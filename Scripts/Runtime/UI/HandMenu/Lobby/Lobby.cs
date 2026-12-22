using System.Collections.Generic;
using System.Linq;
using cpvr_vr_suite.Scripts.Runtime.Network;
using Unity.Netcode;
using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.UI
{
    public class Lobby : MonoBehaviour
    {
        [SerializeField] LobbyEntry m_lobbyEntryPrefab;
        [SerializeField] Transform m_content;
        readonly List<LobbyEntry> m_lobbyEntries = new();

        void Awake()
        {
            // For the whole lifetime: the session can end while the lobby view is hidden, and
            // Netcode starts client ids at 0 again, so old rows would be reused in the next session
            NetworkController.OnNetworkSessionEnded += ClearEntries;
        }

        void OnDestroy()
        {
            NetworkController.OnNetworkSessionEnded -= ClearEntries;
        }

        void OnEnable()
        {
            if (NetworkManager.Singleton == null) return;
            NetworkManager.Singleton.OnConnectionEvent += HandleConnectionEvent;
            UpdateLobby();
        }

        void OnDisable()
        {
            if (NetworkManager.Singleton != null)
                NetworkManager.Singleton.OnConnectionEvent -= HandleConnectionEvent;
        }

        void HandleConnectionEvent(NetworkManager manager, ConnectionEventData data)
        {
            switch (data.EventType)
            {
                case ConnectionEvent.PeerConnected:
                    HandlePlayerSpawn(data.ClientId);
                    break;
                case ConnectionEvent.PeerDisconnected:
                    HandlePlayerDespawn(data.ClientId);
                    break;
                case ConnectionEvent.ClientConnected:
                    HandlePlayerSpawn(manager.LocalClientId);
                    // Only set for the local client of a non-host; the server's event has none
                    if (data.PeerClientIds.IsCreated)
                        foreach (var peerId in data.PeerClientIds)
                            HandlePlayerSpawn(peerId);
                    // On the server this event also comes for every client that connects
                    if (manager.IsServer && data.ClientId != manager.LocalClientId)
                        HandlePlayerSpawn(data.ClientId);
                    break;
                case ConnectionEvent.ClientDisconnected:
                    if (data.ClientId == manager.LocalClientId)
                        ClearEntries();
                    break;
            }
        }

        void UpdateLobby()
        {
            var networkManager = NetworkManager.Singleton;
            if (!networkManager.IsConnectedClient)
            {
                ClearEntries();
                return;
            }

            // Materialised: the loops below change m_lobbyEntries (B9)
            var connectedClientIds = networkManager.ConnectedClientsIds.ToList();
            m_lobbyEntries.RemoveAll(entry => entry == null);
            var existingClientIds = m_lobbyEntries.Select(x => x.ClientId).ToList();
            var missingIds = connectedClientIds.Except(existingClientIds).ToList();
            var removedIds = existingClientIds.Except(connectedClientIds).ToList();

            foreach (var missingId in missingIds)
                HandlePlayerSpawn(missingId);

            foreach (var removedId in removedIds)
                HandlePlayerDespawn(removedId);
        }

        void HandlePlayerSpawn(ulong clientId)
        {
            m_lobbyEntries.RemoveAll(entry => entry == null);
            if (m_lobbyEntries.Any(x => x.ClientId == clientId)) return;

            var networkManager = NetworkManager.Singleton;
            var entry = Instantiate(m_lobbyEntryPrefab, m_content);
            entry.Initialise(clientId,
                networkManager.LocalClientId == clientId,
                clientId == NetworkManager.ServerClientId);
            m_lobbyEntries.Add(entry);
            entry.SetName("Player " + clientId);

            if (networkManager.IsHost)
            {
                entry.SetKickButtonVisibility(networkManager.LocalClientId != clientId);
                // The row goes when Netcode reports the disconnect, not on the click (B11)
                entry.AddListener(() =>
                {
                    entry.SetKickButtonInteractable(false);
                    networkManager.DisconnectClient(clientId, "Kicked by host");
                });
            }

            m_lobbyEntries.Sort((x, y) => x.ClientId.CompareTo(y.ClientId));
            for (var i = 0; i < m_lobbyEntries.Count; i++)
                m_lobbyEntries[i].transform.SetSiblingIndex(i);
        }

        void HandlePlayerDespawn(ulong clientId)
        {
            m_lobbyEntries.RemoveAll(entry => entry == null);
            var entryToRemove = m_lobbyEntries.FirstOrDefault(x => x.ClientId == clientId);
            if (entryToRemove == null) return;

            m_lobbyEntries.Remove(entryToRemove);
            entryToRemove.transform.SetParent(null);
            Destroy(entryToRemove.gameObject);
        }

        void ClearEntries()
        {
            foreach (var entry in m_lobbyEntries)
            {
                if (entry == null) continue;
                entry.transform.SetParent(null);
                Destroy(entry.gameObject);
            }
            m_lobbyEntries.Clear();
        }
    }
}
