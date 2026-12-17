using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly 8-Tab Phase 10 Government Services & Compliance Dashboard:
    /// Departments, Zoning Rules, Permit Applications, My Permits,
    /// Inspections, Violation Notices, Certificates, and Application History.
    /// Also hosts interactive Government Officer NPC dialogue.
    /// </summary>
    public sealed class GovernmentServicesPanel
    {
        public enum GovtSubTab
        {
            Departments = 0,
            ZoningRules = 1,
            PermitApplications = 2,
            MyPermits = 3,
            Inspections = 4,
            ViolationNotices = 5,
            Certificates = 6,
            ApplicationHistory = 7
        }

        private readonly PermitInspectionManager _permits;
        private readonly LandManager _land;
        private readonly PlayerEconomyManager _economy;
        private readonly Func<ArchitecturalDesignDocument> _getDesign;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildRequested;

        private GovtSubTab _subTab = GovtSubTab.Departments;
        private string _selectedDeptId = "dept_urban_planning";
        private string _selectedPlotId = string.Empty;
        private ZoneType _zoningPreviewZone = ZoneType.Residential;
        private string _searchQuery = string.Empty;
        private PermitApplicationStatus? _statusFilter;
        private bool _strictCheckpointsToggle = true;

        // NPC Dialogue state
        private string _activeNpcName = string.Empty;
        private GovernmentOfficerRole _activeNpcRole = GovernmentOfficerRole.CityPlanningOfficer;
        private string _activeNpcGreeting = string.Empty;
        private bool _npcDialogueVisible;

        public GovtSubTab ActiveSubTab => _subTab;

        public GovernmentServicesPanel(
            PermitInspectionManager permits,
            LandManager land,
            PlayerEconomyManager economy,
            Func<ArchitecturalDesignDocument> getDesign,
            Action<string> setBanner,
            Action rebuildRequested)
        {
            _permits = permits;
            _land = land;
            _economy = economy;
            _getDesign = getDesign;
            _setBanner = setBanner;
            _rebuildRequested = rebuildRequested;
        }

        public void OpenSubTab(GovtSubTab tab)
        {
            _subTab = tab;
            _rebuildRequested?.Invoke();
        }

        public void OpenForOfficerNpc(GovernmentOfficerNpc npc)
        {
            if (npc == null) return;
            _selectedDeptId = string.IsNullOrEmpty(npc.DepartmentId) ? "dept_urban_planning" : npc.DepartmentId;
            _activeNpcName = npc.OfficerName;
            _activeNpcRole = npc.Role;
            _activeNpcGreeting = npc.GreetingMessage;
            _npcDialogueVisible = true;
            _subTab = npc.Role switch
            {
                GovernmentOfficerRole.CityPlanningOfficer => GovtSubTab.PermitApplications,
                GovernmentOfficerRole.ZoningOfficer => GovtSubTab.ZoningRules,
                GovernmentOfficerRole.BuildingInspector or GovernmentOfficerRole.FireSafetyInspector => GovtSubTab.Inspections,
                GovernmentOfficerRole.MunicipalOfficer => GovtSubTab.Certificates,
                _ => GovtSubTab.Departments
            };
            _rebuildRequested?.Invoke();
        }

        public void BuildDashboard(Transform contentRoot, Text headerText)
        {
            if (headerText != null)
                headerText.text = "CITY GOVERNMENT — ZONING, BUILDING PERMITS, INSPECTIONS & CERTIFICATES";

            if (_permits == null)
            {
                UIBuilderHelper.CreateText("NoPermits", contentRoot, "PermitInspectionManager unavailable.", 18, Color.white);
                return;
            }

            EnsureSelectedPlot();

            // 1. 8-Tab Navigation Strip
            var strip = UIBuilderHelper.CreatePanel("GovtSubTabs", contentRoot, new Color(0.11f, 0.15f, 0.22f, 1f),
                new Vector2(0.01f, 0.885f), new Vector2(0.99f, 0.985f), Vector2.zero, Vector2.zero);
            var hlg = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4;
            hlg.padding = new RectOffset(4, 4, 4, 4);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddTabBtn(strip, "Departments (7)", GovtSubTab.Departments);
            AddTabBtn(strip, "Zoning Rules", GovtSubTab.ZoningRules);
            AddTabBtn(strip, "Apply Permit", GovtSubTab.PermitApplications);
            AddTabBtn(strip, $"My Permits ({_permits.Applications.Count})", GovtSubTab.MyPermits);
            AddTabBtn(strip, $"Inspections ({_permits.InspectionReports.Count})", GovtSubTab.Inspections);
            AddTabBtn(strip, $"Violations ({_permits.Violations.Count})", GovtSubTab.ViolationNotices);
            AddTabBtn(strip, $"Certificates ({_permits.OccupancyCertificates.Count})", GovtSubTab.Certificates);
            AddTabBtn(strip, "History", GovtSubTab.ApplicationHistory);

            float topY = _npcDialogueVisible ? 0.72f : 0.87f;
            if (_npcDialogueVisible)
            {
                BuildNpcDialogueBanner(contentRoot);
            }

            switch (_subTab)
            {
                case GovtSubTab.Departments: BuildDepartmentsTab(contentRoot, topY); break;
                case GovtSubTab.ZoningRules: BuildZoningRulesTab(contentRoot, topY); break;
                case GovtSubTab.PermitApplications: BuildPermitApplyTab(contentRoot, topY); break;
                case GovtSubTab.MyPermits: BuildMyPermitsTab(contentRoot, topY); break;
                case GovtSubTab.Inspections: BuildInspectionsTab(contentRoot, topY); break;
                case GovtSubTab.ViolationNotices: BuildViolationsTab(contentRoot, topY); break;
                case GovtSubTab.Certificates: BuildCertificatesTab(contentRoot, topY); break;
                case GovtSubTab.ApplicationHistory: BuildHistoryTab(contentRoot, topY); break;
            }
        }

        private void BuildNpcDialogueBanner(Transform root)
        {
            var box = UIBuilderHelper.CreatePanel("GovtNpcDialogue", root, new Color(0.14f, 0.24f, 0.36f, 0.98f),
                new Vector2(0.01f, 0.735f), new Vector2(0.99f, 0.875f), Vector2.zero, Vector2.zero);

            var txt = UIBuilderHelper.CreateText("GovtTalkTxt", box,
                $"<b>{_activeNpcName} [{_activeNpcRole}]:</b> \"{_activeNpcGreeting}\"\n" +
                "<i>Fictional Civil Empire municipal services simulation.</i>",
                13, Color.white);
            var tRt = txt.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.015f, 0.08f);
            tRt.anchorMax = new Vector2(0.82f, 0.92f);
            tRt.offsetMin = Vector2.zero;
            tRt.offsetMax = Vector2.zero;

            var closeBtn = UIBuilderHelper.CreateButton("CloseGovtNpc", box, "Close Officer", new Color(0.56f, 0.20f, 0.20f), () =>
            {
                _npcDialogueVisible = false;
                _rebuildRequested?.Invoke();
            }, 13);
            var bRt = closeBtn.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.84f, 0.18f);
            bRt.anchorMax = new Vector2(0.985f, 0.82f);
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;
        }

        private void BuildDepartmentsTab(Transform root, float topY)
        {
            var left = UIBuilderHelper.CreateScrollColumn("DeptList", root, new Vector2(0.01f, 0.02f), new Vector2(0.52f, topY), 6);
            var right = UIBuilderHelper.CreateScrollColumn("DeptDetail", root, new Vector2(0.535f, 0.02f), new Vector2(0.99f, topY), 6);

            for (int i = 0; i < _permits.Departments.Count; i++)
            {
                var d = _permits.Departments[i];
                bool sel = d.departmentId == _selectedDeptId;
                AddBtn($"Dept_{d.departmentId}", left,
                    $"[{d.badgeCode}] {d.departmentName}\nOfficer: {d.officerName} | Fee ${d.baseApplicationFee:N0} | {d.processingTimeLabel}",
                    sel ? new Color(0.20f, 0.48f, 0.68f) : new Color(0.15f, 0.21f, 0.29f), () =>
                    {
                        _selectedDeptId = d.departmentId;
                        _rebuildRequested?.Invoke();
                    }, 12, 48f);
            }

            var active = _permits.GetDepartment(_selectedDeptId);
            if (active == null) return;

            AddText("DeptBio", right,
                $"<b>[{active.badgeCode}] {active.departmentName}</b>\n" +
                $"Office: {active.officeLocation}\n" +
                $"Services: {active.servicesSummary}\n" +
                $"Standard Processing: {active.processingTimeLabel}  |  Base Review Fee: ${active.baseApplicationFee:N0}\n" +
                $"Officer in Charge: {active.officerName} ({active.officerRole})\n" +
                $"<i>{ArchZoningRegulations.FictionalCityCodeNotice}</i>",
                13, Color.white, 134f);

            AddBtn("TalkGovtBtn", right, $"Consult {active.officerName} ({active.officerRole})",
                new Color(0.18f, 0.46f, 0.64f), () =>
                {
                    _activeNpcName = active.officerName;
                    _activeNpcRole = active.officerRole;
                    _activeNpcGreeting = $"{active.departmentName} ready! {active.servicesSummary}.";
                    _npcDialogueVisible = true;
                    _rebuildRequested?.Invoke();
                }, 13, 38f);

            AddBtn("OpenPermitWizardBtn", right, "Go to Permit Application Wizard ->",
                new Color(0.16f, 0.58f, 0.30f), () =>
                {
                    _subTab = GovtSubTab.PermitApplications;
                    _rebuildRequested?.Invoke();
                }, 14, 40f);
        }

        private void BuildZoningRulesTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("ZoningCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            AddBtn("CycleZoneBtn", col, $"Inspect Zoning Code: {_zoningPreviewZone} (Tap to Switch All 5 Zones)",
                new Color(0.20f, 0.38f, 0.58f), () =>
                {
                    _zoningPreviewZone = (ZoneType)(((int)_zoningPreviewZone + 1) % 5);
                    _rebuildRequested?.Invoke();
                }, 13, 38f);

            var plot = _land?.GetPlotById(_selectedPlotId);
            string district = plot != null && plot.Zone == _zoningPreviewZone ? plot.DistrictName : $"{_zoningPreviewZone} District";
            int maxFloors = _zoningPreviewZone switch
            {
                ZoneType.Commercial => 8,
                ZoneType.MixedUse => 6,
                ZoneType.Residential => 4,
                ZoneType.Industrial => 3,
                ZoneType.Agricultural => 2,
                _ => 4
            };
            var regs = ArchZoningRegulations.ForDistrictAndZone(district, _zoningPreviewZone, maxFloors);

            AddText("RegsBox", col,
                $"<b>{regs.districtName} — {regs.zone} Fictional Zoning Code</b>\n" +
                $"• Max Floors: {regs.maxFloors}   |   Max Building Height: {regs.maxHeightMeters:F1} m\n" +
                $"• Max FSI / FAR: {regs.maxFloorAreaRatio:F2}   |   Max Ground Coverage: {regs.maxCoveragePercent:F0}%\n" +
                $"• Setbacks -> Front: {regs.frontSetbackMeters:F1}m | Rear: {regs.rearSetbackMeters:F1}m | Side: {regs.sideSetbackMeters:F1}m\n" +
                $"• Min Road Width: {regs.minRoadWidthMeters:F1}m   |   Fire Tender Access: {regs.fireAccessWidthMeters:F1}m\n" +
                $"• Parking Requirement: {regs.parkingRequiredBays} bay(s)   |   Min Open Green Cover: {regs.minOpenGreenPercent:F0}%\n" +
                $"• Environmental Clearance: {(regs.requireEnvironmentalClearance ? "MANDATORY" : "Standard")} — {regs.environmentalNotes}\n" +
                $"<i>{ArchZoningRegulations.FictionalCityCodeNotice}</i>",
                13, Color.white, 178f);
        }

        private void BuildPermitApplyTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("ApplyCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);

            AddBtn("SelectPlotBtn", col, $"Target Plot: {_selectedPlotId} (Tap to Cycle Plots)",
                new Color(0.20f, 0.36f, 0.54f), () =>
                {
                    CyclePlotSelection();
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            var plot = _land?.GetPlotById(_selectedPlotId);
            var design = ResolveActiveDesignForPlot(plot);
            var depts = new List<string> { "dept_urban_planning", "dept_building_permission", "dept_land_zoning", "dept_fire_safety" };
            if (plot != null && (plot.Zone == ZoneType.Industrial || plot.Zone == ZoneType.Agricultural))
                depts.Add("dept_environmental");

            string localId = _land != null ? _land.LocalPlayerId : "local-player";
            var valReport = ArchitecturalValidationService.Validate(design, plot, localId);
            double appFee = _permits.CalculateApplicationFee(plot, design, depts);

            AddText("DesignAttachBox", col,
                $"<b>Blueprint & Validation Preview:</b>\n" +
                $"Plot: {(plot != null ? $"{plot.DisplayName} ({plot.Zone}, Owned={plot.IsOwnedBy(localId)})" : "None")}\n" +
                $"Design: {(design != null ? $"{design.buildingName} ({design.FloorCount}F, {design.TotalBuiltUpAreaSqm:F0} m²)" : "Starter Layout")}\n" +
                $"Departments ({depts.Count}): Urban Planning, Building Permission, Zoning, Fire{(depts.Contains("dept_environmental") ? ", Environmental" : "")}\n" +
                $"Application Fee: <color=#FFD166>${appFee:N0}</color>\n" +
                $"Code Check: {(valReport.IsValid ? "<color=#80ED99>" : "<color=#FF8A80>")}{valReport.BuildSummaryText()}</color>",
                13, Color.white, 128f);

            AddBtn("ToggleStrictBtn", col,
                $"7-Checkpoint Inspection Enforcement: {(_strictCheckpointsToggle ? "STRICT (All 7 Checkpoints)" : "Standard (Structural + Final)")}",
                new Color(0.28f, 0.34f, 0.48f), () =>
                {
                    _strictCheckpointsToggle = !_strictCheckpointsToggle;
                    _rebuildRequested?.Invoke();
                }, 13, 34f);

            AddBtn("SubmitPermitAppBtn", col, $"SUBMIT PERMIT APPLICATION (${appFee:N0})",
                new Color(0.16f, 0.58f, 0.30f), () =>
                {
                    string key = $"UI-PRM-{_selectedPlotId}-{DateTime.UtcNow.Ticks}";
                    bool ok = _permits.TrySubmitAndReviewPermitApplication(plot, design, depts, key, _strictCheckpointsToggle, out _, out string msg);
                    _setBanner?.Invoke(msg);
                    if (ok) _subTab = GovtSubTab.MyPermits;
                    _rebuildRequested?.Invoke();
                }, 14, 42f);
        }

        private void BuildMyPermitsTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("MyPermitsCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            if (_permits.Applications.Count == 0)
            {
                AddText("NoPermits", col, "No permit applications submitted yet. Open Apply Permit to file an application.", 14, Color.gray, 36f);
                return;
            }
            for (int i = _permits.Applications.Count - 1; i >= 0; i--)
            {
                var a = _permits.Applications[i];
                AddText($"App_{a.applicationId}", col,
                    $"<b>{a.applicationId}</b> ({a.plotId} • {a.projectName}) — Status: <b>{a.status}</b> | Fee ${a.applicationFee:N0}\n" +
                    $"Permit: {(string.IsNullOrEmpty(a.permitNumber) ? "Pending" : a.permitNumber)} | Officer: {a.reviewingOfficerName} — {a.reviewDecisionNotes}",
                    13, a.status == PermitApplicationStatus.Approved ? new Color(0.70f, 0.96f, 0.78f) : Color.white, 46f);
            }
        }

        private void BuildInspectionsTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("InspCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            var plot = _land?.GetPlotById(_selectedPlotId);
            if (plot == null) return;

            var rec = _permits.GetRecord(plot.PlotId);
            AddText("InspHdr", col,
                $"<b>Construction Checkpoints — {plot.PlotId} ({plot.DisplayName})</b> | Status: {rec.inspectionStatus} | Permit: {(string.IsNullOrEmpty(rec.permitNumber) ? "None" : rec.permitNumber)}",
                13, new Color(0.95f, 0.84f, 0.35f), 32f);

            foreach (ConstructionCheckpointType cp in Enum.GetValues(typeof(ConstructionCheckpointType)))
            {
                bool passed = _permits.IsCheckpointPassed(plot.PlotId, cp);
                AddBtn($"RunCP_{cp}", col,
                    $"{(int)cp + 1}. {cp} — {(passed ? "PASSED" : "PENDING (Tap to Request Officer Inspection)")}",
                    passed ? new Color(0.18f, 0.50f, 0.30f) : new Color(0.20f, 0.36f, 0.56f), () =>
                    {
                        _permits.TryRunCheckpointInspection(plot, cp, false, out _, out string msg);
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    }, 13, 36f);
            }
        }

        private void BuildViolationsTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("ViolCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            if (_permits.Violations.Count == 0)
            {
                AddText("CleanRecord", col, "Zero municipal violations on record. All active sites compliant!", 15, new Color(0.70f, 0.96f, 0.78f), 40f);
                return;
            }
            for (int i = _permits.Violations.Count - 1; i >= 0; i--)
            {
                var v = _permits.Violations[i];
                AddText($"Vio_{v.noticeId}", col,
                    $"<b>{v.noticeId}</b> [{v.category}] on {v.plotId}: {v.title} — Penalty: <color=#FF8A80>${v.penaltyAmount:N0}</color> | Resolved: {v.isResolved}\n" +
                    $"Reason: {v.violationReason} | Fix: {v.correctionRequired}",
                    12, v.isResolved ? Color.gray : Color.white, 48f);

                if (!v.isPenaltyPaid)
                {
                    AddBtn($"PayPen_{v.noticeId}", col, $"Pay Penalty (${v.penaltyAmount:N0})",
                        new Color(0.72f, 0.34f, 0.16f), () =>
                        {
                            _permits.TryPayViolationPenalty(v.noticeId, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 32f);
                }
                else if (!v.isResolved)
                {
                    AddBtn($"Reinsp_{v.noticeId}", col, $"Request Reinspection to Clear {v.noticeId}",
                        new Color(0.18f, 0.48f, 0.66f), () =>
                        {
                            var plot = _land?.GetPlotById(v.plotId);
                            _permits.TryRequestReinspectionAndResolve(v.noticeId, plot, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 32f);
                }
            }
        }

        private void BuildCertificatesTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("CertCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            AddText("CertDisclaimer", col, $"<i>{OccupancyCertificateRecord.FictionalCertificateNotice}</i>", 12, Color.gray, 26f);

            if (_permits.OccupancyCertificates.Count == 0)
            {
                AddText("NoCerts", col, "No Occupancy Certificates issued yet. Complete construction and pass Final Completion Inspection.", 14, Color.white, 36f);
                return;
            }
            for (int i = _permits.OccupancyCertificates.Count - 1; i >= 0; i--)
            {
                var c = _permits.OccupancyCertificates[i];
                AddText($"OCC_{c.certificateId}", col,
                    $"<b>[OCCUPANCY CERTIFICATE: {c.certificateId}]</b>  ({c.status})\n" +
                    $"Holder: {c.playerName}  |  Plot: {c.plotId}  |  Project: {c.projectOrBuildingId}\n" +
                    $"Type: {c.buildingType} ({c.floors} Floors, {c.builtUpAreaSqm:F0} m²)  |  Issued: {c.issueDateUtc}\n" +
                    $"Inspection: {c.inspectionResultSummary}  |  Verification Code: <color=#80ED99>{c.verificationCode}</color>",
                    13, new Color(0.92f, 0.96f, 1f), 92f);
            }
        }

        private void BuildHistoryTab(Transform root, float topY)
        {
            var bar = UIBuilderHelper.CreatePanel("HistFilterBar", root, new Color(0.10f, 0.14f, 0.20f),
                new Vector2(0.01f, topY - 0.09f), new Vector2(0.99f, topY), Vector2.zero, Vector2.zero);
            var hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6;
            hlg.padding = new RectOffset(4, 4, 4, 4);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var search = UIBuilderHelper.CreateInputField("HistSearch", bar, "Search plot or permit...", _searchQuery, 12);
            search.onEndEdit.AddListener(v =>
            {
                _searchQuery = v ?? string.Empty;
                _rebuildRequested?.Invoke();
            });

            UIBuilderHelper.CreateButton("StatFltBtn", bar,
                _statusFilter.HasValue ? $"Status: {_statusFilter.Value}" : "Status: All",
                new Color(0.18f, 0.36f, 0.54f), () =>
                {
                    _statusFilter = _statusFilter.HasValue
                        ? (((int)_statusFilter.Value + 1 >= 7) ? null : (PermitApplicationStatus?)((int)_statusFilter.Value + 1))
                        : PermitApplicationStatus.Approved;
                    _rebuildRequested?.Invoke();
                }, 12);

            var col = UIBuilderHelper.CreateScrollColumn("HistCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY - 0.10f), 5);
            for (int i = _permits.Applications.Count - 1; i >= 0; i--)
            {
                var a = _permits.Applications[i];
                if (_statusFilter.HasValue && a.status != _statusFilter.Value) continue;
                if (!string.IsNullOrWhiteSpace(_searchQuery) &&
                    !a.plotId.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) &&
                    !a.projectName.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                AddText($"HApp_{a.applicationId}", col,
                    $"[APP] {a.applicationId} ({a.plotId}) -> {a.status} ({a.reviewingOfficerName}) | Fee ${a.applicationFee:N0}",
                    12, Color.white, 24f);
            }
            for (int i = _permits.InspectionReports.Count - 1; i >= 0; i--)
            {
                var r = _permits.InspectionReports[i];
                if (!string.IsNullOrWhiteSpace(_searchQuery) &&
                    !r.plotId.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase)) continue;
                AddText($"HRep_{r.reportId}", col,
                    $"[INSP] {r.plotId} • {r.checkpoint} -> {r.outcome} ({r.officerName})",
                    12, new Color(0.75f, 0.90f, 1f), 24f);
            }
        }

        private ArchitecturalDesignDocument ResolveActiveDesignForPlot(LandPlot plot)
        {
            var cur = _getDesign?.Invoke();
            if (cur != null && (plot == null || cur.ownedPlotId == plot.PlotId)) return cur;

            var doc = new ArchitecturalDesignDocument();
            ZoneType z = plot != null ? plot.Zone : ZoneType.Residential;
            float w = plot != null ? plot.WidthMeters : 22f;
            float l = plot != null ? plot.LengthMeters : 22f;
            doc.GenerateTemplate(plot != null ? plot.PlotId : "PLOT-RES-01", z, w, l, 2);
            doc.buildingName = $"{(plot != null ? plot.DisplayName : "Civic")} Design";
            return doc;
        }

        private void EnsureSelectedPlot()
        {
            if (!string.IsNullOrEmpty(_selectedPlotId)) return;
            if (_land?.SelectedPlot != null) { _selectedPlotId = _land.SelectedPlot.PlotId; return; }
            if (_land != null && _land.Plots.Count > 0) _selectedPlotId = _land.Plots[0].PlotId;
        }

        private void CyclePlotSelection()
        {
            if (_land == null || _land.Plots.Count == 0) return;
            int idx = -1;
            for (int i = 0; i < _land.Plots.Count; i++)
                if (_land.Plots[i].PlotId == _selectedPlotId) { idx = i; break; }
            var next = _land.Plots[(idx + 1) % _land.Plots.Count];
            _selectedPlotId = next.PlotId;
            _land.SelectPlot(next);
        }

        private void AddTabBtn(Transform parent, string label, GovtSubTab tab)
        {
            Color col = _subTab == tab ? new Color(0.18f, 0.50f, 0.68f) : new Color(0.16f, 0.22f, 0.30f);
            UIBuilderHelper.CreateButton($"GTab_{tab}", parent, label, col, () =>
            {
                _subTab = tab;
                _rebuildRequested?.Invoke();
            }, 11);
        }

        private static Button AddBtn(string name, Transform parent, string label, Color col, UnityEngine.Events.UnityAction onClick, int fontSize, float height)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, fontSize);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return btn;
        }

        private static Text AddText(string name, Transform parent, string text, int fontSize, Color col, float height)
        {
            var txt = UIBuilderHelper.CreateText(name, parent, text, fontSize, col);
            var le = txt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return txt;
        }
    }
}
