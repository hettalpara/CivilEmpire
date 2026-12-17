using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Banking
{
    [Serializable]
    public sealed class PlayerCreditProfile
    {
        public const string FictionalNotice =
            "Fictional in-game credit profile — for gameplay simulation only, not real credit bureau data.";

        public int creditScore = 640;
        public int completedProjects;
        public int onTimeRepayments;
        public int lateRepayments;
        public int missedRepayments;
        public double outstandingLoanAmount;
        public double estimatedMonthlyIncome;
        public double estimatedMonthlyExpenses;
        public double availableCreditLimit = 250000.0;
        public string eligibilityStatus = "Standard";
    }

    [Serializable]
    public sealed class LoanApplicationRecord
    {
        public string applicationId;
        public string idempotencyKey;
        public string bankId;
        public string bankName;
        public LoanProductType productType;
        public double requestedAmount;
        public int durationMonths;
        public double interestRatePercent;
        public double processingFee;
        public double estimatedMonthlyEmi;
        public string collateralPlotId = string.Empty;
        public LoanApplicationStatus status = LoanApplicationStatus.Submitted;
        public string reviewingOfficerName = "Elena Vance";
        public string decisionReason = string.Empty;
        public string linkedLoanId = string.Empty;
        public string submittedUtc = string.Empty;
    }

    [Serializable]
    public sealed class LoanAgreement
    {
        public string agreementId;
        public string loanId;
        public string bankName;
        public LoanProductType productType;
        public double principal;
        public double annualInterestPercent;
        public double processingFee;
        public int totalMonths;
        public double monthlyEmi;
        public string collateralPlotId = string.Empty;
        public string signedUtc = string.Empty;
        public string termsSummary;
    }

    [Serializable]
    public sealed class EmiScheduleEntry
    {
        public string installmentKey;
        public string loanId;
        public int installmentNumber;
        public int dueCycleIndex;
        public double principalPart;
        public double interestPart;
        public double totalDue;
        public double lateFeeAdded;
        public double amountPaid;
        public bool isPaid;
        public bool isLate;
        public string paidUtc = string.Empty;
    }

    [Serializable]
    public sealed class EmiPaymentRecord
    {
        public string paymentId;
        public string loanId;
        public string bankName;
        public string installmentKey;
        public string paymentType; // "EMI", "Partial", "EarlyClosure"
        public double amount;
        public double remainingBalanceAfter;
        public string paidUtc;
    }

    [Serializable]
    public sealed class LoanRecoveryNotice
    {
        public string noticeId;
        public string loanId;
        public string bankName;
        public int missedInstallments;
        public double lateFeesAssessed;
        public string severity = "GracePeriod"; // GracePeriod, Delinquent, Default
        public string message;
        public string issuedUtc;
    }

    [Serializable]
    public sealed class FinancialStatementSnapshot
    {
        public string statementId;
        public FinancialDateFilter filter;
        public string rangeLabel;
        public string generatedUtc;
        public double walletBalance;
        public double totalPropertyValue;
        public double materialsYardValue;
        public double equipmentAssetsValue;
        public double totalAssets;
        public double outstandingLiabilities;
        public double netWorth;
        public double periodIncome;
        public double periodExpenses;
        public double netProfitLoss;
        public double materialPurchasesCost;
        public double workerSalariesCost;
        public double equipmentRentalCost;
        public double loanRepaymentsCost;
        public double constructionProjectExpenses;
        public double rentalIncomeTotal;
        public double propertySalesIncome;
    }

    [Serializable]
    public sealed class PropertyValuationSnapshot
    {
        public const string FictionalValuationNotice =
            "Fictional in-game estimated property valuation — not a real-world appraisal.";

        public string snapshotId;
        public string plotId;
        public string buildingName;
        public ZoneType zone;
        public float areaSqm;
        public float builtUpAreaSqm;
        public int floors;
        public float constructionQuality01;
        public float finishingQuality01;
        public float facilitiesScore01;
        public float marketConditionMultiplier = 1.0f;
        public double landValue;
        public double structureValue;
        public double totalEstimatedValue;
        public string evaluatedUtc;
    }

    [Serializable]
    public sealed class PropertyRentalAgreement
    {
        public string agreementId;
        public string plotId;
        public string buildingName;
        public string tenantName;
        public string tenantBusiness;
        public double monthlyRent;
        public int startCycleIndex;
        public int lastCollectedCycleIndex;
        public double totalRentCollected;
        public bool isActive = true;
        public string startedUtc;
    }

    [Serializable]
    public sealed class BankingFinanceSaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string savedUtc = string.Empty;
        public int currentCycleIndex = 1;
        public int creditScoreSnapshot = 640;
        public int onTimeRepayments;
        public int lateRepayments;
        public int missedRepayments;
        public int businessReputationScore = 50;
        public double totalRentalIncomeCollected;
        public bool autoPayEmis = true;
        public List<LoanApplicationRecord> applications = new();
        public List<LoanAgreement> agreements = new();
        public List<LoanContract> loans = new();
        public List<EmiScheduleEntry> schedules = new();
        public List<EmiPaymentRecord> paymentHistory = new();
        public List<LoanRecoveryNotice> recoveryNotices = new();
        public List<string> processedApplicationKeys = new();
        public List<string> settledPaymentKeys = new();
        public List<PropertyValuationSnapshot> valuationHistory = new();
        public List<PropertyRentalAgreement> rentalAgreements = new();
        public List<string> settledRentKeys = new();
        public List<FinancialStatementSnapshot> statements = new();
    }

    public sealed class BankingFinanceSaveService
    {
        public const string DefaultSlotName = "civil_empire_banking_finance";
        private readonly LocalSaveService _io = new();

        public bool Save(BankingFinanceSaveData data, string slotName = DefaultSlotName)
        {
            if (data == null) return false;
            data.saveVersion = BankingFinanceSaveData.CurrentSchemaVersion;
            data.savedUtc = DateTime.UtcNow.ToString("O");
            _io.SaveJson(slotName, JsonUtility.ToJson(data, true));
            return true;
        }

        public bool TryLoad(out BankingFinanceSaveData data, string slotName = DefaultSlotName)
        {
            if (!_io.TryLoadJson(slotName, out string json) || string.IsNullOrEmpty(json))
            {
                data = new BankingFinanceSaveData();
                return false;
            }
            data = JsonUtility.FromJson<BankingFinanceSaveData>(json);
            if (data == null || data.saveVersion <= 0)
            {
                data = new BankingFinanceSaveData();
                return false;
            }
            data.applications ??= new List<LoanApplicationRecord>();
            data.agreements ??= new List<LoanAgreement>();
            data.loans ??= new List<LoanContract>();
            data.schedules ??= new List<EmiScheduleEntry>();
            data.paymentHistory ??= new List<EmiPaymentRecord>();
            data.recoveryNotices ??= new List<LoanRecoveryNotice>();
            data.processedApplicationKeys ??= new List<string>();
            data.settledPaymentKeys ??= new List<string>();
            data.valuationHistory ??= new List<PropertyValuationSnapshot>();
            data.rentalAgreements ??= new List<PropertyRentalAgreement>();
            data.settledRentKeys ??= new List<string>();
            data.statements ??= new List<FinancialStatementSnapshot>();
            return true;
        }

        public void Delete(string slotName = DefaultSlotName) => _io.DeleteSlot(slotName);
    }
}
