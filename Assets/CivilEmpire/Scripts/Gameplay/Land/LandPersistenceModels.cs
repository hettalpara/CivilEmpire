using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Network;
using UnityEngine;

namespace CivilEmpire.Land
{
    public enum LandSortOption
    {
        PlotIdAsc = 0,
        PriceAsc = 1,
        PriceDesc = 2,
        AreaDesc = 3,
        AreaAsc = 4
    }

    public enum LandFilterBucket
    {
        All = 0,
        Available = 1,
        Owned = 2,
        Reserved = 3,
        Unavailable = 4
    }

    [Serializable]
    public sealed class OwnershipCertificate
    {
        public const string DefaultDisclaimer =
            "FICTIONAL IN-GAME OWNERSHIP CERTIFICATE (CIVIL EMPIRE) - NOT A REAL-WORLD LEGAL LAND TITLE";

        public string deedId;
        public string certificateNumber;
        public string ownerId;
        public string ownerName;
        public string plotId;
        public string plotName;
        public string districtName;
        public double landAreaSqm;
        public string dimensionsText;
        public ZoneType zone;
        public double purchasePrice;
        public string issuedUtc;
        public string transactionId;
        public string verificationStatus;
        public string verificationCode;
        public string disclaimer;
        public string exportedPdfPath;
        public bool isMortgaged;

        public static string GenerateVerificationCode(string certNumber, string plotId, string ownerId, string txId)
        {
            string seed = $"{certNumber}|{plotId}|{ownerId}|{txId}|CIVIL-EMPIRE";
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(seed));
            return $"CE-{hash[0]:X2}{hash[1]:X2}-{hash[2]:X2}{hash[3]:X2}-{hash[4]:X2}{hash[5]:X2}";
        }
    }

    [Serializable]
    public sealed class LandPlotSaveRecord
    {
        public string plotId;
        public PlotOwnershipStatus ownershipStatus;
        public string ownerId;
        public string ownerName;
        public bool isMortgaged;
        public bool isRented;
        public bool isSold;
    }

    [Serializable]
    public sealed class LandRegistrySaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string playerId = "local-player";
        public double localPrototypeCash = 150000.0;
        public int localPrototypeXp = 0;
        public string savedUtc = string.Empty;
        public List<LandPlotSaveRecord> plots = new();
        public List<WalletTransactionRecord> transactions = new();
        public List<OwnershipCertificate> certificates = new();
    }

    [Serializable]
    public sealed class BackendPlotPurchaseDto
    {
        public string plotId;
        public string ownerId;
        public string ownerName;
        public string status;
        public string deedId;
        public string certificateNumber;
        public string transactionId;
        public double authoritativePrice;
        public double remainingCashBalance;
    }

    public sealed class LandPurchaseResult
    {
        public bool Success;
        public string Message;
        public OwnershipCertificate Certificate;
        public WalletTransactionRecord Transaction;
        public LandPlot Plot;
    }

    /// <summary>
    /// Modular service contract for server-authoritative multiplayer or offline local land registry.
    /// Client NEVER submits purchase price across this boundary.
    /// </summary>
    public interface ILandMarketplaceGateway
    {
        void SubmitAuthoritativePurchase(
            string plotId,
            string playerId,
            string idempotencyKey,
            Action<bool, string> onResult);
    }

    public sealed class BackendLandGateway : ILandMarketplaceGateway
    {
        private readonly BackendApiClient _api;

        public BackendLandGateway(BackendApiClient api)
        {
            _api = api;
        }

        public void SubmitAuthoritativePurchase(
            string plotId,
            string playerId,
            string idempotencyKey,
            Action<bool, string> onResult)
        {
            if (_api == null || !_api.IsOnline)
            {
                onResult?.Invoke(false, "Offline mode active (persisted locally).");
                return;
            }

            // Never send client price; server computes & locks price and verifies balance atomically.
            var payload = $"{{\"playerId\":\"{playerId}\",\"idempotencyKey\":\"{idempotencyKey}\"}}";
            _api.PostAction($"/plots/{plotId}/purchase", payload, (ok, body) =>
            {
                onResult?.Invoke(ok, body);
            }, enqueueIfOffline: true);
        }
    }

    /// <summary>
    /// Versioned local persistence wrapper for player wallets (offline prototype only),
    /// land plot states, immutable purchase transactions, and digital ownership certificates.
    /// </summary>
    public sealed class LandRegistrySaveService
    {
        public const string DefaultSlotName = "land_registry_v1";
        private readonly ISaveStorage _storage;

        public LandRegistrySaveService(ISaveStorage storage = null)
        {
            _storage = storage ?? new LocalSaveService("CivilEmpireSaves");
        }

        public bool Save(LandRegistrySaveData data, string slotName = DefaultSlotName)
        {
            if (data == null) return false;
            data.saveVersion = LandRegistrySaveData.CurrentSchemaVersion;
            data.savedUtc = DateTime.UtcNow.ToString("O");
            string json = JsonUtility.ToJson(data, true);
            _storage.SaveJson(slotName, json);
            return true;
        }

        public bool TryLoad(out LandRegistrySaveData data, string slotName = DefaultSlotName)
        {
            data = null;
            if (!_storage.TryLoadJson(slotName, out string json) || string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                data = JsonUtility.FromJson<LandRegistrySaveData>(json);
                if (data == null || data.saveVersion <= 0 || data.saveVersion > LandRegistrySaveData.CurrentSchemaVersion)
                    return false;

                if (double.IsNaN(data.localPrototypeCash) || double.IsInfinity(data.localPrototypeCash) || data.localPrototypeCash < 0)
                    data.localPrototypeCash = 150000.0;
                data.localPrototypeXp = Math.Max(0, data.localPrototypeXp);
                data.plots ??= new List<LandPlotSaveRecord>();
                data.transactions ??= new List<WalletTransactionRecord>();
                data.certificates ??= new List<OwnershipCertificate>();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LandRegistrySaveService] Failed to parse '{slotName}': {ex.Message}");
                data = null;
                return false;
            }
        }

        public void Delete(string slotName = DefaultSlotName)
        {
            _storage.DeleteSlot(slotName);
        }
    }
}
