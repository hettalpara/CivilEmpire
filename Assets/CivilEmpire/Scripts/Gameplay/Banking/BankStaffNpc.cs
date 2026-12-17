using CivilEmpire.Core;
using CivilEmpire.UI;
using CivilEmpire.World;
using UnityEngine;

namespace CivilEmpire.Banking
{
    /// <summary>
    /// Interactive 3D Bank employee NPC (Receptionist, LoanOfficer, BankManager, Cashier)
    /// supporting dialogue UI, animations (Idle, Talk, DeskWork), and direct banking desk actions.
    /// </summary>
    public sealed class BankStaffNpc : MonoBehaviour, IInteractable
    {
        [SerializeField] private BankNpcRole role = BankNpcRole.Receptionist;
        [SerializeField] private string staffName = "claire Receptionist";
        [SerializeField] private string bankId = "apex_civic";
        [SerializeField] private string greeting = "Welcome to Civil Empire Financial! How can we assist your projects today?";

        private Animator _animator;
        private Transform _playerLookTarget;
        private float _talkTimer;

        public BankNpcRole Role => role;
        public string StaffName => staffName;
        public string BankId => bankId;
        public string GreetingMessage => greeting;
        public bool IsTalking => _talkTimer > 0f;

        public string InteractionPrompt => $"Talk to {staffName} ({role})";

        public void Configure(BankNpcRole npcRole, string npcName, string associatedBankId, string greetingLine)
        {
            role = npcRole;
            staffName = string.IsNullOrWhiteSpace(npcName) ? npcRole.ToString() : npcName;
            bankId = string.IsNullOrWhiteSpace(associatedBankId) ? "apex_civic" : associatedBankId;
            if (!string.IsNullOrWhiteSpace(greetingLine)) greeting = greetingLine;
        }

        private void Awake()
        {
            _animator = GetComponentInChildren<Animator>();
        }

        public void Interact(GameObject interactor)
        {
            _playerLookTarget = interactor != null ? interactor.transform : null;
            StartTalkingAnimation(6.0f);

            var hud = FindAnyObjectByType<CivilEmpireHUD>();
            if (hud != null)
            {
                hud.OpenBankNpcDialogue(this);
            }
        }

        public void StartTalkingAnimation(float durationSeconds = 5.0f)
        {
            _talkTimer = Mathf.Max(_talkTimer, durationSeconds);
            SyncAnimator(true);
        }

        public void StopTalking()
        {
            _talkTimer = 0f;
            SyncAnimator(false);
        }

        private void Update()
        {
            if (_talkTimer > 0f)
            {
                _talkTimer -= Time.deltaTime;
                if (_playerLookTarget != null)
                {
                    Vector3 toPlayer = _playerLookTarget.position - transform.position;
                    toPlayer.y = 0f;
                    if (toPlayer.sqrMagnitude > 0.01f)
                    {
                        transform.rotation = Quaternion.Slerp(
                            transform.rotation,
                            Quaternion.LookRotation(toPlayer.normalized, Vector3.up),
                            7f * Time.deltaTime);
                    }
                }
                if (_talkTimer <= 0f)
                {
                    SyncAnimator(false);
                }
            }
        }

        private void SyncAnimator(bool talking)
        {
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
            if (_animator == null || _animator.runtimeAnimatorController == null) return;

            for (int i = 0; i < _animator.parameterCount; i++)
            {
                var p = _animator.GetParameter(i);
                if (p.name == "IsTalking") _animator.SetBool("IsTalking", talking);
                else if (p.name == "IsAtDesk") _animator.SetBool("IsAtDesk", !talking && (role == BankNpcRole.LoanOfficer || role == BankNpcRole.Cashier));
            }
        }
    }
}
