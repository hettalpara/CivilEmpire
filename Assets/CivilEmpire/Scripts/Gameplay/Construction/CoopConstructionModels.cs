using System;
using CivilEmpire.Core;

namespace CivilEmpire.Construction
{
    public enum CoopProjectRole
    {
        Owner = 0,
        ProjectManager = 1,
        Engineer = 2,
        SiteSupervisor = 3,
        Contractor = 4,
        Worker = 5
    }

    public readonly struct CoopProjectUpdatedEvent : IGameEvent
    {
        public readonly string ProjectId;
        public readonly string Summary;
        public CoopProjectUpdatedEvent(string projectId, string summary)
        {
            ProjectId = projectId;
            Summary = summary;
        }
    }

    public readonly struct CoopProjectActivityEvent : IGameEvent
    {
        public readonly string ProjectId;
        public readonly string Message;
        public CoopProjectActivityEvent(string projectId, string message)
        {
            ProjectId = projectId;
            Message = message;
        }
    }

    [Serializable]
    public sealed class CoopPermissionsDto
    {
        public bool canManageTeam;
        public bool canPauseResume;
        public bool canAssignTasks;
        public bool canPurchaseMaterials;
        public bool canOperateEquipment;
        public bool canRecordWork;
        public bool canApproveWork;
        public bool canRunInspections;

        public static CoopPermissionsDto ForRole(CoopProjectRole role) => role switch
        {
            CoopProjectRole.Owner => new CoopPermissionsDto
            {
                canManageTeam = true, canPauseResume = true, canAssignTasks = true, canPurchaseMaterials = true,
                canOperateEquipment = true, canRecordWork = true, canApproveWork = true, canRunInspections = true
            },
            CoopProjectRole.ProjectManager => new CoopPermissionsDto
            {
                canManageTeam = true, canPauseResume = true, canAssignTasks = true, canPurchaseMaterials = true,
                canOperateEquipment = true, canRecordWork = true, canApproveWork = true, canRunInspections = true
            },
            CoopProjectRole.Engineer => new CoopPermissionsDto
            {
                canAssignTasks = true, canOperateEquipment = true, canRecordWork = true, canApproveWork = true, canRunInspections = true
            },
            CoopProjectRole.SiteSupervisor => new CoopPermissionsDto
            {
                canPauseResume = true, canAssignTasks = true, canOperateEquipment = true, canRecordWork = true, canApproveWork = true, canRunInspections = true
            },
            CoopProjectRole.Contractor => new CoopPermissionsDto
            {
                canPurchaseMaterials = true, canOperateEquipment = true, canRecordWork = true
            },
            _ => new CoopPermissionsDto
            {
                canOperateEquipment = true, canRecordWork = true
            }
        };
    }

    [Serializable]
    public sealed class CoopProjectMemberDto
    {
        public string id;
        public string projectId;
        public string playerId;
        public string username;
        public string profession = "CivilEngineer";
        public string role = "Worker";
        public string responsibility = "Construction team member";
        public string status = "Active"; // Invited | Active | Left | Reconnecting
        public CoopPermissionsDto permissions;
    }

    [Serializable]
    public sealed class CoopWorkLogEntryDto
    {
        public string logId;
        public string playerId;
        public string playerName;
        public float delta01;
        public string summary;
        public bool approved;
        public string timestampUtc;
    }

    [Serializable]
    public sealed class CoopConstructionTaskDto
    {
        public string taskId;
        public string projectId;
        public int stageIndex;
        public string stageName;
        public string title;
        public string requiredProfession;
        public string assignedPlayerId;
        public string assignedPlayerName;
        public string status = "Pending"; // Pending | InProgress | Completed | Blocked
        public float progress01;
        public string startedAtUtc;
        public string completedAtUtc;
        public CoopWorkLogEntryDto[] workRecords = Array.Empty<CoopWorkLogEntryDto>();
        public int seqTick = 1;
    }

    [Serializable]
    public sealed class CoopSharedMaterialDto
    {
        public string material;
        public int quantity;
    }

    [Serializable]
    public sealed class CoopEquipmentReservationDto
    {
        public string equipmentId;
        public string equipmentName;
        public string requiredProfession;
        public string assignedOperatorId;
        public string assignedOperatorName;
        public string reservedByPlayerId;
        public string reservedAtUtc;
    }

    [Serializable]
    public sealed class CoopActivityEntryDto
    {
        public string activityId;
        public string projectId;
        public string actorId;
        public string actorName;
        public string message;
        public string timestampUtc;
    }

    [Serializable]
    public sealed class CoopProjectStateDto
    {
        public string projectId;
        public string plotId;
        public string ownerId;
        public string ownerName;
        public string projectName;
        public string buildingType;
        public int floors = 2;
        public int currentStageIndex;
        public string currentStageName = "Site preparation";
        public float stageProgress01;
        public bool isPaused;
        public bool isCompleted;
        public int seqTick = 1;
        public string myRole = "Owner";
        public CoopPermissionsDto myPermissions;
        public CoopProjectMemberDto[] members = Array.Empty<CoopProjectMemberDto>();
        public CoopConstructionTaskDto[] tasks = Array.Empty<CoopConstructionTaskDto>();
        public CoopSharedMaterialDto[] sharedMaterials = Array.Empty<CoopSharedMaterialDto>();
        public CoopEquipmentReservationDto[] equipmentReservations = Array.Empty<CoopEquipmentReservationDto>();
        public CoopActivityEntryDto[] activities = Array.Empty<CoopActivityEntryDto>();
        public bool isSimulated;
    }

    [Serializable]
    internal sealed class CoopProjectListWrapper { public CoopProjectStateDto[] items; }
}
