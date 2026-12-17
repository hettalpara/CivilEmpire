using System;

namespace CivilEmpire.Core
{
    /// <summary>
    /// Deterministic domain calculations shared across gameplay & unit tests.
    /// Server remains final authority for persisted transactions.
    /// </summary>
    public static class EconomyMath
    {
        public const int BaseFreeWorkerSlots = 4;
        public const int MaxWorkerSlots = 12;

        public static double CalculateMonthlyEmi(double principal, double annualRatePercent, int months)
        {
            if (principal <= 0 || months <= 0) return 0;
            if (annualRatePercent <= 0) return Math.Round(principal / months, 2);

            double r = annualRatePercent / 12.0 / 100.0;
            double factor = Math.Pow(1.0 + r, months);
            double emi = principal * (r * factor) / (factor - 1.0);
            return Math.Round(emi, 2);
        }

        public static int CalculateWorkerLevel(int xp)
        {
            if (xp <= 0) return 1;
            // Level 1 = 0..99, Level 2 = 100..299, Level 3 = 300..599, ...
            int level = 1;
            int threshold = 100;
            int remaining = xp;
            while (remaining >= threshold && level < 50)
            {
                remaining -= threshold;
                level++;
                threshold += 100;
            }
            return level;
        }

        public static int XpRequiredForNextLevel(int currentLevel)
        {
            return Math.Max(100, currentLevel * 100);
        }

        public static float WorkerSpeedMultiplier(int level)
        {
            return 1.0f + (Math.Max(1, level) - 1) * 0.08f;
        }

        public static double CalculatePropertyMarketValue(
            double landCost,
            double materialCostSpent,
            int floors,
            ZoneType zone,
            float inspectionQuality01)
        {
            double zoneMultiplier = zone switch
            {
                ZoneType.Residential => 1.32,
                ZoneType.Commercial => 1.48,
                ZoneType.Industrial => 1.40,
                ZoneType.Agricultural => 1.24,
                ZoneType.MixedUse => 1.44,
                _ => 1.30
            };

            double floorBonus = 1.0 + Math.Max(0, floors - 1) * 0.14;
            double qualityFactor = 0.85 + Math.Clamp(inspectionQuality01, 0f, 1f) * 0.35;
            return Math.Round((landCost + materialCostSpent * zoneMultiplier) * floorBonus * qualityFactor, 2);
        }

        public static double CalculateMonthlyRent(double propertyValue, ZoneType zone)
        {
            double yieldRate = zone switch
            {
                ZoneType.Residential => 0.012,
                ZoneType.Commercial => 0.018,
                ZoneType.Industrial => 0.015,
                ZoneType.Agricultural => 0.010,
                ZoneType.MixedUse => 0.016,
                _ => 0.012
            };
            return Math.Round(propertyValue * yieldRate, 2);
        }

        public static CompanyTier EvaluateCompanyTier(int completedBuildings, double netWorth)
        {
            if (completedBuildings >= 10 && netWorth >= 2_500_000) return CompanyTier.CivilEmpireConglomerate;
            if (completedBuildings >= 5 && netWorth >= 850_000) return CompanyTier.RegionalDeveloper;
            if (completedBuildings >= 2 && netWorth >= 300_000) return CompanyTier.LocalBuilder;
            return CompanyTier.SoloContractor;
        }
    }
}
