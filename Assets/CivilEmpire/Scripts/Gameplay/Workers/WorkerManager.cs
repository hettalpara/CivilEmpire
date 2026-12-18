using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using UnityEngine;

namespace CivilEmpire.Workers
{
    public readonly struct WorkersUpdatedEvent : IGameEvent { }

    public enum WorkerSortCriteria
    {
        SkillDescending = 0,
        ExperienceDescending = 1,
        WageAscending = 2,
        WageDescending = 3,
        LevelDescending = 4
    }

    [Serializable]
    public sealed class WorkerProfile
    {
        public string workerId;
        public string displayName;
        public WorkerProfession profession;
        public bool isOnlinePlayer;
        public int xp;
        public int level = 1;
        public double salaryPerCycle;
        public double hireFee;
        public string assignedPlotId = string.Empty;
        public float speedMultiplier = 1f;

        // Phase 7 enriched profile & workforce simulation metrics
        public string bioSummary = string.Empty;
        public int experienceYears = 1;
        public float skillRating01 = 0.65f;
        public float qualityRating01 = 0.72f;
        public double dailyWage = 280.0;
        public float stamina01 = 1.0f;
        public float morale01 = 0.88f;
        public WorkerEmploymentStatus employmentStatus = WorkerEmploymentStatus.Available;
        public int completedTasksCount;
        public int completedProjectsCount;
        public string activeContractId = string.Empty;

        public int SkillScore100 => Mathf.Clamp(Mathf.RoundToInt(skillRating01 * 100f), 1, 100);
        public int QualityScore100 => Mathf.Clamp(Mathf.RoundToInt(qualityRating01 * 100f), 1, 100);

        public WorkerProfile Clone() => (WorkerProfile)MemberwiseClone();
    }

    /// <summary>
    /// Manages 4 free worker slots + scalable AdMob rewarded slots (up to 12),
    /// Labour Marketplace talent across 10 professions, contracts & non-duplicate wages,
    /// XP/skill/quality progression, attendance tracking, and site assignments.
    /// </summary>
    public sealed class WorkerManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private float salaryCycleSeconds = 75f;
        [SerializeField] private bool autoSaveChanges = true;

        private readonly List<WorkerProfile> _hiredWorkers = new();
        private readonly List<WorkerProfile> _availableMarketPool = new();
        private readonly List<WorkerContract> _contracts = new();
        private readonly List<WagePaymentRecord> _wageHistory = new();
        private readonly List<WorkerAttendanceRecord> _attendanceHistory = new();
        private readonly HashSet<string> _settledPeriodKeys = new();

        private WorkerSaveService _saveService;
        private string _activeSaveSlot = WorkerSaveService.DefaultSlotName;
        private float _salaryTimer;
        private bool _initialized;

        public int UnlockedSlots { get; private set; } = EconomyMath.BaseFreeWorkerSlots;
        public int CurrentDayIndex { get; private set; } = 1;
        public IReadOnlyList<WorkerProfile> HiredWorkers => _hiredWorkers;
        public IReadOnlyList<WorkerProfile> AvailablePool => _availableMarketPool;
        public IReadOnlyList<WorkerContract> Contracts => _contracts;
        public IReadOnlyList<WagePaymentRecord> WageHistory => _wageHistory;
        public IReadOnlyList<WorkerAttendanceRecord> AttendanceHistory => _attendanceHistory;

