using System;
using cpvr_vr_suite.Scripts.Runtime.Util;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace cpvr_vr_suite.Scripts.Runtime.Network
{
    public class NetworkController : Singleton<NetworkController>
    {
        public static event Action OnNetworkSessionStarted;
        public static event Action OnNetworkSessionEnded;

        [SerializeField] NetworkManager m_networkManagerPrefab;
        [SerializeField] NetworkSceneController m_networkSceneControllerPrefab;
        public NetworkSceneController NetworkSceneController { get; set; }
        [SerializeField] GroupedTeleportationManager m_groupedTeleportationManagerPrefab;
        public GroupedTeleportationManager GroupedTeleportationManager { get; set; }

        /// <summary>Lobby beacons (host) and the search for them (client).</summary>
        public LobbyDiscovery LobbyDiscovery { get; private set; }
        /// <summary>The host / join flow the Networking panel shows.</summary>
        public LobbyConnector LobbyConnector { get; private set; }

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;

            // Normally on the prefab; added here so an older prefab still works
            LobbyDiscovery = TryGetComponent(out LobbyDiscovery discovery) ? discovery : gameObject.AddComponent<LobbyDiscovery>();
            LobbyConnector = TryGetComponent(out LobbyConnector connector) ? connector : gameObject.AddComponent<LobbyConnector>();
        }

        void Start()
        {
            //Spawn Network prefabs
            Instantiate(m_networkManagerPrefab);
            NetworkManager.Singleton.OnConnectionEvent += OnClientConnected;
            NetworkManager.Singleton.OnClientStarted += OnClientStarted;
            NetworkManager.Singleton.OnClientStopped += OnClientStopped;

            SceneManager.LoadScene("XRRigBootstrap");
        }

        void OnClientStarted()
        {
            if (NetworkManager.Singleton.IsServer)
                SpawnNetworkObjects();
        }

        void OnClientStopped(bool wasHost) => OnNetworkSessionEnded?.Invoke();

        void OnClientConnected(NetworkManager manager, ConnectionEventData data)
        {
            if (data.EventType == ConnectionEvent.ClientConnected &&
                data.ClientId == manager.LocalClientId)
                OnNetworkSessionStarted?.Invoke();
        }

        void SpawnNetworkObjects()
        {
            if (NetworkSceneController == null)
            {
                NetworkSceneController = Instantiate(m_networkSceneControllerPrefab);
                NetworkSceneController.GetComponent<NetworkObject>().Spawn(false);
            }

            if (GroupedTeleportationManager == null)
            {
                GroupedTeleportationManager = Instantiate(m_groupedTeleportationManagerPrefab);
                GroupedTeleportationManager.GetComponent<NetworkObject>().Spawn(false);
            }
        }

        void OnDestroy()
        {
            if (NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnConnectionEvent -= OnClientConnected;
                NetworkManager.Singleton.OnClientStarted -= OnClientStarted;
                NetworkManager.Singleton.OnClientStopped -= OnClientStopped;
            }
        }
    }
}
