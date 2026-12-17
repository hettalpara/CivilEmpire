using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CivilEmpire.Core
{
    /// <summary>
    /// Drives Humanoid Animator parameters (Idle, Walk, Run, Jump, Land, Turn)
    /// and manages First-Person head/helmet visibility without hiding the body shadow.
    /// </summary>
    public sealed class PlayerAnimatorBridge : MonoBehaviour
    {
        private static readonly int HashSpeed = Animator.StringToHash("Speed");
        private static readonly int HashSpeedNorm = Animator.StringToHash("SpeedNorm");
        private static readonly int HashIsGrounded = Animator.StringToHash("IsGrounded");
        private static readonly int HashVertVel = Animator.StringToHash("VerticalVelocity");
        private static readonly int HashTurnRate = Animator.StringToHash("TurnRate");
        private static readonly int HashJump = Animator.StringToHash("Jump");
        private static readonly int HashLand = Animator.StringToHash("Land");

        [SerializeField] private Animator targetAnimator;
        [SerializeField] private RuntimeAnimatorController defaultController;
        [SerializeField] private Renderer[] headRenderers;

        private bool _initialized;

        public Animator TargetAnimator => targetAnimator;

        private void Awake()
        {
            ResolveReferences();
        }

        public void ResolveReferences()
        {
            if (targetAnimator == null)
            {
                targetAnimator = GetComponentInChildren<Animator>(true);
            }
            if (targetAnimator != null)
            {
                if (targetAnimator.runtimeAnimatorController == null && defaultController != null)
                {
                    targetAnimator.runtimeAnimatorController = defaultController;
                }
                targetAnimator.applyRootMotion = false;
            }

            RefreshHeadRenderers();
            _initialized = true;
        }

        public void BindRig(GameObject visualRoot, RuntimeAnimatorController controllerOverride = null)
        {
            if (visualRoot == null) return;
            targetAnimator = visualRoot.GetComponentInChildren<Animator>(true);
            if (targetAnimator != null)
            {
                if (controllerOverride != null) defaultController = controllerOverride;
                if (targetAnimator.runtimeAnimatorController == null && defaultController != null)
                {
                    targetAnimator.runtimeAnimatorController = defaultController;
                }
                targetAnimator.applyRootMotion = false;
            }
            RefreshHeadRenderers();
            _initialized = true;
        }

        public void RefreshHeadRenderers()
        {
            var list = new List<Renderer>();
            var all = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].gameObject.name;
                if (n.IndexOf("Head", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Helmet", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("HardHat", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    list.Add(all[i]);
                }
            }
            headRenderers = list.ToArray();
        }

        public void SetFirstPersonHeadHidden(bool hideHead)
        {
            if (!_initialized) ResolveReferences();
            if (headRenderers == null || headRenderers.Length == 0) return;

            for (int i = 0; i < headRenderers.Length; i++)
            {
                if (headRenderers[i] == null) continue;
                headRenderers[i].shadowCastingMode = hideHead ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            }
        }

        public void UpdateLocomotion(float horizontalSpeed, float maxRunSpeed, bool isGrounded, float verticalVelocity, float turnRateDegPerSec)
        {
            if (!_initialized) ResolveReferences();
            if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null) return;

            float speedNorm = Mathf.Clamp01(horizontalSpeed / Mathf.Max(0.1f, maxRunSpeed));
            float turnNorm = Mathf.Clamp(turnRateDegPerSec / 180f, -1f, 1f);

            targetAnimator.SetFloat(HashSpeed, horizontalSpeed, 0.08f, Time.deltaTime);
            targetAnimator.SetFloat(HashSpeedNorm, speedNorm, 0.08f, Time.deltaTime);
            targetAnimator.SetBool(HashIsGrounded, isGrounded);
            targetAnimator.SetFloat(HashVertVel, verticalVelocity);
            targetAnimator.SetFloat(HashTurnRate, turnNorm, 0.1f, Time.deltaTime);
        }

        public void TriggerJump()
        {
            if (!_initialized) ResolveReferences();
            if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null) return;
            targetAnimator.ResetTrigger(HashLand);
            targetAnimator.SetTrigger(HashJump);
        }

        public void TriggerLand()
        {
            if (!_initialized) ResolveReferences();
            if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null) return;
            targetAnimator.SetTrigger(HashLand);
        }
    }
}
