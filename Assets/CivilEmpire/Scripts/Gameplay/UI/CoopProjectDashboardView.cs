using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly Phase 11D Cooperative Construction Project dashboard hosted inside MultiplayerSessionPanel:
    /// - Project Overview, Create Co-op Session, Pause/Resume & Inspection
    /// - Team Members, Professions, Roles & Server Permissions + Invite/Join/Leave
    /// - Shared 11-Stage Task Board, Assignments & Progress Work
    /// - Shared Materials & Exclusive Equipment Reservations
    /// - Real-Time Project Activity Feed
    /// - Clear [LIVE BACKEND] vs [SIMULATED SANDBOX] indicator
    /// </summary>
    public sealed class CoopProjectDashboardView
    {
        public enum CoopInnerTab
        {
            OverviewAndTeam = 0,
            TaskBoard = 1,
            MaterialsAndGear = 2,
            ActivityFeed = 3
        }

        private readonly CoopConstructionManager _coop;
        private readonly LandManager _land;
        private readonly MaterialsMarketManager _market;
        private readonly VehicleFleetManager _fleet;
        private readonly OnlineJobsMarketplaceService _onlineJobs;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildParent;

        private CoopInnerTab _innerTab = CoopInnerTab.OverviewAndTeam;
        private string _newProjPlotId = string.Empty;
        private string _newProjName = "Oakwood Co-op Tower";
        private string _invitePlayerId = string.Empty;
        private string _invitePlayerName = "Invited Builder";
        private CoopProjectRole _inviteRole = CoopProjectRole.Worker;
        private string _selectedTaskId = string.Empty;
        private string _assignMemberId = string.Empty;

        public CoopInnerTab ActiveInnerTab => _innerTab;

        public CoopProjectDashboardView(
            CoopConstructionManager coop,
            LandManager land,
            MaterialsMarketManager market,
            VehicleFleetManager fleet,
            OnlineJobsMarketplaceService onlineJobs,
            Action<string> setBanner,
            Action rebuildParent)
        {
            _coop = coop;
            _land = land;
            _market = market;
            _fleet = fleet;
            _onlineJobs = onlineJobs;
            _setBanner = setBanner;
            _rebuildParent = rebuildParent;
        }

        public void OpenInnerTab(CoopInnerTab tab)
        {
            _innerTab = tab;
            _rebuildParent?.Invoke();
        }

        public void BuildCoopUI(Transform body)
        {
            if (_coop == null)
            {
                UIBuilderHelper.CreateText("NoCoopMgr", body, "CoopConstructionManager unavailable.", 16, new Color(1f, 0.55f, 0.55f));
                return;
            }

            EnsureDefaultOwnedPlot();

            // Mode indicator bar
            var modeBar = UIBuilderHelper.CreatePanel("CoopModeStrip", body,
                _coop.IsSimulatedSandbox ? new Color(0.38f, 0.25f, 0.08f, 0.96f) : new Color(0.08f, 0.30f, 0.24f, 0.96f),
                new Vector2(0.005f, 0.90f), new Vector2(0.995f, 0.99f), Vector2.zero, Vector2.zero);
            string modeTxt = _coop.IsSimulatedSandbox
                ? "[SIMULATED SANDBOX] Co-op construction runs locally with simulated team locks & permissions."
                : $"[LIVE BACKEND] Synced as {_coop.LocalPlayerName} — Authoritative Multi-Player Construction Active";
            var txt = UIBuilderHelper.CreateText("CoopModeTxt", modeBar, modeTxt, 12, Color.white);
            var tRt = txt.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.01f, 0f);
            tRt.anchorMax = new Vector2(0.84f, 1f);
            tRt.offsetMin = Vector2.zero;
            tRt.offsetMax = Vector2.zero;

            var syncBtn = UIBuilderHelper.CreateButton("SyncCoopBtn", modeBar, "Refresh Co-op", new Color(0.18f, 0.44f, 0.68f), () =>
            {
                _coop.RefreshProjects((_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12);
            var sRt = syncBtn.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0.85f, 0.1f);
            sRt.anchorMax = new Vector2(0.99f, 0.9f);
            sRt.offsetMin = Vector2.zero;
            sRt.offsetMax = Vector2.zero;

            // Inner 4-tab bar
            var tabs = UIBuilderHelper.CreatePanel("CoopInnerTabs", body, new Color(0.12f, 0.16f, 0.22f, 1f),
                new Vector2(0.005f, 0.80f), new Vector2(0.995f, 0.89f), Vector2.zero, Vector2.zero);
            var hlg = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4;
            hlg.padding = new RectOffset(4, 4, 3, 3);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var proj = _coop.ActiveProject;
            AddInnerBtn(tabs, $"Overview & Team ({proj?.members?.Length ?? 0})", CoopInnerTab.OverviewAndTeam);
            AddInnerBtn(tabs, $"Shared Tasks ({proj?.tasks?.Length ?? 0})", CoopInnerTab.TaskBoard);
            AddInnerBtn(tabs, "Materials & Equipment", CoopInnerTab.MaterialsAndGear);
            AddInnerBtn(tabs, $"Activity Feed ({_coop.ActivityFeed.Count})", CoopInnerTab.ActivityFeed);

            var content = UIBuilderHelper.CreatePanel("CoopInnerBody", body, new Color(0.08f, 0.11f, 0.16f, 0.7f),
                new Vector2(0.005f, 0.01f), new Vector2(0.995f, 0.79f), Vector2.zero, Vector2.zero);

            switch (_innerTab)
            {
                case CoopInnerTab.OverviewAndTeam: BuildOverviewAndTeam(content); break;
                case CoopInnerTab.TaskBoard: BuildTaskBoard(content); break;
                case CoopInnerTab.MaterialsAndGear: BuildMaterialsAndGear(content); break;
                case CoopInnerTab.ActivityFeed: BuildActivityFeed(content); break;
            }
        }

        private void BuildOverviewAndTeam(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("CoopOvLeft", content, new Vector2(0.005f, 0.01f), new Vector2(0.495f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("CoopOvRight", content, new Vector2(0.505f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "COOPERATIVE SESSIONS");
            for (int i = 0; i < _coop.Projects.Count; i++)
            {
                var p = _coop.Projects[i];
                bool sel = _coop.ActiveProject != null && _coop.ActiveProject.projectId == p.projectId;
                string tag = p.isSimulated ? "[SIM]" : "[LIVE]";
                string st = p.isCompleted ? "COMPLETED" : (p.isPaused ? "PAUSED" : $"{p.currentStageName} ({p.stageProgress01 * 100f:F0}%)");
                AddBtn($"CoopProj_{p.projectId}", left,
                    $"{p.projectName} {tag} • {p.plotId}\nRole: {p.myRole} | Stage {p.currentStageIndex + 1}/11: {st}",
                    sel ? new Color(0.18f, 0.46f, 0.68f) : new Color(0.16f, 0.22f, 0.30f),
                    () => { _coop.SelectProject(p.projectId); _rebuildParent?.Invoke(); }, 12, 44f);
            }

            AddHdr(left, "CREATE NEW COOPERATIVE PROJECT");
            AddBtn("PlotCycleCoop", left,
                string.IsNullOrEmpty(_newProjPlotId) ? "Target Plot: None Owned (Buy Plot First)" : $"Target Owned Plot: {_newProjPlotId}",
                new Color(0.20f, 0.36f, 0.56f), () => { CycleOwnedPlot(); _rebuildParent?.Invoke(); }, 12, 32f);
            var nIn = AddInput(left, "Project Name...", _newProjName);
            nIn.onValueChanged.AddListener(v => _newProjName = v);
            AddBtn("CreateCoopBtn", left, "Create Co-op Project Session", new Color(0.16f, 0.58f, 0.32f), () =>
            {
                _coop.CreateProject(_newProjPlotId, _newProjName, 2, (_, __, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 36f);

            var active = _coop.ActiveProject;
            if (active == null)
            {
                AddText("NoCoopSel", right, "Create or join a cooperative project on the left.", 14, Color.gray, 40f);
                return;
            }

            AddHdr(right, $"PROJECT OVERVIEW: {active.projectName}");
            AddText("CoopInfo", right,
                $"ID: {active.projectId} | Plot: {active.plotId} | Owner: {active.ownerName}\n" +
                $"Stage {active.currentStageIndex + 1}/11: {active.currentStageName} ({active.stageProgress01 * 100f:F0}%)\n" +
                $"Your Role: {active.myRole} | SeqTick #{active.seqTick} | Paused: {active.isPaused} | Done: {active.isCompleted}",
                12, new Color(0.88f, 0.94f, 1f), 60f);

            AddBtn("TogglePauseCoop", right, active.isPaused ? "Resume Cooperative Construction" : "Pause Cooperative Construction",
                new Color(0.56f, 0.40f, 0.16f), () =>
                {
                    _coop.TogglePause(_coop.LocalPlayerId, active.projectId, !active.isPaused, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 12, 34f);

            AddBtn("InspectCompleteCoop", right, "Run Authorized Inspection & Complete", new Color(0.18f, 0.50f, 0.68f), () =>
            {
                _coop.RunInspectionAndComplete(_coop.LocalPlayerId, active.projectId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 34f);

            AddHdr(right, "INVITE MEMBER / ACCEPT / LEAVE");
            if (_onlineJobs != null && _onlineJobs.Contracts.Count > 0)
            {
                var c = _onlineJobs.Contracts[0];
                string candId = c.workerId != _coop.LocalPlayerId ? c.workerId : c.employerId;
                string candName = c.workerId != _coop.LocalPlayerId ? c.workerName : c.employerName;
                AddBtn("PrefillContractWorker", right, $"Pick Contracted Player: {candName}", new Color(0.24f, 0.38f, 0.54f), () =>
                {
                    _invitePlayerId = candId;
                    _invitePlayerName = candName;
                    _rebuildParent?.Invoke();
                }, 11, 30f);
            }
            var pidIn = AddInput(right, "Target Player ID...", _invitePlayerId);
            pidIn.onValueChanged.AddListener(v => _invitePlayerId = v);
            AddBtn("CycleInviteRole", right, $"Invite Role: {_inviteRole}", new Color(0.28f, 0.32f, 0.48f), () =>
            {
                int next = ((int)_inviteRole + 1) % 6;
                if (next == 0) next = 1; // Keep non-Owner assignable
                _inviteRole = (CoopProjectRole)next;
                _rebuildParent?.Invoke();
            }, 12, 32f);
            AddBtn("InviteMemberBtn", right, "Send Co-op Project Invitation", new Color(0.16f, 0.54f, 0.32f), () =>
            {
                _coop.InviteMember(active.projectId, _invitePlayerId, _invitePlayerName, _inviteRole, $"{_inviteRole} team",
                    (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 34f);

            AddBtn("JoinInvitedBtn", right, "Join / Reconnect Active Project", new Color(0.20f, 0.46f, 0.68f), () =>
            {
                _coop.JoinProject(_coop.LocalPlayerId, active.projectId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 32f);
            AddBtn("LeaveCoopBtn", right, "Leave Cooperative Project", new Color(0.64f, 0.22f, 0.22f), () =>
            {
                _coop.LeaveProject(_coop.LocalPlayerId, active.projectId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 32f);

            AddHdr(right, "PROJECT TEAM ROSTER & PERMISSIONS");
            if (active.members != null)
            {
                for (int i = 0; i < active.members.Length; i++)
                {
                    var m = active.members[i];
                    string permTags = m.permissions != null
                        ? $"{(m.permissions.canAssignTasks ? "Assign " : "")}{(m.permissions.canApproveWork ? "Approve " : "")}{(m.permissions.canRunInspections ? "Inspect " : "")}{(m.permissions.canRecordWork ? "Work" : "")}"
                        : m.role;
                    AddText($"Mem_{m.playerId}", right,
                        $"{m.username} [{m.role} • {m.status}] ({m.profession})\nResponsibility: {m.responsibility} | Perms: {permTags}",
                        11, m.status == "Reconnecting" ? new Color(1f, 0.78f, 0.32f) : Color.white, 34f);
                }
            }
        }

        private void BuildTaskBoard(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("CoopTaskLeft", content, new Vector2(0.005f, 0.01f), new Vector2(0.515f, 0.99f), 5);
            var right = UIBuilderHelper.CreateScrollColumn("CoopTaskRight", content, new Vector2(0.525f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            var proj = _coop.ActiveProject;
            if (proj == null || proj.tasks == null || proj.tasks.Length == 0)
            {
                AddText("NoCoopTasks", left, "Create or select a cooperative project first.", 14, Color.gray, 36f);
                return;
            }

            AddHdr(left, $"SHARED TASK BOARD — {proj.currentStageName} ({proj.stageProgress01 * 100f:F0}%)");
            if (string.IsNullOrEmpty(_selectedTaskId) || !Array.Exists(proj.tasks, t => t.taskId == _selectedTaskId))
                _selectedTaskId = proj.tasks[Mathf.Clamp(proj.currentStageIndex, 0, proj.tasks.Length - 1)].taskId;

            for (int i = 0; i < proj.tasks.Length; i++)
            {
                var t = proj.tasks[i];
                bool sel = t.taskId == _selectedTaskId;
                Color c = t.status == "Completed"
                    ? new Color(0.14f, 0.42f, 0.24f)
                    : (sel ? new Color(0.18f, 0.46f, 0.68f) : new Color(0.16f, 0.22f, 0.30f));
                string who = string.IsNullOrEmpty(t.assignedPlayerName) ? "Unassigned" : t.assignedPlayerName;
                AddBtn($"Task_{t.taskId}", left,
                    $"{t.stageIndex + 1}. {t.stageName} [{t.status} {t.progress01 * 100f:F0}%]\nReq: {t.requiredProfession} | Assigned: {who}",
                    c, () => { _selectedTaskId = t.taskId; _rebuildParent?.Invoke(); }, 11, 40f);
            }

            var selTask = Array.Find(proj.tasks, t => t.taskId == _selectedTaskId) ?? proj.tasks[0];
            AddHdr(right, $"TASK: {selTask.stageName} ({selTask.title})");
            AddText("TaskMeta", right,
                $"Status: {selTask.status} | Progress: {selTask.progress01 * 100f:F0}% | SeqTick: #{selTask.seqTick}\n" +
                $"Required Profession: {selTask.requiredProfession}\n" +
                $"Assigned Member: {(string.IsNullOrEmpty(selTask.assignedPlayerName) ? "None" : selTask.assignedPlayerName)}\n" +
                $"Started: {(string.IsNullOrEmpty(selTask.startedAtUtc) ? "-" : selTask.startedAtUtc)}",
                12, new Color(0.88f, 0.94f, 1f), 72f);

            if (proj.members != null && proj.members.Length > 0)
            {
                if (string.IsNullOrEmpty(_assignMemberId)) _assignMemberId = proj.members[0].playerId;
                var mem = Array.Find(proj.members, m => m.playerId == _assignMemberId) ?? proj.members[0];
                _assignMemberId = mem.playerId;

                AddBtn("CycleAssigneeBtn", right, $"Assignee Target: {mem.username} ({mem.role})", new Color(0.24f, 0.36f, 0.52f), () =>
                {
                    int idx = Array.FindIndex(proj.members, m => m.playerId == _assignMemberId);
                    _assignMemberId = proj.members[(idx + 1) % proj.members.Length].playerId;
                    _rebuildParent?.Invoke();
                }, 12, 32f);

                AddBtn("AssignTaskBtn", right, $"Assign Task -> {mem.username}", new Color(0.18f, 0.44f, 0.68f), () =>
                {
                    _coop.AssignTask(_coop.LocalPlayerId, proj.projectId, selTask.taskId, _assignMemberId, (_, msg) =>
                    {
                        _setBanner?.Invoke(msg);
                        _rebuildParent?.Invoke();
                    });
                }, 12, 34f);
            }

            if (selTask.status != "Completed")
            {
                AddBtn("WorkStepBtn", right, "Perform Authorized Construction Work (+35%)", new Color(0.16f, 0.56f, 0.32f), () =>
                {
                    _coop.PerformTaskWork(_coop.LocalPlayerId, proj.projectId, selTask.taskId, 0.35f, $"Team progress on {selTask.stageName}",
                        null, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 12, 36f);
                AddBtn("WorkCompleteBtn", right, "Complete Stage Task (+100%)", new Color(0.22f, 0.54f, 0.44f), () =>
                {
                    _coop.PerformTaskWork(_coop.LocalPlayerId, proj.projectId, selTask.taskId, 1.0f, $"Finished {selTask.stageName}",
                        null, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 12, 36f);
            }

            AddHdr(right, "RECENT TASK WORK LOGS");
            if (selTask.workRecords == null || selTask.workRecords.Length == 0)
            {
                AddText("NoTaskLogs", right, "No work logged on this stage yet.", 12, Color.gray, 28f);
            }
            else
            {
                for (int i = 0; i < selTask.workRecords.Length; i++)
                {
                    var w = selTask.workRecords[i];
                    AddText($"WLog_{i}", right, $"{w.playerName}: +{w.delta01 * 100f:F0}% — {w.summary}", 11, Color.white, 24f);
                }
            }
        }

        private void BuildMaterialsAndGear(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("CoopMatLeft", content, new Vector2(0.005f, 0.01f), new Vector2(0.495f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("CoopGearRight", content, new Vector2(0.505f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            var proj = _coop.ActiveProject;
            if (proj == null)
            {
                AddText("NoCoopGear", left, "Select or create a cooperative project first.", 14, Color.gray, 36f);
                return;
            }

            AddHdr(left, "SHARED PROJECT MATERIALS POOL");
            AddBtn("AllocConcreteBtn", left, "Allocate +10 Concrete from Warehouse", new Color(0.18f, 0.48f, 0.66f), () =>
            {
                _coop.AllocateSharedMaterialFromWarehouse(_coop.LocalPlayerId, proj.projectId, MaterialType.Concrete, 10,
                    (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 34f);

            if (proj.sharedMaterials != null)
            {
                for (int i = 0; i < proj.sharedMaterials.Length; i++)
                {
                    var m = proj.sharedMaterials[i];
                    AddBtn($"Mat_{m.material}", left, $"{m.material}: {m.quantity} units (Tap to consume 2)", new Color(0.16f, 0.24f, 0.34f), () =>
                    {
                        _coop.ConsumeSharedMaterial(_coop.LocalPlayerId, proj.projectId, m.material, 2, null,
                            (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 32f);
                }
            }

            AddHdr(right, "EXCLUSIVE EQUIPMENT RESERVATIONS");
            if (proj.equipmentReservations != null && proj.equipmentReservations.Length > 0)
            {
                for (int i = 0; i < proj.equipmentReservations.Length; i++)
                {
                    var eq = proj.equipmentReservations[i];
                    AddBtn($"RelEq_{eq.equipmentId}", right,
                        $"[RESERVED] {eq.equipmentName}\nOperator: {eq.assignedOperatorName} (Tap to Release)",
                        new Color(0.56f, 0.34f, 0.14f), () =>
                        {
                            _coop.ReleaseEquipment(_coop.LocalPlayerId, proj.projectId, eq.equipmentId,
                                (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                        }, 11, 40f);
                }
            }
            else
            {
                AddText("NoEqRes", right, "No equipment exclusively reserved on this project.", 12, Color.gray, 28f);
            }

            AddHdr(right, "AVAILABLE FLEET TO RESERVE");
            if (_fleet != null && _fleet.Catalog.Count > 0)
            {
                for (int i = 0; i < Math.Min(6, _fleet.Catalog.Count); i++)
                {
                    var cat = _fleet.Catalog[i];
                    string eqId = $"FLEET-{cat.type}";
                    AddBtn($"ResEq_{eqId}", right, $"Reserve {cat.name} (Req: {cat.requiredOperator})", new Color(0.16f, 0.48f, 0.32f), () =>
                    {
                        _coop.ReserveEquipment(_coop.LocalPlayerId, proj.projectId, eqId, cat.name, cat.requiredOperator.ToString(),
                            (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 32f);
                }
            }
        }

        private void BuildActivityFeed(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("CoopActCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 5);
            AddHdr(col, "REAL-TIME PROJECT ACTIVITY FEED");
            if (_coop.ActivityFeed.Count == 0)
            {
                AddText("NoAct", col, "No cooperative construction activity recorded yet.", 13, Color.gray, 32f);
                return;
            }
            for (int i = 0; i < _coop.ActivityFeed.Count; i++)
            {
                AddText($"Act_{i}", col, _coop.ActivityFeed[i], 12, new Color(0.92f, 0.94f, 0.68f), 26f);
            }
        }

        private void EnsureDefaultOwnedPlot()
        {
            if (_land == null) return;
            if (!string.IsNullOrEmpty(_newProjPlotId))
            {
                var p = _land.GetPlotById(_newProjPlotId);
                if (p != null && p.IsOwnedBy(_land.LocalPlayerId)) return;
            }
            for (int i = 0; i < _land.Plots.Count; i++)
            {
                if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId))
                {
                    _newProjPlotId = _land.Plots[i].PlotId;
                    return;
                }
            }
            _newProjPlotId = string.Empty;
        }

        private void CycleOwnedPlot()
        {
            if (_land == null) return;
            var owned = new List<string>();
            for (int i = 0; i < _land.Plots.Count; i++)
            {
                if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId)) owned.Add(_land.Plots[i].PlotId);
            }
            if (owned.Count == 0) { _newProjPlotId = string.Empty; return; }
            int idx = owned.IndexOf(_newProjPlotId);
            _newProjPlotId = owned[(idx + 1) % owned.Count];
        }

        private void AddInnerBtn(Transform parent, string label, CoopInnerTab tab)
        {
            UIBuilderHelper.CreateButton($"CInn_{tab}", parent, label,
                _innerTab == tab ? new Color(0.16f, 0.52f, 0.72f) : new Color(0.18f, 0.24f, 0.34f),
                () => OpenInnerTab(tab), 11);
        }

        private static InputField AddInput(Transform parent, string placeholder, string value)
        {
            var f = UIBuilderHelper.CreateInputField($"In_{Guid.NewGuid().ToString("N")[..4]}", parent, placeholder, value, 12);
            var le = f.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 30f;
            le.preferredHeight = 30f;
            return f;
        }

        private static Text AddHdr(Transform p, string title) => AddText("Hdr", p, $"<b>{title}</b>", 13, new Color(0.98f, 0.82f, 0.28f), 26f);

        private static Text AddText(string n, Transform p, string txt, int sz, Color c, float h)
        {
            var t = UIBuilderHelper.CreateText(n, p, txt, sz, c);
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.minHeight = h;
            le.preferredHeight = h;
            return t;
        }

        private static Button AddBtn(string n, Transform p, string lbl, Color col, UnityEngine.Events.UnityAction onClick, int sz, float h)
        {
            var b = UIBuilderHelper.CreateButton(n, p, lbl, col, onClick, sz);
            var le = b.gameObject.AddComponent<LayoutElement>();
            le.minHeight = h;
            le.preferredHeight = h;
            return b;
        }
    }
}
