using System.Collections.Generic;
using cpvr_vr_suite.Scripts.Runtime.Core;
using cpvr_vr_suite.Scripts.Runtime.Network;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace cpvr_vr_suite.Scripts.Runtime.UI
{
    /// <summary>
    /// The Networking panel of the hand menu. Shows the state of <see cref="LobbyConnector"/> and
    /// forwards clicks to it; the flow itself runs on the persistent NetworkController.
    /// </summary>
    public class NetworkPanel : MonoBehaviour
    {
        const string k_noLobbyHint =
            "No lobby found yet. Some Wi-Fi networks block devices from seeing each other. " +
            "Use a dedicated router or hotspot, or enter the host's code.";

        [Header("Main Content")]
        [SerializeField] GameObject m_mainContent;
        [SerializeField] TMP_Text m_title;
        [SerializeField] Button m_hostButton;
        [SerializeField] Button m_clientButton;
        [SerializeField] TMP_Text m_infoText;

        [Header("Search Content")]
        [SerializeField] GameObject m_searchContent;
        [SerializeField] GameObject m_spinner;
        [SerializeField] TMP_Text m_searchStatusText;
        [SerializeField] GameObject m_lobbyList;
        [SerializeField] Transform m_lobbyListContent;
        [SerializeField] Button m_lobbyButtonPrefab;
        [SerializeField] TMP_Text m_searchHintText;
        [SerializeField] Button m_searchCancelButton;
        [SerializeField] Button m_manualJoinButton;

        [Header("Manual Join Content")]
        [SerializeField] GameObject m_manualContent;
        [SerializeField] TMP_InputField m_joincodeInputField;
        [SerializeField] TMP_Text m_manualMessageText;
        [SerializeField] Button m_connectButton;
        [SerializeField] Button m_manualBackButton;

        [Header("Lobby Content")]
        [SerializeField] GameObject m_lobbyContent;
        [SerializeField] Lobby m_lobby;
        [SerializeField] CalibrationManager m_calibrationManager;
        [SerializeField] TMP_Text m_joincodeText;
        [SerializeField] Button m_calibrationButton;
        [SerializeField] Button m_exitButton;
        [SerializeField] Toggle m_localTeleportToggle;

        bool m_isCalibrating;
        LobbyConnector m_connector;
        HandMenuController m_handMenuController;
        readonly Dictionary<DiscoveredLobby, Button> m_lobbyButtons = new();

        LobbyConnector Connector
        {
            get
            {
                if (m_connector == null && NetworkController.Instance != null)
                    m_connector = NetworkController.Instance.LobbyConnector;
                return m_connector;
            }
        }

        void Awake()
        {
            m_hostButton.onClick.AddListener(() => WithConnector(c => c.StartHost()));
            m_clientButton.onClick.AddListener(() => WithConnector(c => c.StartSearch()));

            m_searchCancelButton.onClick.AddListener(CancelSearchOrJoin);
            m_manualJoinButton.onClick.AddListener(() => WithConnector(c => c.EnterManualEntry()));

            m_connectButton.onClick.AddListener(JoinWithCode);
            m_joincodeInputField.onSubmit.AddListener(_ => JoinWithCode());
            m_manualBackButton.onClick.AddListener(() => WithConnector(c => c.LeaveManualEntry()));

            m_calibrationButton.onClick.AddListener(Calibrate);
            m_exitButton.onClick.AddListener(() => WithConnector(c => c.Leave()));

            m_localTeleportToggle.isOn = false;
            m_localTeleportToggle.onValueChanged.AddListener(ToggleLocalTeleport);

            // For the panel's whole lifetime, not OnEnable: the session can end while the hand
            // menu is hidden, and calibration mode must still be left (B8)
            NetworkController.OnNetworkSessionEnded += OnSessionEnded;
        }

        void OnDestroy()
        {
            NetworkController.OnNetworkSessionEnded -= OnSessionEnded;
        }

        void OnEnable()
        {
            if (Connector != null)
                Connector.Changed += Render;
            Render();
        }

        void OnDisable()
        {
            if (m_connector != null)
                m_connector.Changed -= Render;
        }

        void WithConnector(System.Action<LobbyConnector> action)
        {
            var connector = Connector;
            if (connector != null)
                action(connector);
        }

        void CancelSearchOrJoin()
        {
            if (Connector == null) return;
            if (Connector.State == LobbyConnectionState.Joining)
                Connector.CancelJoin();
            else
                Connector.CancelSearch();
        }

        void JoinWithCode()
        {
            if (Connector == null || Connector.State != LobbyConnectionState.ManualEntry) return;
            Connector.JoinWithCode(m_joincodeInputField.text);
        }

        void Render()
        {
            var connector = Connector;
            if (connector == null)
            {
                ShowContent(m_mainContent);
                m_title.text = "Multiplayer";
                m_infoText.text = "Multiplayer is not available: start the app from the NetworkBootstrap scene.";
                m_hostButton.interactable = false;
                m_clientButton.interactable = false;
                return;
            }

            m_hostButton.interactable = true;
            m_clientButton.interactable = true;

            switch (connector.State)
            {
                case LobbyConnectionState.Idle:
                    ShowContent(m_mainContent);
                    m_title.text = "Multiplayer";
                    m_infoText.text = connector.Message;
                    break;
                case LobbyConnectionState.Searching:
                    ShowContent(m_searchContent);
                    m_title.text = "Join";
                    RenderSearch(connector);
                    break;
                case LobbyConnectionState.Joining:
                    ShowContent(m_searchContent);
                    m_title.text = "Join";
                    RenderJoining(connector);
                    break;
                case LobbyConnectionState.ManualEntry:
                    ShowContent(m_manualContent);
                    m_title.text = "Join Code";
                    RenderManualEntry(connector);
                    break;
                case LobbyConnectionState.Connected:
                    ShowContent(m_lobbyContent);
                    m_title.text = "Lobby";
                    m_joincodeText.text = string.IsNullOrEmpty(connector.SessionCode)
                        ? "Address: " + connector.SessionAddress
                        : "Lobby Code: " + connector.SessionCode;
                    break;
            }
        }

        void ShowContent(GameObject content)
        {
            m_mainContent.SetActive(content == m_mainContent);
            m_searchContent.SetActive(content == m_searchContent);
            m_manualContent.SetActive(content == m_manualContent);
            m_lobbyContent.SetActive(content == m_lobbyContent);
        }

        void RenderSearch(LobbyConnector connector)
        {
            var lobbies = connector.Lobbies;
            m_spinner.SetActive(true);
            m_searchStatusText.text = lobbies.Count == 0 ? "Searching for lobbies…" : "Pick a lobby to join:";
            m_lobbyList.SetActive(lobbies.Count > 0);
            UpdateLobbyButtons(lobbies);

            if (!string.IsNullOrEmpty(connector.Message))
                m_searchHintText.text = connector.Message;
            else
                m_searchHintText.text = connector.ManualJoinOffered && lobbies.Count == 0 ? k_noLobbyHint : string.Empty;

            m_searchCancelButton.gameObject.SetActive(true);
            m_manualJoinButton.gameObject.SetActive(connector.ManualJoinOffered);
        }

        void RenderJoining(LobbyConnector connector)
        {
            m_spinner.SetActive(true);
            m_searchStatusText.text = $"Joining {connector.JoinTargetName}…";
            m_lobbyList.SetActive(false);
            m_searchHintText.text = string.Empty;
            m_searchCancelButton.gameObject.SetActive(true);
            m_manualJoinButton.gameObject.SetActive(false);
        }

        void RenderManualEntry(LobbyConnector connector)
        {
            var available = connector.Network.IsSlash24;
            m_joincodeInputField.gameObject.SetActive(available);
            m_connectButton.gameObject.SetActive(available);

            if (!available)
                m_manualMessageText.text = connector.ManualJoinUnavailableMessage;
            else if (!string.IsNullOrEmpty(connector.Message))
                m_manualMessageText.text = connector.Message;
            else
                m_manualMessageText.text = "Enter the code shown in the host's lobby.";
        }

        // One button per lobby, updated in place so a beacon doesn't rebuild a button being poked
        void UpdateLobbyButtons(IReadOnlyList<DiscoveredLobby> lobbies)
        {
            var stale = new List<DiscoveredLobby>();
            foreach (var pair in m_lobbyButtons)
            {
                var found = false;
                foreach (var lobby in lobbies)
                    if (lobby == pair.Key) { found = true; break; }
                if (!found) stale.Add(pair.Key);
            }

            foreach (var lobby in stale)
            {
                if (m_lobbyButtons[lobby] != null)
                    Destroy(m_lobbyButtons[lobby].gameObject);
                m_lobbyButtons.Remove(lobby);
            }

            for (var i = 0; i < lobbies.Count; i++)
            {
                var lobby = lobbies[i];
                if (!m_lobbyButtons.TryGetValue(lobby, out var button) || button == null)
                {
                    button = Instantiate(m_lobbyButtonPrefab, m_lobbyListContent);
                    button.gameObject.SetActive(true);
                    var label = button.GetComponentInChildren<TMP_Text>();
                    label.textWrappingMode = TextWrappingModes.NoWrap;
                    label.enableAutoSizing = true;
                    label.fontSizeMin = 10;
                    label.fontSizeMax = 18;
                    button.onClick.AddListener(() => WithConnector(c => c.Join(lobby)));
                    RegisterSoundFeedback(button);
                    m_lobbyButtons[lobby] = button;
                }

                var players = lobby.PlayerCount == 1 ? "1 player" : $"{lobby.PlayerCount} players";
                button.GetComponentInChildren<TMP_Text>().text = lobby.IsCompatible
                    ? $"{lobby.DisplayName} · {players}"
                    : $"{lobby.DisplayName} · other app version";
                button.interactable = lobby.IsCompatible;
                button.transform.SetSiblingIndex(i);
            }
        }

        void RegisterSoundFeedback(Button button)
        {
            if (m_handMenuController == null && TryGetComponent<HandmenuPanel>(out var panel))
                m_handMenuController = panel.HandMenuController;
            if (m_handMenuController != null)
                m_handMenuController.AddButtonSoundFeedback(button);
        }

        void Calibrate()
        {
            m_isCalibrating = !m_isCalibrating;
            UpdateCalibrationButton();
            RigManager.Instance.Get<RigOrchestrator>().BlockTeleport(this, m_isCalibrating);
            m_calibrationManager.Calibrate();
        }

        // Leaving the session while calibrating ends calibration mode without saving the markers
        void OnSessionEnded()
        {
            if (!m_isCalibrating) return;
            m_isCalibrating = false;
            UpdateCalibrationButton();
            if (RigManager.Instance != null)
                RigManager.Instance.Get<RigOrchestrator>().BlockTeleport(this, false);
            if (m_calibrationManager != null)
                m_calibrationManager.CancelCalibration();
        }

        void UpdateCalibrationButton()
        {
            var buttonText = m_calibrationButton.transform.GetChild(0).GetComponent<TMP_Text>();
            buttonText.text = m_isCalibrating ? "Finish calibration" : "Calibrate";
        }

        void ToggleLocalTeleport(bool value)
        {
            if (NetworkController.Instance == null || NetworkController.Instance.GroupedTeleportationManager == null) return;
            NetworkController.Instance.GroupedTeleportationManager.SetLocalTeleportation(value);
        }
    }
}
