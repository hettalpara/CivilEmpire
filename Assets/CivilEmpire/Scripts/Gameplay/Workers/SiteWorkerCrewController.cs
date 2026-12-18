using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Land;
using CivilEmpire.Workers;
using UnityEngine;
using UnityEngine.AI;

namespace CivilEmpire.Construction
{
    public enum WorkerAIState
    {
        IdleOnPerimeter = 0,
        MovingToStation = 1,
        Working = 2
    }

    /// <summary>
    /// Smart Worker AI controller for ConstructionSite:
    /// - Spawns profession-specific Humanoid character prefabs and equips matching tools.
    /// - Uses Unity NavMeshAgent when a baked NavMesh exists, with automatic local physics/collider obstacle avoidance fallback.
    /// - Dynamically adapts work stations to building design & lifecycle stages.
    /// - Stops working, holsters tools, and idles cleanly when construction is paused, unstarted, or completed.
    /// </summary>
    [RequireComponent(typeof(ConstructionSite))]
    public sealed class SiteWorkerCrewController : MonoBehaviour
    {
        private sealed class AgentRecord
        {
            public string WorkerId;
            public string WorkerName;
            public WorkerProfession Profession;
            public GameObject Root;
            public GameObject ToolGo;
            public Animator Animator;
            public NavMeshAgent NavAgent;
            public Vector3 TargetLocal;
            public WorkerAIState State;
            public float WorkPhaseOffset;
            public bool ToolActive;
            public bool WorkingAnimActive;
        }

        private readonly Dictionary<string, AgentRecord> _agents = new();
        private ConstructionSite _site;
        private WorkerManager _workers;
        private float _syncTimer;

        public int ActiveAgentCount => _agents.Count;

        private static readonly int AnimSpeedHash = Animator.StringToHash("Speed");
        private static readonly int AnimSpeedNormHash = Animator.StringToHash("SpeedNorm");
        private static readonly int AnimIsGroundedHash = Animator.StringToHash("IsGrounded");
        private static readonly int AnimIsWorkingHash = Animator.StringToHash("IsWorking");
        private static readonly int AnimWorkVariantHash = Animator.StringToHash("WorkVariant");
        private readonly Collider[] _avoidanceBuffer = new Collider[24];

        private void Awake()
        {
            _site = GetComponent<ConstructionSite>();
            _workers = FindAnyObjectByType<WorkerManager>();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<WorkersUpdatedEvent>(OnWorkersOrStageChanged);
            EventBus.Subscribe<ConstructionStageUpdatedEvent>(OnStageUpdated);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<WorkersUpdatedEvent>(OnWorkersOrStageChanged);
            EventBus.Unsubscribe<ConstructionStageUpdatedEvent>(OnStageUpdated);
        }

        private void Start()
        {
            SyncCrew();
        }

        private void OnWorkersOrStageChanged(WorkersUpdatedEvent _) => SyncCrew();

        private void OnStageUpdated(ConstructionStageUpdatedEvent evt)
        {
            if (evt.IsCompleted && _site?.Plot != null && evt.PlotId == _site.Plot.PlotId) SyncCrew();
        }

        private void Update()
        {
            _syncTimer += Time.deltaTime;
            if (_syncTimer >= 1.5f)
            {
                _syncTimer = 0f;
                SyncCrew();
            }

            bool workAvailable = _site != null && _site.HasStarted && !_site.IsPaused && !_site.IsConstructionComplete;

            foreach (var kv in _agents)
            {
                var ag = kv.Value;
                if (ag.Root == null) continue;

                UpdateAgentMovementAndBehavior(ag, workAvailable);
            }
        }

        public bool TryGetAgentSnapshot(string workerId, out WorkerAIState aiState, out bool toolVisible, out bool isWorkingAnim, out WorkerProfession profession)
        {
            if (_agents.TryGetValue(workerId, out var ag) && ag.Root != null)
            {
                aiState = ag.State;
                toolVisible = ag.ToolActive;
                isWorkingAnim = ag.WorkingAnimActive;
                profession = ag.Profession;
                return true;
            }
            aiState = WorkerAIState.IdleOnPerimeter;
            toolVisible = false;
            isWorkingAnim = false;
            profession = WorkerProfession.GeneralLabourer;
            return false;
        }

