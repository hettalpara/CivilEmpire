using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using UnityEngine;

namespace CivilEmpire.Workers
{
    public readonly struct WorkersUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class WorkerProfile
    {
        public string workerId;
        public string displayName;
        public WorkerProfession profession;
        public bool isOnlinePlayer;
        public int xp;
        public int level;
        public double salaryPerCycle;
        public double hireFee;
        public string assignedPlotId;
        public float speedMultiplier;
    }

    /// <summary>
    /// Manages 4 free worker slots + AdMob rewarded extra slots (up to 12),
    /// NPC & online workers, professions, XP/leveling, salaries, and site assignments.
    /// </summary>
    public sealed class WorkerManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private float salaryCycleSeconds = 75f;

        private readonly List<WorkerProfile> _hiredWorkers = new();
        private readonly List<WorkerProfile> _availableMarketPool = new();
        private float _salaryTimer;

        public int UnlockedSlots { get; private set; } = EconomyMath.BaseFreeWorkerSlots;
        public IReadOnlyList<WorkerProfile> HiredWorkers => _hiredWorkers;
        public IReadOnlyList<WorkerProfile> AvailablePool => _availableMarketPool;

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            SeedRecruitmentPool();
        }

        private void Update()
        {
            if (economy == null || economy.ActiveMode == GameModeType.FreeBuild || _hiredWorkers.Count == 0) return;

            _salaryTimer += Time.deltaTime;
            if (_salaryTimer >= salaryCycleSeconds)
            {
                _salaryTimer = 0f;
                PaySalaries();
            }
        }

        public bool CanUnlockExtraSlot() => UnlockedSlots < EconomyMath.MaxWorkerSlots;

        public bool UnlockExtraSlotFromRewardedAd()
        {
            if (!CanUnlockExtraSlot()) return false;
            UnlockedSlots++;
            EventBus.Publish(new WorkersUpdatedEvent());
            return true;
        }

        public void SetAuthoritativeUnlockedSlots(int slots)
        {
            UnlockedSlots = Mathf.Clamp(slots, EconomyMath.BaseFreeWorkerSlots, EconomyMath.MaxWorkerSlots);
            EventBus.Publish(new WorkersUpdatedEvent());
        }

        public bool TryHireWorker(string workerId, string assignPlotId, out string error)
        {
            error = string.Empty;
            if (_hiredWorkers.Count >= UnlockedSlots)
            {
                error = $"All {UnlockedSlots} worker slots are full. Watch a rewarded ad to unlock another slot.";
                return false;
            }

            WorkerProfile candidate = null;
            for (int i = 0; i < _availableMarketPool.Count; i++)
            {
                if (_availableMarketPool[i].workerId == workerId)
                {
                    candidate = _availableMarketPool[i];
                    break;
                }
            }

            if (candidate == null)
            {
                error = "Worker is no longer available.";
                return false;
            }

            if (economy != null && !economy.TryDebit(candidate.hireFee, $"Hire Worker: {candidate.displayName}"))
            {
                error = "Insufficient funds for hiring fee.";
                return false;
            }

            _availableMarketPool.Remove(candidate);
            candidate.assignedPlotId = assignPlotId;
            _hiredWorkers.Add(candidate);
            EventBus.Publish(new WorkersUpdatedEvent());
            return true;
        }

        public bool FireWorker(string workerId)
        {
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                if (_hiredWorkers[i].workerId != workerId) continue;
                var w = _hiredWorkers[i];
                w.assignedPlotId = string.Empty;
                _hiredWorkers.RemoveAt(i);
                _availableMarketPool.Add(w);
                EventBus.Publish(new WorkersUpdatedEvent());
                return true;
            }
            return false;
        }

        public List<WorkerProfile> GetAssignedWorkersForPlot(string plotId)
        {
            var list = new List<WorkerProfile>();
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                if (string.Equals(_hiredWorkers[i].assignedPlotId, plotId, StringComparison.OrdinalIgnoreCase))
                    list.Add(_hiredWorkers[i]);
            }
            return list;
        }

        public List<CivilEmpire.Construction.WorkerAssignmentSaveRecord> ExportAssignments()
        {
            var list = new List<CivilEmpire.Construction.WorkerAssignmentSaveRecord>();
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                list.Add(new CivilEmpire.Construction.WorkerAssignmentSaveRecord
                {
                    workerId = w.workerId,
                    plotId = w.assignedPlotId,
                    xp = w.xp
                });
            }
            return list;
        }

        public void RestoreAssignments(List<CivilEmpire.Construction.WorkerAssignmentSaveRecord> records)
        {
            if (records == null) return;
            for (int i = 0; i < records.Count; i++)
            {
                var rec = records[i];
                if (rec == null || string.IsNullOrEmpty(rec.workerId)) continue;

                var already = _hiredWorkers.Find(w => w.workerId == rec.workerId);
                if (already == null)
                {
                    var fromPool = _availableMarketPool.Find(w => w.workerId == rec.workerId);
                    if (fromPool != null && _hiredWorkers.Count < UnlockedSlots)
                    {
                        _availableMarketPool.Remove(fromPool);
                        _hiredWorkers.Add(fromPool);
                        already = fromPool;
                    }
                }
                if (already != null)
                {
                    already.assignedPlotId = rec.plotId ?? string.Empty;
                    already.xp = Math.Max(already.xp, rec.xp);
                    already.level = EconomyMath.CalculateWorkerLevel(already.xp);
                    already.speedMultiplier = EconomyMath.WorkerSpeedMultiplier(already.level);
                }
            }
            EventBus.Publish(new WorkersUpdatedEvent());
        }

        public void AssignWorkerToPlot(string workerId, string plotId)
        {
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                if (_hiredWorkers[i].workerId == workerId)
                {
                    _hiredWorkers[i].assignedPlotId = plotId;
                    EventBus.Publish(new WorkersUpdatedEvent());
                    return;
                }
            }
        }

        public float GetSiteLaborMultiplier(string plotId, ConstructionStageType stage)
        {
            float bonus = 0f;
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                if (w.assignedPlotId != plotId) continue;
                float match = IsProfessionMatch(w.profession, stage) ? 1.5f : 1.0f;
                bonus += 0.35f * w.speedMultiplier * match;
            }
            return 1.0f + bonus;
        }

        public void AwardSiteWorkersXp(string plotId, int baseXp)
        {
            bool changed = false;
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                if (w.assignedPlotId != plotId) continue;
                w.xp += baseXp;
                int newLevel = EconomyMath.CalculateWorkerLevel(w.xp);
                if (newLevel != w.level)
                {
                    w.level = newLevel;
                    w.speedMultiplier = EconomyMath.WorkerSpeedMultiplier(newLevel);
                    w.salaryPerCycle = Math.Round(w.salaryPerCycle * 1.08, 2);
                }
                changed = true;
            }
            if (changed) EventBus.Publish(new WorkersUpdatedEvent());
        }

        public void RegisterOnlineWorkerCandidate(string playerId, string name, WorkerProfession profession, int level)
        {
            for (int i = 0; i < _availableMarketPool.Count; i++)
            {
                if (_availableMarketPool[i].workerId == playerId) return;
            }

            _availableMarketPool.Add(new WorkerProfile
            {
                workerId = playerId,
                displayName = $"{name} (Online)",
                profession = profession,
                isOnlinePlayer = true,
                level = Math.Max(1, level),
                xp = (level - 1) * 100,
                salaryPerCycle = 420 + level * 45,
                hireFee = 600,
                speedMultiplier = EconomyMath.WorkerSpeedMultiplier(level)
            });
            EventBus.Publish(new WorkersUpdatedEvent());
        }

        private void PaySalaries()
        {
            if (economy == null) return;
            var sites = FindObjectsByType<CivilEmpire.Construction.ConstructionSite>();
            double total = 0;
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                total += w.salaryPerCycle;
                if (!string.IsNullOrEmpty(w.assignedPlotId))
                {
                    for (int s = 0; s < sites.Length; s++)
                    {
                        if (sites[s].Plot != null && sites[s].Plot.PlotId == w.assignedPlotId && sites[s].HasStarted && !sites[s].IsPaused)
                        {
                            sites[s].RecordProjectExpense(CivilEmpire.Construction.ConstructionExpenseCategory.Wages, w.salaryPerCycle);
                            break;
                        }
                    }
                }
            }
            if (total > 0)
            {
                economy.TryDebit(total, "Worker Salaries");
            }
        }

        private static bool IsProfessionMatch(WorkerProfession prof, ConstructionStageType stage)
        {
            return (prof, stage) switch
            {
                (WorkerProfession.ExcavatorOperator, ConstructionStageType.Excavation) => true,
                (WorkerProfession.SteelFixer, ConstructionStageType.SteelReinforcement) => true,
                (WorkerProfession.Mason, ConstructionStageType.Foundation) => true,
                (WorkerProfession.Mason, ConstructionStageType.Columns) => true,
                (WorkerProfession.Mason, ConstructionStageType.Brickwork) => true,
                (WorkerProfession.Carpenter, ConstructionStageType.Beams) => true,
                (WorkerProfession.Carpenter, ConstructionStageType.Slabs) => true,
                (WorkerProfession.Plumber, ConstructionStageType.Plumbing) => true,
                (WorkerProfession.Electrician, ConstructionStageType.ElectricalWork) => true,
                (WorkerProfession.Painter, ConstructionStageType.Finishing) => true,
                (WorkerProfession.SiteSupervisor, _) => true,
                _ => false
            };
        }

        private void SeedRecruitmentPool()
        {
            _availableMarketPool.Clear();
            var names = new[]
            {
                ("Marcus Vance", WorkerProfession.ExcavatorOperator, 2),
                ("Elena Rostova", WorkerProfession.SteelFixer, 3),
                ("Tariq Mansoor", WorkerProfession.Mason, 2),
                ("Liam O'Connor", WorkerProfession.Carpenter, 2),
                ("Priya Nair", WorkerProfession.Plumber, 3),
                ("Kenji Sato", WorkerProfession.Electrician, 4),
                ("Sofia Alvarez", WorkerProfession.Painter, 2),
                ("Viktor Novak", WorkerProfession.SiteSupervisor, 5),
                ("Noah Becker", WorkerProfession.Mason, 1),
                ("Aisha Patel", WorkerProfession.SteelFixer, 2)
            };

            for (int i = 0; i < names.Length; i++)
            {
                var (name, prof, lvl) = names[i];
                _availableMarketPool.Add(new WorkerProfile
                {
                    workerId = $"npc_w_{i + 1}",
                    displayName = name,
                    profession = prof,
                    isOnlinePlayer = false,
                    level = lvl,
                    xp = (lvl - 1) * 120,
                    salaryPerCycle = 280 + lvl * 55,
                    hireFee = 450 + lvl * 120,
                    speedMultiplier = EconomyMath.WorkerSpeedMultiplier(lvl)
                });
            }
        }
    }
}
