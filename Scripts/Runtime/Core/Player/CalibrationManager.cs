using System.Linq;
using cpvr_vr_suite.Scripts.Runtime.Network;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    /// <summary>
    /// Calibrates the room for co-located sessions with two markers on the floor. They are placed
    /// with the teleport gesture: point with one hand, confirm with the other. The right hand
    /// places the first (red) marker, the left hand the second (blue) one.
    /// </summary>
    public class CalibrationManager : MonoBehaviour
    {
        [SerializeField] CalibrationSurface m_surface;
        [SerializeField] Collider m_planeCollider;
        [SerializeField] Transform m_firstMarker;
        [SerializeField] Transform m_secondMarker;

        Passthrough m_passthrough;
        CalibrationMarker m_rightHandMarker;
        CalibrationMarker m_leftHandMarker;
        bool m_isCalibrating;

        void Start()
        {
            m_isCalibrating = false;
            m_firstMarker.gameObject.SetActive(false);
            m_secondMarker.gameObject.SetActive(false);
            m_surface.enabled = false;

            LoadMarkers();

            m_passthrough = RigManager.Instance ? RigManager.Instance.Get<Passthrough>() : null;
        }

        void OnEnable() => m_surface.PositionConfirmed += PlaceMarker;

        void OnDisable() => m_surface.PositionConfirmed -= PlaceMarker;

        // After HandInteractorManager.Update, which switches the teleport rays on and off
        void LateUpdate()
        {
            if (!m_isCalibrating) return;
            m_rightHandMarker.UpdateDimming();
            m_leftHandMarker.UpdateDimming();
        }

        public void Calibrate()
        {
            SetCalibrating(!m_isCalibrating);

            if (!m_isCalibrating)
                SaveCalibration();
        }

        /// <summary>
        /// Leaves calibration mode without saving, e.g. when the session ends meanwhile. The
        /// markers go back to the last saved calibration.
        /// </summary>
        public void CancelCalibration()
        {
            if (!m_isCalibrating) return;
            SetCalibrating(false);
            LoadMarkers();
        }

        void SetCalibrating(bool value)
        {
            m_isCalibrating = value;
            Debug.Log($"[Calibration] {(value ? "Started" : "Ended")}");
            FindRays();

            if (m_passthrough != null)
                m_passthrough.ActivePassthrough(value, !value);

            SetInteractables(!value);

            // The teleport rays now place the markers: they must neither teleport nor be shared
            // with the other users
            if (RigManager.Instance != null &&
                RigManager.Instance.TryGet<NetworkTeleportationProvider>(out var teleportationProvider))
                teleportationProvider.IsSuspended = value;

            m_planeCollider.enabled = value;
            m_surface.enabled = value;

            // Only the calibration floor: colliders of the hidden scene would block the rays
            LayerMask raycastMask = 1 << m_planeCollider.gameObject.layer;
            m_rightHandMarker.SetActive(value, raycastMask);
            m_leftHandMarker.SetActive(value, raycastMask);
        }

        void FindRays()
        {
            if (m_rightHandMarker != null) return;

            // Hands and controllers; the rays are inactive while nobody points
            var teleportLayer = InteractionLayerMask.GetMask("Teleport");
            var rays = RigManager.Instance.Get<XROrigin>().GetComponentsInChildren<XRRayInteractor>(true)
                .Where(ray => ray.interactionLayers.value == teleportLayer)
                .ToList();
            m_rightHandMarker = new CalibrationMarker(m_firstMarker,
                rays.Where(ray => ray.handedness == InteractorHandedness.Right));
            m_leftHandMarker = new CalibrationMarker(m_secondMarker,
                rays.Where(ray => ray.handedness == InteractorHandedness.Left));
        }

        void PlaceMarker(XRRayInteractor interactor, Vector3 position)
        {
            if (!m_isCalibrating) return;
            if (m_rightHandMarker.IsPlacedBy(interactor))
                m_firstMarker.position = position;
            else if (m_leftHandMarker.IsPlacedBy(interactor))
                m_secondMarker.position = position;
            Debug.Log($"[Calibration] {interactor.handedness} hand placed its marker at {position}");
        }

        // The saved positions are relative to the XR Origin, like in SaveCalibration
        void LoadMarkers()
        {
            if (!MarkerPrefs.LoadPrefs(out var pos1, out var pos2)) return;
            m_firstMarker.localPosition = pos1;
            m_secondMarker.localPosition = pos2;
        }

        void SaveCalibration()
        {
            Vector3[] coordinates = { m_firstMarker.localPosition, m_secondMarker.localPosition };

            MarkerPrefs.SavePrefs(coordinates[0], coordinates[1]);

            // Without a network session the markers are only saved: GroupedTeleportationManager
            // loads them when the next session starts
            var manager = NetworkController.Instance != null
                ? NetworkController.Instance.GroupedTeleportationManager
                : null;
            if (manager == null || !manager.IsSpawned)
                return;

            manager.SetMarkers(coordinates);
            manager.RecenterXROrigin();
        }

        void SetInteractables(bool value)
        {
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            foreach (var root in roots)
            {
                if (root.TryGetComponent<VRPlayerBehaviour>(out _)) continue;
                if (root.TryGetComponent<RigManager>(out _)) continue;
                foreach (var interactable in root.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>())
                    interactable.enabled = value;
                foreach (var snapVolume in root.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Interactables.XRInteractableSnapVolume>())
                    snapVolume.enabled = value;
            }
        }
    }
}

