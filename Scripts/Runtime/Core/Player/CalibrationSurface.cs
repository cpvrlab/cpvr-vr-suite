using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    /// <summary>
    /// The floor the teleport rays point at during calibration. It is confirmed like a teleport
    /// area (on select exit), but reports the position instead of moving the user.
    /// </summary>
    public class CalibrationSurface : XRBaseInteractable, IXRReticleDirectionProvider
    {
        /// <summary>A ray confirmed a position (world space) on this surface.</summary>
        public event Action<XRRayInteractor, Vector3> PositionConfirmed;

        protected override void Awake()
        {
            interactionLayers = InteractionLayerMask.GetMask("Teleport");
            selectMode = InteractableSelectMode.Multiple;
            base.Awake();
        }

        protected override void OnSelectExited(SelectExitEventArgs args)
        {
            base.OnSelectExited(args);

            // Canceled: the hand stopped pointing before the other hand released the pinch
            if (args.isCanceled || args.interactorObject is not XRRayInteractor ray) return;
            if (!ray.TryGetCurrent3DRaycastHit(out var hit) || !colliders.Contains(hit.collider)) return;

            PositionConfirmed?.Invoke(ray, hit.point);
        }

        // The reticle is a copy of the marker, so it lies on the floor in the marker's direction
        public void GetReticleDirection(IXRInteractor interactor, Vector3 hitNormal, out Vector3 reticleUp,
            out Vector3? optionalReticleForward)
        {
            reticleUp = transform.up;
            optionalReticleForward = transform.forward;
        }
    }
}
