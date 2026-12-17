using System;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Economy
{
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
    /// Tracks company finances, credit score, career/free-build mode, and expansion tier.
    /// Synchronizes authoritative deltas with NestJS backend when online.
    /// </summary>
    public sealed class PlayerEconomyManager : MonoBehaviour
    {
        [SerializeField] private GameModeType activeMode = GameModeType.Career;
        [SerializeField] private double startingCash = 150000.0;
        [SerializeField] private int startingCreditScore = 640;

        public GameModeType ActiveMode => activeMode;
        public double CashBalance { get; private set; }
        public int CreditScore { get; private set; }
        public int PlayerXp { get; private set; }
        public int CompletedBuildings { get; private set; }
        public double TotalPropertyAssetsValue { get; private set; }
        public CompanyTier CurrentTier { get; private set; } = CompanyTier.SoloContractor;
        public string CompanyName { get; private set; } = "Civil Empire Builders";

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
            if (amount < 0) return false;
            if (activeMode != GameModeType.FreeBuild)
            {
                if (CashBalance < amount) return false;
                CashBalance = Math.Round(CashBalance - amount, 2);
            }
            Publish();
            return true;
        }

        public void Credit(double amount, string reason)
        {
            if (amount <= 0) return;
            CashBalance = Math.Round(CashBalance + amount, 2);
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
