using System;
using System.Collections.Generic;
using CivilEmpire.Core;

namespace CivilEmpire.Market
{
    public readonly struct PlayerTradingUpdatedEvent : IGameEvent
    {
        public readonly string Message;
        public PlayerTradingUpdatedEvent(string message) => Message = message;
    }

    public readonly struct PlayerTradingNotificationEvent : IGameEvent
    {
        public readonly string EventName;
        public readonly string Message;
        public PlayerTradingNotificationEvent(string eventName, string message)
        {
            EventName = eventName;
            Message = message;
        }
    }

    [Serializable]
    public sealed class PlayerMaterialListingDto
    {
        public string listingId;
        public string sellerId;
        public string sellerName;
        public string materialType;
        public string qualityGrade = "Standard";
        public int initialQuantity;
        public int availableQuantity;
        public int reservedQuantity;
        public double unitPrice;
        public string location = "Central Civic Depot";
        public string status = "Active"; // Active | Paused | SoldOut | Cancelled
        public string createdAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class PlayerTradeTransactionDto
    {
        public string transactionId;
        public string listingId;
        public string sellerId;
        public string sellerName;
        public string buyerId;
        public string buyerName;
        public string materialType;
        public string qualityGrade = "Standard";
        public int quantity;
        public double unitPrice;
        public double subtotal;
        public double taxAmount;
        public double platformFee;
        public double totalBuyerCharged;
        public double netSellerPayout;
        public string targetPlotId = "WAREHOUSE";
        public string deliveryStatus = "PendingDispatch"; // PendingDispatch | Dispatched | Delivered | CancelledRefunded
        public string disputeStatus = "None"; // None | Open | Resolved
        public string disputeReason = string.Empty;
        public string idempotencyKey;
        public bool fraudFlag;
        public string createdAt;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class PlayerOwnedEquipmentDto
    {
        public string equipmentId;
        public string ownerId;
        public string ownerName;
        public string equipmentType;
        public string displayName;
        public double purchasePrice;
        public float condition01 = 1f;
        public bool isListedForRent;
        public string activeRentalId;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class EquipmentRentalListingDto
    {
        public string rentalListingId;
        public string equipmentId;
        public string ownerId;
        public string ownerName;
        public string equipmentType;
        public string equipmentName;
        public float condition01 = 1f;
        public double hourlyRate;
        public double dailyRate;
        public double projectRate;
        public string location = "CivilCity Equipment Yard";
        public string status = "Available"; // Available | Rented | Cancelled
        public bool isSimulated;
    }

    [Serializable]
    public sealed class EquipmentRentalBookingDto
    {
        public string rentalId;
        public string rentalListingId;
        public string equipmentId;
        public string ownerId;
        public string ownerName;
        public string renterId;
        public string renterName;
        public string equipmentName;
        public string pricingMode = "Daily"; // Hourly | Daily | ProjectBased
        public int durationUnits = 1;
        public double rateApplied;
        public double totalFee;
        public double latePenaltyFee;
        public string targetPlotId = "WAREHOUSE";
        public string status = "Requested"; // Requested | Active | Rejected | Returned | LateReturned | Cancelled
        public string requestedAtUtc;
        public string startedAtUtc;
        public string expectedEndAtUtc;
        public string returnedAtUtc;
        public bool isSimulated;
    }

    [Serializable]
    public sealed class MarketplaceReviewDto
    {
        public string reviewId;
        public string referenceType; // Trade | Rental
        public string referenceId;
        public string reviewerId;
        public string reviewerName;
        public string sellerId;
        public int rating = 5;
        public string comment;
        public string createdAt;
    }

    [Serializable]
    public sealed class SellerReputationDto
    {
        public string playerId;
        public string username;
        public float averageRating = 5f;
        public int reviewCount;
        public int completedSalesCount;
        public int completedRentalsCount;
        public int disputedCount;
        public int fraudFlagsCount;
        public double totalTradeRevenue;
        public MarketplaceReviewDto[] reviews = Array.Empty<MarketplaceReviewDto>();
    }

    [Serializable]
    public sealed class MaterialListingsWrapper
    {
        public PlayerMaterialListingDto[] listings = Array.Empty<PlayerMaterialListingDto>();
    }

    [Serializable]
    public sealed class RentalListingsWrapper
    {
        public EquipmentRentalListingDto[] rentals = Array.Empty<EquipmentRentalListingDto>();
    }

    [Serializable]
    public sealed class OwnedEquipmentWrapper
    {
        public PlayerOwnedEquipmentDto[] ownedEquipment = Array.Empty<PlayerOwnedEquipmentDto>();
    }

    [Serializable]
    public sealed class TradeConfirmDeliveryResponse
    {
        public PlayerTradeTransactionDto transaction;
        public int buyerQuantity;
    }

    [Serializable]
    public sealed class PlayerInventoryKvDto
    {
        public string Cement;
        public int quantity;
    }

    [Serializable]
    public sealed class PlayerTradingHistoryDto
    {
        public PlayerTradeTransactionDto[] purchases = Array.Empty<PlayerTradeTransactionDto>();
        public PlayerTradeTransactionDto[] sales = Array.Empty<PlayerTradeTransactionDto>();
        public EquipmentRentalBookingDto[] rentals = Array.Empty<EquipmentRentalBookingDto>();
        public PlayerOwnedEquipmentDto[] ownedEquipment = Array.Empty<PlayerOwnedEquipmentDto>();
    }
}