        public int AssignedWorkersCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _hiredWorkers.Count; i++)
                {
                    if (!string.IsNullOrEmpty(_hiredWorkers[i].assignedPlotId)) count++;
                }
                return count;
            }
        }

        public double TotalDailyWageExpense
        {
            get
            {
                double sum = 0.0;
                for (int i = 0; i < _hiredWorkers.Count; i++)
                {
                    sum += _hiredWorkers[i].dailyWage > 0 ? _hiredWorkers[i].dailyWage : _hiredWorkers[i].salaryPerCycle;
                }
                return Math.Round(sum, 2);
            }
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        private void EnsureInitialized()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            _saveService ??= new WorkerSaveService();
            if (!_initialized)
            {
                _initialized = true;
                SeedRecruitmentPool();
            }
        }

        private void Update()
        {
            if (economy == null || economy.ActiveMode == GameModeType.FreeBuild || _hiredWorkers.Count == 0) return;

            _salaryTimer += Time.deltaTime;
            if (_salaryTimer >= salaryCycleSeconds)
            {
                _salaryTimer = 0f;
                AdvanceWorkDay();
                TryPayPeriodWages($"DAY-{CurrentDayIndex}", out _, out _);
            }
        }

        public void ConfigureSaveSlotForTests(string slotName, bool enableAutoSave = false)
        {
            EnsureInitialized();
            if (!string.IsNullOrWhiteSpace(slotName)) _activeSaveSlot = slotName;
            autoSaveChanges = enableAutoSave;
        }

        public bool CanUnlockExtraSlot() => UnlockedSlots < EconomyMath.MaxWorkerSlots;

        public bool UnlockExtraSlotFromRewardedAd()
        {
            if (!CanUnlockExtraSlot()) return false;
            UnlockedSlots++;
            if (autoSaveChanges) SaveWorkerState();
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
            return TryHireWorker(workerId, assignPlotId, WorkerContractType.Daily, 1, out error);
        }

        public bool TryHireWorker(string workerId, string assignPlotId, WorkerContractType contractType, int durationDays, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(workerId))
            {
                error = "Invalid worker ID.";
                return false;
            }
            if (_hiredWorkers.Count >= UnlockedSlots)
            {
                error = $"All {UnlockedSlots} worker slots are full. Release a worker or unlock another slot.";
                return false;
            }
            if (_hiredWorkers.Exists(w => w.workerId == workerId))
            {
                error = "Worker is already on your payroll.";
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
                error = "Worker is no longer available in the Labour Marketplace.";
                return false;
            }

            if (economy != null && !economy.TryDebit(candidate.hireFee, $"Hire Worker: {candidate.displayName}", out _, assignPlotId ?? string.Empty))
            {
                error = $"Insufficient funds for onboarding fee (${candidate.hireFee:N0}).";
                return false;
            }

            _availableMarketPool.Remove(candidate);
            candidate.assignedPlotId = assignPlotId ?? string.Empty;
            candidate.employmentStatus = string.IsNullOrEmpty(candidate.assignedPlotId)
                ? WorkerEmploymentStatus.HiredIdle
                : WorkerEmploymentStatus.Assigned;
            _hiredWorkers.Add(candidate);

            if (!TryCreateContract(candidate.workerId, contractType, durationDays, candidate.assignedPlotId, out _, out string cErr))
            {
                // Rollback if invalid contract parameters supplied
                _hiredWorkers.Remove(candidate);
                candidate.assignedPlotId = string.Empty;
                candidate.employmentStatus = WorkerEmploymentStatus.Available;
                _availableMarketPool.Add(candidate);
                error = cErr;
                return false;
            }

            RecordAttendanceInternal(candidate, candidate.assignedPlotId, "Onboarding", "Hired & onboarded", 0f);
            if (autoSaveChanges) SaveWorkerState();
            EventBus.Publish(new WorkersUpdatedEvent());
            return true;
        }

        public bool FireWorker(string workerId)
        {
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                if (_hiredWorkers[i].workerId != workerId) continue;
                var w = _hiredWorkers[i];

                // Terminate active contract cleanly
                if (!string.IsNullOrEmpty(w.activeContractId))
                {
                    TryTerminateContract(w.activeContractId, out _);
                }

                w.assignedPlotId = string.Empty;
                w.employmentStatus = WorkerEmploymentStatus.Dismissed;
                w.activeContractId = string.Empty;
                _hiredWorkers.RemoveAt(i);

                // Make candidate re-available cleanly in marketplace pool
                w.employmentStatus = WorkerEmploymentStatus.Available;
                if (!_availableMarketPool.Exists(c => c.workerId == w.workerId))
                {
                    _availableMarketPool.Add(w);
                }

                if (autoSaveChanges) SaveWorkerState();
                EventBus.Publish(new WorkersUpdatedEvent());
                return true;
            }
            return false;
        }

        public WorkerProfile GetWorkerById(string workerId)
        {
            for (int i = 0; i < _hiredWorkers.Count; i++)
                if (_hiredWorkers[i].workerId == workerId) return _hiredWorkers[i];
            for (int i = 0; i < _availableMarketPool.Count; i++)
                if (_availableMarketPool[i].workerId == workerId) return _availableMarketPool[i];
            return null;
        }

        public List<WorkerProfile> QueryMarketPool(
            WorkerProfession? professionFilter = null,
            int minSkillPercent = 0,
            int minExperienceYears = 0,
            double maxDailyWage = double.MaxValue,
            WorkerSortCriteria sortBy = WorkerSortCriteria.SkillDescending,
            string searchQuery = null)
        {
            var results = new List<WorkerProfile>();
            string q = string.IsNullOrWhiteSpace(searchQuery) ? string.Empty : searchQuery.Trim();

            for (int i = 0; i < _availableMarketPool.Count; i++)
            {
                var w = _availableMarketPool[i];
                if (professionFilter.HasValue && w.profession != professionFilter.Value) continue;
                if (w.SkillScore100 < minSkillPercent) continue;
                if (w.experienceYears < minExperienceYears) continue;
                double wage = w.dailyWage > 0 ? w.dailyWage : w.salaryPerCycle;
                if (wage > maxDailyWage) continue;
                if (!string.IsNullOrEmpty(q) &&
                    !w.displayName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !WorkerProfessionCatalog.GetDisplayName(w.profession).Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                results.Add(w);
            }

            results.Sort((a, b) => sortBy switch
            {
                WorkerSortCriteria.SkillDescending => b.skillRating01.CompareTo(a.skillRating01),
                WorkerSortCriteria.ExperienceDescending => b.experienceYears.CompareTo(a.experienceYears),
                WorkerSortCriteria.WageAscending => a.dailyWage.CompareTo(b.dailyWage),
                WorkerSortCriteria.WageDescending => b.dailyWage.CompareTo(a.dailyWage),
                WorkerSortCriteria.LevelDescending => b.level.CompareTo(a.level),
                _ => b.skillRating01.CompareTo(a.skillRating01)
            });

            return results;
        }

        public WorkerContract GetActiveContract(string workerId)
        {
            for (int i = _contracts.Count - 1; i >= 0; i--)
            {
                if (_contracts[i].workerId == workerId && _contracts[i].status == WorkerContractStatus.Active)
                    return _contracts[i];
            }
            return null;
        }

        public bool TryCreateContract(
            string workerId,
            WorkerContractType contractType,
            int durationDays,
            string assignPlotId,
            out WorkerContract contract,
            out string error)
        {
            contract = null;
            error = string.Empty;

            var worker = _hiredWorkers.Find(w => w.workerId == workerId);
            if (worker == null)
            {
                error = "Worker must be hired before issuing an employment contract.";
                return false;
            }
            if (contractType == WorkerContractType.ProjectBased && string.IsNullOrWhiteSpace(assignPlotId))
            {
                error = "Project-based contracts require a valid construction plot assignment.";
                return false;
            }

            int days = contractType switch
            {
                WorkerContractType.Daily => Math.Max(1, durationDays),
                WorkerContractType.Weekly => Math.Max(7, durationDays <= 1 ? 7 : durationDays),
                WorkerContractType.ProjectBased => Math.Max(14, durationDays),
                _ => 1
            };

            if (durationDays <= 0 && contractType == WorkerContractType.Daily)
            {
                error = "Contract duration must be at least 1 day.";
                return false;
            }

            // Expire/replace any existing active contract on the same worker cleanly
            var prev = GetActiveContract(workerId);
            if (prev != null)
            {
                prev.status = WorkerContractStatus.Completed;
            }

            double rateFactor = contractType switch
            {
                WorkerContractType.Weekly => 0.94,
                WorkerContractType.ProjectBased => 0.90,
                _ => 1.0
            };
            double effectiveDaily = Math.Round((worker.dailyWage > 0 ? worker.dailyWage : worker.salaryPerCycle) * rateFactor, 2);

            DateTime startUtc = DateTime.UtcNow;
            DateTime endUtc = startUtc.AddDays(days);

            contract = new WorkerContract
            {
                contractId = $"CTR-W-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                workerId = worker.workerId,
                workerName = worker.displayName,
                profession = worker.profession,
                contractType = contractType,
                status = WorkerContractStatus.Active,
                assignedPlotId = assignPlotId ?? string.Empty,
                startDayIndex = CurrentDayIndex,
                endDayIndex = CurrentDayIndex + days - 1,
                startDateUtc = startUtc.ToString("O"),
                endDateUtc = endUtc.ToString("O"),
                dailyWage = effectiveDaily,
                totalContractValue = Math.Round(effectiveDaily * days, 2),
                renewCount = 0,
                lastPaidDayIndex = 0
            };

            _contracts.Add(contract);
            worker.activeContractId = contract.contractId;
            if (!string.IsNullOrEmpty(assignPlotId))
            {
                worker.assignedPlotId = assignPlotId;
                worker.employmentStatus = WorkerEmploymentStatus.Assigned;
            }
            if (autoSaveChanges) SaveWorkerState();
            EventBus.Publish(new WorkersUpdatedEvent());
            return true;
        }

        public bool TryRenewContract(string contractId, int extraDays, out string error)
        {
            error = string.Empty;
            if (extraDays <= 0)
            {
                error = "Renewal extension must be greater than 0 days.";
                return false;
            }
            var contract = _contracts.Find(c => c.contractId == contractId);
            if (contract == null)
            {
                error = "Contract not found.";
                return false;
            }
            if (contract.status == WorkerContractStatus.Terminated)
            {
                error = "Terminated contracts cannot be renewed; re-hire the worker instead.";
                return false;
            }

            contract.status = WorkerContractStatus.Active;
            contract.endDayIndex += extraDays;
            if (DateTime.TryParse(contract.endDateUtc, out var oldEnd))
                contract.endDateUtc = oldEnd.AddDays(extraDays).ToString("O");
            else
                contract.endDateUtc = DateTime.UtcNow.AddDays(extraDays).ToString("O");
            contract.totalContractValue = Math.Round(contract.dailyWage * contract.DurationDays, 2);
            contract.renewCount++;

            if (autoSaveChanges) SaveWorkerState();
            EventBus.Publish(new WorkersUpdatedEvent());
            return true;
        }

        public bool TryTerminateContract(string contractId, out string error)
        {
            error = string.Empty;
            var contract = _contracts.Find(c => c.contractId == contractId);
            if (contract == null)
            {
                error = "Contract not found.";
                return false;
            }
            if (contract.status != WorkerContractStatus.Active)
            {
                error = $"Contract is already {contract.status}.";
                return false;
            }

            contract.status = WorkerContractStatus.Terminated;
            contract.endDayIndex = Math.Min(contract.endDayIndex, CurrentDayIndex);
            contract.endDateUtc = DateTime.UtcNow.ToString("O");

            var worker = _hiredWorkers.Find(w => w.workerId == contract.workerId);
            if (worker != null)
            {
                worker.assignedPlotId = string.Empty;
                worker.activeContractId = string.Empty;
                worker.employmentStatus = WorkerEmploymentStatus.HiredIdle;
                worker.morale01 = Mathf.Max(0.35f, worker.morale01 - 0.08f);
            }

            if (autoSaveChanges) SaveWorkerState();
            EventBus.Publish(new WorkersUpdatedEvent());
            return true;
        }

        public double CalculateWageDueForPeriod(WorkerContract contract)
        {
            if (contract == null || contract.status != WorkerContractStatus.Active) return 0.0;
            return contract.contractType switch
            {
                WorkerContractType.Weekly => Math.Round(contract.dailyWage, 2),
                WorkerContractType.ProjectBased => Math.Round(contract.dailyWage * 1.10, 2),
                _ => Math.Round(contract.dailyWage, 2)
            };
        }

        public bool HasSettledPeriod(string contractId, string periodKey)
        {
            if (string.IsNullOrEmpty(contractId) || string.IsNullOrEmpty(periodKey)) return false;
            return _settledPeriodKeys.Contains($"{contractId}:{periodKey}");
        }

        public bool TryPayWorkerPeriod(string workerId, string periodKey, out string message)
        {
            message = string.Empty;
            var worker = _hiredWorkers.Find(w => w.workerId == workerId);
            if (worker == null)
            {
                message = "Worker is not currently hired.";
                return false;
            }
            var contract = GetActiveContract(workerId);
            if (contract == null)
            {
                message = $"{worker.displayName} has no active contract.";
                return false;
            }

            string normalizedPeriod = string.IsNullOrWhiteSpace(periodKey) ? $"DAY-{CurrentDayIndex}" : periodKey.Trim();
            string dedupeKey = $"{contract.contractId}:{normalizedPeriod}";
            if (_settledPeriodKeys.Contains(dedupeKey))
            {
                message = $"Wage already paid to {worker.displayName} for {normalizedPeriod} (duplicate payment blocked).";
                return false;
            }

            double amount = CalculateWageDueForPeriod(contract);
            if (amount <= 0)
            {
                message = "No wage due for inactive contract.";
                return false;
            }

            if (economy != null && !economy.TryDebit(amount, $"Worker Wage ({normalizedPeriod}): {worker.displayName}", out _, worker.assignedPlotId, dedupeKey))
            {
                message = $"Insufficient funds to pay {worker.displayName} (${amount:N0}).";
                return false;
            }

            _settledPeriodKeys.Add(dedupeKey);
            contract.lastPaidDayIndex = CurrentDayIndex;
            worker.morale01 = Mathf.Min(1.0f, worker.morale01 + 0.04f);

            var rec = new WagePaymentRecord
            {
                paymentId = $"PAY-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                workerId = worker.workerId,
                workerName = worker.displayName,
                contractId = contract.contractId,
                plotId = worker.assignedPlotId ?? string.Empty,
                periodKey = normalizedPeriod,
                amount = amount,
                paidUtc = DateTime.UtcNow.ToString("O"),
                contractType = contract.contractType
            };
            _wageHistory.Add(rec);

            RecordWageExpenseOnSite(worker.assignedPlotId, amount, dedupeKey);
            if (autoSaveChanges) SaveWorkerState();
            EventBus.Publish(new WorkersUpdatedEvent());
            message = $"Paid ${amount:N0} to {worker.displayName} for {normalizedPeriod}.";
            return true;
        }

        public bool TryPayPeriodWages(string periodKeyOverride, out double totalPaid, out string message)
        {
            totalPaid = 0.0;
            int paidCount = 0;
            int skippedDupes = 0;
            string pKey = string.IsNullOrWhiteSpace(periodKeyOverride) ? $"DAY-{CurrentDayIndex}" : periodKeyOverride.Trim();

            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                var contract = GetActiveContract(w.workerId);
                if (contract == null) continue;
                if (HasSettledPeriod(contract.contractId, pKey))
                {
                    skippedDupes++;
                    continue;
                }

                double due = CalculateWageDueForPeriod(contract);
                if (TryPayWorkerPeriod(w.workerId, pKey, out _))
                {
                    totalPaid += due;
                    paidCount++;
                }
            }

            totalPaid = Math.Round(totalPaid, 2);
            if (paidCount == 0 && skippedDupes > 0)
            {
                message = $"All active crew already paid for {pKey} (duplicate payments prevented).";
                return false;
            }
            message = paidCount > 0
                ? $"Paid ${totalPaid:N0} across {paidCount} worker(s) for {pKey}."
                : $"No eligible active contracts due for {pKey}.";
            return paidCount > 0;
        }

        public void AdvanceWorkDay()
        {
            CurrentDayIndex++;
            for (int i = 0; i < _contracts.Count; i++)
            {
                var c = _contracts[i];
                if (c.status != WorkerContractStatus.Active) continue;
                if (c.contractType != WorkerContractType.ProjectBased && CurrentDayIndex > c.endDayIndex)
                {
                    c.status = WorkerContractStatus.Expired;
                    var w = _hiredWorkers.Find(x => x.workerId == c.workerId);
                    if (w != null)
                    {
                        w.assignedPlotId = string.Empty;
                        w.activeContractId = string.Empty;
                        w.employmentStatus = WorkerEmploymentStatus.HiredIdle;
                    }
                }
            }

            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                w.stamina01 = string.IsNullOrEmpty(w.assignedPlotId)
                    ? 1.0f
                    : Mathf.Min(1.0f, w.stamina01 + 0.35f);
            }
            EventBus.Publish(new WorkersUpdatedEvent());
        }

        public List<WorkerProfile> GetAssignedWorkersForPlot(string plotId)
        {
            var list = new List<WorkerProfile>();
            if (string.IsNullOrEmpty(plotId)) return list;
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
                    already.employmentStatus = string.IsNullOrEmpty(already.assignedPlotId)
                        ? WorkerEmploymentStatus.HiredIdle
                        : WorkerEmploymentStatus.Assigned;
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
                    _hiredWorkers[i].assignedPlotId = plotId ?? string.Empty;
                    _hiredWorkers[i].employmentStatus = string.IsNullOrEmpty(_hiredWorkers[i].assignedPlotId)
                        ? WorkerEmploymentStatus.HiredIdle
                        : WorkerEmploymentStatus.Assigned;

                    var c = GetActiveContract(workerId);
                    if (c != null) c.assignedPlotId = _hiredWorkers[i].assignedPlotId;

                    if (!string.IsNullOrEmpty(plotId))
                        RecordAttendanceInternal(_hiredWorkers[i], plotId, "Assignment", $"Assigned to {plotId}", 0f);

                    if (autoSaveChanges) SaveWorkerState();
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
                if (!string.Equals(w.assignedPlotId, plotId, StringComparison.OrdinalIgnoreCase)) continue;
                float match = IsProfessionMatch(w.profession, stage) ? 1.5f : 1.0f;
                float skillFactor = Mathf.Lerp(0.85f, 1.35f, w.skillRating01);
                float fatigueFactor = w.stamina01 > 0.15f ? 1.0f : 0.72f;
                bonus += 0.35f * w.speedMultiplier * match * skillFactor * fatigueFactor;
            }
            return 1.0f + bonus;
        }

        public void AwardSiteWorkersXp(string plotId, int baseXp, string completedStageName = "Construction Stage")
        {
            bool changed = false;
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                if (!string.Equals(w.assignedPlotId, plotId, StringComparison.OrdinalIgnoreCase)) continue;
                w.xp += Math.Max(1, baseXp);
                w.completedTasksCount++;
                w.skillRating01 = Mathf.Min(1.0f, w.skillRating01 + 0.015f);
                w.qualityRating01 = Mathf.Min(1.0f, w.qualityRating01 + 0.010f);
                w.stamina01 = Mathf.Max(0.25f, w.stamina01 - 0.08f);

                int newLevel = EconomyMath.CalculateWorkerLevel(w.xp);
                if (newLevel != w.level)
                {
                    w.level = newLevel;
                    w.speedMultiplier = EconomyMath.WorkerSpeedMultiplier(newLevel);
                    w.salaryPerCycle = Math.Round(w.salaryPerCycle * 1.06, 2);
                    w.dailyWage = Math.Round(w.dailyWage * 1.06, 2);
                }

                RecordAttendanceInternal(w, plotId, completedStageName, $"Completed task (+{baseXp} XP)", 2.0f);
                changed = true;
            }
            if (changed)
            {
                if (autoSaveChanges) SaveWorkerState();
                EventBus.Publish(new WorkersUpdatedEvent());
            }
        }

        public void OnProjectCompletedOnPlot(string plotId)
        {
            bool changed = false;
            for (int i = 0; i < _hiredWorkers.Count; i++)
            {
                var w = _hiredWorkers[i];
                if (!string.Equals(w.assignedPlotId, plotId, StringComparison.OrdinalIgnoreCase)) continue;
                w.completedProjectsCount++;
                w.morale01 = Mathf.Min(1.0f, w.morale01 + 0.10f);
                var c = GetActiveContract(w.workerId);
                if (c != null && c.contractType == WorkerContractType.ProjectBased)
                {
                    c.status = WorkerContractStatus.Completed;
                    c.endDateUtc = DateTime.UtcNow.ToString("O");
                    w.assignedPlotId = string.Empty;
                    w.activeContractId = string.Empty;
                    w.employmentStatus = WorkerEmploymentStatus.HiredIdle;
                }
                changed = true;
            }
            if (changed)
            {
                if (autoSaveChanges) SaveWorkerState();
                EventBus.Publish(new WorkersUpdatedEvent());
            }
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
                xp = Math.Max(0, level - 1) * 100,
                experienceYears = Math.Max(1, level + 1),
                skillRating01 = Mathf.Clamp(0.62f + level * 0.05f, 0.50f, 0.98f),
                qualityRating01 = Mathf.Clamp(0.66f + level * 0.04f, 0.55f, 0.98f),
                salaryPerCycle = 420 + level * 45,
                dailyWage = 420 + level * 45,
                hireFee = 600,
                stamina01 = 1f,
                morale01 = 0.92f,
                employmentStatus = WorkerEmploymentStatus.Available,
                bioSummary = $"Online certified {WorkerProfessionCatalog.GetDisplayName(profession)} open for contract hire.",
                speedMultiplier = EconomyMath.WorkerSpeedMultiplier(level)
            });
            EventBus.Publish(new WorkersUpdatedEvent());
        }

        /// <summary>
        /// Phase 11C integration: attaches or updates a contracted real online player into WorkerManager
        /// without duplicating WorkerProfile entries or breaking existing NPC crew rosters.
        /// </summary>
        public bool UpsertOnlinePlayerContractWorker(
            string playerId,
            string displayName,
            WorkerProfession profession,
            int level,
            double dailyWageRate,
            string assignPlotId,
            string externalContractId,
            int durationDays,
            out string error)
        {
            EnsureInitialized();
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(playerId))
            {
                error = "Invalid playerId for online worker assignment.";
                return false;
            }

            // Reuse existing entry across both pools to avoid duplicates
            var existing = _hiredWorkers.Find(w => w.workerId == playerId);
            if (existing == null)
            {
                int marketIdx = _availableMarketPool.FindIndex(w => w.workerId == playerId);
                if (marketIdx >= 0)
                {
                    existing = _availableMarketPool[marketIdx];
                    _availableMarketPool.RemoveAt(marketIdx);
                }
                else
                {
                    existing = new WorkerProfile
                    {
                        workerId = playerId,
                        isOnlinePlayer = true,
                        xp = Math.Max(0, level - 1) * 100,
                        experienceYears = Math.Max(1, level),
                        skillRating01 = Mathf.Clamp(0.65f + level * 0.04f, 0.5f, 0.98f),
                        qualityRating01 = Mathf.Clamp(0.70f + level * 0.03f, 0.55f, 0.98f),
                        stamina01 = 1f,
                        morale01 = 0.95f
                    };
                }
                _hiredWorkers.Add(existing);
            }

            existing.isOnlinePlayer = true;
            existing.displayName = string.IsNullOrWhiteSpace(displayName) ? playerId : $"{displayName} (Online)";
            existing.profession = profession;
            existing.level = Math.Max(1, level);
            existing.speedMultiplier = EconomyMath.WorkerSpeedMultiplier(existing.level);
            existing.dailyWage = Math.Round(Math.Max(20.0, dailyWageRate), 2);
            existing.salaryPerCycle = existing.dailyWage;
            existing.assignedPlotId = assignPlotId ?? string.Empty;
            existing.activeContractId = externalContractId ?? string.Empty;
            existing.employmentStatus = string.IsNullOrEmpty(assignPlotId) ? WorkerEmploymentStatus.HiredIdle : WorkerEmploymentStatus.Assigned;

            var existingContract = _contracts.Find(c => c.contractId == externalContractId);
            if (existingContract == null && !string.IsNullOrEmpty(externalContractId))
            {
                int cleanDays = Math.Max(1, durationDays);
                _contracts.Add(new WorkerContract
                {
                    contractId = externalContractId,
                    workerId = existing.workerId,
                    workerName = existing.displayName,
                    profession = profession,
                    contractType = WorkerContractType.ProjectBased,
                    status = WorkerContractStatus.Active,
                    assignedPlotId = assignPlotId ?? string.Empty,
                    startDayIndex = CurrentDayIndex,
                    endDayIndex = CurrentDayIndex + cleanDays - 1,
                    startDateUtc = DateTime.UtcNow.ToString("O"),
                    endDateUtc = DateTime.UtcNow.AddDays(cleanDays).ToString("O"),
                    dailyWage = existing.dailyWage,
                    totalContractValue = Math.Round(existing.dailyWage * cleanDays, 2)
                });
            }

            if (autoSaveChanges) SaveWorkerState();
            EventBus.Publish(new WorkersUpdatedEvent());
            return true;
        }

        public void SyncExternalContractCompletion(string externalContractId, string workerId, bool cancelled)
        {
            var c = _contracts.Find(x => x.contractId == externalContractId);
            if (c != null)
            {
                c.status = cancelled ? WorkerContractStatus.Terminated : WorkerContractStatus.Completed;
            }
            var w = _hiredWorkers.Find(x => x.workerId == workerId && x.activeContractId == externalContractId);
            if (w != null)
            {
                _hiredWorkers.Remove(w);
                w.assignedPlotId = string.Empty;
                w.activeContractId = string.Empty;
                w.employmentStatus = WorkerEmploymentStatus.Available;
                if (!cancelled) w.completedProjectsCount++;
                if (!_availableMarketPool.Exists(m => m.workerId == w.workerId))
                    _availableMarketPool.Add(w);
            }
            if (autoSaveChanges) SaveWorkerState();
            EventBus.Publish(new WorkersUpdatedEvent());
        }

        public WorkerSystemSaveData ExportSystemSaveData()
        {
            var data = new WorkerSystemSaveData
            {
                unlockedSlots = UnlockedSlots,
                currentDayIndex = CurrentDayIndex
            };
            for (int i = 0; i < _hiredWorkers.Count; i++) data.hiredWorkers.Add(_hiredWorkers[i].Clone());
            for (int i = 0; i < _availableMarketPool.Count; i++) data.availablePool.Add(_availableMarketPool[i].Clone());
            for (int i = 0; i < _contracts.Count; i++) data.contracts.Add(_contracts[i]);
            for (int i = 0; i < _wageHistory.Count; i++) data.wageHistory.Add(_wageHistory[i]);
            foreach (var k in _settledPeriodKeys) data.settledPeriodKeys.Add(k);
            for (int i = 0; i < _attendanceHistory.Count; i++) data.attendanceHistory.Add(_attendanceHistory[i]);
            return data;
        }

        public void ApplySystemSaveData(WorkerSystemSaveData data)
        {
            if (data == null) return;
            UnlockedSlots = Mathf.Clamp(data.unlockedSlots, EconomyMath.BaseFreeWorkerSlots, EconomyMath.MaxWorkerSlots);
            CurrentDayIndex = Math.Max(1, data.currentDayIndex);

            _hiredWorkers.Clear();
            if (data.hiredWorkers != null)
            {
                for (int i = 0; i < data.hiredWorkers.Count && _hiredWorkers.Count < UnlockedSlots; i++)
                {
                    if (data.hiredWorkers[i] != null) _hiredWorkers.Add(data.hiredWorkers[i].Clone());
                }
            }

            if (data.availablePool != null && data.availablePool.Count > 0)
            {
                _availableMarketPool.Clear();
                for (int i = 0; i < data.availablePool.Count; i++)
                {
                    var p = data.availablePool[i];
                    if (p != null && !_hiredWorkers.Exists(h => h.workerId == p.workerId))
                        _availableMarketPool.Add(p.Clone());
                }
            }

            _contracts.Clear();
            if (data.contracts != null) _contracts.AddRange(data.contracts);

            _wageHistory.Clear();
            if (data.wageHistory != null) _wageHistory.AddRange(data.wageHistory);

            _settledPeriodKeys.Clear();
            if (data.settledPeriodKeys != null)
            {
                for (int i = 0; i < data.settledPeriodKeys.Count; i++)
                {
                    if (!string.IsNullOrEmpty(data.settledPeriodKeys[i]))
                        _settledPeriodKeys.Add(data.settledPeriodKeys[i]);
                }
            }

            _attendanceHistory.Clear();
            if (data.attendanceHistory != null) _attendanceHistory.AddRange(data.attendanceHistory);

            EventBus.Publish(new WorkersUpdatedEvent());
        }

        public bool SaveWorkerState(string slotName = null)
        {
            _saveService ??= new WorkerSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            return _saveService.Save(ExportSystemSaveData(), slot);
        }

        public bool LoadWorkerState(string slotName = null)
        {
            _saveService ??= new WorkerSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            if (!_saveService.TryLoad(out var data, slot)) return false;
            ApplySystemSaveData(data);
            return true;
        }

        private void RecordWageExpenseOnSite(string plotId, double amount, string dedupeKey)
        {
            if (string.IsNullOrEmpty(plotId) || amount <= 0) return;
            var sites = FindObjectsByType<CivilEmpire.Construction.ConstructionSite>();
            for (int s = 0; s < sites.Length; s++)
            {
                if (sites[s].Plot != null &&
                    string.Equals(sites[s].Plot.PlotId, plotId, StringComparison.OrdinalIgnoreCase) &&
                    sites[s].HasStarted)
                {
                    sites[s].RecordProjectExpense(CivilEmpire.Construction.ConstructionExpenseCategory.Wages, amount, dedupeKey);
                    break;
                }
            }
        }

        private void RecordAttendanceInternal(WorkerProfile w, string plotId, string stageName, string summary, float hours)
        {
            if (w == null) return;
            _attendanceHistory.Add(new WorkerAttendanceRecord
            {
                recordId = $"ATT-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                workerId = w.workerId,
                workerName = w.displayName,
                plotId = plotId ?? string.Empty,
                stageName = stageName ?? string.Empty,
                taskSummary = summary ?? string.Empty,
                hoursWorked = hours,
                timestampUtc = DateTime.UtcNow.ToString("O")
            });
            if (_attendanceHistory.Count > 120) _attendanceHistory.RemoveAt(0);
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
                (WorkerProfession.CivilEngineer, ConstructionStageType.Foundation) => true,
                (WorkerProfession.CivilEngineer, ConstructionStageType.Columns) => true,
                (WorkerProfession.CivilEngineer, ConstructionStageType.Slabs) => true,
                (WorkerProfession.GeneralLabourer, ConstructionStageType.Excavation) => true,
                (WorkerProfession.GeneralLabourer, ConstructionStageType.Brickwork) => true,
                (WorkerProfession.SiteSupervisor, _) => true,
                _ => false
            };
        }

        private void SeedRecruitmentPool()
        {
            _availableMarketPool.Clear();
            var seeds = new (string name, WorkerProfession prof, int lvl, int expYrs, float skill, float qual, double wage, string bio)[]
            {
                ("Marcus Vance", WorkerProfession.ExcavatorOperator, 2, 4, 0.72f, 0.74f, 340, "Certified heavy earthmoving operator experienced in trenching."),
                ("Elena Rostova", WorkerProfession.SteelFixer, 3, 6, 0.80f, 0.82f, 390, "Structural rebar binder & seismic cage fabricator."),
                ("Tariq Mansoor", WorkerProfession.Mason, 2, 5, 0.75f, 0.79f, 330, "Precision load-bearing brickwork and concrete curing mason."),
                ("Liam O'Connor", WorkerProfession.Carpenter, 2, 4, 0.73f, 0.76f, 325, "Formwork shoring and custom interior timber framing specialist."),
                ("Priya Nair", WorkerProfession.Plumber, 3, 6, 0.81f, 0.85f, 410, "Pressurized supply lines, drainage stacks, and bath fit-outs."),
                ("Kenji Sato", WorkerProfession.Electrician, 4, 8, 0.88f, 0.90f, 460, "Three-phase conduits, breaker panels, and safety grounding."),
                ("Sofia Alvarez", WorkerProfession.Painter, 2, 3, 0.70f, 0.78f, 290, "Exterior weatherproofing coats and smooth interior finishes."),
                ("Viktor Novak", WorkerProfession.SiteSupervisor, 5, 11, 0.93f, 0.92f, 540, "Veteran foreman enforcing PPE compliance and stage schedules."),
                ("Noah Becker", WorkerProfession.Mason, 1, 2, 0.62f, 0.68f, 250, "Reliable apprentice block-layer and mortar mixer."),
                ("Aisha Patel", WorkerProfession.SteelFixer, 2, 4, 0.74f, 0.77f, 345, "High-tensile bar cutter and slab mesh installer."),
                ("Dr. Samuel Chen", WorkerProfession.CivilEngineer, 5, 12, 0.95f, 0.96f, 590, "Licensed structural & geotechnical engineer overseeing QA."),
                ("Claire Beaumont", WorkerProfession.CivilEngineer, 3, 7, 0.84f, 0.87f, 470, "Blueprint inspector specializing in residential multi-floor builds."),
                ("Rafael Morales", WorkerProfession.GeneralLabourer, 1, 1, 0.56f, 0.64f, 210, "Fast material hauler, site cleanup & trench support crew."),
                ("Hannah Brooks", WorkerProfession.GeneralLabourer, 2, 3, 0.64f, 0.69f, 235, "Dependable general site hand supporting concrete & brick teams."),
                ("Darius Thorne", WorkerProfession.Carpenter, 4, 9, 0.85f, 0.84f, 430, "Multi-floor timber trusses, staircases, and architectural doors."),
                ("Meera Krishnan", WorkerProfession.Electrician, 2, 4, 0.74f, 0.79f, 355, "Residential wiring loops and smart metering installations."),
                ("Lucas Lindqvist", WorkerProfession.Plumber, 2, 4, 0.72f, 0.76f, 340, "Kitchen & wet-room manifold piping specialist."),
                ("Carlos Mendez", WorkerProfession.ExcavatorOperator, 4, 8, 0.86f, 0.83f, 455, "Precision deep-foundation excavator and grading expert."),
                ("Nadia Al-Khouri", WorkerProfession.SiteSupervisor, 3, 6, 0.82f, 0.86f, 445, "Quality-first foreman focused on defect reduction."),
                ("Grace Kim", WorkerProfession.Painter, 4, 7, 0.84f, 0.89f, 395, "Fine texture plastering, primer sealing & acoustic finishes.")
            };

            for (int i = 0; i < seeds.Length; i++)
            {
                var s = seeds[i];
                _availableMarketPool.Add(new WorkerProfile
                {
                    workerId = $"npc_w_{i + 1}",
                    displayName = s.name,
                    profession = s.prof,
                    isOnlinePlayer = false,
                    level = s.lvl,
                    xp = (s.lvl - 1) * 120,
                    experienceYears = s.expYrs,
                    skillRating01 = s.skill,
                    qualityRating01 = s.qual,
                    salaryPerCycle = s.wage,
                    dailyWage = s.wage,
                    hireFee = Math.Round(350.0 + s.lvl * 115.0, 2),
                    stamina01 = 1.0f,
                    morale01 = 0.88f,
                    employmentStatus = WorkerEmploymentStatus.Available,
                    bioSummary = s.bio,
                    speedMultiplier = EconomyMath.WorkerSpeedMultiplier(s.lvl)
                });
            }
        }
    }
}
