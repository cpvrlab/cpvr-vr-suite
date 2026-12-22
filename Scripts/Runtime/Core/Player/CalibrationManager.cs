using cpvr_vr_suite.Scripts.Runtime.Network;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    public class CalibrationManager : MonoBehaviour
    {
        [SerializeField] Collider m_planeCollider;
        [SerializeField] Transform m_firstMarker;
        [SerializeField] Transform m_secondMarker;

        Passthrough m_passthrough;
        bool m_isCalibrating;

        void Start()
        {
            m_isCalibrating = false;
            m_firstMarker.gameObject.SetActive(false);
            m_secondMarker.gameObject.SetActive(false);

            if (MarkerPrefs.LoadPrefs(out var pos1, out var pos2))
            {
                m_firstMarker.position = pos1;
                m_secondMarker.position = pos2;
            }

            m_passthrough = RigManager.Instance ? RigManager.Instance.Get<Passthrough>() : null;
        }

        public void Calibrate()
        {
            m_isCalibrating = !m_isCalibrating;

            m_passthrough.ActivePassthrough(m_isCalibrating, !m_isCalibrating);

            SetInteractables(!m_isCalibrating);

            m_firstMarker.gameObject.SetActive(m_isCalibrating);
            m_secondMarker.gameObject.SetActive(m_isCalibrating);
            m_planeCollider.enabled = m_isCalibrating;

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
            m_isCalibrating = false;

            if (m_passthrough != null)
                m_passthrough.ActivePassthrough(false, true);

            SetInteractables(true);

            m_firstMarker.gameObject.SetActive(false);
            m_secondMarker.gameObject.SetActive(false);
            m_planeCollider.enabled = false;

            // Same as Start: the markers show the saved calibration again
            if (MarkerPrefs.LoadPrefs(out var pos1, out var pos2))
            {
                m_firstMarker.position = pos1;
                m_secondMarker.position = pos2;
            }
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

