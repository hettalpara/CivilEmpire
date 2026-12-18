using System;
using System.Collections.Generic;
using System.Globalization;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Construction
{
    /// <summary>
    /// Phase 11D Cooperative Multiplayer Construction Coordinator.
    /// Reuses ConstructionSite, ProgressiveConstructionVisualizer, MaterialsMarketManager,
    /// VehicleFleetManager, OnlineJobsMarketplaceService, and MultiplayerManager/Socket.IO.
    /// Enforces server-authoritative roles, locks, idempotency keys, and sequence ticks in Live mode
    /// while supporting an isolated LocalSimulation sandbox and leaving single-player construction untouched.
    /// </summary>
    public sealed class CoopConstructionManager : MonoBehaviour
    {
        [SerializeField] private MultiplayerManager multiplayer;
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private OnlineAuthService authService;
        [SerializeField] private LandManager landManager;
        [SerializeField] private MaterialsMarketManager marketManager;
        [SerializeField] private VehicleFleetManager fleetManager;
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private OnlineJobsMarketplaceService onlineJobs;

        private readonly List<CoopProjectStateDto> _projects = new();
        private readonly Dictionary<string, int> _lastAppliedSeqByProject = new();
        private readonly HashSet<string> _simLocks = new();
        private readonly HashSet<string> _simIdem = new();
        private readonly List<string> _activityFeed = new();
        private IMultiplayerProvider _boundProvider;

        private static readonly (string stageName, string title, string prof)[] CoopStages =
        {
            ("Site preparation", "Site clearing & safety perimeter setup", "SiteSupervisor"),
            ("Excavation", "Foundation trench excavation", "ExcavatorOperator"),
            ("Foundation", "PCC bed & footing concrete pour", "Mason"),
            ("Reinforcement", "Steel rebar cage tying & placement", "SteelFixer"),
            ("Columns and beams", "RCC structural columns & beams", "CivilEngineer"),
            ("Brickwork", "External & partition masonry walls", "Mason"),
            ("Roofing", "Roof slab formwork & waterproofing", "Carpenter"),
            ("Electrical work", "Conduits, earthing & distribution panel", "Electrician"),
            ("Plumbing", "Supply risers, drainage & wet fixtures", "Plumber"),
            ("Plastering", "Interior & exterior wall plastering", "Mason"),
            ("Finishing", "Floor tiling, paint & final fixtures", "Painter")
        };

        public bool IsLiveBackendMode =>
            multiplayer != null && !multiplayer.IsSimulatedSession && apiClient != null && apiClient.HasAuthToken;

        public bool IsSimulatedSandbox => !IsLiveBackendMode;

        public IReadOnlyList<CoopProjectStateDto> Projects => _projects;
        public string ActiveProjectId { get; private set; } = string.Empty;
        public IReadOnlyList<string> ActivityFeed => _activityFeed;
        public string LastStatusMessage { get; private set; } = string.Empty;

        public CoopProjectStateDto ActiveProject =>
            _projects.Find(p => p.projectId == ActiveProjectId) ?? (_projects.Count > 0 ? _projects[0] : null);

        public string LocalPlayerId
        {
            get
            {
                if (IsLiveBackendMode && apiClient != null && !string.IsNullOrEmpty(apiClient.PlayerId))
                    return apiClient.PlayerId;
                if (authService != null && !string.IsNullOrEmpty(authService.CurrentProfile.playerId))
                    return authService.CurrentProfile.playerId;
                if (apiClient != null && !string.IsNullOrEmpty(apiClient.PlayerId))
                    return apiClient.PlayerId;
                return "local-player";
            }
        }

        public string LocalPlayerName
        {
            get
            {
                if (authService != null && !string.IsNullOrWhiteSpace(authService.CurrentProfile.displayName))
                    return authService.CurrentProfile.displayName;
                return economy != null ? economy.CompanyName : "CivilBuilder";
            }
        }

        private void Awake()
        {
            ResolveDependencies();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            BindProviderEvents();
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            UnbindProviderEvents();
        }

        public void ConfigureForTests(
            MultiplayerManager mp,
            BackendApiClient api,
            OnlineAuthService auth,
            LandManager land,
            MaterialsMarketManager market,
            VehicleFleetManager fleet,
            PlayerEconomyManager econ)
        {
            multiplayer = mp;
            apiClient = api;
            authService = auth;
            landManager = land;
            marketManager = market;
            fleetManager = fleet;
            economy = econ;
            _projects.Clear();
            _lastAppliedSeqByProject.Clear();
            _simLocks.Clear();
            _simIdem.Clear();
            _activityFeed.Clear();
            ActiveProjectId = string.Empty;
            BindProviderEvents();
        }

        private void ResolveDependencies()
        {
            if (multiplayer == null) multiplayer = FindAnyObjectByType<MultiplayerManager>();
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (authService == null) authService = FindAnyObjectByType<OnlineAuthService>();
            if (landManager == null) landManager = FindAnyObjectByType<LandManager>();
            if (marketManager == null) marketManager = FindAnyObjectByType<MaterialsMarketManager>();
            if (fleetManager == null) fleetManager = FindAnyObjectByType<VehicleFleetManager>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (onlineJobs == null) onlineJobs = FindAnyObjectByType<OnlineJobsMarketplaceService>();
        }

        public void SelectProject(string projectId)
        {
            if (!string.IsNullOrEmpty(projectId))
            {
                ActiveProjectId = projectId;
                if (IsLiveBackendMode)
                    multiplayer?.ActiveProvider?.SendSocketCustomEvent("subscribe_coop_project", $"{{\"projectId\":\"{projectId}\"}}");
                EventBus.Publish(new CoopProjectUpdatedEvent(projectId, "Selected project"));
            }
        }

        public void RefreshProjects(Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            BindProviderEvents();
            if (!IsLiveBackendMode)
            {
                onDone?.Invoke(true, $"Local simulation projects ready ({_projects.Count}).");
                return;
            }

            // Drop any stale simulated projects on entering Live backend mode
            _projects.RemoveAll(p => p.isSimulated);
            apiClient.GetJson("/coop/projects", (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var wrapped = JsonUtility.FromJson<CoopProjectListWrapper>("{\"items\":" + json + "}");
                    _projects.Clear();
                    if (wrapped?.items != null)
                    {
                        for (int i = 0; i < wrapped.items.Length; i++) ApplySnapshot(wrapped.items[i]);
                    }
                    onDone?.Invoke(true, $"Synced {_projects.Count} cooperative project(s).");
                    return;
                }
                onDone?.Invoke(false, "Failed to sync cooperative projects.");
            });
        }

        public void CreateProject(string plotId, string projectName, int floors = 2, Action<bool, CoopProjectStateDto, string> onDone = null)
        {
            ResolveDependencies();
            BindProviderEvents();
            if (string.IsNullOrWhiteSpace(plotId))
            {
                onDone?.Invoke(false, null, "Select an owned plot first.");
                return;
            }

            if (IsLiveBackendMode)
            {
                var req = new CreateCoopReq
                {
                    plotId = plotId.Trim(),
                    projectName = string.IsNullOrWhiteSpace(projectName) ? $"{plotId} Co-op Build" : projectName.Trim(),
                    buildingType = landManager?.GetPlotById(plotId)?.Zone.ToString() ?? "Residential",
                    floors = Mathf.Clamp(floors, 1, 12)
                };
                apiClient.PostAction("/coop/projects", req, (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var snap = JsonUtility.FromJson<CoopProjectStateDto>(body);
                        ApplySnapshot(snap);
                        SelectProject(snap.projectId);
                        onDone?.Invoke(true, snap, $"Created co-op project {snap.projectName}");
                        return;
                    }
                    onDone?.Invoke(false, null, ExtractError(body, "Failed to create cooperative project."));
                }, enqueueIfOffline: false);
                return;
            }

            var plot = landManager != null ? landManager.GetPlotById(plotId) : null;
            if (plot == null || !plot.IsOwnedBy(landManager.LocalPlayerId))
            {
                onDone?.Invoke(false, null, $"Only the owner of '{plotId}' can create a cooperative project.");
                return;
            }

            var simTasks = new CoopConstructionTaskDto[CoopStages.Length];
            for (int i = 0; i < CoopStages.Length; i++)
            {
                simTasks[i] = new CoopConstructionTaskDto
                {
                    taskId = $"SIM-TASK-{i + 1}",
                    stageIndex = i,
                    stageName = CoopStages[i].stageName,
                    title = CoopStages[i].title,
                    requiredProfession = CoopStages[i].prof,
                    status = "Pending",
                    progress01 = 0f,
                    seqTick = 1
                };
            }

            var simProj = new CoopProjectStateDto
            {
                projectId = $"SIM-COOP-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                plotId = plotId,
                ownerId = LocalPlayerId,
                ownerName = $"{LocalPlayerName} [SIM]",
                projectName = string.IsNullOrWhiteSpace(projectName) ? $"{plot.DisplayName} Co-op [SIM]" : projectName.Trim(),
                buildingType = plot.Zone.ToString(),
                floors = Mathf.Clamp(floors, 1, 12),
                currentStageIndex = 0,
                currentStageName = CoopStages[0].stageName,
                myRole = "Owner",
                myPermissions = CoopPermissionsDto.ForRole(CoopProjectRole.Owner),
                members = new[]
                {
                    new CoopProjectMemberDto
                    {
                        id = $"m_{LocalPlayerId}",
                        playerId = LocalPlayerId,
                        username = $"{LocalPlayerName} [SIM]",
                        profession = "CivilEngineer",
                        role = "Owner",
                        responsibility = "Project Owner & Lead",
                        status = "Active",
                        permissions = CoopPermissionsDto.ForRole(CoopProjectRole.Owner)
                    }
                },
                tasks = simTasks,
                sharedMaterials = new[]
                {
                    new CoopSharedMaterialDto { material = "Concrete", quantity = 30 },
                    new CoopSharedMaterialDto { material = "Cement", quantity = 30 },
                    new CoopSharedMaterialDto { material = "Sand", quantity = 30 },
                    new CoopSharedMaterialDto { material = "Aggregate", quantity = 30 },
                    new CoopSharedMaterialDto { material = "Steel", quantity = 25 },
                    new CoopSharedMaterialDto { material = "Bricks", quantity = 40 },
                    new CoopSharedMaterialDto { material = "Wood", quantity = 25 }
                },
                equipmentReservations = Array.Empty<CoopEquipmentReservationDto>(),
                seqTick = 1,
                isSimulated = true
            };
            for (int i = 0; i < simTasks.Length; i++) simTasks[i].projectId = simProj.projectId;
            ApplySnapshot(simProj);
            ActiveProjectId = simProj.projectId;
            LogActivity(simProj.projectId, $"Created simulated cooperative project '{simProj.projectName}' on {plotId}.");
            onDone?.Invoke(true, simProj, $"Created co-op project '{simProj.projectName}' [SIM].");
        }

        public void InviteMember(string projectId, string targetPlayerId, string targetDisplayName, CoopProjectRole role, string responsibility, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                var req = new InviteReq
                {
                    targetPlayerId = targetPlayerId,
                    role = role.ToString(),
                    responsibility = responsibility ?? string.Empty
                };
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/invite", req, (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                        onDone?.Invoke(true, $"Invited {targetDisplayName} as {role}.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Invite failed."));
                }, enqueueIfOffline: false);
                return;
            }

            if (!CheckSimPermission(LocalPlayerId, projectId, p => p.canManageTeam, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            if (role == CoopProjectRole.Owner)
            {
                onDone?.Invoke(false, "Cannot assign another Owner.");
                return;
            }

            var list = new List<CoopProjectMemberDto>(proj.members);
            if (list.Exists(m => m.playerId == targetPlayerId && m.status == "Active"))
            {
                onDone?.Invoke(false, "Member is already active in project.");
                return;
            }
            list.RemoveAll(m => m.playerId == targetPlayerId);
            list.Add(new CoopProjectMemberDto
            {
                id = $"{projectId}:{targetPlayerId}",
                projectId = projectId,
                playerId = targetPlayerId,
                username = string.IsNullOrWhiteSpace(targetDisplayName) ? targetPlayerId : targetDisplayName,
                profession = "Mason",
                role = role.ToString(),
                responsibility = string.IsNullOrEmpty(responsibility) ? $"{role} on {proj.plotId}" : responsibility,
                status = "Invited",
                permissions = CoopPermissionsDto.ForRole(role)
            });
            proj.members = list.ToArray();
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, $"Invited {targetDisplayName} ({role}) [SIM].");
            onDone?.Invoke(true, $"Invited {targetDisplayName} as {role} [SIM].");
        }

        public void JoinProject(string actorId, string projectId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/join", "{}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var snap = JsonUtility.FromJson<CoopProjectStateDto>(body);
                        ApplySnapshot(snap);
                        SelectProject(snap.projectId);
                        onDone?.Invoke(true, $"Joined project {snap.projectName}.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Unable to join project."));
                }, enqueueIfOffline: false);
                return;
            }

            var proj = _projects.Find(p => p.projectId == projectId);
            if (proj == null) { onDone?.Invoke(false, "Project not found."); return; }
            var member = Array.Find(proj.members, m => m.playerId == actorId && m.status != "Left");
            if (member == null) { onDone?.Invoke(false, "Invitation required before joining project."); return; }
            member.status = "Active";
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, $"{member.username} joined cooperative project [SIM].");
            onDone?.Invoke(true, $"{member.username} joined project [SIM].");
        }

        public void LeaveProject(string actorId, string projectId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/leave", "{}", (ok, body) =>
                {
                    if (ok)
                    {
                        RefreshProjects();
                        onDone?.Invoke(true, "Left cooperative project.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Unable to leave project."));
                }, enqueueIfOffline: false);
                return;
            }

            var proj = _projects.Find(p => p.projectId == projectId);
            if (proj == null) { onDone?.Invoke(false, "Project not found."); return; }
            if (proj.ownerId == actorId) { onDone?.Invoke(false, "Project Owner cannot leave an active project."); return; }
            var member = Array.Find(proj.members, m => m.playerId == actorId);
            if (member == null || member.status == "Left") { onDone?.Invoke(false, "Not an active member."); return; }
            member.status = "Left";
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, $"{member.username} left project [SIM].");
            onDone?.Invoke(true, $"{member.username} left project [SIM].");
        }

        public void AssignTask(string actorId, string projectId, string taskId, string assigneePlayerId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/tasks/{Uri.EscapeDataString(taskId)}/assign",
                    $"{{\"assigneePlayerId\":\"{assigneePlayerId}\"}}", (ok, body) =>
                    {
                        if (ok && !string.IsNullOrEmpty(body))
                        {
                            ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                            onDone?.Invoke(true, "Task assigned.");
                            return;
                        }
                        onDone?.Invoke(false, ExtractError(body, "Task assignment failed."));
                    }, enqueueIfOffline: false);
                return;
            }

            if (!CheckSimPermission(actorId, projectId, p => p.canAssignTasks, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            var assignee = Array.Find(proj.members, m => m.playerId == assigneePlayerId && (m.status == "Active" || m.status == "Reconnecting"));
            if (assignee == null) { onDone?.Invoke(false, "Assignee must be an active member."); return; }
            var task = Array.Find(proj.tasks, t => t.taskId == taskId);
            if (task == null || task.status == "Completed") { onDone?.Invoke(false, "Task unavailable or already completed."); return; }
            task.assignedPlayerId = assignee.playerId;
            task.assignedPlayerName = assignee.username;
            task.seqTick++;
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, $"Assigned '{task.stageName}' to {assignee.username} [SIM].");
            onDone?.Invoke(true, $"Assigned '{task.stageName}' to {assignee.username} [SIM].");
        }

        public void TogglePause(string actorId, string projectId, bool pause, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/pause", $"{{\"paused\":{(pause ? "true" : "false")}}}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                        onDone?.Invoke(true, pause ? "Project paused." : "Project resumed.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Pause/resume failed."));
                }, enqueueIfOffline: false);
                return;
            }

            if (!CheckSimPermission(actorId, projectId, p => p.canPauseResume, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            proj.isPaused = pause;
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, pause ? "Paused construction [SIM]." : "Resumed construction [SIM].");
            onDone?.Invoke(true, pause ? "Project paused [SIM]." : "Project resumed [SIM].");
        }

        public void PerformTaskWork(string actorId, string projectId, string taskId, float deltaProgress01, string summary, string idempotencyKey = null, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                string dStr = Mathf.Clamp(deltaProgress01, 0.05f, 1f).ToString("F2", CultureInfo.InvariantCulture);
                string escSum = (summary ?? string.Empty).Replace("\"", string.Empty);
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/tasks/{Uri.EscapeDataString(taskId)}/work",
                    $"{{\"deltaProgress01\":{dStr},\"summary\":\"{escSum}\"}}", (ok, body) =>
                    {
                        if (ok && !string.IsNullOrEmpty(body))
                        {
                            ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                            onDone?.Invoke(true, "Work progress synced with server.");
                            return;
                        }
                        onDone?.Invoke(false, ExtractError(body, "Work rejected by server."));
                    }, enqueueIfOffline: false);
                return;
            }

            string key = string.IsNullOrEmpty(idempotencyKey) ? $"sim_w_{Guid.NewGuid():N}" : $"sim_w_{idempotencyKey}";
            if (!_simIdem.Add(key))
            {
                onDone?.Invoke(false, "Duplicate work request blocked by idempotency guard.");
                return;
            }
            string lockKey = $"task:{projectId}:{taskId}";
            if (!_simLocks.Add(lockKey))
            {
                onDone?.Invoke(false, "Task locked by concurrent update.");
                return;
            }
            try
            {
                if (!CheckSimPermission(actorId, projectId, p => p.canRecordWork, out var proj, out string err))
                {
                    onDone?.Invoke(false, err);
                    return;
                }
                if (proj.isPaused) { onDone?.Invoke(false, "Project is paused."); return; }
                if (proj.isCompleted) { onDone?.Invoke(false, "Project already completed."); return; }

                var task = Array.Find(proj.tasks, t => t.taskId == taskId);
                if (task == null) { onDone?.Invoke(false, "Task not found."); return; }
                if (task.status == "Completed") { onDone?.Invoke(false, $"Task '{task.stageName}' already completed (duplicate prevented)."); return; }
                if (task.stageIndex > proj.currentStageIndex) { onDone?.Invoke(false, $"Stage gating: complete '{proj.currentStageName}' first."); return; }

                var actorMember = Array.Find(proj.members, m => m.playerId == actorId);
                if (!string.IsNullOrEmpty(task.assignedPlayerId) && task.assignedPlayerId != actorId && (actorMember?.permissions == null || !actorMember.permissions.canAssignTasks))
                {
                    onDone?.Invoke(false, $"Task is assigned to {task.assignedPlayerName}.");
                    return;
                }

                float delta = Mathf.Clamp(deltaProgress01, 0.05f, 1f);
                if (string.IsNullOrEmpty(task.startedAtUtc)) task.startedAtUtc = DateTime.UtcNow.ToString("O");
                task.progress01 = Mathf.Clamp01(task.progress01 + delta);
                var logs = new List<CoopWorkLogEntryDto>(task.workRecords ?? Array.Empty<CoopWorkLogEntryDto>());
                logs.Insert(0, new CoopWorkLogEntryDto
                {
                    logId = $"WORK-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}",
                    playerId = actorId,
                    playerName = actorMember != null ? actorMember.username : actorId,
                    delta01 = delta,
                    summary = summary ?? $"Worked on {task.stageName}",
                    approved = actorMember?.permissions?.canApproveWork ?? false,
                    timestampUtc = DateTime.UtcNow.ToString("O")
                });
                task.workRecords = logs.ToArray();
                task.seqTick++;

                if (task.progress01 >= 0.999f)
                {
                    task.progress01 = 1f;
                    task.status = "Completed";
                    task.completedAtUtc = DateTime.UtcNow.ToString("O");
                    if (task.stageIndex == proj.currentStageIndex && proj.currentStageIndex < CoopStages.Length - 1)
                    {
                        proj.currentStageIndex++;
                        proj.currentStageName = CoopStages[proj.currentStageIndex].stageName;
                        proj.stageProgress01 = 0f;
                    }
                    else if (task.stageIndex == proj.currentStageIndex)
                    {
                        proj.stageProgress01 = 1f;
                    }
                }
                else
                {
                    task.status = "InProgress";
                    if (task.stageIndex == proj.currentStageIndex) proj.stageProgress01 = task.progress01;
                }

                proj.seqTick++;
                ApplySnapshot(proj);
                LogActivity(projectId, $"{actorMember?.username}: {(task.status == "Completed" ? "Completed" : "Updated")} '{task.stageName}' [SIM].");
                onDone?.Invoke(true, $"Updated '{task.stageName}' ({task.progress01 * 100f:F0}%) [SIM].");
            }
            finally
            {
                _simLocks.Remove(lockKey);
            }
        }

        public void ConsumeSharedMaterial(string actorId, string projectId, string materialName, int quantity, string idempotencyKey = null, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/materials/consume",
                    $"{{\"material\":\"{materialName}\",\"quantity\":{quantity}}}", (ok, body) =>
                    {
                        if (ok && !string.IsNullOrEmpty(body))
                        {
                            ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                            onDone?.Invoke(true, $"Consumed {quantity}x {materialName}.");
                            return;
                        }
                        onDone?.Invoke(false, ExtractError(body, "Material consumption rejected."));
                    }, enqueueIfOffline: false);
                return;
            }

            string key = string.IsNullOrEmpty(idempotencyKey) ? $"sim_mat_{Guid.NewGuid():N}" : $"sim_mat_{idempotencyKey}";
            if (!_simIdem.Add(key))
            {
                onDone?.Invoke(false, "Duplicate material consumption blocked.");
                return;
            }
            if (!CheckSimPermission(actorId, projectId, p => p.canRecordWork, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            var entry = Array.Find(proj.sharedMaterials, m => string.Equals(m.material, materialName, StringComparison.OrdinalIgnoreCase));
            if (entry == null || entry.quantity < quantity || quantity <= 0)
            {
                onDone?.Invoke(false, $"Insufficient shared {materialName} stock.");
                return;
            }
            entry.quantity -= quantity;
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, $"Consumed {quantity}x {materialName} from shared stockpile [SIM].");
            onDone?.Invoke(true, $"Consumed {quantity}x {materialName} [SIM].");
        }

        public void AllocateSharedMaterialFromWarehouse(string actorId, string projectId, MaterialType matType, int quantity, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/materials/allocate",
                    $"{{\"material\":\"{matType}\",\"quantity\":{quantity}}}", (ok, body) =>
                    {
                        if (ok && !string.IsNullOrEmpty(body))
                        {
                            ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                            onDone?.Invoke(true, $"Allocated +{quantity}x {matType} to project.");
                            return;
                        }
                        onDone?.Invoke(false, ExtractError(body, "Allocation failed."));
                    }, enqueueIfOffline: false);
                return;
            }

            if (!CheckSimPermission(actorId, projectId, p => p.canPurchaseMaterials, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            if (marketManager != null && !marketManager.TryTransferWarehouseToPlot(proj.plotId, matType, quantity, out string xferErr))
            {
                onDone?.Invoke(false, xferErr);
                return;
            }

            var list = new List<CoopSharedMaterialDto>(proj.sharedMaterials ?? Array.Empty<CoopSharedMaterialDto>());
            var existing = list.Find(m => string.Equals(m.material, matType.ToString(), StringComparison.OrdinalIgnoreCase));
            if (existing != null) existing.quantity += quantity;
            else list.Add(new CoopSharedMaterialDto { material = matType.ToString(), quantity = quantity });
            proj.sharedMaterials = list.ToArray();
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, $"Allocated +{quantity}x {matType} into shared pool [SIM].");
            onDone?.Invoke(true, $"Allocated +{quantity}x {matType} [SIM].");
        }

        public void ReserveEquipment(string actorId, string projectId, string equipmentId, string equipmentName, string reqProf, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/equipment/reserve",
                    $"{{\"equipmentId\":\"{equipmentId}\",\"equipmentName\":\"{equipmentName}\",\"requiredProfession\":\"{reqProf}\"}}", (ok, body) =>
                    {
                        if (ok && !string.IsNullOrEmpty(body))
                        {
                            ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                            onDone?.Invoke(true, $"Reserved {equipmentName}.");
                            return;
                        }
                        onDone?.Invoke(false, ExtractError(body, "Equipment reservation conflict."));
                    }, enqueueIfOffline: false);
                return;
            }

            if (!CheckSimPermission(actorId, projectId, p => p.canOperateEquipment, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            for (int i = 0; i < _projects.Count; i++)
            {
                if (_projects[i].isCompleted) continue;
                if (Array.Exists(_projects[i].equipmentReservations ?? Array.Empty<CoopEquipmentReservationDto>(), e => e.equipmentId == equipmentId))
                {
                    onDone?.Invoke(false, $"Equipment '{equipmentName}' is exclusively locked on '{_projects[i].projectName}'.");
                    return;
                }
            }
            var actor = Array.Find(proj.members, m => m.playerId == actorId);
            var list = new List<CoopEquipmentReservationDto>(proj.equipmentReservations ?? Array.Empty<CoopEquipmentReservationDto>());
            list.Add(new CoopEquipmentReservationDto
            {
                equipmentId = equipmentId,
                equipmentName = equipmentName,
                requiredProfession = reqProf,
                assignedOperatorId = actorId,
                assignedOperatorName = actor != null ? actor.username : actorId,
                reservedByPlayerId = actorId,
                reservedAtUtc = DateTime.UtcNow.ToString("O")
            });
            proj.equipmentReservations = list.ToArray();
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, $"Reserved exclusive equipment '{equipmentName}' [SIM].");
            onDone?.Invoke(true, $"Reserved {equipmentName} [SIM].");
        }

        public void ReleaseEquipment(string actorId, string projectId, string equipmentId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/equipment/{Uri.EscapeDataString(equipmentId)}/release", "{}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                        onDone?.Invoke(true, "Equipment released.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Release failed."));
                }, enqueueIfOffline: false);
                return;
            }

            if (!CheckSimPermission(actorId, projectId, p => p.canOperateEquipment, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            var list = new List<CoopEquipmentReservationDto>(proj.equipmentReservations ?? Array.Empty<CoopEquipmentReservationDto>());
            int removed = list.RemoveAll(e => e.equipmentId == equipmentId);
            if (removed == 0) { onDone?.Invoke(false, "Reservation not found."); return; }
            proj.equipmentReservations = list.ToArray();
            proj.seqTick++;
            ApplySnapshot(proj);
            onDone?.Invoke(true, "Equipment released [SIM].");
        }

        public void RunInspectionAndComplete(string actorId, string projectId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/coop/projects/{Uri.EscapeDataString(projectId)}/inspect", "{}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        ApplySnapshot(JsonUtility.FromJson<CoopProjectStateDto>(body));
                        onDone?.Invoke(true, "Inspection passed — Cooperative build completed!");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Inspection blocked."));
                }, enqueueIfOffline: false);
                return;
            }

            if (!CheckSimPermission(actorId, projectId, p => p.canRunInspections, out var proj, out string err))
            {
                onDone?.Invoke(false, err);
                return;
            }
            int incomplete = 0;
            for (int i = 0; i < proj.tasks.Length; i++) if (proj.tasks[i].status != "Completed") incomplete++;
            if (incomplete > 0)
            {
                onDone?.Invoke(false, $"Cannot certify completion: {incomplete} stage task(s) still incomplete.");
                return;
            }
            proj.isCompleted = true;
            proj.stageProgress01 = 1f;
            proj.seqTick++;
            ApplySnapshot(proj);
            LogActivity(projectId, "Final inspection certified cooperative project complete! [SIM]");
            onDone?.Invoke(true, "Final inspection passed — Cooperative build completed! [SIM]");
        }

        public void ApplySnapshot(CoopProjectStateDto snap)
        {
            if (snap == null || string.IsNullOrEmpty(snap.projectId)) return;
            if (string.IsNullOrEmpty(snap.ownerId) || snap.tasks == null || snap.tasks.Length == 0) return;
            if (_lastAppliedSeqByProject.TryGetValue(snap.projectId, out int lastSeq) && snap.seqTick < lastSeq)
            {
                return; // Reject stale out-of-order network updates cleanly
            }
            _lastAppliedSeqByProject[snap.projectId] = snap.seqTick;

            int idx = _projects.FindIndex(p => p.projectId == snap.projectId);
            if (idx >= 0) _projects[idx] = snap;
            else _projects.Insert(0, snap);
            if (string.IsNullOrEmpty(ActiveProjectId)) ActiveProjectId = snap.projectId;

            if (IsLiveBackendMode)
            {
                multiplayer?.ActiveProvider?.SendSocketCustomEvent("subscribe_coop_project", $"{{\"projectId\":\"{snap.projectId}\"}}");
            }

            // Synchronize shared 3D ProgressiveConstructionVisualizer onto scene ConstructionSite cleanly!
            var sites = FindObjectsByType<ConstructionSite>();
            for (int i = 0; i < sites.Length; i++)
            {
                var sitePlot = sites[i] != null ? (sites[i].Plot ?? sites[i].GetComponent<LandPlot>()) : null;
                if (sitePlot != null &&
                    string.Equals(sitePlot.PlotId, snap.plotId, StringComparison.OrdinalIgnoreCase))
                {
                    sites[i].ApplyAuthoritativeCoopProgress(snap.currentStageIndex, snap.stageProgress01, snap.isPaused, snap.isCompleted);
                    break;
                }
            }

            // Sync fleet vehicle visual assignments if matching plot equipment reserved
            if (fleetManager != null && snap.equipmentReservations != null)
            {
                for (int i = 0; i < snap.equipmentReservations.Length; i++)
                {
                    var res = snap.equipmentReservations[i];
                    var veh = FindVehicleByIdOrName(res.equipmentId, res.equipmentName);
                    veh?.AssignToPlot(snap.plotId);
                }
            }

            if (snap.activities != null && snap.activities.Length > 0)
            {
                LastStatusMessage = snap.activities[0].message;
            }
            EventBus.Publish(new CoopProjectUpdatedEvent(snap.projectId, LastStatusMessage));
        }

        private ConstructionVehicle FindVehicleByIdOrName(string eqId, string eqName)
        {
            if (fleetManager == null) return null;
            for (int i = 0; i < fleetManager.Fleet.Count; i++)
            {
                var v = fleetManager.Fleet[i];
                if (v != null && (v.EquipmentId == eqId || v.DisplayName == eqName)) return v;
            }
            return null;
        }

        private bool CheckSimPermission(
            string actorId,
            string projectId,
            Func<CoopPermissionsDto, bool> pred,
            out CoopProjectStateDto proj,
            out string error)
        {
            error = string.Empty;
            proj = _projects.Find(p => p.projectId == projectId);
            if (proj == null) { error = "Project not found."; return false; }
            var member = Array.Find(proj.members, m => m.playerId == actorId && (m.status == "Active" || m.status == "Reconnecting"));
            if (member == null) { error = "Unauthorized: not an active member of this project."; return false; }
            var perms = member.permissions ?? (Enum.TryParse<CoopProjectRole>(member.role, true, out var r)
                ? CoopPermissionsDto.ForRole(r)
                : CoopPermissionsDto.ForRole(CoopProjectRole.Worker));
            if (!pred(perms))
            {
                error = $"Forbidden: role '{member.role}' lacks permission for this action.";
                return false;
            }
            return true;
        }

        private void LogActivity(string projectId, string msg)
        {
            _activityFeed.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {msg}");
            if (_activityFeed.Count > 35) _activityFeed.RemoveAt(_activityFeed.Count - 1);
            LastStatusMessage = msg;
            EventBus.Publish(new CoopProjectActivityEvent(projectId, msg));
            EventBus.Publish(new CoopProjectUpdatedEvent(projectId, msg));
        }

        private void OnSessionChanged(MultiplayerSessionChangedEvent evt)
        {
            BindProviderEvents();
            if (evt.Phase == NetworkConnectionPhase.JoinedRoom && IsLiveBackendMode)
            {
                RefreshProjects();
            }
        }

        private void BindProviderEvents()
        {
            if (multiplayer == null) return;
            var p = multiplayer.ActiveProvider;
            if (_boundProvider == p) return;
            UnbindProviderEvents();
            _boundProvider = p;
            if (_boundProvider != null)
                _boundProvider.OnCustomSocketEvent += HandleCoopSocketEvent;
        }

        private void UnbindProviderEvents()
        {
            if (_boundProvider == null) return;
            _boundProvider.OnCustomSocketEvent -= HandleCoopSocketEvent;
            _boundProvider = null;
        }

        private void HandleCoopSocketEvent(string evt, string json)
        {
            if (string.IsNullOrEmpty(evt) || string.IsNullOrEmpty(json)) return;
            if (!evt.StartsWith("coop_", StringComparison.Ordinal)) return;

            try
            {
                if (evt == "coop_member_presence")
                {
                    var pres = JsonUtility.FromJson<CoopPresencePatchDto>(json);
                    if (pres != null && !string.IsNullOrEmpty(pres.projectId) && !string.IsNullOrEmpty(pres.playerId))
                    {
                        var proj = _projects.Find(p => p.projectId == pres.projectId);
                        if (proj?.members != null)
                        {
                            var m = Array.Find(proj.members, x => x.playerId == pres.playerId);
                            if (m != null)
                            {
                                m.status = pres.status;
                                EventBus.Publish(new CoopProjectUpdatedEvent(proj.projectId, $"{m.username}: {m.status}"));
                            }
                        }
                    }
                    return;
                }

                var snap = JsonUtility.FromJson<CoopProjectStateDto>(json);
                if (snap != null && !string.IsNullOrEmpty(snap.projectId))
                {
                    ApplySnapshot(snap);
                    if (snap.activities != null && snap.activities.Length > 0)
                    {
                        LogActivity(snap.projectId, snap.activities[0].message);
                    }
                }
            }
            catch { }
        }

        public void ResetModeScopedState()
        {
            _projects.Clear();
            _activityFeed.Clear();
            _lastAppliedSeqByProject.Clear();
            ActiveProjectId = string.Empty;
            if (IsLiveBackendMode) RefreshProjects();
            EventBus.Publish(new CoopProjectUpdatedEvent(string.Empty, "Switched co-op mode state"));
        }

        private static string ExtractError(string body, string fallback)
        {
            if (string.IsNullOrWhiteSpace(body)) return fallback;
            int idx = body.IndexOf("\"message\":", StringComparison.Ordinal);
            if (idx >= 0)
            {
                int q1 = body.IndexOf('"', idx + 10);
                int q2 = q1 >= 0 ? body.IndexOf('"', q1 + 1) : -1;
                if (q1 >= 0 && q2 > q1) return body.Substring(q1 + 1, q2 - q1 - 1);
            }
            return fallback;
        }

        [Serializable] private sealed class CreateCoopReq { public string plotId; public string projectName; public string buildingType; public int floors; }
        [Serializable] private sealed class InviteReq { public string targetPlayerId; public string role; public string responsibility; }
        [Serializable] private sealed class CoopPresencePatchDto { public string projectId; public string playerId; public string status; }
    }
}
