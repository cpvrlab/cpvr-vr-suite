using UnityEngine;
using UnityEngine.XR.Hands;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    public class HandInteractorManager : MonoBehaviour
    {
        [field: SerializeField] public SkinnedMeshRenderer HandMeshRenderer { get; private set; }
        [field: SerializeField] public XRHandTrackingEvents HandTrackingEvents { get; private set; }
        [SerializeField] InteractorControl[] m_interactorControls;

        const string k_teleportInteractorName = "Teleport Interactor";

        /// <summary>True while this hand points with its teleport ray.</summary>
        public bool IsPointing
        {
            get
            {
                if (!isActiveAndEnabled) return false;
                foreach (var control in m_interactorControls)
                    if (control.interactor.name == k_teleportInteractorName && control.IsActive)
                        return true;
                return false;
            }
        }

        void Update()
        {
            foreach (var control in m_interactorControls)
                control.interactor.SetActive(control.IsActive);
        }

        public void BlockTeleport(bool value)
        {
            foreach (var item in m_interactorControls)
            {
                if (item.interactor.name == k_teleportInteractorName)
                {
                    item.blocked = value;
                    Debug.Log($"{transform.name}: the teleport interactor is now blocked: {value}");
                }
            }
        }

        public bool TryGetHandPosition(out Transform handTransform)
        {
            handTransform = HandMeshRenderer.rootBone.transform;
            return HandTrackingEvents.handIsTracked;
        }
    }
}