        public void SyncCrew()
        {
            if (_site == null || _site.Plot == null) return;
            if (_workers == null) _workers = FindAnyObjectByType<WorkerManager>();
            if (_workers == null) return;

            var assigned = _workers.GetAssignedWorkersForPlot(_site.Plot.PlotId);
            bool workAvailable = _site.HasStarted && !_site.IsPaused && !_site.IsConstructionComplete;
            var activeIds = new HashSet<string>();

            float bw = 9f;
            float bl = 8f;
            if (_site.ActiveDesign != null)
            {
                _site.ActiveDesign.GetBuildingDimensions(out bw, out bl);
                bw = Mathf.Max(5f, bw);
                bl = Mathf.Max(5f, bl);
            }

            for (int i = 0; i < assigned.Count; i++)
            {
                var w = assigned[i];
                activeIds.Add(w.workerId);

                if (!_agents.TryGetValue(w.workerId, out var ag) || ag.Root == null || ag.Profession != w.profession)
                {
                    if (ag != null && ag.Root != null) Destroy(ag.Root);
                    ag = SpawnAgent(w, i);
                    _agents[w.workerId] = ag;
                }

                ag.WorkerName = w.displayName;
                ag.TargetLocal = workAvailable
                    ? ComputeTaskStation(i, _site.CurrentLifecycleStage, w.profession, bw, bl)
                    : ComputeIdlePerimeterPad(i, w.profession, bw, bl);
            }

            var toRemove = new List<string>();
            foreach (var kv in _agents)
            {
                if (!activeIds.Contains(kv.Key)) toRemove.Add(kv.Key);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                var key = toRemove[i];
                if (_agents[key].Root != null) Destroy(_agents[key].Root);
                _agents.Remove(key);
            }
        }

        private AgentRecord SpawnAgent(WorkerProfile w, int slotIndex)
        {
            string resPath = WorkerProfessionCatalog.GetCharacterResourcePath(w.profession);
            var prefab = Resources.Load<GameObject>(resPath) ?? Resources.Load<GameObject>("Characters/PFB_WorkerVisual");

            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, transform);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(transform, false);
                go.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
            }

            go.name = $"SiteWorker_{w.displayName}";
            float ang = (slotIndex * 65f) * Mathf.Deg2Rad;
            go.transform.localPosition = new Vector3(Mathf.Cos(ang) * 9.5f, 0.08f, Mathf.Sin(ang) * 9.5f);

            // Attach appropriate hand tool to RightHand bone (or root fallback)
            GameObject toolGo = AttachProfessionTool(go.transform, w.profession);

