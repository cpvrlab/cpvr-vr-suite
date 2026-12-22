using UnityEngine;

namespace cpvr_vr_suite.Scripts.Runtime.UI
{
    /// <summary>
    /// Turns its transform in steps while active, like <see cref="LoadingIndicator"/>. Driven by
    /// Update instead of a coroutine, so it keeps turning after the hand menu was hidden and shown.
    /// </summary>
    public class Spinner : MonoBehaviour
    {
        [SerializeField] float m_stepDegrees = 45f;
        [SerializeField] float m_stepInterval = 0.125f;

        float m_nextStep;

        void OnEnable() => m_nextStep = Time.unscaledTime + m_stepInterval;

        void Update()
        {
            if (Time.unscaledTime < m_nextStep) return;
            m_nextStep = Time.unscaledTime + m_stepInterval;
            transform.Rotate(0f, 0f, -m_stepDegrees);
        }
    }
}
