using CivilEmpire.Core;
using CivilEmpire.UI;
using CivilEmpire.World;
using UnityEngine;

namespace CivilEmpire.Construction
{
    /// <summary>
    /// Interactive 3D Municipal Government Officer NPC supporting dialogue UI,
    /// Idle/Talk/DeskWork animations, and department-specific permitting/inspection workflows.
    /// </summary>
    public sealed class GovernmentOfficerNpc : MonoBehaviour, IInteractable
    {
        [SerializeField] private GovernmentOfficerRole role = GovernmentOfficerRole.CityPlanningOfficer;
        [SerializeField] private string officerName = "Arthur Pendelton";
        [SerializeField] private string departmentId = "dept_urban_planning";
        [SerializeField] private string greeting = "Welcome to Municipal Services. Submit architectural designs for zoning & permit review.";

        private Animator _animator;
        private Transform _playerLookTarget;
        private float _talkTimer;

        public GovernmentOfficerRole Role => role;
        public string OfficerName => officerName;
        public string DepartmentId => departmentId;
        public string GreetingMessage => greeting;
        public bool IsTalking => _talkTimer > 0f;

        public string InteractionPrompt => $"Consult {officerName} ({role})";

        public void Configure(GovernmentOfficerRole npcRole, string npcName, string deptId, string greetingLine)
        {
            role = npcRole;
            officerName = string.IsNullOrWhiteSpace(npcName) ? npcRole.ToString() : npcName;
            departmentId = string.IsNullOrWhiteSpace(deptId) ? "dept_urban_planning" : deptId;
            if (!string.IsNullOrWhiteSpace(greetingLine)) greeting = greetingLine;
        }

        private void Awake()
        {
            _animator = GetComponentInChildren<Animator>();
            SyncAnimator(false);
        }

        public void Interact(GameObject interactor)
        {
            _playerLookTarget = interactor != null ? interactor.transform : null;
            StartTalkingAnimation(6.0f);

            var hud = FindAnyObjectByType<CivilEmpireHUD>();
            if (hud != null)
            {
                hud.OpenGovernmentNpcDialogue(this);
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
                else if (p.name == "IsAtDesk") _animator.SetBool("IsAtDesk", !talking && (role == GovernmentOfficerRole.ZoningOfficer || role == GovernmentOfficerRole.MunicipalOfficer));
            }
        }
    }
}
