using CivilEmpire.Architecture;
using CivilEmpire.Core;
using NUnit.Framework;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class EconomyAndDomainTests
    {
        [Test]
        public void MonthlyEmi_MatchesStandardAmortization()
        {
            // $100,000 at 6% APR for 12 months => ~$8,606.64
            double emi = EconomyMath.CalculateMonthlyEmi(100_000, 6.0, 12);
            Assert.That(emi, Is.InRange(8606.60, 8606.70));
        }

        [Test]
        public void WorkerLevelProgression_IncreasesSpeedMultiplier()
        {
            Assert.AreEqual(1, EconomyMath.CalculateWorkerLevel(0));
            Assert.AreEqual(2, EconomyMath.CalculateWorkerLevel(100));
            Assert.AreEqual(3, EconomyMath.CalculateWorkerLevel(300));
            Assert.Greater(EconomyMath.WorkerSpeedMultiplier(5), EconomyMath.WorkerSpeedMultiplier(1));
        }

        [Test]
        public void BlueprintValidation_ChecksDoorsWallsAndZoningFloors()
        {
            var bp = new FloorPlanBlueprint();
            bp.GenerateStarterLayout(ZoneType.Residential, 2);
            Assert.IsTrue(bp.Validate(4, out _));
            Assert.IsFalse(bp.Validate(1, out _));
        }

        [Test]
        public void PropertyValuation_CommercialYieldsHigherThanResidential()
        {
            double res = EconomyMath.CalculatePropertyMarketValue(40000, 30000, 2, ZoneType.Residential, 0.9f);
            double com = EconomyMath.CalculatePropertyMarketValue(40000, 30000, 2, ZoneType.Commercial, 0.9f);
            Assert.Greater(com, res);
            Assert.Greater(EconomyMath.CalculateMonthlyRent(com, ZoneType.Commercial),
                EconomyMath.CalculateMonthlyRent(res, ZoneType.Residential));
        }
    }
}
