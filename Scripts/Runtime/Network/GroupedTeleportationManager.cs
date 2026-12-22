using System;
using System.Collections.Generic;
using System.Linq;
using cpvr_vr_suite.Scripts.Runtime.Core;
using Unity.Collections;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace cpvr_vr_suite.Scripts.Runtime.Network
{
    public class GroupedTeleportationManager : NetworkBehaviour
    {
        [field: SerializeField] public bool LocalTeleportation { get; private set; }
        [SerializeField] LineRenderer m_lineRenderer;

        NetworkTeleportationProvider m_networkTeleportationProvider;
        readonly NetworkVariable<ulong> m_ownerId = new(ulong.MaxValue);
        readonly NetworkVariable<PositionsData> m_positionsData = new(new PositionsData
        {
            Positions = Array.Empty<Vector3>()
        });

        Vector3[] m_markers = new Vector3[2];
        Vector3 m_teleportOffset;

        // True once this client knows the room markers, from a saved calibration or a new one
        public bool IsCalibrated { get; private set; }

        // True while a calibrated network session aligns the virtual world with the real room for all
        // co-located users. This manager then sets the rig pose alone: other scripts must not move or
        // turn the rig, or they break the shared alignment.
        public static bool IsRoomAlignmentActive
        {
            get
            {
                var manager = NetworkController.Instance != null
                    ? NetworkController.Instance.GroupedTeleportationManager
                    : null;
                return manager != null && manager.IsSpawned && manager.IsCalibrated;
            }
        }

        public override void OnNetworkSpawn()
        {
            NetworkController.Instance.GroupedTeleportationManager = this;

            if (MarkerPrefs.LoadPrefs(out var pos1, out var pos2))
            {
                m_markers[0] = pos1;
                m_markers[1] = pos2;
                IsCalibrated = true;
                RecenterXROrigin();
            }

            LocalTeleportation = false;
            m_networkTeleportationProvider = RigManager.Instance.Get<NetworkTeleportationProvider>();
            m_networkTeleportationProvider.GroupedTeleportationManager = this;
            m_networkTeleportationProvider.locomotionStarted += OnLocomotionStarted;
            m_networkTeleportationProvider.locomotionEnded += OnLocomotionEnded;

            m_ownerId.OnValueChanged += (_, newOwnerId) =>
            {
                Debug.Log($"Ray owner id: {newOwnerId}");
                m_lineRenderer.enabled = IsOwnedByOther(newOwnerId);
                UpdateTeleportBlock();
            };

            m_positionsData.OnValueChanged += (_, newValue) => UpdateLineRenderer(newValue.Positions);

            NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler("TeleportPositionMessage",
                ReceiveTeleportPosition);

            NetworkManager.SceneManager.OnLoadEventCompleted += OnLoadEventCompleted;
        }

        public override void OnNetworkDespawn()
        {
            if (m_networkTeleportationProvider != null)
            {
                m_networkTeleportationProvider.GroupedTeleportationManager = null;
                m_networkTeleportationProvider.locomotionStarted -= OnLocomotionStarted;
                m_networkTeleportationProvider.locomotionEnded -= OnLocomotionEnded;
            }
            NetworkManager.SceneManager.OnLoadEventCompleted -= OnLoadEventCompleted;

            if (RigManager.Instance != null && RigManager.Instance.TryGet<RigOrchestrator>(out var orchestrator))
                orchestrator.BlockTeleport(this, false);
        }

        static bool IsOwnedByOther(ulong ownerId) =>
            ownerId != NetworkManager.Singleton.LocalClientId && ownerId != ulong.MaxValue;

        /// <summary>
        /// Blocks the local teleport rays while another user owns the shared ray, except while they
        /// are suspended from teleporting anyway (calibration).
        /// </summary>
        public void UpdateTeleportBlock()
        {
            if (!IsSpawned) return;
            var suspended = m_networkTeleportationProvider != null && m_networkTeleportationProvider.IsSuspended;
            RigManager.Instance.Get<RigOrchestrator>().BlockTeleport(this, IsOwnedByOther(m_ownerId.Value) && !suspended);
        }

        public bool OwnsTeleportRay() => m_ownerId.Value == NetworkManager.Singleton.LocalClientId;

        void ReceiveTeleportPosition(ulong senderId, FastBufferReader messagePayload)
        {
            messagePayload.ReadValueSafe(out ForceNetworkSerializeByMemcpy<Vector3> teleportPosition);

            SetNewPosition(teleportPosition, !LocalTeleportation);
        }

        void OnLoadEventCompleted(string _, LoadSceneMode __, List<ulong> ___, List<ulong> ____)
        {
            //Debug.Log("OnLoadEventCompleted()");
            SetNewPosition(Vector3.zero, true);
        }

        public void SetMarkers(Vector3[] markers)
        {
            m_markers = markers;
            IsCalibrated = true;
        }

        void SetNewPosition(Vector3 position, bool withRecenter)
        {
            Debug.Log($"Setting new position to: {position}");
            transform.position = position;

            if (withRecenter)
                RecenterXROrigin();
        }

        public void RecenterXROrigin()
        {
            var xrOriginTransform = RigManager.Instance.Get<XROrigin>().transform;

            // Without room markers there is no room direction to align with: move the rig to the group
            // position but keep the user's view direction. Turning it to a fixed angle would also swing
            // the head around the origin and move the teleport owner off the target.
            if (!IsCalibrated)
            {
                xrOriginTransform.position = transform.position;
                return;
            }

            var localOrigin = m_markers[0];
            var localForward = (m_markers[1] - m_markers[0]).normalized;
            var angle = Vector3.SignedAngle(localForward, Vector3.forward, Vector3.up);

            xrOriginTransform.SetPositionAndRotation(transform.position, Quaternion.AngleAxis(angle, Vector3.up));
            xrOriginTransform.position = xrOriginTransform.TransformPoint(-localOrigin);
        }

        void UpdateLineRenderer(Vector3[] positions)
        {
            if (!m_lineRenderer.enabled) return;

            m_lineRenderer.positionCount = positions.Length;
            m_lineRenderer.SetPositions(positions);
        }

        public void SetLocalTeleportation(bool status)
        {
            LocalTeleportation = status;
            if (!status)
                RecenterXROrigin();
        }

        public bool ClaimOwnership()
        {
            if (m_ownerId.Value == ulong.MaxValue)
            {
                ClaimOwnershipRpc();
                return true;
            }
            else return false;
        }

        public void ReleaseOwnership()
        {
            // Not checked with OwnsTeleportRay: after a short point, the claim may not be back from
            // the server yet, and the ray would stay owned and block the others. The server checks.
            if (IsSpawned)
                ReleaseOwnershipRpc();
        }

        // Offset must be taken before the local teleport moves the camera; locomotionEnded fires after it
        void OnLocomotionStarted(LocomotionProvider _) => m_teleportOffset = GetOffset();

        void OnLocomotionEnded(LocomotionProvider _) => StartTeleportation();

        public void StartTeleportation()
        {
            if (OwnsTeleportRay() &&
                m_positionsData.Value.Positions?.Length > 0)
            {
                var position = m_positionsData.Value.Positions.Last() + m_teleportOffset;
                SendTeleportPositionRpc(position);
            }
        }

        public void SetPositionsData(PositionsData data)
        {
            if (OwnsTeleportRay())
                SetPositionsDataRpc(data);
        }

        Vector3 GetOffset()
        {
            var pos = transform.position;
            var camera = RigManager.Instance.Get<XROrigin>().Camera.transform.position;
            camera.y = pos.y;
            return pos - camera;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void ClaimOwnershipRpc(RpcParams rpcParams = default)
        {
            if (m_ownerId.Value == ulong.MaxValue)
                m_ownerId.Value = rpcParams.Receive.SenderClientId;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void SetPositionsDataRpc(PositionsData data, RpcParams rpcParams = default)
        {
            if (m_ownerId.Value == rpcParams.Receive.SenderClientId)
                m_positionsData.Value = data;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void ReleaseOwnershipRpc(RpcParams rpcParams = default)
        {
            if (m_ownerId.Value == rpcParams.Receive.SenderClientId)
                m_ownerId.Value = ulong.MaxValue;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void SendTeleportPositionRpc(Vector3 teleportPosition)
        {
            var messageContent = new ForceNetworkSerializeByMemcpy<Vector3>(teleportPosition);
            var writer = new FastBufferWriter(1100, Allocator.Temp);
            var customMessagingManager = NetworkManager.CustomMessagingManager;
            using (writer)
            {
                writer.WriteValueSafe(messageContent);
                customMessagingManager.SendNamedMessageToAll("TeleportPositionMessage", writer);
            }
        }
    }
}