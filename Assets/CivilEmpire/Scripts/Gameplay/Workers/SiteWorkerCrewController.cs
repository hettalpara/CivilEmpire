using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Land;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Construction
{
    /// <summary>
    /// Spawns and animates assigned NPC construction workers around active sites,
    /// walking them to task stations matching the current construction stage.
    /// </summary>
    [RequireComponent(typeof(ConstructionSite))]
    public sealed class SiteWorkerCrewController : MonoBehaviour
    {
        private readonly Dictionary<string, GameObject> _spawnedAgents = new();
        private readonly Dictionary<string, Vector3> _targetOffsets = new();
        private ConstructionSite _site;
        private WorkerManager _workers;
        private GameObject _workerVisualPrefab;
        private float _syncTimer;

        private void Awake()
        {
            _site = GetComponent<ConstructionSite>();
            _workers = FindAnyObjectByType<WorkerManager>();
            _workerVisualPrefab = Resources.Load<GameObject>("Characters/PFB_WorkerVisual");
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
            if (_site?.Plot != null && evt.PlotId == _site.Plot.PlotId) SyncCrew();
        }

        private void Update()
        {
            _syncTimer += Time.deltaTime;
            if (_syncTimer >= 2.0f)
            {
                _syncTimer = 0f;
                SyncCrew();
            }

            foreach (var kv in _spawnedAgents)
            {
                var agent = kv.Value;
                if (agent == null) continue;
                if (!_targetOffsets.TryGetValue(kv.Key, out Vector3 targetLocal)) continue;

                Vector3 diff = targetLocal - agent.transform.localPosition;
                diff.y = 0f;
                float dist = diff.magnitude;
                var anim = agent.GetComponentInChildren<Animator>();

                if (dist > 0.25f)
                {
                    Vector3 step = diff.normalized * Mathf.Min(dist, 2.6f * Time.deltaTime);
                    agent.transform.localPosition += step;
                    Quaternion targetRot = Quaternion.LookRotation(diff.normalized, Vector3.up);
                    agent.transform.localRotation = Quaternion.Slerp(agent.transform.localRotation, targetRot, 8f * Time.deltaTime);
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.SetFloat("Speed", 2.6f);
                        anim.SetFloat("SpeedNorm", 0.45f);
                        anim.SetBool("IsGrounded", true);
                    }
                }
                else
                {
                    Vector3 toCenter = -agent.transform.localPosition;
                    toCenter.y = 0f;
                    if (toCenter.sqrMagnitude > 0.01f)
                    {
                        agent.transform.localRotation = Quaternion.Slerp(agent.transform.localRotation, Quaternion.LookRotation(toCenter.normalized), 6f * Time.deltaTime);
                    }
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.SetFloat("Speed", 0f);
                        anim.SetFloat("SpeedNorm", 0f);
                        anim.SetBool("IsGrounded", true);
                    }
                }
            }
        }

        public void SyncCrew()
        {
            if (_site == null || _site.Plot == null || _workers == null) return;
            var assigned = _workers.GetAssignedWorkersForPlot(_site.Plot.PlotId);

            var activeIds = new HashSet<string>();
            for (int i = 0; i < assigned.Count; i++)
            {
                var w = assigned[i];
                activeIds.Add(w.workerId);

                if (!_spawnedAgents.ContainsKey(w.workerId))
                {
                    GameObject go;
                    if (_workerVisualPrefab != null)
                    {
                        go = Instantiate(_workerVisualPrefab, transform);
                    }
                    else
                    {
                        go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                        DestroyImmediate(go.GetComponent<Collider>());
                        go.transform.SetParent(transform, false);
                        go.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
                    }
                    go.name = $"SiteWorker_{w.displayName}";
                    float ang = (i * 65f) * Mathf.Deg2Rad;
                    go.transform.localPosition = new Vector3(Mathf.Cos(ang) * 9.5f, 0.10f, Mathf.Sin(ang) * 9.5f);
                    _spawnedAgents[w.workerId] = go;
                }

                _targetOffsets[w.workerId] = ComputeTaskStation(i, _site.CurrentLifecycleStage, w.profession);
            }

            var toRemove = new List<string>();
            foreach (var kv in _spawnedAgents)
            {
                if (!activeIds.Contains(kv.Key)) toRemove.Add(kv.Key);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                if (_spawnedAgents[toRemove[i]] != null) Destroy(_spawnedAgents[toRemove[i]]);
                _spawnedAgents.Remove(toRemove[i]);
                _targetOffsets.Remove(toRemove[i]);
            }
        }

        private static Vector3 ComputeTaskStation(int index, ConstructionLifecycleStage stage, WorkerProfession prof)
        {
            float baseRadius = stage switch
            {
                ConstructionLifecycleStage.SitePreparation => 8.2f,
                ConstructionLifecycleStage.Excavation => 6.4f,
                ConstructionLifecycleStage.Foundation => 5.6f,
                ConstructionLifecycleStage.StructuralFramework => 6.0f,
                ConstructionLifecycleStage.Brickwork => 7.2f,
                _ => 7.6f
            };
            float ang = ((index * 52f) + ((int)prof * 24f)) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(ang) * baseRadius, 0.10f, Mathf.Sin(ang) * baseRadius);
        }
    }
}
