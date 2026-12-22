using System.Collections.Generic;
using System.Linq;
using cpvr_vr_suite.Scripts.Runtime.Util;
using cpvr_vr_suite.Scripts.Runtime.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace cpvr_vr_suite.Scripts.Runtime.UI
{
    public class HandMenuController : MonoBehaviour
    {
        public bool OpenLastPanel { get; set; }

        [SerializeField] SoundClip _hoverClip;
        [SerializeField] SoundClip _clickClip;
        [SerializeField] bool _playHoverSound;

        [Header("UI Panels")]
        [SerializeField] List<HandmenuPanel> _panels;
        [SerializeField, Tooltip("Optional. Shows the app version in the corner of whichever panel is open.")]
        TMP_Text _versionText;

        HandmenuPanel m_lastPanel = null;
        RigOrchestrator m_orchestrator;
        bool m_initialized = false;
        EventTrigger.Entry m_hover;
        EventTrigger.Entry m_select;
        EventTrigger.Entry m_deselect;
        readonly HashSet<Selectable> m_elementsWithFeedback = new();

        void Awake()
        {
            m_hover = new EventTrigger.Entry();
            m_hover.eventID = EventTriggerType.PointerEnter;
            m_hover.callback.AddListener(_ => { PlaySound(_hoverClip); });

            // Input fields keep their selection while they are edited.
            m_select = new EventTrigger.Entry();
            m_select.eventID = EventTriggerType.Select;
            m_select.callback.AddListener(_ => { PlaySound(_clickClip); });

            m_deselect = new EventTrigger.Entry();
            m_deselect.eventID = EventTriggerType.Deselect;
            m_deselect.callback.AddListener(_ => { PlaySound(_clickClip); });

            // Subscribed for the whole lifetime, not in OnEnable: the XRI HandMenu hides the menu
            // (its parent) when the palm turns away, and dynamic panels must still be removed
            // when the scene changes while the menu is hidden.
            SceneManager.activeSceneChanged += OnActiveSceneChanged;

            if (_versionText != null)
                _versionText.text = "v" + Application.version;
        }

        void OnDestroy()
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        }

        void Start()
        {
            m_orchestrator = RigManager.Instance ? RigManager.Instance.Get<RigOrchestrator>() : null;
            OpenLastPanel = PlayerPrefs.GetInt("reopenPanel") == 1;
            CloseAllPanels();
        }

        void OnDisable()
        {
            CloseAllPanels();

            if (m_orchestrator != null)
                m_orchestrator.ToggleHandMenu(false);
        }

        void OnActiveSceneChanged(Scene _, Scene __) => UnregisterDynamicPanels();

        public void OpenPanel(HandmenuPanel panel)
        {
            CloseAllPanels();
            panel.gameObject.SetActive(true);
            m_lastPanel = panel;

            // Attached to the panel, because panels don't all sit at the same height
            if (_versionText != null)
            {
                _versionText.transform.SetParent(panel.transform, false);
                _versionText.transform.SetAsLastSibling();
                _versionText.gameObject.SetActive(true);
            }
        }

        public void OpenMainPanel()
        {
            CloseAllPanels();
            OpenPanel(_panels.First());
        }

        public void ToggleMenu()
        {
            // The menu pinch also arrives while the menu is hidden (palm turned away, or the user
            // looks elsewhere). Opening it then would block the teleport rays with no menu in sight.
            if (!isActiveAndEnabled) return;

            foreach (var panel in _panels)
            {
                if (panel.gameObject.activeSelf)
                {
                    CloseAllPanels();
                    if (m_orchestrator != null)
                        m_orchestrator.ToggleHandMenu(false);
                    return;
                }
            }

            // While one hand points, a pinch of the menu hand is the confirmation, not the menu gesture
            if (m_orchestrator != null && m_orchestrator.IsPointing) return;

            if (OpenLastPanel && m_lastPanel != null && _panels.Contains(m_lastPanel))
                OpenPanel(m_lastPanel);
            else
                OpenMainPanel();

            if (m_orchestrator != null)
                m_orchestrator.ToggleHandMenu(true);
        }

        public void RegisterPanel(HandmenuPanel panel)
        {
            if (!m_initialized)
                InitializeMainPanel();

            panel.transform.SetParent(transform);
            panel.transform.SetPositionAndRotation(_panels.First().transform.position, _panels.First().transform.rotation);
            panel.transform.localScale = Vector3.one;

            if (!gameObject.activeInHierarchy)
                panel.GetComponent<RectTransform>().localPosition = new Vector3(0, 50, 0);

            AddUiElementSoundFeedback(panel);

            if (!_panels.Contains(panel))
            {
                _panels.First().GetComponent<MainPanel>().AddPanelButton(panel);
                _panels.Add(panel);
                panel.gameObject.SetActive(false);
            }
        }

        public void UnregisterDynamicPanels()
        {
            var dynamicPanels = _panels.Where(item => item.PanelType == PanelType.Dynamic).ToList();
            if (!_panels.First().TryGetComponent<MainPanel>(out var mainPanel))
            {
                Debug.LogError("First panel does not have a MainPanel Component.");
                return;
            }

            foreach (var panel in dynamicPanels)
            {
                mainPanel.RemovePanelButton(panel);
                _panels.Remove(panel);
                // The version label must not be destroyed together with the panel
                if (_versionText != null && _versionText.transform.parent == panel.transform)
                {
                    _versionText.gameObject.SetActive(false);
                    _versionText.transform.SetParent(transform, false);
                }
                panel.transform.SetParent(null);
                panel.gameObject.SetActive(false);
                Destroy(panel.gameObject);
            }
        }

        void InitializeMainPanel()
        {
            if (_panels.First().TryGetComponent<MainPanel>(out var mainPanel))
            {
                m_initialized = true;
                RegisterPanel(_panels.First());
                mainPanel.SetHandMenuController(this);
            }
        }

        void CloseAllPanels()
        {
            foreach (var panel in _panels) panel.gameObject.SetActive(false);
        }

        /// <summary>How long the click sound plays, in seconds (a lower pitch plays longer).</summary>
        public float ClickSoundDuration =>
            _clickClip.clip != null ? _clickClip.clip.length / Mathf.Max(0.1f, _clickClip.pitch - 0.025f) : 0f;

        void PlaySound(SoundClip clip)
        {
            var go = new GameObject("SoundFX");
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.clip = clip.clip;
            source.volume = clip.volume;
            source.pitch = clip.pitch + Random.Range(-0.025f, 0.025f);
            source.Play();
            Destroy(go, clip.clip.length * 1.1f);
        }

        // Includes inactive elements: panels such as the Networking panel show and hide parts of
        // themselves, and those parts were left without click sound.
        void AddUiElementSoundFeedback(HandmenuPanel panel)
        {
            var buttons = panel.GetComponentsInChildren<Button>(true);
            foreach (var button in buttons)
                AddButtonSoundFeedback(button);

            var toggles = panel.GetComponentsInChildren<Toggle>(true);
            foreach (var toggle in toggles)
                AddToggleSoundFeedback(toggle);

            var inputFields = panel.GetComponentsInChildren<TMP_InputField>(true);
            foreach (var inputField in inputFields)
                AddInputFieldSoundFeedback(inputField);
        }

        // Buttons and toggles get the click sound from onClick / onValueChanged, so it plays
        // whenever the element really fires, however it was triggered. An EventTrigger is only
        // added for the optional hover sound, because it also takes drag and scroll events.
        public void AddButtonSoundFeedback(Button button)
        {
            if (!m_elementsWithFeedback.Add(button)) return;
            button.onClick.AddListener(OnElementActivated);
            AddHoverSound(button.gameObject);
        }

        public void AddToggleSoundFeedback(Toggle toggle)
        {
            if (!m_elementsWithFeedback.Add(toggle)) return;
            toggle.onValueChanged.AddListener(_ => OnElementActivated());
            AddHoverSound(toggle.gameObject);
        }

        void AddHoverSound(GameObject go)
        {
            if (!_playHoverSound) return;
            var uiInteraction = go.AddComponent<EventTrigger>();
            uiInteraction.triggers.Add(m_hover);
        }

        // Plays the click sound and clears the selection. A selected element shows its Selected
        // color instead of the Highlighted color, so without this a second poke on the same
        // element would show no hover.
        void OnElementActivated()
        {
            PlaySound(_clickClip);
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(null);
        }

        public void AddInputFieldSoundFeedback(TMP_InputField inputField)
        {
            if (!m_elementsWithFeedback.Add(inputField)) return;
            var uiInteraction = inputField.gameObject.AddComponent<EventTrigger>();
            if (_playHoverSound) uiInteraction.triggers.Add(m_hover);
            uiInteraction.triggers.Add(m_select);
            uiInteraction.triggers.Add(m_deselect);
        }
    }
}
