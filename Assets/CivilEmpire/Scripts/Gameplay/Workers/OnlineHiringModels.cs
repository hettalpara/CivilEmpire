using System;
using CivilEmpire.Core;

namespace CivilEmpire.Workers
{
    public readonly struct OnlineHiringUpdatedEvent : IGameEvent
    {
        public readonly string Summary;
        public OnlineHiringUpdatedEvent(string summary) => Summary = summary;
    }

    public readonly struct OnlineHiringNotificationEvent : IGameEvent
    {
        public readonly string EventType;
        public readonly string Message;
        public OnlineHiringNotificationEvent(string eventType, string message)
        {
            EventType = eventType;
            Message = message;
        }
    }

    [Serializable]
    public sealed class OnlineWorkHistoryEntryDto
    {
        public string contractId;
        public string jobTitle;
        public string employerName;
        public string plotId;
        public string profession;
        public double earnedAmount;
        public int rating;
        public string completedUtc;
    }

    [Serializable]
    public sealed class OnlineWorkerProfileDto
    {
        public string playerId;
        public string username;
        public string profession = "CivilEngineer";
        public string[] skills = Array.Empty<string>();
        public int experienceYears = 1;
        public int level = 1;
        public int xp;
        public double rating = 4.5;
        public int ratingCount;
        public int completedJobsCount;
        public string availabilityStatus = "Available"; // Available | Busy | Offline
        public double expectedWage = 360;
        public string preferredPaymentType = "Daily";   // Hourly | Daily | ProjectBased
        public string employmentStatus = "Available";   // Available | Contracted | OnProject
        public string activeContractId;
        public string portfolioSummary = string.Empty;
        public OnlineWorkHistoryEntryDto[] workHistory = Array.Empty<OnlineWorkHistoryEntryDto>();
        public bool isSimulated;
        public bool isOnlinePlayer = true;
    }

    [Serializable]
    public sealed class EmployerJobPostingDto
    {
        public string jobId;
        public string employerId;
        public string employerName;
        public string title;
        public string description;
        public string projectId;
        public string plotId;
        public string requiredProfession = "Mason";
        public int requiredSkillLevel = 1;
        public int requiredExperienceYears;
        public int workersNeeded = 1;
        public int workersHiredCount;
        public string paymentType = "Daily"; // Hourly | Daily | ProjectBased
        public double offeredWage = 380;
        public int estimatedDurationDays = 3;
        public string location = "CivilCity District";
        public string requiredStartDateUtc;
        public string status = "Open"; // Open | InProgress | Filled | Cancelled | Closed
        public string createdAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class JobBidApplicationDto
    {
        public string bidId;
        public string jobId;
        public string employerId;
        public string workerId;
        public string workerName;
        public string workerProfession = "Mason";
        public double proposedWage;
        public double counterWage;
        public string coverMessage = string.Empty;
        public string employerNote = string.Empty;
        public string status = "Submitted"; // Submitted | CounterOffered | Accepted | Rejected | Withdrawn | Expired
        public string expiresAtUtc;
        public string createdAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class OnlineEmploymentContractDto
    {
        public string contractId;
        public string jobId;
        public string bidId;
        public string employerId;
        public string employerName;
        public string workerId;
        public string workerName;
        public string projectId;
        public string plotId;
        public string jobTitle;
        public string profession;
        public string paymentType = "Daily";
        public double agreedWage;
        public int durationDays = 3;
        public string responsibilities;
        public string status = "Active"; // Active | Completed | Cancelled
        public double totalHoursWorked;
        public double totalPaidAmount;
        public int employerRating;
        public string createdAt;
        public string updatedAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class EmploymentWorkRecordDto
    {
        public string recordId;
        public string contractId;
        public string employerId;
        public string workerId;
        public string workerName;
        public string plotId;
        public double hoursWorked;
        public string taskSummary;
        public double calculatedWage;
        public string approvalStatus = "PendingApproval"; // PendingApproval | Approved | Rejected
        public string payrollTransactionId;
        public string loggedAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class JobDetailResponseDto
    {
        public EmployerJobPostingDto job;
        public JobBidApplicationDto[] bids;
    }

    [Serializable]
    public sealed class BidAcceptResponseDto
    {
        public JobBidApplicationDto bid;
        public OnlineEmploymentContractDto contract;
        public EmployerJobPostingDto job;
    }

    [Serializable]
    public sealed class ContractDetailResponseDto
    {
        public OnlineEmploymentContractDto contract;
        public EmploymentWorkRecordDto[] workRecords;
    }

    [Serializable]
    public sealed class WorkApproveResponseDto
    {
        public EmploymentWorkRecordDto record;
        public OnlineEmploymentContractDto contract;
    }

    [Serializable]
    public sealed class ContractCompleteResponseDto
    {
        public OnlineEmploymentContractDto contract;
        public OnlineWorkerProfileDto workerProfile;
    }

    [Serializable]
    internal sealed class OnlineWorkerListWrapper { public OnlineWorkerProfileDto[] items; }

    [Serializable]
    internal sealed class EmployerJobListWrapper { public EmployerJobPostingDto[] items; }

    [Serializable]
    internal sealed class JobBidListWrapper { public JobBidApplicationDto[] items; }

    [Serializable]
    internal sealed class EmploymentContractListWrapper { public OnlineEmploymentContractDto[] items; }
}
