using System.Collections;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Gestures;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;

namespace cpvr_vr_suite.Scripts.Runtime.Core
{
    public class HandGestureInputReader : MonoBehaviour, IXRInputButtonReader
    {
        [SerializeField]
        [Tooltip("The hand tracking events component to subscribe to receive updated joint data to be used for gesture detection.")]
        XRHandTrackingEvents m_handTrackingEvents;

        [SerializeField]
        [Tooltip("The hand shape or pose that must be detected for the gesture to be performed.")]
        ScriptableObject m_handShapeOrPose;

        [SerializeField]
        [Tooltip("The minimum amount of time the hand must be held in the required shape and orientation for the gesture to be performed.")]
        float m_minimumHoldTime = 0.2f;

        [SerializeField]
        [Tooltip("The interval at which the gesture detection is performed.")]
        float m_gestureDetectionInterval = 0.1f;

        [SerializeField]
        [Tooltip("Optional, looser hand shape or pose that keeps the gesture going once it is performed. Without it, the shape or pose above is used.")]
        ScriptableObject m_holdShapeOrPose;

        [SerializeField]
        [Tooltip("How long the hand may miss the shape or pose before a performed gesture ends, in seconds. Bridges short tracking errors.")]
        float m_releaseDelay;

        bool m_wasDetected;
        float m_lastDetectedTime;
        float m_timeOfLastConditionCheck;
        float m_holdStartTime;
        bool m_currentlyPerformed, m_frameCheck;
        BoolReference m_wasDetectedThisFrame, m_wasReleasedThisFrame;

        void Start()
        {
            m_wasDetectedThisFrame = new BoolReference(false);
            m_wasReleasedThisFrame = new BoolReference(false);

            m_handTrackingEvents.jointsUpdated.AddListener(OnJointsUpdated);
        }

        void Update()
        {
            if (m_currentlyPerformed && !m_frameCheck)
                StartCoroutine(TrueForOneFrame(m_wasDetectedThisFrame));
            else if (!m_currentlyPerformed && m_frameCheck)
                StartCoroutine(TrueForOneFrame(m_wasReleasedThisFrame));

            m_frameCheck = m_currentlyPerformed;
        }

        void OnDestroy()
        {
            if (m_handTrackingEvents != null)
                m_handTrackingEvents.jointsUpdated.RemoveListener(OnJointsUpdated);
        }

        void OnJointsUpdated(XRHandJointsUpdatedEventArgs eventArgs)
        {
            if (!isActiveAndEnabled || Time.time < m_timeOfLastConditionCheck + m_gestureDetectionInterval)
                return;

            var required = m_currentlyPerformed && m_holdShapeOrPose != null ? m_holdShapeOrPose : m_handShapeOrPose;
            var wasPerformed = m_currentlyPerformed;
            UpdateGesture(CheckConditions(required, eventArgs), Time.timeSinceLevelLoad);

            // With a separate hold pose the limits are meant to be tuned, so log what ended the gesture
            if (wasPerformed && !m_currentlyPerformed && m_holdShapeOrPose != null)
                LogRelease(eventArgs.hand);

            m_timeOfLastConditionCheck = Time.time;
        }

        static bool CheckConditions(ScriptableObject shapeOrPose, XRHandJointsUpdatedEventArgs eventArgs) =>
            shapeOrPose switch
            {
                XRHandShape shape => shape.CheckConditions(eventArgs),
                XRHandPose pose => pose.CheckConditions(eventArgs),
                _ => false
            };

        void UpdateGesture(bool detected, float time)
        {
            if (detected)
            {
                if (!m_wasDetected)
                    m_holdStartTime = time;

                m_lastDetectedTime = time;
                if (time - m_holdStartTime > m_minimumHoldTime)
                    m_currentlyPerformed = true;
            }
            else if (m_currentlyPerformed && time - m_lastDetectedTime < m_releaseDelay)
            {
                return;
            }
            else
            {
                m_currentlyPerformed = false;
            }

            m_wasDetected = detected;
        }

        void LogRelease(XRHand hand)
        {
            string Curl(XRHandFingerID finger, XRFingerShapeTypes type)
            {
                var shape = hand.CalculateFingerShape(finger, type);
                var hasValue = type == XRFingerShapeTypes.FullCurl ? shape.TryGetFullCurl(out var value) : shape.TryGetTipCurl(out value);
                return hasValue ? value.ToString("F2") : "-";
            }

            Debug.Log($"[Gesture] {hand.handedness} {m_handShapeOrPose.name} ended: index curl {Curl(XRHandFingerID.Index, XRFingerShapeTypes.FullCurl)}, " +
                $"tip curl middle {Curl(XRHandFingerID.Middle, XRFingerShapeTypes.TipCurl)}, ring {Curl(XRHandFingerID.Ring, XRFingerShapeTypes.TipCurl)}, " +
                $"little {Curl(XRHandFingerID.Little, XRFingerShapeTypes.TipCurl)}");
        }

        IEnumerator TrueForOneFrame(BoolReference boolRef)
        {
            boolRef.Value = true;
            yield return new WaitForEndOfFrame();
            boolRef.Value = false;
        }

        public bool ReadIsPerformed()
        {
            return m_currentlyPerformed;
        }

        public float ReadValue()
        {
            return m_currentlyPerformed ? 1 : 0;
        }

        public bool ReadWasCompletedThisFrame()
        {
            return m_wasReleasedThisFrame.Value;
        }

        public bool ReadWasPerformedThisFrame()
        {
            return m_wasDetectedThisFrame.Value;
        }

        public bool TryReadValue(out float value)
        {
            value = m_currentlyPerformed ? 1 : 0;
            return m_currentlyPerformed;
        }

        class BoolReference
        {
            public bool Value { get; set; }
            public BoolReference(bool reference)
            {
                Value = reference;
            }
        }
    }
}