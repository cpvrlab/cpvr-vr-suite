using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using cpvr_vr_suite.Scripts.Runtime.Util;
using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.Network
{
    /// <summary>
    /// Finds lobbies on the local network. A host broadcasts a <see cref="LobbyBeacon"/> once per
    /// second; a searching client listens for them and keeps a list of the lobbies it hears.
    /// Lives on the persistent NetworkController object, so closing the hand menu doesn't stop it.
    /// </summary>
    public class LobbyDiscovery : MonoBehaviour
    {
        [Tooltip("UDP port of the beacons. The game itself uses the transport's port (7777).")]
        [SerializeField] ushort m_discoveryPort = 47777;
        [Tooltip("Seconds between two beacons of a host.")]
        [SerializeField] float m_beaconInterval = 1f;
        [Tooltip("A lobby not heard for this many seconds leaves the list.")]
        [SerializeField] float m_lobbyTimeout = 3f;

        public ushort DiscoveryPort => m_discoveryPort;
        public bool IsAdvertising => m_sender != null;
        public bool IsSearching => m_listener != null;
        public IReadOnlyList<DiscoveredLobby> Lobbies => m_lobbies;
        /// <summary>Why the last StartSearch or StartAdvertising failed.</summary>
        public string LastError { get; private set; } = string.Empty;

        /// <summary>A lobby was found or lost, or its player count or version changed.</summary>
        public event Action LobbiesChanged;

        // Host
        UdpClient m_sender;
        readonly List<IPEndPoint> m_beaconTargets = new();
        readonly LobbyBeacon m_beacon = new();
        Func<int> m_playerCount;
        float m_nextBeaconTime;
        bool m_sendErrorLogged;

        // Client
        UdpClient m_listener;
        readonly List<DiscoveredLobby> m_lobbies = new();
#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject m_multicastLock;
#endif

        void Update() => Tick(Time.realtimeSinceStartup);

        void OnDisable()
        {
            StopAdvertising();
            StopSearch();
        }

        /// <summary>Sends due beacons and reads received ones. Called every frame; public for tests.</summary>
        public void Tick(float now)
        {
            if (m_sender != null && now >= m_nextBeaconTime)
            {
                m_nextBeaconTime = now + m_beaconInterval;
                SendBeacon();
            }

            if (m_listener != null)
                Poll(now);
        }

        #region Host

        /// <summary>Starts broadcasting a beacon for a lobby on the given game port.</summary>
        /// <param name="network">The host's network; its broadcast address is a beacon target.</param>
        /// <param name="gamePort">The port the host listens on.</param>
        /// <param name="joinCode">The join code shown to clients; empty when there is none.</param>
        /// <param name="playerCount">Called before every beacon.</param>
        public bool StartAdvertising(LocalNetworkInfo network, ushort gamePort, string joinCode, Func<int> playerCount)
        {
            StopAdvertising();
            try
            {
                m_sender = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogWarning($"[LobbyDiscovery] Could not open the beacon socket: {e.Message}");
                m_sender = null;
                return false;
            }

            m_beaconTargets.Clear();
            if (network.BroadcastAddress != null)
                m_beaconTargets.Add(new IPEndPoint(network.BroadcastAddress, m_discoveryPort));
            m_beaconTargets.Add(new IPEndPoint(IPAddress.Broadcast, m_discoveryPort));

            m_beacon.app = Application.version;
            m_beacon.port = gamePort;
            m_beacon.code = joinCode ?? string.Empty;
            m_playerCount = playerCount;
            m_sendErrorLogged = false;
            m_nextBeaconTime = 0f;
            Debug.Log($"[LobbyDiscovery] Announcing lobby '{m_beacon.code}' on {network}, game port {gamePort}, discovery port {m_discoveryPort}");
            return true;
        }

        public void StopAdvertising()
        {
            if (m_sender == null) return;
            m_sender.Close();
            m_sender = null;
            Debug.Log("[LobbyDiscovery] Stopped announcing");
        }

        void SendBeacon()
        {
            try
            {
                m_beacon.players = m_playerCount != null ? m_playerCount() : 0;
            }
            catch (Exception)
            {
                m_beacon.players = 0;
            }

            var data = m_beacon.Encode();
            foreach (var target in m_beaconTargets)
            {
                try
                {
                    m_sender.Send(data, data.Length, target);
                }
                catch (Exception e)
                {
                    // No network for a moment (Wi-Fi off, roaming): keep trying, log once
                    if (m_sendErrorLogged) continue;
                    m_sendErrorLogged = true;
                    Debug.LogWarning($"[LobbyDiscovery] Could not send a beacon to {target}: {e.Message}");
                }
            }
        }

        #endregion

        #region Client

        /// <summary>Starts listening for beacons. Clears the list. False when the port can't be opened.</summary>
        public bool StartSearch()
        {
            StopSearch();
            LastError = string.Empty;

            try
            {
                var listener = new UdpClient(AddressFamily.InterNetwork);
                // Several listeners on one PC (Editor and a desktop build) all get the broadcasts
                listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listener.Client.Bind(new IPEndPoint(IPAddress.Any, m_discoveryPort));
                listener.EnableBroadcast = true;
                m_listener = listener;
            }
            catch (Exception e)
            {
                LastError = $"port {m_discoveryPort} could not be opened ({e.Message})";
                Debug.LogWarning($"[LobbyDiscovery] Could not listen for lobbies: {e.Message}");
                m_listener = null;
                return false;
            }

            AcquireMulticastLock();
            Debug.Log($"[LobbyDiscovery] Searching for lobbies on port {m_discoveryPort}");
            return true;
        }

        public void StopSearch()
        {
            if (m_listener != null)
            {
                m_listener.Close();
                m_listener = null;
                ReleaseMulticastLock();
                Debug.Log("[LobbyDiscovery] Stopped searching");
            }

            if (m_lobbies.Count == 0) return;
            m_lobbies.Clear();
            LobbiesChanged?.Invoke();
        }

        void Poll(float now)
        {
            var changed = false;

            // Bounded, so a flood of packets can't stall a frame
            for (var i = 0; i < 64; i++)
            {
                byte[] data;
                IPEndPoint remote = null;
                try
                {
                    if (m_listener.Available <= 0) break;
                    data = m_listener.Receive(ref remote);
                }
                catch (Exception)
                {
                    // Windows reports ICMP errors of earlier sends here; nothing to read now
                    break;
                }

                if (remote == null || !LobbyBeacon.TryDecode(data, data.Length, out var beacon)) continue;

                var lobby = Find(remote.Address);
                if (lobby == null)
                {
                    lobby = new DiscoveredLobby(remote.Address);
                    m_lobbies.Add(lobby);
                    changed = true;
                    lobby.Update(beacon, now);
                    Debug.Log($"[LobbyDiscovery] Found {lobby.DisplayName} at {lobby.Address}:{lobby.Port}, app {lobby.AppVersion}, {lobby.PlayerCount} players");
                }
                else if (lobby.Update(beacon, now))
                {
                    changed = true;
                }
            }

            for (var i = m_lobbies.Count - 1; i >= 0; i--)
            {
                if (now - m_lobbies[i].LastHeard <= m_lobbyTimeout) continue;
                Debug.Log($"[LobbyDiscovery] Lost {m_lobbies[i].DisplayName} at {m_lobbies[i].Address}");
                m_lobbies.RemoveAt(i);
                changed = true;
            }

            if (!changed) return;
            m_lobbies.Sort(CompareLobbies);
            LobbiesChanged?.Invoke();
        }

        DiscoveredLobby Find(IPAddress address)
        {
            foreach (var lobby in m_lobbies)
                if (lobby.Address.Equals(address))
                    return lobby;
            return null;
        }

        // By join code as a number, lobbies without a code last, then by address
        static int CompareLobbies(DiscoveredLobby a, DiscoveredLobby b)
        {
            var hasA = int.TryParse(a.JoinCode, out var codeA);
            var hasB = int.TryParse(b.JoinCode, out var codeB);
            if (hasA && hasB && codeA != codeB) return codeA.CompareTo(codeB);
            if (hasA != hasB) return hasA ? -1 : 1;
            return string.CompareOrdinal(a.Address.ToString(), b.Address.ToString());
        }

        // Android may drop broadcast packets for apps that don't hold a multicast lock
        void AcquireMulticastLock()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                using var context = activity.Call<AndroidJavaObject>("getApplicationContext");
                using var wifi = context.Call<AndroidJavaObject>("getSystemService", "wifi");
                if (wifi == null) return;
                m_multicastLock = wifi.Call<AndroidJavaObject>("createMulticastLock", "LobbyDiscovery");
                m_multicastLock.Call("setReferenceCounted", false);
                m_multicastLock.Call("acquire");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LobbyDiscovery] Could not acquire the multicast lock: {e.Message}");
                m_multicastLock?.Dispose();
                m_multicastLock = null;
            }
#endif
        }

        void ReleaseMulticastLock()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_multicastLock == null) return;
            try
            {
                if (m_multicastLock.Call<bool>("isHeld"))
                    m_multicastLock.Call("release");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LobbyDiscovery] Could not release the multicast lock: {e.Message}");
            }
            m_multicastLock.Dispose();
            m_multicastLock = null;
#endif
        }

        #endregion
    }
}
