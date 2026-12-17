using UnityEngine;

namespace CivilEmpire.Phase1
{
    /// <summary>
    /// Smoothly animates the articulated Blender player rig (Idle, Walk, Run, Turn bank, Jump)
    /// without external animation clip bloat, keeping Android memory footprint minimal.
    /// </summary>
    public sealed class PlayerProceduralAnimator : MonoBehaviour
    {
        [Header("Rig Pivots (Auto-discovered if empty)")]
        [SerializeField] private Transform hips;
        [SerializeField] private Transform torso;
        [SerializeField] private Transform headPivot;
        [SerializeField] private Transform armL;
        [SerializeField] private Transform armR;
        [SerializeField] private Transform legL;
        [SerializeField] private Transform legR;

        [Header("Gait Tuning")]
        [SerializeField] private float walkFrequency = 7.5f;
        [SerializeField] private float runFrequency = 12.0f;
        [SerializeField] private float walkSwingDegrees = 34f;
        [SerializeField] private float runSwingDegrees = 56f;
        [SerializeField] private float blendSpeed = 12f;

        private float _phase;
        private float _currentSpeedNorm;
        private Vector3 _hipsBaseLocalPos;
        private Quaternion _hipsBaseRot;
        private Quaternion _torsoBaseRot;
        private Quaternion _armLBaseRot;
        private Quaternion _armRBaseRot;
        private Quaternion _legLBaseRot;
        private Quaternion _legRBaseRot;
        private bool _pivotsCached;

        private void Awake()
        {
            CachePivots();
        }

        public void CachePivots()
        {
            if (_pivotsCached) return;
            hips ??= FindDeepChild(transform, "Hips");
            torso ??= FindDeepChild(transform, "Torso");
            headPivot ??= FindDeepChild(transform, "HeadPivot");
            armL ??= FindDeepChild(transform, "ArmPivot_L");
            armR ??= FindDeepChild(transform, "ArmPivot_R");
            legL ??= FindDeepChild(transform, "LegPivot_L");
            legR ??= FindDeepChild(transform, "LegPivot_R");

            if (hips != null)
            {
                _hipsBaseLocalPos = hips.localPosition;
                _hipsBaseRot = hips.localRotation;
            }
            if (torso != null) _torsoBaseRot = torso.localRotation;
            if (armL != null) _armLBaseRot = armL.localRotation;
            if (armR != null) _armRBaseRot = armR.localRotation;
            if (legL != null) _legLBaseRot = legL.localRotation;
            if (legR != null) _legRBaseRot = legR.localRotation;

            _pivotsCached = hips != null;
        }

        public void UpdateAnimation(float horizontalSpeed, float maxRunSpeed, bool isRunning, bool isGrounded, float turnRateDegPerSec)
        {
            if (!_pivotsCached) CachePivots();
            if (!_pivotsCached) return;

            float targetNorm = Mathf.Clamp01(horizontalSpeed / Mathf.Max(0.1f, maxRunSpeed));
            _currentSpeedNorm = Mathf.Lerp(_currentSpeedNorm, targetNorm, blendSpeed * Time.deltaTime);

            bool moving = _currentSpeedNorm > 0.04f;
            float freq = isRunning ? runFrequency : walkFrequency;
            if (moving && isGrounded)
            {
                _phase += Time.deltaTime * freq * Mathf.Lerp(0.65f, 1.15f, _currentSpeedNorm);
            }
            else
            {
                _phase += Time.deltaTime * 2.2f; // Idle breathing rhythm
            }

            float swingAmp = isRunning ? runSwingDegrees : walkSwingDegrees;
            float stride = moving ? Mathf.Sin(_phase) * swingAmp * Mathf.Clamp01(_currentSpeedNorm * 1.4f) : 0f;
            float bob = moving && isGrounded ? Mathf.Abs(Mathf.Cos(_phase)) * 0.045f * _currentSpeedNorm : Mathf.Sin(_phase) * 0.012f;

            if (!isGrounded)
            {
                // Airborne jump pose
                hips.localPosition = Vector3.Lerp(hips.localPosition, _hipsBaseLocalPos + Vector3.up * 0.04f, blendSpeed * Time.deltaTime);
                legL.localRotation = Quaternion.Slerp(legL.localRotation, _legLBaseRot * Quaternion.Euler(28f, 0f, 0f), blendSpeed * Time.deltaTime);
                legR.localRotation = Quaternion.Slerp(legR.localRotation, _legRBaseRot * Quaternion.Euler(-18f, 0f, 0f), blendSpeed * Time.deltaTime);
                armL.localRotation = Quaternion.Slerp(armL.localRotation, _armLBaseRot * Quaternion.Euler(-38f, 0f, 14f), blendSpeed * Time.deltaTime);
                armR.localRotation = Quaternion.Slerp(armR.localRotation, _armRBaseRot * Quaternion.Euler(-38f, 0f, -14f), blendSpeed * Time.deltaTime);
                torso.localRotation = Quaternion.Slerp(torso.localRotation, _torsoBaseRot * Quaternion.Euler(6f, 0f, 0f), blendSpeed * Time.deltaTime);
                return;
            }

            hips.localPosition = _hipsBaseLocalPos + new Vector3(0f, bob, 0f);
            float bank = Mathf.Clamp(-turnRateDegPerSec * 0.04f, -10f, 10f);
            hips.localRotation = _hipsBaseRot * Quaternion.Euler(0f, 0f, bank);

            float forwardLean = isRunning && moving ? 11f * _currentSpeedNorm : (moving ? 4f * _currentSpeedNorm : 0f);
            float torsoTwist = moving ? Mathf.Cos(_phase) * 4f * _currentSpeedNorm : 0f;
            if (torso != null)
            {
                torso.localRotation = _torsoBaseRot * Quaternion.Euler(forwardLean, torsoTwist, 0f);
            }

            if (legL != null) legL.localRotation = _legLBaseRot * Quaternion.Euler(stride, 0f, 0f);
            if (legR != null) legR.localRotation = _legRBaseRot * Quaternion.Euler(-stride, 0f, 0f);

            float armIdleSway = Mathf.Sin(_phase * 0.5f) * 2.5f;
            if (armL != null) armL.localRotation = _armLBaseRot * Quaternion.Euler(-stride * 0.85f + armIdleSway, 0f, 4f);
            if (armR != null) armR.localRotation = _armRBaseRot * Quaternion.Euler(stride * 0.85f - armIdleSway, 0f, -4f);

            if (headPivot != null)
            {
                headPivot.localRotation = Quaternion.Euler(-forwardLean * 0.4f, 0f, 0f);
            }
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child.name == targetName) return child;
                var found = FindDeepChild(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
