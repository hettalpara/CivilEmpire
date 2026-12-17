using System;
using CivilEmpire.Banking;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase9BankingFinanceTests
    {
        private const string TestFinanceSlot = "test_phase9_banking_edit";

        [TearDown]
        public void Cleanup()
        {
            new BankingFinanceSaveService().Delete(TestFinanceSlot);
        }

        [Test]
        public void BankSetupEligibilityLoanApprovalRejectionAndDuplicatePrevention_Work()
        {
            var host = new GameObject("EditBankHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var bank = host.AddComponent<BankingManager>();
                bank.ConfigureSaveSlotForTests(TestFinanceSlot, false);

                Assert.AreEqual(6, bank.Banks.Count);
                foreach (var b in bank.Banks)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(b.bankId));
                    Assert.IsFalse(string.IsNullOrEmpty(b.customerServiceNpcName));
                }

                // Offer comparison ranks eligible offers cleanly
                var offers = bank.CompareLoanOffers(LoanProductType.ConstructionLoan, 60_000, 24);
                Assert.AreEqual(6, offers.Count);

                // Sovereign Guild requires 760 credit -> rejected cleanly for 640 starter score
                Assert.IsFalse(bank.TrySubmitAndReviewApplication(
                    "sovereign_guild", LoanProductType.ConstructionLoan, 200_000, 24, string.Empty, "KEY-REJ-1",
                    out var rejApp, out var rejLoan, out string rejMsg));
                Assert.AreEqual(LoanApplicationStatus.Rejected, rejApp.status);
                Assert.IsNull(rejLoan);
                StringAssert.Contains("credit score", rejMsg.ToLowerInvariant());

                // Apex Civic approves eligible loan & disburses exactly (principal - fee) once
                double cashBefore = eco.CashBalance;
                Assert.IsTrue(bank.TrySubmitAndReviewApplication(
                    "apex_civic", LoanProductType.LandPurchaseLoan, 50_000, 12, "PLOT-RES-01", "KEY-APP-1",
                    out var okApp, out var loan, out string okMsg), okMsg);
                Assert.AreEqual(LoanApplicationStatus.Disbursed, okApp.status);
                Assert.IsNotNull(loan);
                Assert.AreEqual(12, bank.RepaymentSchedule.Count);
                Assert.AreEqual(1, bank.Agreements.Count);
                Assert.AreEqual(cashBefore + (50_000 - okApp.processingFee), eco.CashBalance, 0.01);

                // Duplicate application with same idempotency key is strictly rejected
                Assert.IsFalse(bank.TrySubmitAndReviewApplication(
                    "apex_civic", LoanProductType.LandPurchaseLoan, 50_000, 12, "PLOT-RES-01", "KEY-APP-1",
                    out _, out _, out string dupMsg));
                StringAssert.Contains("duplicate", dupMsg.ToLowerInvariant());
                Assert.AreEqual(cashBefore + (50_000 - okApp.processingFee), eco.CashBalance, 0.01);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void EmiRepaymentPartialPrepayEarlyClosureLateFeesAndCreditScore_Work()
        {
            var host = new GameObject("EditEmiHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var bank = host.AddComponent<BankingManager>();
                bank.ConfigureSaveSlotForTests(TestFinanceSlot, false);

                Assert.IsTrue(bank.TrySubmitAndReviewApplication(
                    "apex_civic", LoanProductType.ConstructionLoan, 40_000, 12, "PLOT-RES-01", "KEY-EMI-1",
                    out _, out var loan, out _));

                int scoreBefore = eco.CreditScore;
                Assert.IsTrue(bank.TryPayNextDueEmi(loan.loanId, "EMI-PAY-1", out _));
                Assert.Greater(eco.CreditScore, scoreBefore);
                Assert.Less(loan.remainingPrincipal, 40_000);

                // Duplicate EMI key blocked
                double balAfterFirst = eco.CashBalance;
                Assert.IsFalse(bank.TryPayNextDueEmi(loan.loanId, "EMI-PAY-1", out _));
                Assert.AreEqual(balAfterFirst, eco.CashBalance, 0.01);

                // Partial repayment lowers remaining principal & boosts credit score
                double remBeforePart = loan.remainingPrincipal;
                Assert.IsTrue(bank.TryMakePartialRepayment(loan.loanId, 5_000, "PART-1", out _));
                Assert.Less(loan.remainingPrincipal, remBeforePart);

                // Trigger missed EMI -> GracePeriod first -> Delinquent with late fee & recovery notice
                eco.TryDebit(eco.CashBalance, "Drain cash for default test");
                bank.ProcessAllDueEmis();
                Assert.AreEqual(LoanStatus.GracePeriod, loan.status);
                bank.ProcessAllDueEmis();
                Assert.AreEqual(LoanStatus.Delinquent, loan.status);
                Assert.Greater(loan.lateFeesDue, 0.0);
                Assert.GreaterOrEqual(bank.RecoveryNotices.Count, 2);

                // Fund wallet & close loan early (settles remainingPrincipal + lateFeesDue)
                eco.Credit(60_000, "Refill cash");
                Assert.IsTrue(bank.TryCloseLoanEarly(loan.loanId, "CLOSE-1", out _));
                Assert.IsTrue(loan.isClosed);
                Assert.AreEqual(0.0, loan.remainingPrincipal, 0.01);
                Assert.AreEqual(0.0, loan.lateFeesDue, 0.01);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void FinancialStatementsAndSaveReload_RoundTripCleanly()
        {
            var host = new GameObject("EditFinSaveHost");
            try
            {
                var eco = host.AddComponent<PlayerEconomyManager>();
                eco.ResetForMode(GameModeType.Career);
                var bank = host.AddComponent<BankingManager>();
                bank.ConfigureSaveSlotForTests(TestFinanceSlot, false);

                eco.TryDebit(12_000, "Material Purchase: 100x Bricks");
                eco.TryDebit(3_500, "Worker Wage: Tariq");
                Assert.IsTrue(bank.TrySubmitAndReviewApplication(
                    "apex_civic", LoanProductType.EquipmentLoan, 30_000, 12, string.Empty, "KEY-FIN-1",
                    out _, out var loan, out _));

                var snap = bank.GenerateFinancialStatement(FinancialDateFilter.Today, saveSnapshot: true);
                Assert.Greater(snap.materialPurchasesCost, 0.0);
                Assert.Greater(snap.workerSalariesCost, 0.0);
                Assert.Greater(snap.outstandingLiabilities, 0.0);
                Assert.AreEqual(1, bank.SavedStatements.Count);

                Assert.IsTrue(bank.SaveFinanceState(TestFinanceSlot));

                var host2 = new GameObject("EditFinSaveHost2");
                try
                {
                    host2.AddComponent<PlayerEconomyManager>().ResetForMode(GameModeType.Career);
                    var bank2 = host2.AddComponent<BankingManager>();
                    Assert.IsTrue(bank2.LoadFinanceState(TestFinanceSlot));

                    Assert.AreEqual(1, bank2.ActiveLoans.Count);
                    Assert.AreEqual(loan.loanId, bank2.ActiveLoans[0].loanId);
                    Assert.AreEqual(1, bank2.Applications.Count);
                    Assert.AreEqual(1, bank2.Agreements.Count);
                    Assert.AreEqual(12, bank2.RepaymentSchedule.Count);
                    Assert.AreEqual(1, bank2.SavedStatements.Count);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(host2);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
