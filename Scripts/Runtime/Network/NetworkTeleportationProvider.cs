using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

namespace cpvr_vr_suite.Scripts.Runtime.Network
{
    public class NetworkTeleportationProvider : TeleportationProvider
    {
        LineRenderer m_currentRayRenderer;
        public GroupedTeleportationManager GroupedTeleportationManager { get; set; }

        bool m_isSuspended;

        /// <summary>
        /// While true, the teleport rays are used for something else (the calibration): they don't
        /// teleport, are not shared with the other users and are not blocked by another user's ray.
        /// </summary>
        public bool IsSuspended
        {
            get => m_isSuspended;
            set
            {
                m_isSuspended = value;
                if (GroupedTeleportationManager != null)
                    GroupedTeleportationManager.UpdateTeleportBlock();
            }
        }

        [field: SerializeField] public GameObject LeftHandTeleport { get; private set; }
        bool m_leftPreviousState;
        [field: SerializeField] public GameObject RightHandTeleport { get; private set; }
        bool m_rightPreviousState;

        protected override void Update()
        {
            if (GroupedTeleportationManager != null)
            {
                var leftState = LeftHandTeleport.activeSelf && !IsSuspended;
                var rightState = RightHandTeleport.activeSelf && !IsSuspended;

                if (m_leftPreviousState != leftState)
                {
                    if (leftState)
                        OnInteractionStarted(LeftHandTeleport);
                    else
                        OnInteractionEnded(LeftHandTeleport);
                }

                if (m_rightPreviousState != rightState)
                {
                    if (rightState)
                        OnInteractionStarted(RightHandTeleport);
                    else
                        OnInteractionEnded(RightHandTeleport);
                }

                m_leftPreviousState = leftState;
                m_rightPreviousState = rightState;

                if (GroupedTeleportationManager.OwnsTeleportRay() &&
                    m_currentRayRenderer != null)
                {
                    var positionArray = new Vector3[m_currentRayRenderer.positionCount];
                    m_currentRayRenderer.GetPositions(positionArray);

                    GroupedTeleportationManager.SetPositionsData(new PositionsData { Positions = positionArray });
                }
            }

            base.Update();
        }

        public override bool QueueTeleportRequest(TeleportRequest teleportRequest)
        {
            var condition = !IsSuspended && (GroupedTeleportationManager == null || GroupedTeleportationManager.OwnsTeleportRay() || GroupedTeleportationManager.LocalTeleportation);
            Debug.Log($"Teleport request success: {condition}");
            return condition && base.QueueTeleportRequest(teleportRequest);
        }

        void OnInteractionStarted(GameObject interactorObject)
        {
            if (!interactorObject.name.Contains("Teleport")) return;
            if(!GroupedTeleportationManager.ClaimOwnership()) return;

            interactorObject.TryGetComponent(out m_currentRayRenderer);
        }

        void OnInteractionEnded(GameObject interactorObject)
        {
            if (!interactorObject.name.Contains("Teleport")) return;
            // Only the hand that claimed the ray may release it, else the other hand's active ray loses ownership
            if (m_currentRayRenderer == null || m_currentRayRenderer.gameObject != interactorObject) return;

            m_currentRayRenderer = null;
            GroupedTeleportationManager.ReleaseOwnership();
        }
    }
}
