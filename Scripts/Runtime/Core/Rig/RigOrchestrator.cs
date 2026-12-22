using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    public class RigOrchestrator : MonoBehaviour
    {
        public Transform Origin { get; private set; }

        [field: SerializeField] public GameObject Camera { get; private set; }
        [field: SerializeField] public HandInteractorManager LeftHandInteractorManager { get; private set; }
        [field: SerializeField] public HandInteractorManager RightHandInteractorManager { get; private set; }

        readonly List<InteractorManager> m_interactorManagers = new();
        readonly HashSet<object> m_teleportBlockers = new();

        /// <summary>True while a hand points with its teleport ray (teleport or calibration).</summary>
        public bool IsPointing =>
            (LeftHandInteractorManager != null && LeftHandInteractorManager.IsPointing) ||
            (RightHandInteractorManager != null && RightHandInteractorManager.IsPointing);

        void Awake()
        {
            Origin = transform;

            var managers = GetComponentsInChildren<InteractorManager>();
            m_interactorManagers.AddRange(managers);
        }

        public void SwitchToRay()
        {
            if (TryGetInteractorManager<HandMenuManager>(out var handMenuManager))
                handMenuManager.Blocked = true;
            else
                Debug.LogWarning("No HandMenuManager for the right hand found.");
        }

        public void ToggleHandMenu(bool value)
        {
            if (!TryGetInteractorManager<HandMenuManager>(out var handMenuManager)) return;

            // Closing must always get through: blocking the menu hides it, and the rays would stay blocked
            if (value && handMenuManager.Blocked) return;

            if (TryGetInteractorManager<GazeManager>(out var gazeManager))
                gazeManager.BlockInteractor(value);
            else
                Debug.LogWarning("No GazeManager found.");

            BlockTeleport(handMenuManager, value);
        }

        public bool TryGetInteractorManager<T>(out T interactorManager) where T : InteractorManager
        {
            interactorManager = m_interactorManagers.OfType<T>().FirstOrDefault();
            return interactorManager != null;
        }

        // Hand menu and network ray ownership block independently; teleport stays blocked while any source holds a block
        public void BlockTeleport(object source, bool value)
        {
            if (value)
                m_teleportBlockers.Add(source);
            else
                m_teleportBlockers.Remove(source);

            var blocked = m_teleportBlockers.Count > 0;
            if (LeftHandInteractorManager != null)
                LeftHandInteractorManager.BlockTeleport(blocked);
            if (RightHandInteractorManager != null)
                RightHandInteractorManager.BlockTeleport(blocked);
        }
    }
}