            // Attach Unity NavMeshAgent when a baked NavMesh exists on the scene terrain
            NavMeshAgent nav = null;
            if (NavMesh.SamplePosition(go.transform.position, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
            {
                nav = go.AddComponent<NavMeshAgent>();
                nav.radius = 0.36f;
                nav.height = 1.8f;
                nav.speed = 2.6f;
                nav.stoppingDistance = 0.35f;
                nav.Warp(hit.position);
            }

            return new AgentRecord
            {
                WorkerId = w.workerId,
                WorkerName = w.displayName,
                Profession = w.profession,
                Root = go,
                ToolGo = toolGo,
                Animator = go.GetComponentInChildren<Animator>(),
                NavAgent = nav,
                WorkPhaseOffset = slotIndex * 1.15f
            };
        }

        private GameObject AttachProfessionTool(Transform workerRoot, WorkerProfession prof)
        {
            string toolPath = WorkerProfessionCatalog.GetToolResourcePath(prof);
            var toolPrefab = Resources.Load<GameObject>(toolPath);
            if (toolPrefab == null) return null;

            Transform hand = FindDeepChild(workerRoot, "RightHand")
                             ?? FindDeepChild(workerRoot, "Hand_R")
                             ?? workerRoot;

            var tool = Instantiate(toolPrefab, hand);
            tool.name = $"HeldTool_{prof}";
            if (hand != workerRoot)
            {
                tool.transform.localPosition = new Vector3(0f, 0.06f, 0.03f);
                tool.transform.localRotation = Quaternion.Euler(78f, 0f, 0f);
            }
            else
            {
                tool.transform.localPosition = new Vector3(0.28f, 0.95f, 0.25f);
            }
            tool.SetActive(false);
            return tool;
        }

        private void UpdateAgentMovementAndBehavior(AgentRecord ag, bool workAvailable)
        {
            Vector3 worldTarget = transform.TransformPoint(ag.TargetLocal);
            Vector3 currentLocal = ag.Root.transform.localPosition;
            Vector3 diffLocal = ag.TargetLocal - currentLocal;
            diffLocal.y = 0f;
            float dist = diffLocal.magnitude;

            if (dist > 0.32f)
            {
                ag.State = WorkerAIState.MovingToStation;
                ag.WorkingAnimActive = false;
                SetToolVisible(ag, false);

                if (ag.NavAgent != null && ag.NavAgent.isOnNavMesh)
                {
                    ag.NavAgent.isStopped = false;
                    ag.NavAgent.SetDestination(worldTarget);
                }
                else
                {
                    Vector3 desiredWorldDir = (worldTarget - ag.Root.transform.position);
                    desiredWorldDir.y = 0f;
                    if (desiredWorldDir.sqrMagnitude > 0.0001f)
                    {
                        Vector3 steeredWorldDir = ComputeObstacleAvoidanceDirection(ag.Root.transform.position, desiredWorldDir.normalized);
                        Vector3 nextWorld = ag.Root.transform.position + steeredWorldDir * Mathf.Min(dist, 2.75f * Time.deltaTime);
                        nextWorld.y = transform.position.y + 0.08f;
                        ag.Root.transform.position = nextWorld;

                        Quaternion lookRot = Quaternion.LookRotation(steeredWorldDir, Vector3.up);
                        ag.Root.transform.rotation = Quaternion.Slerp(ag.Root.transform.rotation, lookRot, 9f * Time.deltaTime);
                    }
                }

                ApplyAnimatorParams(ag.Animator, 2.6f, 0.48f, false, 0);
                return;
            }

            if (ag.NavAgent != null && ag.NavAgent.isOnNavMesh)
            {
                ag.NavAgent.isStopped = true;
            }

            // Face center of construction site while performing task or idling cleanly
            Vector3 toCenter = -ag.Root.transform.localPosition;
            toCenter.y = 0f;
            if (toCenter.sqrMagnitude > 0.01f)
            {
                ag.Root.transform.localRotation = Quaternion.Slerp(
                    ag.Root.transform.localRotation,
                    Quaternion.LookRotation(toCenter.normalized, Vector3.up),
                    7f * Time.deltaTime);
            }

            if (workAvailable)
            {
                ag.State = WorkerAIState.Working;
                ag.WorkingAnimActive = true;
                SetToolVisible(ag, true);
                int variant = WorkerProfessionCatalog.GetWorkAnimVariant(ag.Profession);
                ApplyAnimatorParams(ag.Animator, 0f, 0f, true, variant);

                // Subtle fallback work oscillation on held tool for visual life even on base rigs
                if (ag.ToolGo != null)
                {
                    float swing = Mathf.Sin(Time.time * 5.2f + ag.WorkPhaseOffset) * (variant == 1 ? 6f : 18f);
                    ag.ToolGo.transform.localRotation = Quaternion.Euler(78f + swing, 0f, 0f);
                }
            }
            else
            {
                ag.State = WorkerAIState.IdleOnPerimeter;
                ag.WorkingAnimActive = false;
                SetToolVisible(ag, false);
                ApplyAnimatorParams(ag.Animator, 0f, 0f, false, 0);
            }
        }

        private Vector3 ComputeObstacleAvoidanceDirection(Vector3 origin, Vector3 desiredDir)
        {
            Vector3 avoidance = Vector3.zero;
            Vector3 probe = origin + Vector3.up * 0.85f;

            // Repel from walls, vehicles, fences, and equipment colliders while ignoring ground slab / plot trigger
            int nearbyCount = Physics.OverlapSphereNonAlloc(probe + desiredDir * 1.1f, 1.35f, _avoidanceBuffer);
            for (int i = 0; i < nearbyCount; i++)
            {
                var col = _avoidanceBuffer[i];
                if (col == null || col.isTrigger || col is TerrainCollider) continue;
                if (col.transform.IsChildOf(transform) && col.gameObject.name.StartsWith("SiteWorker_")) continue;
                if (col.bounds.size.y < 0.35f && col.bounds.size.x > 6f) continue; // ground/slab floor

                Vector3 closest = col.ClosestPointOnBounds(probe);
                Vector3 away = probe - closest;
                away.y = 0f;
                float d = away.magnitude;
                if (d < 1.25f)
                {
                    if (d < 0.01f) away = Vector3.Cross(desiredDir, Vector3.up);
                    avoidance += away.normalized * (1.25f - d);
                }
            }

            Vector3 result = desiredDir + avoidance * 1.65f;
            result.y = 0f;
            return result.sqrMagnitude > 0.001f ? result.normalized : desiredDir;
        }

        private static void SetToolVisible(AgentRecord ag, bool visible)
        {
            if (ag.ToolGo == null || ag.ToolActive == visible) return;
            ag.ToolGo.SetActive(visible);
            ag.ToolActive = visible;
        }

        private static void ApplyAnimatorParams(Animator anim, float speed, float speedNorm, bool isWorking, int workVariant)
        {
            if (anim == null || anim.runtimeAnimatorController == null) return;
            anim.SetFloat(AnimSpeedHash, speed);
            anim.SetFloat(AnimSpeedNormHash, speedNorm);
            anim.SetBool(AnimIsGroundedHash, true);

            for (int i = 0; i < anim.parameterCount; i++)
            {
                int hash = anim.GetParameter(i).nameHash;
                if (hash == AnimIsWorkingHash) anim.SetBool(AnimIsWorkingHash, isWorking);
                else if (hash == AnimWorkVariantHash) anim.SetInteger(AnimWorkVariantHash, workVariant);
            }
        }

        private static Vector3 ComputeTaskStation(int index, ConstructionLifecycleStage stage, WorkerProfession prof, float bw, float bl)
        {
            float halfMax = Mathf.Max(bw, bl) * 0.5f;
            float standOff = stage switch
            {
                ConstructionLifecycleStage.SitePreparation => halfMax + 2.4f,
                ConstructionLifecycleStage.Excavation => halfMax + 1.4f,
                ConstructionLifecycleStage.Foundation => halfMax + 1.2f,
                ConstructionLifecycleStage.StructuralFramework => halfMax + 1.5f,
                ConstructionLifecycleStage.Brickwork => halfMax + 1.6f,
                _ => halfMax + 1.9f
            };
            standOff = Mathf.Clamp(standOff, 5.2f, 9.6f);
            float ang = ((index * 52f) + ((int)prof * 24f)) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(ang) * standOff, 0.08f, Mathf.Sin(ang) * standOff);
        }

        private static Vector3 ComputeIdlePerimeterPad(int index, WorkerProfession prof, float bw, float bl)
        {
            float padRadius = Mathf.Clamp(Mathf.Max(bw, bl) * 0.5f + 2.8f, 8.2f, 10.0f);
            float ang = ((index * 52f) + ((int)prof * 24f)) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(ang) * padRadius, 0.08f, Mathf.Sin(ang) * padRadius);
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                var ch = parent.GetChild(i);
                if (ch.name == targetName) return ch;
                var nested = FindDeepChild(ch, targetName);
                if (nested != null) return nested;
            }
            return null;
        }
    }
}
