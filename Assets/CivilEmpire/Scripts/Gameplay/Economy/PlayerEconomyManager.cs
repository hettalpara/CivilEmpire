using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Economy
{
    [Serializable]
    public sealed class WalletTransactionRecord
    {
        public string transactionId;
        public string type; // "DEBIT" or "CREDIT"
        public double amount;
        public double balanceBefore;
        public double balanceAfter;
        public string reason;
        public string plotId;
        public string idempotencyKey;
        public string timestampUtc;
        public bool isAuthoritativeServer;
    }

    public readonly struct EconomyChangedEvent : IGameEvent
    {
        public readonly double CashBalance;
        public readonly int CreditScore;
        public readonly CompanyTier Tier;
        public EconomyChangedEvent(double cash, int credit, CompanyTier tier)
        {
            CashBalance = cash;
            CreditScore = credit;
            Tier = tier;
        }
    }

    /// <summary>
    /// Centralized player wallet and company finance authority.
    /// Tracks immutable transactions and prevents UI scripts from mutating balances directly.
    /// Synchronizes authoritative deltas with NestJS backend when online.
    /// </summary>
    public sealed class PlayerEconomyManager : MonoBehaviour
    {
        [SerializeField] private GameModeType activeMode = GameModeType.Career;
        [SerializeField] private double startingCash = 150000.0;
        [SerializeField] private int startingCreditScore = 640;

        private readonly List<WalletTransactionRecord> _transactions = new();

        public GameModeType ActiveMode => activeMode;
        public double CashBalance { get; private set; }
        public int CreditScore { get; private set; }
        public int PlayerXp { get; private set; }
        public int CompletedBuildings { get; private set; }
        public double TotalPropertyAssetsValue { get; private set; }
        public CompanyTier CurrentTier { get; private set; } = CompanyTier.SoloContractor;
        public string CompanyName { get; private set; } = "Civil Empire Builders";
        public IReadOnlyList<WalletTransactionRecord> TransactionHistory => _transactions;

        private void Awake()
        {
            ResetForMode(activeMode);
        }

        public void ResetForMode(GameModeType mode)
        {
            activeMode = mode;
            CashBalance = mode == GameModeType.FreeBuild ? 999_999_999.0 : startingCash;
            CreditScore = startingCreditScore;
            PlayerXp = 0;
            CompletedBuildings = 0;
            TotalPropertyAssetsValue = 0;
            _transactions.Clear();
            RecalculateTier();
            Publish();
        }

        public void SetCompanyName(string name)
        {
            if (!string.IsNullOrWhiteSpace(name)) CompanyName = name.Trim();
        }

        public bool CanAfford(double amount)
        {
            if (activeMode == GameModeType.FreeBuild) return true;
            return amount >= 0 && CashBalance >= amount;
        }

        public bool TryDebit(double amount, string reason)
        {
            return TryDebit(amount, reason, out _, string.Empty, string.Empty);
        }

        public bool TryDebit(double amount, string reason, out WalletTransactionRecord transaction, string plotId = "", string idempotencyKey = "")
        {
            transaction = null;
            if (amount < 0 || double.IsNaN(amount) || double.IsInfinity(amount)) return false;

            double before = CashBalance;
            if (activeMode != GameModeType.FreeBuild)
            {
                if (CashBalance < amount) return false;
                CashBalance = Math.Round(CashBalance - amount, 2);
            }

            transaction = RecordTransaction("DEBIT", amount, before, CashBalance, reason, plotId, idempotencyKey, false);
            RecalculateTier();
            Publish();
            return true;
        }

        public void Credit(double amount, string reason, string plotId = "")
        {
            if (amount <= 0 || double.IsNaN(amount) || double.IsInfinity(amount)) return;
            double before = CashBalance;
            CashBalance = Math.Round(CashBalance + amount, 2);
            RecordTransaction("CREDIT", amount, before, CashBalance, reason, plotId, string.Empty, false);
            RecalculateTier();
            Publish();
        }

        public void RestoreLocalPrototypeWallet(double savedCash, int savedXp, IReadOnlyList<WalletTransactionRecord> savedHistory)
        {
            if (activeMode == GameModeType.Multiplayer) return; // Never overwrite multiplayer server wallet locally
            CashBalance = Math.Round(Math.Max(0.0, savedCash), 2);
            PlayerXp = Math.Max(0, savedXp);
            _transactions.Clear();
            if (savedHistory != null)
            {
                for (int i = 0; i < savedHistory.Count; i++)
                {
                    if (savedHistory[i] != null) _transactions.Add(savedHistory[i]);
                }
            }
            RecalculateTier();
            Publish();
        }

        public void ApplyServerSnapshot(double authoritativeCash, int authoritativeCreditScore, int authoritativeXp)
        {
            CashBalance = Math.Round(authoritativeCash, 2);
            CreditScore = Mathf.Clamp(authoritativeCreditScore, 300, 900);
            PlayerXp = Math.Max(0, authoritativeXp);
            RecalculateTier();
            Publish();
        }

        public void AdjustCreditScore(int delta)
        {
            CreditScore = Mathf.Clamp(CreditScore + delta, 300, 900);
            Publish();
        }

        public void AddPlayerXp(int xp)
        {
            if (xp <= 0) return;
            PlayerXp += xp;
            Publish();
        }

        public void RegisterCompletedBuilding(double assetValue)
        {
            CompletedBuildings++;
            TotalPropertyAssetsValue = Math.Round(TotalPropertyAssetsValue + assetValue, 2);
            AddPlayerXp(250);
            RecalculateTier();
            Publish();
        }

        public void UpdatePropertyAssetTotal(double totalAssetsValue)
        {
            TotalPropertyAssetsValue = Math.Round(Math.Max(0, totalAssetsValue), 2);
            RecalculateTier();
            Publish();
        }

        private WalletTransactionRecord RecordTransaction(string type, double amount, double before, double after, string reason,
            string plotId, string idempotencyKey, bool authoritativeServer)
        {
            var tx = new WalletTransactionRecord
            {
                transactionId = $"TX-{DateTime.UtcNow:yyyyMMddHHmmss}-{UnityEngine.Random.Range(1000, 9999)}",
                type = type,
                amount = Math.Round(amount, 2),
                balanceBefore = Math.Round(before, 2),
                balanceAfter = Math.Round(after, 2),
                reason = string.IsNullOrEmpty(reason) ? "Transaction" : reason,
                plotId = plotId ?? string.Empty,
                idempotencyKey = idempotencyKey ?? string.Empty,
                timestampUtc = DateTime.UtcNow.ToString("O"),
                isAuthoritativeServer = authoritativeServer
            };
            _transactions.Add(tx);
            return tx;
        }

        private void RecalculateTier()
        {
            CurrentTier = EconomyMath.EvaluateCompanyTier(CompletedBuildings, CashBalance + TotalPropertyAssetsValue);
        }

        private void Publish()
        {
            EventBus.Publish(new EconomyChangedEvent(CashBalance, CreditScore, CurrentTier));
        }
    }
}
