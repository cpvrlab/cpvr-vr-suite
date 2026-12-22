using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    /// <summary>
    /// Lets the teleport rays of one hand place a calibration marker: while active, the rays take
    /// the marker's color, hit only the calibration floor and show a copy of the marker as reticle.
    /// The marker itself is greyed out while the hand points.
    /// </summary>
    class CalibrationMarker
    {
        const float k_validAlpha = 0.6f;
        const float k_invalidAlpha = 0.25f;
        const float k_dimAmount = 0.85f;
        const float k_reticleScale = 1.05f;
        static readonly Color s_dimColor = new(0.3f, 0.3f, 0.3f);
        static readonly int s_baseColor = Shader.PropertyToID("_BaseColor");

        readonly Transform m_marker;
        readonly Renderer[] m_renderers;
        readonly Color m_color;
        readonly MaterialPropertyBlock m_dimProperties = new();
        readonly GameObject m_reticle;
        readonly List<Ray> m_rays = new();

        bool m_active;
        bool m_dimmed;

        public CalibrationMarker(Transform marker, IEnumerable<XRRayInteractor> interactors)
        {
            m_marker = marker;
            m_renderers = marker.GetComponentsInChildren<Renderer>(true);
            m_color = m_renderers[0].sharedMaterial.GetColor(s_baseColor);
            m_dimProperties.SetColor(s_baseColor, Color.Lerp(m_color, s_dimColor, k_dimAmount));

            m_reticle = Object.Instantiate(marker.gameObject, marker.parent);
            m_reticle.name = marker.name + " Reticle";
            // Slightly bigger, so it doesn't flicker against the marker it was just placed on
            m_reticle.transform.localScale *= k_reticleScale;
            m_reticle.SetActive(false);

            foreach (var interactor in interactors)
                if (interactor.TryGetComponent<XRInteractorLineVisual>(out var visual))
                    m_rays.Add(new Ray(interactor, visual));
        }

        public bool IsPlacedBy(XRRayInteractor interactor)
        {
            foreach (var ray in m_rays)
                if (ray.Interactor == interactor) return true;
            return false;
        }

        public void SetActive(bool value, LayerMask raycastMask)
        {
            if (m_active == value) return;
            m_active = value;

            foreach (var ray in m_rays)
            {
                if (value)
                    ray.Override(raycastMask, m_reticle, SolidGradient(m_color, k_validAlpha), SolidGradient(m_color, k_invalidAlpha));
                else
                    ray.Restore();
            }

            m_reticle.SetActive(false);
            m_marker.gameObject.SetActive(value);
            SetDimmed(false);
        }

        /// <summary>Call every frame while active.</summary>
        public void UpdateDimming()
        {
            var isPointing = false;
            foreach (var ray in m_rays)
                isPointing |= ray.Interactor.isActiveAndEnabled;
            SetDimmed(isPointing);
        }

        void SetDimmed(bool value)
        {
            if (m_dimmed == value) return;
            m_dimmed = value;
            foreach (var renderer in m_renderers)
                renderer.SetPropertyBlock(value ? m_dimProperties : null);
        }

        static Gradient SolidGradient(Color color, float alpha)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(alpha, 0f), new GradientAlphaKey(alpha, 1f) });
            return gradient;
        }

        class Ray
        {
            public readonly XRRayInteractor Interactor;
            readonly XRInteractorLineVisual m_visual;
            LayerMask m_raycastMask;
            GameObject m_reticle;
            Gradient m_validGradient;
            Gradient m_invalidGradient;

            public Ray(XRRayInteractor interactor, XRInteractorLineVisual visual)
            {
                Interactor = interactor;
                m_visual = visual;
            }

            public void Override(LayerMask raycastMask, GameObject reticle, Gradient valid, Gradient invalid)
            {
                m_raycastMask = Interactor.raycastMask;
                m_reticle = m_visual.reticle;
                m_validGradient = m_visual.validColorGradient;
                m_invalidGradient = m_visual.invalidColorGradient;

                Interactor.raycastMask = raycastMask;
                m_visual.reticle = reticle;
                m_visual.validColorGradient = valid;
                m_visual.invalidColorGradient = invalid;
            }

            public void Restore()
            {
                if (Interactor == null || m_visual == null) return;
                Interactor.raycastMask = m_raycastMask;
                m_visual.reticle = m_reticle;
                m_visual.validColorGradient = m_validGradient;
                m_visual.invalidColorGradient = m_invalidGradient;
            }
        }
    }
}
