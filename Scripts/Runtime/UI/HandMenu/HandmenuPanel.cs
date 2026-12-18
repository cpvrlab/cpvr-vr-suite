using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.UI
{
    public enum PanelType
    {
        Static,
        Dynamic
    }

    public sealed class HandmenuPanel : MonoBehaviour
    {
        [field: SerializeField] public HandMenuController HandMenuController { get; private set; }
        [field: SerializeField] public PanelType PanelType { get; private set; } = PanelType.Static;
        [field: SerializeField] public Sprite Sprite { get; private set; }
        [field: SerializeField] public string PanelName { get; private set; }

        void Start() => Init();

        public void OnBackClicked()
        {
            if (HandMenuController == null) return;
            HandMenuController.OpenMainPanel();
        }

        static bool s_quitting;

        // Waits until the click sound has played, then quits. Awaitable instead of a coroutine,
        // because the hand menu (and this panel) can be hidden while waiting.
        public async void OnQuitClicked()
        {
            if (s_quitting) return;
            s_quitting = true;

            var delay = HandMenuController != null ? HandMenuController.ClickSoundDuration : 0f;
            if (delay > 0f)
                await Awaitable.WaitForSecondsAsync(delay);

#if UNITY_EDITOR
            s_quitting = false;
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void Init()
        {
            if (HandMenuController == null)
                HandMenuController = FindAnyObjectByType(typeof(HandMenuController), FindObjectsInactive.Include) as HandMenuController;
            if (HandMenuController != null)
                HandMenuController.RegisterPanel(this);
            else
                Debug.LogError($"[PANEL {transform.name}]: No HandMenuController found to attach panel to.");
        }
    }
}
