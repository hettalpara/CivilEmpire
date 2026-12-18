using System;
using CivilEmpire.Core;

namespace CivilEmpire.Multiplayer
{
    public readonly struct SocialDataUpdatedEvent : IGameEvent
    {
        public readonly string Message;
        public SocialDataUpdatedEvent(string message) => Message = message;
    }

    public readonly struct CompanyDataUpdatedEvent : IGameEvent
    {
        public readonly string Message;
        public CompanyDataUpdatedEvent(string message) => Message = message;
    }

    public readonly struct ChatMessageUpdatedEvent : IGameEvent
    {
        public readonly string ChannelId;
        public readonly string Preview;
        public ChatMessageUpdatedEvent(string channelId, string preview)
        {
            ChannelId = channelId;
            Preview = preview;
        }
    }

    public readonly struct NotificationsUpdatedEvent : IGameEvent
    {
        public readonly int UnreadCount;
        public readonly string LatestTitle;
        public NotificationsUpdatedEvent(int unreadCount, string latestTitle)
        {
            UnreadCount = unreadCount;
            LatestTitle = latestTitle;
        }
    }

    [Serializable]
    public sealed class PlayerSearchEntryDto
    {
        public string playerId;
        public string username;
        public string displayName;
        public string companyName;
        public string primaryProfession;
        public int level = 1;
        public string presenceState = "Offline";
        public string activeRoomId;
        public bool isFriend;
        public bool isBlocked;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class PlayerSearchWrapper
    {
        public PlayerSearchEntryDto[] players = Array.Empty<PlayerSearchEntryDto>();
    }

    [Serializable]
    public sealed class FriendSummaryDto
    {
        public string playerId;
        public string username;
        public string displayName;
        public string profession;
        public int level = 1;
        public string presenceState = "Offline";
        public string activeRoomId;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class FriendRequestDto
    {
        public string requestId;
        public string requesterId;
        public string requesterName;
        public string recipientId;
        public string recipientName;
        public string status = "Pending";
        public bool isSimulated;
    }

    [Serializable]
    public sealed class BlockedPlayerDto
    {
        public string playerId;
        public string displayName;
        public string reason;
    }

    [Serializable]
    public sealed class FriendsOverviewDto
    {
        public FriendSummaryDto[] friends = Array.Empty<FriendSummaryDto>();
        public FriendRequestDto[] incomingRequests = Array.Empty<FriendRequestDto>();
        public FriendRequestDto[] outgoingRequests = Array.Empty<FriendRequestDto>();
        public BlockedPlayerDto[] blocked = Array.Empty<BlockedPlayerDto>();
    }

    [Serializable]
    public sealed class ConstructionCompanyDto
    {
        public string companyId;
        public string name;
        public string logoCode = "CIV-GOLD";
        public string description;
        public string specialization = "Commercial & Residential";
        public string ownerId;
        public string ownerName;
        public float reputationScore = 5.0f;
        public int completedProjectsCount;
        public int completedContractsCount;
        public int reviewCount;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class CompanyMemberDto
    {
        public string id;
        public string companyId;
        public string playerId;
        public string username;
        public string role = "Worker";
        public string presenceState = "Online";
        public string profession = "CivilEngineer";
        public int level = 1;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class CompanyInvitationDto
    {
        public string invitationId;
        public string companyId;
        public string companyName;
        public string inviterId;
        public string inviterName;
        public string inviteeId;
        public string inviteeName;
        public string proposedRole = "Worker";
        public string status = "Pending";
        public bool isSimulated;
    }

    [Serializable]
    public sealed class CompanyDashboardDto
    {
        public ConstructionCompanyDto company;
        public string myRole;
        public CompanyMemberDto[] members = Array.Empty<CompanyMemberDto>();
        public CompanyInvitationDto[] pendingInvitationsForMe = Array.Empty<CompanyInvitationDto>();
        public CompanyInvitationDto[] pendingOutgoingInvitations = Array.Empty<CompanyInvitationDto>();
    }

    [Serializable]
    public sealed class ChatMessageDto
    {
        public string messageId;
        public string channelType = "Private"; // Private | Company | CoopProject | Session
        public string channelId;
        public string senderId;
        public string senderName;
        public string recipientId;
        public string content;
        public string deliveryStatus = "Delivered";
        public string createdAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class ChatHistoryDto
    {
        public string channelType;
        public string channelId;
        public ChatMessageDto[] messages = Array.Empty<ChatMessageDto>();
        public int unreadCount;
    }

    [Serializable]
    public sealed class NotificationDto
    {
        public string notificationId;
        public string playerId;
        public string category = "Friend";
        public string title;
        public string message;
        public string targetRoute = "Notifications";
        public string referenceId;
        public bool isRead;
        public string createdAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class NotificationsListDto
    {
        public NotificationDto[] notifications = Array.Empty<NotificationDto>();
        public int unreadCount;
    }
}
