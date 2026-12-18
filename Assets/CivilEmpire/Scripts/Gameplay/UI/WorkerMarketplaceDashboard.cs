using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Ads;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Workers;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly Phase 7 Worker Management Dashboard & Labour Marketplace UI:
    /// - Crew Roster + Overview KPIs + Slot Capacity (with optional Rewarded Ad hook)
    /// - Searchable / Filterable / Sortable Labour Marketplace across all 10 professions
    /// - 3D Character Portrait Preview + Ability/Salary Comparison
    /// - Contract & Wage Management + Duplicate-Payment Safe Payroll + Attendance Log
    /// </summary>
    public sealed class WorkerMarketplaceDashboard
    {
        public enum WorkerSubTab
        {
            CrewRoster = 0,
            LabourMarketplace = 1,
            ContractsAndWages = 2,
            AttendanceLog = 3,
            OnlineJobs = 4
        }

        private readonly WorkerManager _workers;
        private readonly LandManager _land;
        private readonly PlayerEconomyManager _economy;
        private readonly RewardedAdsService _ads;
        private readonly OnlineJobsMarketplaceService _onlineJobs;
        private readonly WorkerOnlineJobsTabView _onlineJobsView;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildRequested;

        private WorkerSubTab _subTab = WorkerSubTab.LabourMarketplace;
        private WorkerProfession? _profFilter;
        private WorkerSortCriteria _sortBy = WorkerSortCriteria.SkillDescending;
        private WorkerContractType _hireContractType = WorkerContractType.Daily;
        private string _selectedWorkerId = string.Empty;
        private string _compareWorkerId = string.Empty;
        private string _targetAssignPlotId = string.Empty;

        // Lightweight offscreen 3D portrait preview studio
        private GameObject _previewStage;
        private Camera _previewCam;
        private RenderTexture _previewRt;
        private GameObject _previewCharacter;
        private string _previewLoadedKey = string.Empty;

        public WorkerMarketplaceDashboard(
            WorkerManager workers,
            LandManager land,
            PlayerEconomyManager economy,
            RewardedAdsService ads,
            Action<string> setBanner,
            Action rebuildRequested,
            OnlineJobsMarketplaceService onlineJobs = null)
        {
            _workers = workers;
            _land = land;
            _economy = economy;
            _ads = ads;
            _onlineJobs = onlineJobs ?? UnityEngine.Object.FindAnyObjectByType<OnlineJobsMarketplaceService>();
            _setBanner = setBanner;
            _rebuildRequested = rebuildRequested;
            _onlineJobsView = new WorkerOnlineJobsTabView(_onlineJobs, _land, _economy, _setBanner, _rebuildRequested);
        }

        public WorkerOnlineJobsTabView OnlineJobsView => _onlineJobsView;

        public void OpenSubTab(WorkerSubTab tab)
        {
            _subTab = tab;
            _rebuildRequested?.Invoke();
        }

        public void Cleanup()
        {
            if (_previewCharacter != null) UnityEngine.Object.Destroy(_previewCharacter);
            if (_previewStage != null) UnityEngine.Object.Destroy(_previewStage);
            if (_previewRt != null)
            {
                _previewRt.Release();
                UnityEngine.Object.Destroy(_previewRt);
            }
            _previewLoadedKey = string.Empty;
        }

        public void BuildDashboard(Transform contentRoot, Text headerText)
        {
            if (headerText != null)
                headerText.text = "LABOUR MARKETPLACE & WORKER MANAGEMENT DASHBOARD";

            if (_workers == null)
            {
                UIBuilderHelper.CreateText("NoWrk", contentRoot, "WorkerManager unavailable.", 18, Color.white);
                return;
            }

            EnsureDefaultTargetPlot();

            // 1. Top KPI Summary Banner
            var kpiBar = UIBuilderHelper.CreatePanel("WorkerKpiBar", contentRoot, new Color(0.11f, 0.15f, 0.22f, 0.98f),
                new Vector2(0.01f, 0.89f), new Vector2(0.99f, 0.985f), Vector2.zero, Vector2.zero);
            var kpiTxt = UIBuilderHelper.CreateText("KpiTxt", kpiBar,
                $"Crew: {_workers.HiredWorkers.Count}/{_workers.UnlockedSlots} (Max {EconomyMath.MaxWorkerSlots})   |   " +
                $"Pool: {_workers.AvailablePool.Count}   |   Assigned: {_workers.AssignedWorkersCount}   |   " +
                $"Daily Payroll: ${_workers.TotalDailyWageExpense:N0}/day   |   Day #{_workers.CurrentDayIndex}",
                15, new Color(0.95f, 0.88f, 0.45f));
            var kpiRt = kpiTxt.GetComponent<RectTransform>();
            kpiRt.anchorMin = new Vector2(0.01f, 0.05f);
            kpiRt.anchorMax = _workers.CanUnlockExtraSlot() ? new Vector2(0.76f, 0.95f) : new Vector2(0.99f, 0.95f);
            kpiRt.offsetMin = Vector2.zero;
            kpiRt.offsetMax = Vector2.zero;

            if (_workers.CanUnlockExtraSlot())
            {
                var adBtn = UIBuilderHelper.CreateButton("ExpandSlotBtn", kpiBar, "+1 Slot (Ad Hook)",
                    new Color(0.76f, 0.44f, 0.12f), () =>
                    {
                        if (_ads != null)
                        {
                            _ads.ShowRewardedSlotAd((_, msg) =>
                            {
                                _setBanner?.Invoke(msg);
                                _rebuildRequested?.Invoke();
                            });
                        }
                    }, 14);
                var bRt = adBtn.GetComponent<RectTransform>();
                bRt.anchorMin = new Vector2(0.77f, 0.12f);
                bRt.anchorMax = new Vector2(0.99f, 0.88f);
                bRt.offsetMin = Vector2.zero;
                bRt.offsetMax = Vector2.zero;
            }

            // 2. Sub-Tab Strip
            var subStrip = UIBuilderHelper.CreatePanel("WorkerSubTabs", contentRoot, new Color(0.13f, 0.17f, 0.24f, 1f),
                new Vector2(0.01f, 0.80f), new Vector2(0.99f, 0.88f), Vector2.zero, Vector2.zero);
            var hlg = subStrip.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6;
            hlg.padding = new RectOffset(6, 6, 4, 4);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddSubTabBtn(subStrip, $"Labour Market ({_workers.AvailablePool.Count})", WorkerSubTab.LabourMarketplace);
            AddSubTabBtn(subStrip, $"Crew Roster ({_workers.HiredWorkers.Count})", WorkerSubTab.CrewRoster);
            AddSubTabBtn(subStrip, $"Contracts & Wages ({_workers.Contracts.Count})", WorkerSubTab.ContractsAndWages);
            AddSubTabBtn(subStrip, $"Attendance Log ({_workers.AttendanceHistory.Count})", WorkerSubTab.AttendanceLog);
            int jobsCnt = _onlineJobs != null ? _onlineJobs.JobPostings.Count : 0;
            AddSubTabBtn(subStrip, $"Online Jobs ({jobsCnt})", WorkerSubTab.OnlineJobs);

            // 3. Body Content (Below Y=0.79)
            switch (_subTab)
            {
                case WorkerSubTab.LabourMarketplace: BuildMarketplaceBody(contentRoot); break;
                case WorkerSubTab.CrewRoster: BuildCrewRosterBody(contentRoot); break;
                case WorkerSubTab.ContractsAndWages: BuildContractsAndWagesBody(contentRoot); break;
                case WorkerSubTab.AttendanceLog: BuildAttendanceBody(contentRoot); break;
                case WorkerSubTab.OnlineJobs: _onlineJobsView?.BuildOnlineJobsUI(contentRoot); break;
            }
        }

        private void BuildMarketplaceBody(Transform contentRoot)
        {
            // Left: Filter & Talent List | Right: 3D Preview, Profile & Comparison
            var filterBar = UIBuilderHelper.CreatePanel("FilterStrip", contentRoot, new Color(0.10f, 0.13f, 0.19f),
                new Vector2(0.01f, 0.69f), new Vector2(0.55f, 0.79f), Vector2.zero, Vector2.zero);
            var flg = filterBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            flg.spacing = 4;
            flg.padding = new RectOffset(4, 4, 4, 4);
            flg.childForceExpandWidth = true;
            flg.childForceExpandHeight = true;

            UIBuilderHelper.CreateButton("FltAll", filterBar, _profFilter == null ? "[ALL]" : "All",
                _profFilter == null ? new Color(0.22f, 0.54f, 0.34f) : new Color(0.18f, 0.24f, 0.32f), () =>
                {
                    _profFilter = null;
                    _rebuildRequested?.Invoke();
                }, 13);

            UIBuilderHelper.CreateButton("FltCycle", filterBar,
                _profFilter.HasValue ? $"Prof: {WorkerProfessionCatalog.GetDisplayName(_profFilter.Value)}" : "Cycle Profession >",
                new Color(0.18f, 0.34f, 0.54f), () =>
                {
                    int next = _profFilter.HasValue ? ((int)_profFilter.Value + 1) % 10 : 0;
                    _profFilter = (WorkerProfession)next;
                    _rebuildRequested?.Invoke();
                }, 13);

            UIBuilderHelper.CreateButton("SortBtn", filterBar, $"Sort: {_sortBy}", new Color(0.32f, 0.28f, 0.48f), () =>
            {
                _sortBy = (WorkerSortCriteria)(((int)_sortBy + 1) % 5);
                _rebuildRequested?.Invoke();
            }, 13);

            var listCol = UIBuilderHelper.CreateScrollColumn("MarketList", contentRoot,
                new Vector2(0.01f, 0.02f), new Vector2(0.55f, 0.68f), 6);
            var detailCol = UIBuilderHelper.CreateScrollColumn("MarketDetail", contentRoot,
                new Vector2(0.565f, 0.02f), new Vector2(0.99f, 0.79f), 6);

            var filtered = _workers.QueryMarketPool(_profFilter, 0, 0, double.MaxValue, _sortBy);
            if (filtered.Count == 0)
            {
                UIBuilderHelper.CreateText("EmptyPool", listCol, "No workers match the active profession filter.", 15, Color.gray);
            }
            else
            {
                if (string.IsNullOrEmpty(_selectedWorkerId) || !filtered.Exists(x => x.workerId == _selectedWorkerId))
                {
                    if (_workers.GetWorkerById(_selectedWorkerId) == null || !filtered.Exists(x => x.workerId == _selectedWorkerId))
                        _selectedWorkerId = filtered[0].workerId;
                }

                for (int i = 0; i < filtered.Count; i++)
                {
                    var w = filtered[i];
                    bool isSel = w.workerId == _selectedWorkerId;
                    Color baseCol = isSel ? new Color(0.20f, 0.46f, 0.68f) : WorkerProfessionCatalog.GetProfessionColor(w.profession) * 0.45f;
                    baseCol.a = 1f;
                    AddBtn($"Cand_{w.workerId}", listCol,
                        $"{w.displayName} • {WorkerProfessionCatalog.GetDisplayName(w.profession)}\n" +
                        $"Lv.{w.level} | Skill {w.SkillScore100}% | Exp {w.experienceYears}y | Wage ${w.dailyWage:N0}/d | Fee ${w.hireFee:N0}",
                        baseCol, () =>
                        {
                            _selectedWorkerId = w.workerId;
                            _rebuildRequested?.Invoke();
                        }, 13, 48f);
                }
            }

            RenderSelectedWorkerCard(detailCol, true);
        }

        private void BuildCrewRosterBody(Transform contentRoot)
        {
            var left = UIBuilderHelper.CreateScrollColumn("CrewList", contentRoot,
                new Vector2(0.01f, 0.02f), new Vector2(0.50f, 0.79f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("CrewDetail", contentRoot,
                new Vector2(0.515f, 0.02f), new Vector2(0.99f, 0.79f), 6);

            if (_workers.HiredWorkers.Count == 0)
            {
                AddText("NoCrew", left, "No workers hired yet. Browse Labour Market to hire your crew!", 16, Color.white, 48f);
            }
            else
            {
                if (_workers.HiredWorkers.Count > 0 && !_workers.HiredWorkers.ToList().Exists(x => x.workerId == _selectedWorkerId))
                {
                    _selectedWorkerId = _workers.HiredWorkers[0].workerId;
                }

                for (int i = 0; i < _workers.HiredWorkers.Count; i++)
                {
                    var w = _workers.HiredWorkers[i];
                    bool isSel = w.workerId == _selectedWorkerId;
                    string siteTag = string.IsNullOrEmpty(w.assignedPlotId) ? "Unassigned (Idle)" : w.assignedPlotId;
                    AddBtn($"Hired_{w.workerId}", left,
                        $"{w.displayName} [{WorkerProfessionCatalog.GetDisplayName(w.profession)} Lv.{w.level}]\n" +
                        $"Site: {siteTag} | Stamina {w.stamina01 * 100f:F0}% | Wage ${w.dailyWage:N0}/d",
                        isSel ? new Color(0.22f, 0.48f, 0.34f) : new Color(0.16f, 0.24f, 0.30f), () =>
                        {
                            _selectedWorkerId = w.workerId;
                            _rebuildRequested?.Invoke();
                        }, 13, 48f);
                }
            }

            RenderSelectedWorkerCard(right, false);
        }

        private void BuildContractsAndWagesBody(Transform contentRoot)
        {
            var left = UIBuilderHelper.CreateScrollColumn("ContractCol", contentRoot,
                new Vector2(0.01f, 0.02f), new Vector2(0.52f, 0.79f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("PayrollCol", contentRoot,
                new Vector2(0.535f, 0.02f), new Vector2(0.99f, 0.79f), 6);

            AddBtn("PayAllBtn", left,
                $"Pay Active Crew Daily Wages (${_workers.TotalDailyWageExpense:N0} for Day #{_workers.CurrentDayIndex})",
                new Color(0.18f, 0.56f, 0.30f), () =>
                {
                    _workers.TryPayPeriodWages($"DAY-{_workers.CurrentDayIndex}", out _, out string msg);
                    _setBanner?.Invoke(msg);
                    _rebuildRequested?.Invoke();
                }, 14, 42f);

            AddBtn("NextDayBtn", left,
                $"Advance Work Day (Day #{_workers.CurrentDayIndex} -> #{_workers.CurrentDayIndex + 1})",
                new Color(0.22f, 0.40f, 0.62f), () =>
                {
                    _workers.AdvanceWorkDay();
                    _setBanner?.Invoke($"Advanced to Work Day #{_workers.CurrentDayIndex}.");
                    _rebuildRequested?.Invoke();
                }, 14, 40f);

            AddText("CtrHdr", left, "Active & Past Employment Contracts", 15, new Color(0.95f, 0.84f, 0.35f), 26f);
            for (int i = _workers.Contracts.Count - 1; i >= 0; i--)
            {
                var c = _workers.Contracts[i];
                AddText($"CtrInfo_{c.contractId}", left,
                    $"{c.workerName} ({c.contractType}) [{c.status}] • Days {c.startDayIndex}-{c.endDayIndex} | ${c.dailyWage:N0}/d | Plot: {c.assignedPlotId}",
                    13, c.status == WorkerContractStatus.Active ? Color.white : new Color(0.68f, 0.72f, 0.78f), 24f);

                if (c.status == WorkerContractStatus.Active)
                {
                    AddBtn($"Renew_{c.contractId}", left, $"Renew {c.contractId} (+7 Days)",
                        new Color(0.22f, 0.44f, 0.54f), () =>
                        {
                            _workers.TryRenewContract(c.contractId, 7, out string err);
                            _setBanner?.Invoke(string.IsNullOrEmpty(err) ? $"Renewed {c.contractId} +7 days." : err);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);

                    AddBtn($"Term_{c.contractId}", left, $"Terminate {c.contractId}",
                        new Color(0.62f, 0.22f, 0.22f), () =>
                        {
                            _workers.TryTerminateContract(c.contractId, out string err);
                            _setBanner?.Invoke(string.IsNullOrEmpty(err) ? $"Terminated contract {c.contractId}." : err);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);
                }
            }

            AddText("PayHdr", right, "Salary Payment History (Duplicate-Protected)", 15, new Color(0.95f, 0.84f, 0.35f), 26f);
            if (_workers.WageHistory.Count == 0)
            {
                AddText("NoPay", right, "No wage payments recorded yet.", 14, Color.gray, 26f);
            }
            for (int i = _workers.WageHistory.Count - 1; i >= 0 && i >= _workers.WageHistory.Count - 25; i--)
            {
                var p = _workers.WageHistory[i];
                AddText($"Pay_{p.paymentId}", right,
                    $"{p.periodKey} • {p.workerName}: <color=#80ED99>${p.amount:N0}</color> ({p.contractType}) [{p.contractId}]",
                    13, Color.white, 24f);
            }
        }

        private void BuildAttendanceBody(Transform contentRoot)
        {
            var col = UIBuilderHelper.CreateScrollColumn("AttendanceCol", contentRoot,
                new Vector2(0.01f, 0.02f), new Vector2(0.99f, 0.79f), 5);
            AddText("AttHdr", col, "Workforce Attendance & Completed Task Ledger", 16, new Color(0.95f, 0.84f, 0.35f), 28f);
            if (_workers.AttendanceHistory.Count == 0)
            {
                AddText("NoAtt", col, "No site attendance entries logged yet.", 14, Color.gray, 26f);
                return;
            }
            for (int i = _workers.AttendanceHistory.Count - 1; i >= 0 && i >= _workers.AttendanceHistory.Count - 30; i--)
            {
                var a = _workers.AttendanceHistory[i];
                AddText($"Att_{a.recordId}", col,
                    $"[{a.stageName}] {a.workerName} @ {(string.IsNullOrEmpty(a.plotId) ? "Pool" : a.plotId)} — {a.taskSummary} ({a.hoursWorked:F1}h)",
                    14, Color.white, 24f);
            }
        }

        private void RenderSelectedWorkerCard(Transform parent, bool isMarketplaceHireMode)
        {
            var worker = _workers.GetWorkerById(_selectedWorkerId);
            if (worker == null)
            {
                UIBuilderHelper.CreateText("NoSel", parent, "Select a worker to inspect profile, 3D portrait & contract options.", 15, Color.gray);
                return;
            }

            // 3D Portrait Preview
            Update3DPreview(worker.profession);
            if (_previewRt != null)
            {
                var previewHolder = new GameObject("PortraitFrame", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
                previewHolder.transform.SetParent(parent, false);
                var raw = previewHolder.GetComponent<RawImage>();
                raw.texture = _previewRt;
                var le = previewHolder.GetComponent<LayoutElement>();
                le.minHeight = 148f;
                le.preferredHeight = 148f;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"<b>{worker.displayName}</b>  •  {WorkerProfessionCatalog.GetDisplayName(worker.profession)}  (ID: {worker.workerId})");
            sb.AppendLine($"Level {worker.level} (XP: {worker.xp})   |   Experience: {worker.experienceYears} yrs   |   Status: {worker.employmentStatus}");
            sb.AppendLine($"Skill: {worker.SkillScore100}%   |   Quality: {worker.QualityScore100}%   |   Speed: x{worker.speedMultiplier:F2}");
            sb.AppendLine($"Stamina: {worker.stamina01 * 100f:F0}%   |   Morale: {worker.morale01 * 100f:F0}%   |   Tool: {WorkerProfessionCatalog.GetToolDisplayName(worker.profession)}");
            sb.AppendLine($"Daily Wage: <color=#FFD166>${worker.dailyWage:N0}/day</color>   |   Hire Fee: ${worker.hireFee:N0}");
            sb.AppendLine($"Tasks Done: {worker.completedTasksCount}   |   Projects: {worker.completedProjectsCount}");
            if (!string.IsNullOrEmpty(worker.bioSummary)) sb.AppendLine($"<i>{worker.bioSummary}</i>");

            AddText("ProfileStats", parent, sb.ToString(), 13, Color.white, 130f);

            // Optional side-by-side comparison block
            if (!string.IsNullOrEmpty(_compareWorkerId) && _compareWorkerId != worker.workerId)
            {
                var cmp = _workers.GetWorkerById(_compareWorkerId);
                if (cmp != null)
                {
                    int skillDelta = worker.SkillScore100 - cmp.SkillScore100;
                    double wageDelta = worker.dailyWage - cmp.dailyWage;
                    AddText("CmpBox", parent,
                        $"<b>Compare vs {cmp.displayName}:</b> Skill {(skillDelta >= 0 ? "+" : "")}{skillDelta}% | " +
                        $"Quality {(worker.QualityScore100 - cmp.QualityScore100 >= 0 ? "+" : "")}{worker.QualityScore100 - cmp.QualityScore100}% | " +
                        $"Wage {(wageDelta >= 0 ? "+$" : "-$")}{Math.Abs(wageDelta):N0}/d",
                        13, new Color(0.75f, 0.92f, 1f), 32f);
                }
            }

            AddBtn("SetCmpBtn", parent,
                _compareWorkerId == worker.workerId ? "Pinned for Comparison" : "Pin Worker for Side-by-Side Compare",
                new Color(0.24f, 0.30f, 0.44f), () =>
                {
                    _compareWorkerId = worker.workerId;
                    _rebuildRequested?.Invoke();
                }, 13, 34f);

            // Plot Assignment Selector (owned plots)
            AddBtn("CyclePlotBtn", parent,
                $"Target Owned Plot: {(string.IsNullOrEmpty(_targetAssignPlotId) ? "Unassigned" : _targetAssignPlotId)} (Tap to Cycle)",
                new Color(0.20f, 0.36f, 0.54f), () =>
                {
                    CycleOwnedTargetPlot();
                    _rebuildRequested?.Invoke();
                }, 13, 34f);

            if (isMarketplaceHireMode)
            {
                AddBtn("ContractTypeBtn", parent,
                    $"Contract Type: {_hireContractType} (Tap to Switch Daily / Weekly / Project)",
                    new Color(0.28f, 0.34f, 0.48f), () =>
                    {
                        _hireContractType = (WorkerContractType)(((int)_hireContractType + 1) % 3);
                        _rebuildRequested?.Invoke();
                    }, 13, 34f);

                AddBtn("HireSelectedBtn", parent,
                    $"HIRE {worker.displayName.ToUpperInvariant()} (${worker.hireFee:N0} Onboarding)",
                    new Color(0.16f, 0.58f, 0.30f), () =>
                    {
                        int days = _hireContractType switch
                        {
                            WorkerContractType.Weekly => 7,
                            WorkerContractType.ProjectBased => 14,
                            _ => 1
                        };
                        string assign = _hireContractType == WorkerContractType.ProjectBased && string.IsNullOrEmpty(_targetAssignPlotId)
                            ? "PLOT-RES-01"
                            : _targetAssignPlotId;
                        bool ok = _workers.TryHireWorker(worker.workerId, assign, _hireContractType, days, out string err);
                        _setBanner?.Invoke(ok ? $"Hired {worker.displayName} ({_hireContractType})!" : err);
                        if (ok) _subTab = WorkerSubTab.CrewRoster;
                        _rebuildRequested?.Invoke();
                    }, 14, 40f);
            }
            else
            {
                AddBtn("AssignPlotBtn", parent,
                    $"Assign to {(string.IsNullOrEmpty(_targetAssignPlotId) ? "Bench (Idle)" : _targetAssignPlotId)}",
                    new Color(0.18f, 0.48f, 0.66f), () =>
                    {
                        _workers.AssignWorkerToPlot(worker.workerId, _targetAssignPlotId);
                        _setBanner?.Invoke($"Assigned {worker.displayName} -> {_targetAssignPlotId}");
                        _rebuildRequested?.Invoke();
                    }, 13, 34f);

                AddBtn("PaySingleBtn", parent,
                    $"Pay Period Wage (${worker.dailyWage:N0} for Day #{_workers.CurrentDayIndex})",
                    new Color(0.22f, 0.52f, 0.34f), () =>
                    {
                        _workers.TryPayWorkerPeriod(worker.workerId, $"DAY-{_workers.CurrentDayIndex}", out string msg);
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    }, 13, 34f);

                AddBtn("DismissBtn", parent, $"Dismiss {worker.displayName}",
                    new Color(0.68f, 0.22f, 0.22f), () =>
                    {
                        _workers.FireWorker(worker.workerId);
                        _setBanner?.Invoke($"Dismissed {worker.displayName}.");
                        _rebuildRequested?.Invoke();
                    }, 13, 36f);
            }
        }

        private void EnsureDefaultTargetPlot()
        {
            if (!string.IsNullOrEmpty(_targetAssignPlotId)) return;
            if (_land?.SelectedPlot != null && _land.SelectedPlot.IsOwnedBy(_land.LocalPlayerId))
            {
                _targetAssignPlotId = _land.SelectedPlot.PlotId;
                return;
            }
            if (_land != null)
            {
                for (int i = 0; i < _land.Plots.Count; i++)
                {
                    if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId))
                    {
                        _targetAssignPlotId = _land.Plots[i].PlotId;
                        return;
                    }
                }
            }
        }

        private void CycleOwnedTargetPlot()
        {
            if (_land == null) return;
            var owned = new List<string>();
            for (int i = 0; i < _land.Plots.Count; i++)
            {
                if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId)) owned.Add(_land.Plots[i].PlotId);
            }
            if (owned.Count == 0)
            {
                _targetAssignPlotId = string.Empty;
                return;
            }
            int idx = owned.IndexOf(_targetAssignPlotId);
            _targetAssignPlotId = owned[(idx + 1) % owned.Count];
        }

        private void Update3DPreview(WorkerProfession prof)
        {
            string key = WorkerProfessionCatalog.GetCharacterResourcePath(prof);
            if (_previewStage == null)
            {
                _previewStage = new GameObject("WorkerPortraitPreviewStage");
                _previewStage.transform.position = new Vector3(0f, -60f, 0f);
                var camGo = new GameObject("PortraitCamera", typeof(Camera));
                camGo.transform.SetParent(_previewStage.transform, false);
                camGo.transform.localPosition = new Vector3(0.45f, 1.25f, 2.55f);
                camGo.transform.LookAt(_previewStage.transform.position + new Vector3(0f, 1.08f, 0f));

                var lightGo = new GameObject("PortraitKeyLight", typeof(Light));
                lightGo.transform.SetParent(_previewStage.transform, false);
                lightGo.transform.localRotation = Quaternion.Euler(35f, -145f, 0f);
                var l = lightGo.GetComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.15f;

                _previewCam = camGo.GetComponent<Camera>();
                _previewCam.clearFlags = CameraClearFlags.SolidColor;
                _previewCam.backgroundColor = new Color(0.11f, 0.15f, 0.21f, 1f);
                _previewCam.fieldOfView = 35f;

                _previewRt = new RenderTexture(360, 220, 16);
                _previewCam.targetTexture = _previewRt;
            }

            if (_previewLoadedKey == key && _previewCharacter != null) return;
            _previewLoadedKey = key;
            if (_previewCharacter != null) UnityEngine.Object.Destroy(_previewCharacter);

            var prefab = Resources.Load<GameObject>(key) ?? Resources.Load<GameObject>("Characters/PFB_WorkerVisual");
            if (prefab != null)
            {
                _previewCharacter = UnityEngine.Object.Instantiate(prefab, _previewStage.transform);
                _previewCharacter.transform.localPosition = Vector3.zero;
                _previewCharacter.transform.localRotation = Quaternion.Euler(0f, 165f, 0f);
            }
            if (_previewCam != null) _previewCam.Render();
        }

        private static Button AddBtn(string name, Transform parent, string label, Color col, UnityEngine.Events.UnityAction onClick, int fontSize, float height)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, fontSize);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return btn;
        }

        private static Text AddText(string name, Transform parent, string text, int fontSize, Color col, float minHeight)
        {
            var txt = UIBuilderHelper.CreateText(name, parent, text, fontSize, col);
            var le = txt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = minHeight;
            le.preferredHeight = minHeight;
            return txt;
        }

        private void AddSubTabBtn(Transform parent, string label, WorkerSubTab tab)
        {
            Color col = _subTab == tab ? new Color(0.18f, 0.50f, 0.68f) : new Color(0.18f, 0.24f, 0.34f);
            UIBuilderHelper.CreateButton($"WTab_{tab}", parent, label, col, () =>
            {
                _subTab = tab;
                _rebuildRequested?.Invoke();
            }, 14);
        }
    }

    internal static class WorkerUiExtensions
    {
        public static List<WorkerProfile> ToList(this IReadOnlyList<WorkerProfile> src)
        {
            var list = new List<WorkerProfile>(src.Count);
            for (int i = 0; i < src.Count; i++) list.Add(src[i]);
            return list;
        }
    }
}
