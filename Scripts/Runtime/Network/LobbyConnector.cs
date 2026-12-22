using System;
using System.Collections.Generic;
using System.Net;
using cpvr_vr_suite.Scripts.Runtime.Util;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.Network
{
    public enum LobbyConnectionState
    {
        /// <summary>No session; Host and Join are offered.</summary>
        Idle,
        /// <summary>Listening for lobbies; joins a single one by itself while auto-join is armed.</summary>
        Searching,
        /// <summary>The user types a join code. Listening goes on, auto-join is off.</summary>
        ManualEntry,
        /// <summary>Connecting to a lobby.</summary>
        Joining,
        /// <summary>In a session, as host or client.</summary>
        Connected
    }

    /// <summary>
    /// The multiplayer flow behind the Networking panel: host, search, auto-join, manual join,
    /// cancel and leave. The panel only shows this state and forwards clicks, so the flow goes on
    /// while the hand menu is hidden and the panel never gets stuck.
    /// </summary>
    public class LobbyConnector : MonoBehaviour
    {
        [Tooltip("Seconds of searching without a lobby before the manual join code is offered.")]
        [SerializeField] float m_manualJoinDelay = 5f;

        public LobbyConnectionState State { get; private set; } = LobbyConnectionState.Idle;

        /// <summary>The state, the message or the list of lobbies changed.</summary>
        public event Action Changed;

        /// <summary>Last result to show: an error, or why the session ended. Empty when there is none.</summary>
        public string Message { get; private set; } = string.Empty;

        /// <summary>This device's network, read when Host or Join is pressed.</summary>
        public LocalNetworkInfo Network { get; private set; }

        /// <summary>The next single compatible lobby heard is joined by itself.</summary>
        public bool AutoJoinArmed { get; private set; }

        /// <summary>The search ran long enough, or auto-join is off: offer the manual join code.</summary>
        public bool ManualJoinOffered { get; private set; }

        public bool IsHost { get; private set; }

        /// <summary>"Lobby 42" while joining.</summary>
        public string JoinTargetName { get; private set; } = string.Empty;

        /// <summary>Join code of the current session; empty when the host's network is not /24.</summary>
        public string SessionCode { get; private set; } = string.Empty;

        /// <summary>Host address of the current session.</summary>
        public string SessionAddress { get; private set; } = string.Empty;

        public float SearchElapsed => IsSearchState ? Time.realtimeSinceStartup - m_searchStartTime : 0f;

        public IReadOnlyList<DiscoveredLobby> Lobbies =>
            m_discovery != null ? m_discovery.Lobbies : Array.Empty<DiscoveredLobby>();

        public LobbyDiscovery Discovery => m_discovery;

        bool IsSearchState => State is LobbyConnectionState.Searching or LobbyConnectionState.ManualEntry
            or LobbyConnectionState.Joining;

        LobbyDiscovery m_discovery;
        float m_searchStartTime;
        LobbyConnectionState m_stateBeforeJoin = LobbyConnectionState.Searching;
        bool m_cancellingJoin;
        bool m_leaving;
        ushort m_defaultPort;

        void Awake()
        {
            if (!TryGetComponent(out m_discovery))
                m_discovery = gameObject.AddComponent<LobbyDiscovery>();
        }

        void OnEnable()
        {
            NetworkController.OnNetworkSessionStarted += HandleSessionStarted;
            NetworkController.OnNetworkSessionEnded += HandleSessionEnded;
            m_discovery.LobbiesChanged += HandleLobbiesChanged;
        }

        void OnDisable()
        {
            NetworkController.OnNetworkSessionStarted -= HandleSessionStarted;
            NetworkController.OnNetworkSessionEnded -= HandleSessionEnded;
            m_discovery.LobbiesChanged -= HandleLobbiesChanged;
        }

        void Update()
        {
            if (!IsSearchState || ManualJoinOffered || SearchElapsed < m_manualJoinDelay) return;
            ManualJoinOffered = true;
            Changed?.Invoke();
        }

        #region Actions

        public void StartHost()
        {
            if (!CanStartSession(out var networkManager, out var transport)) return;

            m_discovery.StopSearch();
            Network = LocalNetworkInfo.Get();
            transport.ConnectionData.Port = m_defaultPort;
            IsHost = true;
            SessionCode = Network.IsSlash24 ? Network.LastOctet.ToString() : string.Empty;
            SessionAddress = Network.IsValid ? Network.Address.ToString() : string.Empty;
            Message = string.Empty;
            Debug.Log($"[LobbyConnector] Starting host on {Network}, code '{SessionCode}'");

            if (networkManager.StartHost())
            {
                // The host's own ClientConnected usually arrives inside StartHost
                if (networkManager.IsConnectedClient && State != LobbyConnectionState.Connected)
                    HandleSessionStarted();
                return;
            }

            IsHost = false;
            SetState(LobbyConnectionState.Idle, "Could not start a session.");
        }

        /// <summary>Join pressed: listen for lobbies and join a single one by itself.</summary>
        public void StartSearch()
        {
            if (!CanStartSession(out _, out _)) return;

            Network = LocalNetworkInfo.Get();
            m_searchStartTime = Time.realtimeSinceStartup;
            AutoJoinArmed = true;
            ManualJoinOffered = false;
            var message = string.Empty;

            if (!m_discovery.StartSearch())
            {
                DisarmAutoJoin();
                message = $"Can't search for lobbies: {m_discovery.LastError}.";
            }
            else if (!Network.IsValid)
            {
                message = "This headset seems to have no network connection.";
            }

            Debug.Log($"[LobbyConnector] Searching on {Network}");
            SetState(LobbyConnectionState.Searching, message);
        }

        public void CancelSearch()
        {
            if (State is not (LobbyConnectionState.Searching or LobbyConnectionState.ManualEntry)) return;
            m_discovery.StopSearch();
            AutoJoinArmed = false;
            SetState(LobbyConnectionState.Idle, string.Empty);
        }

        public void EnterManualEntry()
        {
            if (State != LobbyConnectionState.Searching) return;
            DisarmAutoJoin();
            SetState(LobbyConnectionState.ManualEntry, string.Empty);
        }

        public void LeaveManualEntry()
        {
            if (State != LobbyConnectionState.ManualEntry) return;
            SetState(LobbyConnectionState.Searching, string.Empty);
        }

        /// <summary>Joins the host whose last octet is <paramref name="text"/> (/24 networks only).</summary>
        public void JoinWithCode(string text)
        {
            if (State != LobbyConnectionState.ManualEntry) return;
            text = text?.Trim() ?? string.Empty;

            if (!Network.IsSlash24)
            {
                SetMessage(ManualJoinUnavailableMessage);
                return;
            }

            if (!int.TryParse(text, out var number) || number < 1 || number > 254)
            {
                SetMessage(text.Length == 0
                    ? "Enter the host's join code."
                    : $"'{text}' is not a join code. Enter a number from 1 to 254.");
                return;
            }

            if (number == Network.LastOctet)
            {
                SetMessage($"{number} is this headset's own code. Enter the code shown by the host.");
                return;
            }

            Network.TryGetSlash24Address(number, out var address);
            Join(address, DefaultPort, "Lobby " + number, number.ToString());
        }

        public void Join(DiscoveredLobby lobby)
        {
            if (lobby == null || State is not (LobbyConnectionState.Searching or LobbyConnectionState.ManualEntry)) return;

            if (!lobby.IsCompatible)
            {
                SetMessage($"{lobby.DisplayName} runs app version {lobby.AppVersion}; this headset has {Application.version}.");
                return;
            }

            Join(lobby.Address, lobby.Port, lobby.DisplayName, lobby.JoinCode);
        }

        public void CancelJoin()
        {
            if (State != LobbyConnectionState.Joining) return;
            var networkManager = NetworkManager.Singleton;
            if (networkManager != null && (networkManager.IsClient || networkManager.IsListening))
            {
                // Shutdown completes in the network update and raises OnNetworkSessionEnded
                m_cancellingJoin = true;
                networkManager.Shutdown();
                return;
            }

            SetState(m_stateBeforeJoin, string.Empty);
        }

        /// <summary>Exit in the lobby view: ends the session (as host: for everyone).</summary>
        public void Leave()
        {
            var networkManager = NetworkManager.Singleton;
            m_discovery.StopAdvertising();
            if (networkManager != null && (networkManager.IsClient || networkManager.IsServer))
            {
                m_leaving = true;
                networkManager.Shutdown();
                return;
            }

            IsHost = false;
            SetState(LobbyConnectionState.Idle, string.Empty);
        }

        #endregion

        public string ManualJoinUnavailableMessage =>
            $"Manual join only works on networks like 192.168.1.x (this network is {Network.PrefixDescription}). " +
            "Lobbies on this network are still found automatically.";

        void Join(IPAddress address, ushort port, string name, string code)
        {
            if (!CanStartSession(out var networkManager, out var transport)) return;

            m_stateBeforeJoin = State;
            DisarmAutoJoin();
            IsHost = false;
            JoinTargetName = name;
            SessionCode = code ?? string.Empty;
            SessionAddress = address.ToString();
            m_cancellingJoin = false;
            transport.ConnectionData.Address = SessionAddress;
            transport.ConnectionData.Port = port;
            Debug.Log($"[LobbyConnector] Joining {name} at {SessionAddress}:{port}");
            SetState(LobbyConnectionState.Joining, string.Empty);

            if (!networkManager.StartClient())
                SetState(m_stateBeforeJoin, $"Could not join {name}.");
        }

        void HandleLobbiesChanged()
        {
            if (State == LobbyConnectionState.Searching && AutoJoinArmed)
            {
                DiscoveredLobby single = null;
                var compatible = 0;
                foreach (var lobby in Lobbies)
                {
                    if (!lobby.IsCompatible) continue;
                    compatible++;
                    single = lobby;
                }

                if (compatible == 1)
                {
                    Join(single);
                    return;
                }

                // Several lobbies heard at once: let the user pick
                if (compatible > 1)
                    DisarmAutoJoin();
            }

            Changed?.Invoke();
        }

        void HandleSessionStarted()
        {
            m_discovery.StopSearch();
            AutoJoinArmed = false;

            if (IsHost)
            {
                var transport = GetTransport(NetworkManager.Singleton);
                var port = transport != null ? transport.ConnectionData.Port : DefaultPort;
                m_discovery.StartAdvertising(Network, port, SessionCode, CountPlayers);
            }

            SetState(LobbyConnectionState.Connected, string.Empty);
        }

        void HandleSessionEnded()
        {
            m_discovery.StopAdvertising();
            var networkManager = NetworkManager.Singleton;
            var reason = networkManager != null ? networkManager.DisconnectReason : string.Empty;

            if (!string.IsNullOrEmpty(reason))
                Debug.Log($"[LobbyConnector] Session ended in state {State}: {reason}");

            switch (State)
            {
                case LobbyConnectionState.Joining:
                    // The search is still running; back to the list or the code entry
                    SetState(m_stateBeforeJoin, m_cancellingJoin ? string.Empty : $"Could not join {JoinTargetName}.");
                    break;
                case LobbyConnectionState.Connected:
                    IsHost = false;
                    SetState(LobbyConnectionState.Idle, m_leaving ? string.Empty : ReadableReason(reason));
                    break;
                default:
                    IsHost = false;
                    break;
            }

            m_cancellingJoin = false;
            m_leaving = false;
        }

        // Reasons set by a host ("Kicked by host", "Disconnected due to host shutting down.") are
        // shown as they are; Netcode's own transport messages start with "[Disconnect Event]"
        static string ReadableReason(string reason)
        {
            if (string.IsNullOrEmpty(reason) || reason.StartsWith("["))
                return "The connection to the session was lost.";
            return reason;
        }

        void DisarmAutoJoin()
        {
            AutoJoinArmed = false;
            ManualJoinOffered = true;
        }

        void SetState(LobbyConnectionState state, string message)
        {
            State = state;
            Message = message ?? string.Empty;
            Changed?.Invoke();
        }

        void SetMessage(string message)
        {
            Message = message ?? string.Empty;
            Changed?.Invoke();
        }

        static int CountPlayers()
        {
            var networkManager = NetworkManager.Singleton;
            return networkManager != null && networkManager.IsServer ? networkManager.ConnectedClientsIds.Count : 0;
        }

        ushort DefaultPort
        {
            get
            {
                if (m_defaultPort == 0)
                {
                    var transport = GetTransport(NetworkManager.Singleton);
                    m_defaultPort = transport != null ? transport.ConnectionData.Port : (ushort)7777;
                }
                return m_defaultPort;
            }
        }

        static UnityTransport GetTransport(NetworkManager networkManager) =>
            networkManager != null ? networkManager.GetComponent<UnityTransport>() : null;

        bool CanStartSession(out NetworkManager networkManager, out UnityTransport transport)
        {
            networkManager = NetworkManager.Singleton;
            transport = GetTransport(networkManager);
            if (networkManager == null || transport == null)
            {
                SetMessage("Multiplayer is not available: no NetworkManager.");
                return false;
            }

            if (networkManager.IsListening || networkManager.ShutdownInProgress)
            {
                SetMessage("The last session is still closing. Try again in a moment.");
                return false;
            }

            // Read before the first join changes the transport's port
            _ = DefaultPort;
            return true;
        }
    }
}
