using System;
using System.Collections.Generic;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Market;
using CivilEmpire.Property;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Banking
{
    public readonly struct LoansUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class BankProfile
    {
        public string bankId;
        public string bankName;
        public string badgeCode = "BNK";
        public string logoColorHex = "#2563EB";
        public string branchLocation = "Main Civic Boulevard";
        public string specialty;
        public double annualInterestRatePercent;
        public double processingFeePercent = 1.0;
        public double maxLoanAmount;
        public int maxTenorMonths;
        public int[] durationOptionsMonths = new[] { 6, 12, 24, 36 };
        public int minCreditScore;
        public string customerServiceNpcName = "Evelyn Brooks";
        public string customerServiceNpcRole = "Senior Loan Officer";
    }

    [Serializable]
    public sealed class LoanContract
    {
        public string loanId;
        public string agreementId = string.Empty;
        public string bankId;
        public string bankName;
        public LoanProductType productType = LoanProductType.ConstructionLoan;
        public double principal;
        public double annualInterestRate;
        public double processingFeePaid;
        public int totalMonths;
        public int remainingMonths;
        public double monthlyEmi;
        public double remainingPrincipal;
        public double lateFeesDue;
        public double totalPaidToDate;
        public int missedPayments;
        public int graceCyclesRemaining = 1;
        public bool autoPayEnabled = true;
        public bool isClosed;
        public LoanStatus status = LoanStatus.Active;
        public string collateralPlotId = string.Empty;
        public string startUtc = string.Empty;
    }

    public sealed class LoanOfferQuote
    {
        public BankProfile Bank;
        public LoanProductType ProductType;
        public double EffectiveApr;
        public double ProcessingFee;
        public double MonthlyEmi;
        public bool IsEligible;
        public string EligibilityReason;
    }

    /// <summary>
    /// Phase 9 Complete Banking, Credit Bureau, 5-Product Loan Marketplace, EMI & Default Engine,
    /// and Centralized Financial Statements Analytics (reusing PlayerEconomyManager without duplication).
    /// </summary>
    public sealed class BankingManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private float emiCycleSeconds = 60f;
        [SerializeField] private bool autoSaveChanges;

        private readonly List<BankProfile> _banks = new();
        private readonly List<LoanContract> _activeLoans = new();
        private readonly List<LoanApplicationRecord> _applications = new();
        private readonly List<LoanAgreement> _agreements = new();
        private readonly List<EmiScheduleEntry> _schedules = new();
        private readonly List<EmiPaymentRecord> _paymentHistory = new();
        private readonly List<LoanRecoveryNotice> _recoveryNotices = new();
        private readonly List<FinancialStatementSnapshot> _statements = new();
        private readonly HashSet<string> _processedApplicationKeys = new();
        private readonly HashSet<string> _settledPaymentKeys = new();

        private BankingFinanceSaveService _saveService;
        private string _activeSaveSlot = BankingFinanceSaveService.DefaultSlotName;
        private float _emiTimer;
        private int _currentCycleIndex = 1;
        private int _onTimeRepayments;
        private int _lateRepayments;
        private int _missedRepayments;
        private bool _autoPayEmis = true;
        private bool _initialized;

        public IReadOnlyList<BankProfile> Banks { get { EnsureInitialized(); return _banks; } }
        public IReadOnlyList<LoanContract> ActiveLoans { get { EnsureInitialized(); return _activeLoans; } }
        public IReadOnlyList<LoanApplicationRecord> Applications => _applications;
        public IReadOnlyList<LoanAgreement> Agreements => _agreements;
        public IReadOnlyList<EmiScheduleEntry> RepaymentSchedule => _schedules;
        public IReadOnlyList<EmiPaymentRecord> PaymentHistory => _paymentHistory;
        public IReadOnlyList<LoanRecoveryNotice> RecoveryNotices => _recoveryNotices;
        public IReadOnlyList<FinancialStatementSnapshot> SavedStatements => _statements;
        public int CurrentCycleIndex => _currentCycleIndex;
        public bool AutoPayEmis { get => _autoPayEmis; set => _autoPayEmis = value; }

        private void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            _saveService ??= new BankingFinanceSaveService();
            if (!_initialized)
            {
                _initialized = true;
                SeedSixBanks();
            }
        }

        private void Update()
        {
            EnsureInitialized();
            if (economy == null || economy.ActiveMode == GameModeType.FreeBuild || _activeLoans.Count == 0) return;

            _emiTimer += Time.deltaTime;
            if (_emiTimer >= emiCycleSeconds)
            {
                _emiTimer = 0f;
                if (_autoPayEmis) ProcessAllDueEmis();
            }
        }

        public void ConfigureSaveSlotForTests(string slotName, bool enableAutoSave = false)
        {
            EnsureInitialized();
            if (!string.IsNullOrWhiteSpace(slotName)) _activeSaveSlot = slotName;
            autoSaveChanges = enableAutoSave;
        }

        public PlayerCreditProfile GetCreditProfile()
        {
            EnsureInitialized();
            int score = economy != null ? economy.CreditScore : 640;
            int completed = economy != null ? economy.CompletedBuildings : 0;

            double outstanding = 0.0;
            double totalMonthlyEmis = 0.0;
            for (int i = 0; i < _activeLoans.Count; i++)
            {
                if (_activeLoans[i].isClosed) continue;
                outstanding += _activeLoans[i].remainingPrincipal + _activeLoans[i].lateFeesDue;
                totalMonthlyEmis += _activeLoans[i].monthlyEmi;
            }

            var st = GenerateFinancialStatement(FinancialDateFilter.ThisMonth);
            double limit = Math.Round(Math.Max(50000.0, (score - 350) * 1800.0 + completed * 125000.0), 0);
            string tier = score switch
            {
                >= 740 => "Prime (Tier A)",
                >= 620 => "Standard (Tier B)",
                >= 500 => "Subprime (Tier C)",
                _ => "High Risk (Restricted)"
            };

            return new PlayerCreditProfile
            {
                creditScore = score,
                completedProjects = completed,
                onTimeRepayments = _onTimeRepayments,
                lateRepayments = _lateRepayments,
                missedRepayments = _missedRepayments,
                outstandingLoanAmount = Math.Round(outstanding, 2),
                estimatedMonthlyIncome = Math.Round(Math.Max(st.periodIncome, st.rentalIncomeTotal), 2),
                estimatedMonthlyExpenses = Math.Round(totalMonthlyEmis + st.workerSalariesCost, 2),
                availableCreditLimit = Math.Round(Math.Max(0.0, limit - outstanding), 2),
                eligibilityStatus = tier
            };
        }

        public double GetEffectiveApr(BankProfile bank, LoanProductType product)
        {
            if (bank == null) return 8.0;
            double adj = product switch
            {
                LoanProductType.LandPurchaseLoan => -0.4,
                LoanProductType.ConstructionLoan => 0.0,
                LoanProductType.EquipmentLoan => +0.6,
                LoanProductType.BusinessExpansionLoan => -0.2,
                LoanProductType.EmergencyWorkingCapitalLoan => +2.1,
                _ => 0.0
            };
            return Math.Round(Math.Max(3.5, bank.annualInterestRatePercent + adj), 2);
        }

        public int GetRequiredMinScore(BankProfile bank, LoanProductType product)
        {
            if (bank == null) return 550;
            int delta = product switch
            {
                LoanProductType.EmergencyWorkingCapitalLoan => -40,
                LoanProductType.BusinessExpansionLoan => +25,
                _ => 0
            };
            return Mathf.Clamp(bank.minCreditScore + delta, 350, 850);
        }

        public List<LoanOfferQuote> CompareLoanOffers(LoanProductType product, double amount, int durationMonths)
        {
            EnsureInitialized();
            var list = new List<LoanOfferQuote>();
            var prof = GetCreditProfile();

            for (int i = 0; i < _banks.Count; i++)
            {
                var b = _banks[i];
                double apr = GetEffectiveApr(b, product);
                double fee = Math.Round(amount * (b.processingFeePercent / 100.0), 2);
                double emi = amount > 0 && durationMonths > 0 ? EconomyMath.CalculateMonthlyEmi(amount, apr, durationMonths) : 0;
                bool ok = CheckEligibility(b, product, amount, durationMonths, prof, out string reason);
                list.Add(new LoanOfferQuote
                {
                    Bank = b,
                    ProductType = product,
                    EffectiveApr = apr,
                    ProcessingFee = fee,
                    MonthlyEmi = emi,
                    IsEligible = ok,
                    EligibilityReason = reason
                });
            }

            list.Sort((a, b) =>
            {
                if (a.IsEligible != b.IsEligible) return a.IsEligible ? -1 : 1;
                return a.EffectiveApr.CompareTo(b.EffectiveApr);
            });
            return list;
        }

        public bool TryTakeLoan(string bankId, double amount, int months, out LoanContract createdLoan, out string error)
        {
            string key = $"DIRECT-{bankId}-{DateTime.UtcNow.Ticks}";
            return TrySubmitAndReviewApplication(bankId, LoanProductType.ConstructionLoan, amount, months, string.Empty, key, out _, out createdLoan, out error);
        }

        public bool TrySubmitAndReviewApplication(
            string bankId,
            LoanProductType productType,
            double requestedAmount,
            int durationMonths,
            string collateralPlotId,
            string idempotencyKey,
            out LoanApplicationRecord application,
            out LoanContract createdLoan,
            out string message)
        {
            EnsureInitialized();
            application = null;
            createdLoan = null;
            message = string.Empty;

            if (economy == null)
            {
                message = "Economy service unavailable.";
                return false;
            }

            BankProfile bank = GetBank(bankId);
            if (bank == null)
            {
                message = "Bank not found.";
                return false;
            }

            string normalizedKey = string.IsNullOrWhiteSpace(idempotencyKey)
                ? $"APP-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}"
                : idempotencyKey.Trim();

            if (_processedApplicationKeys.Contains(normalizedKey))
            {
                message = $"Duplicate loan application blocked for key '{normalizedKey}'.";
                return false;
            }

            var profile = GetCreditProfile();
            double apr = GetEffectiveApr(bank, productType);
            double fee = Math.Round(Math.Max(0, requestedAmount) * (bank.processingFeePercent / 100.0), 2);
            double emi = requestedAmount > 0 && durationMonths > 0
                ? EconomyMath.CalculateMonthlyEmi(requestedAmount, apr, durationMonths)
                : 0.0;

            bool eligible = CheckEligibility(bank, productType, requestedAmount, durationMonths, profile, out string reason);

            application = new LoanApplicationRecord
            {
                applicationId = $"APP-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                idempotencyKey = normalizedKey,
                bankId = bank.bankId,
                bankName = bank.bankName,
                productType = productType,
                requestedAmount = Math.Round(requestedAmount, 2),
                durationMonths = durationMonths,
                interestRatePercent = apr,
                processingFee = fee,
                estimatedMonthlyEmi = emi,
                collateralPlotId = collateralPlotId ?? string.Empty,
                status = eligible ? LoanApplicationStatus.Disbursed : LoanApplicationStatus.Rejected,
                reviewingOfficerName = bank.customerServiceNpcName,
                decisionReason = eligible ? $"Approved by {bank.customerServiceNpcName}" : reason,
                submittedUtc = DateTime.UtcNow.ToString("O")
            };
            _applications.Add(application);
            _processedApplicationKeys.Add(normalizedKey);

            if (!eligible)
            {
                message = reason;
                if (autoSaveChanges) SaveFinanceState();
                EventBus.Publish(new LoansUpdatedEvent());
                return false;
            }

            string loanId = $"LN-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            string agrId = $"AGR-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            createdLoan = new LoanContract
            {
                loanId = loanId,
                agreementId = agrId,
                bankId = bank.bankId,
                bankName = bank.bankName,
                productType = productType,
                principal = Math.Round(requestedAmount, 2),
                annualInterestRate = apr,
                processingFeePaid = fee,
                totalMonths = durationMonths,
                remainingMonths = durationMonths,
                monthlyEmi = emi,
                remainingPrincipal = Math.Round(requestedAmount, 2),
                lateFeesDue = 0.0,
                totalPaidToDate = 0.0,
                missedPayments = 0,
                graceCyclesRemaining = 1,
                autoPayEnabled = true,
                isClosed = false,
                status = LoanStatus.Active,
                collateralPlotId = collateralPlotId ?? string.Empty,
                startUtc = DateTime.UtcNow.ToString("O")
            };

            application.linkedLoanId = loanId;
            _activeLoans.Add(createdLoan);

            _agreements.Add(new LoanAgreement
            {
                agreementId = agrId,
                loanId = loanId,
                bankName = bank.bankName,
                productType = productType,
                principal = createdLoan.principal,
                annualInterestPercent = apr,
                processingFee = fee,
                totalMonths = durationMonths,
                monthlyEmi = emi,
                collateralPlotId = collateralPlotId ?? string.Empty,
                signedUtc = DateTime.UtcNow.ToString("O"),
                termsSummary = $"Fictional game loan: {productType} of ${createdLoan.principal:N0} @ {apr:F1}% APR for {durationMonths} cycles."
            });

            BuildAmortizationSchedule(createdLoan);

            double netDisbursement = Math.Round(Math.Max(0.0, requestedAmount - fee), 2);
            if (fee > 0)
            {
                // Credit net disbursed principal cleanly (single credit transaction for transparency)
                economy.Credit(netDisbursement, $"Loan Disbursed ({productType}, fee ${fee:N0}): {bank.bankName}", collateralPlotId ?? string.Empty);
            }
            else
            {
                economy.Credit(createdLoan.principal, $"Loan Disbursed: {bank.bankName}", collateralPlotId ?? string.Empty);
            }

            if (autoSaveChanges) SaveFinanceState();
            EventBus.Publish(new LoansUpdatedEvent());
            message = $"Approved! Disbursed ${netDisbursement:N0} ({bank.bankName}) — Loan {loanId}.";
            return true;
        }

        public bool TryPayNextDueEmi(string loanId, string paymentKey, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            var loan = _activeLoans.Find(l => l.loanId == loanId);
            if (loan == null)
            {
                message = "Loan not found.";
                return false;
            }
            if (loan.isClosed)
            {
                message = "Loan is already closed.";
                return false;
            }

            EmiScheduleEntry nextEntry = _schedules.Find(s => s.loanId == loanId && !s.isPaid);
            string key = string.IsNullOrWhiteSpace(paymentKey)
                ? (nextEntry != null ? nextEntry.installmentKey : $"{loanId}-C{_currentCycleIndex}")
                : paymentKey.Trim();

            if (_settledPaymentKeys.Contains(key))
            {
                message = $"Duplicate EMI payment blocked for key '{key}'.";
                return false;
            }

            double lateDue = loan.lateFeesDue;
            double dueAmount = nextEntry != null
                ? Math.Round(Math.Min(loan.remainingPrincipal + nextEntry.interestPart, nextEntry.totalDue) + lateDue, 2)
                : Math.Round(loan.monthlyEmi + lateDue, 2);

            if (economy == null || !economy.TryDebit(dueAmount, $"EMI Payment ({loan.bankName})", out _, loan.collateralPlotId, key))
            {
                message = $"Insufficient funds for EMI payment (${dueAmount:N2}).";
                return false;
            }

            _settledPaymentKeys.Add(key);
            double interest = nextEntry != null
                ? nextEntry.interestPart
                : Math.Round(loan.remainingPrincipal * (loan.annualInterestRate / 12.0 / 100.0), 2);
            double principalComp = Math.Max(0.0, Math.Round((dueAmount - lateDue) - interest, 2));

            loan.lateFeesDue = 0.0;
            loan.remainingPrincipal = Math.Max(0.0, Math.Round(loan.remainingPrincipal - principalComp, 2));
            loan.remainingMonths = Math.Max(0, loan.remainingMonths - 1);
            loan.totalPaidToDate = Math.Round(loan.totalPaidToDate + dueAmount, 2);

            if (nextEntry != null)
            {
                nextEntry.isPaid = true;
                nextEntry.amountPaid = dueAmount;
                nextEntry.paidUtc = DateTime.UtcNow.ToString("O");
            }

            if (loan.status == LoanStatus.GracePeriod || loan.status == LoanStatus.Delinquent)
                _lateRepayments++;
            else
                _onTimeRepayments++;

            economy.AdjustCreditScore(+4);
            if (loan.remainingMonths == 0 || loan.remainingPrincipal <= 0.05)
            {
                loan.remainingPrincipal = 0.0;
                loan.remainingMonths = 0;
                loan.isClosed = true;
                loan.status = LoanStatus.ClosedPaidOff;
                economy.AdjustCreditScore(+18);
            }
            else
            {
                loan.status = LoanStatus.Active;
            }

            _paymentHistory.Add(new EmiPaymentRecord
            {
                paymentId = $"EMIP-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                loanId = loan.loanId,
                bankName = loan.bankName,
                installmentKey = key,
                paymentType = "EMI",
                amount = dueAmount,
                remainingBalanceAfter = loan.remainingPrincipal,
                paidUtc = DateTime.UtcNow.ToString("O")
            });

            if (autoSaveChanges) SaveFinanceState();
            EventBus.Publish(new LoansUpdatedEvent());
            message = $"Paid ${dueAmount:N2} EMI on {loan.loanId}. Remaining principal: ${loan.remainingPrincipal:N2}.";
            return true;
        }

        public bool TryMakePartialRepayment(string loanId, double amount, string paymentKey, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            var loan = _activeLoans.Find(l => l.loanId == loanId);
            if (loan == null || loan.isClosed)
            {
                message = "Active loan not found.";
                return false;
            }
            if (amount <= 0)
            {
                message = "Partial repayment amount must be greater than zero.";
                return false;
            }

            string key = string.IsNullOrWhiteSpace(paymentKey)
                ? $"PART-{loanId}-{DateTime.UtcNow.Ticks}"
                : paymentKey.Trim();
            if (_settledPaymentKeys.Contains(key))
            {
                message = $"Duplicate partial repayment blocked for '{key}'.";
                return false;
            }

            double payoffCap = Math.Round(loan.remainingPrincipal + loan.lateFeesDue, 2);
            double charge = Math.Round(Math.Min(amount, payoffCap), 2);
            if (economy == null || !economy.TryDebit(charge, $"Partial Loan Prepayment ({loan.bankName})", out _, loan.collateralPlotId, key))
            {
                message = $"Insufficient funds for partial repayment (${charge:N2}).";
                return false;
            }

            _settledPaymentKeys.Add(key);
            double feeClear = Math.Min(loan.lateFeesDue, charge);
            loan.lateFeesDue = Math.Round(loan.lateFeesDue - feeClear, 2);
            double principalReduction = Math.Round(charge - feeClear, 2);
            loan.remainingPrincipal = Math.Max(0.0, Math.Round(loan.remainingPrincipal - principalReduction, 2));
            loan.totalPaidToDate = Math.Round(loan.totalPaidToDate + charge, 2);

            if (loan.remainingPrincipal <= 0.05 && loan.lateFeesDue <= 0.01)
            {
                loan.remainingPrincipal = 0.0;
                loan.remainingMonths = 0;
                loan.isClosed = true;
                loan.status = LoanStatus.ClosedEarly;
                MarkRemainingSchedulePaid(loan.loanId);
                economy.AdjustCreditScore(+22);
            }
            else
            {
                loan.monthlyEmi = EconomyMath.CalculateMonthlyEmi(loan.remainingPrincipal, loan.annualInterestRate, Math.Max(1, loan.remainingMonths));
                loan.status = LoanStatus.Active;
                economy.AdjustCreditScore(+3);
            }

            _paymentHistory.Add(new EmiPaymentRecord
            {
                paymentId = $"PART-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                loanId = loan.loanId,
                bankName = loan.bankName,
                installmentKey = key,
                paymentType = "Partial",
                amount = charge,
                remainingBalanceAfter = loan.remainingPrincipal,
                paidUtc = DateTime.UtcNow.ToString("O")
            });

            if (autoSaveChanges) SaveFinanceState();
            EventBus.Publish(new LoansUpdatedEvent());
            message = $"Partial payment ${charge:N2} applied. Remaining principal: ${loan.remainingPrincipal:N2}.";
            return true;
        }

        public bool TryCloseLoanEarly(string loanId, string paymentKey, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            var loan = _activeLoans.Find(l => l.loanId == loanId && !l.isClosed);
            if (loan == null)
            {
                message = "Active loan not found.";
                return false;
            }

            string key = string.IsNullOrWhiteSpace(paymentKey)
                ? $"CLOSE-{loanId}"
                : paymentKey.Trim();
            if (_settledPaymentKeys.Contains(key))
            {
                message = $"Duplicate early closure blocked for '{key}'.";
                return false;
            }

            double payoffAmount = Math.Round(loan.remainingPrincipal + loan.lateFeesDue, 2);
            if (economy == null || !economy.TryDebit(payoffAmount, $"Early Loan Closure: {loan.bankName}", out _, loan.collateralPlotId, key))
            {
                message = $"Insufficient funds to settle loan (${payoffAmount:N2}).";
                return false;
            }

            _settledPaymentKeys.Add(key);
            loan.remainingPrincipal = 0.0;
            loan.lateFeesDue = 0.0;
            loan.remainingMonths = 0;
            loan.totalPaidToDate = Math.Round(loan.totalPaidToDate + payoffAmount, 2);
            loan.isClosed = true;
            loan.status = LoanStatus.ClosedEarly;
            MarkRemainingSchedulePaid(loan.loanId);

            economy.AdjustCreditScore(+25);
            _paymentHistory.Add(new EmiPaymentRecord
            {
                paymentId = $"CLS-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                loanId = loan.loanId,
                bankName = loan.bankName,
                installmentKey = key,
                paymentType = "EarlyClosure",
                amount = payoffAmount,
                remainingBalanceAfter = 0.0,
                paidUtc = DateTime.UtcNow.ToString("O")
            });

            if (autoSaveChanges) SaveFinanceState();
            EventBus.Publish(new LoansUpdatedEvent());
            message = $"Closed loan {loan.loanId} early (${payoffAmount:N2} settled; +25 credit score)!";
            return true;
        }

        public bool TryPayOffLoan(string loanId) => TryCloseLoanEarly(loanId, $"PAYOFF-{loanId}-{DateTime.UtcNow.Ticks}", out _);

        public void ProcessAllDueEmis()
        {
            if (economy == null) return;
            _currentCycleIndex++;
            bool changed = false;

            for (int i = 0; i < _activeLoans.Count; i++)
            {
                LoanContract loan = _activeLoans[i];
                if (loan.isClosed || loan.remainingMonths <= 0) continue;

                string autoKey = $"{loan.loanId}-CYCLE-{_currentCycleIndex}";
                if (TryPayNextDueEmi(loan.loanId, autoKey, out _))
                {
                    changed = true;
                    continue;
                }

                // Missed payment -> GracePeriod -> Late Fee -> Default & Recovery Notice
                loan.missedPayments++;
                _missedRepayments++;
                double lateFee = 0.0;
                if (loan.graceCyclesRemaining > 0)
                {
                    loan.graceCyclesRemaining--;
                    loan.status = LoanStatus.GracePeriod;
                }
                else
                {
                    lateFee = Math.Round(Math.Max(50.0, loan.monthlyEmi * 0.05), 2);
                    loan.lateFeesDue = Math.Round(loan.lateFeesDue + lateFee, 2);
                    loan.status = loan.missedPayments >= 3 ? LoanStatus.Defaulted : LoanStatus.Delinquent;
                }

                economy.AdjustCreditScore(-22);
                _recoveryNotices.Add(new LoanRecoveryNotice
                {
                    noticeId = $"REC-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                    loanId = loan.loanId,
                    bankName = loan.bankName,
                    missedInstallments = loan.missedPayments,
                    lateFeesAssessed = lateFee,
                    severity = loan.status.ToString(),
                    message = loan.status == LoanStatus.GracePeriod
                        ? $"Grace period warning for {loan.loanId}: settle ${loan.monthlyEmi:N0} before next cycle to avoid late fees."
                        : $"{loan.status} notice on {loan.loanId}: late fee +${lateFee:N0} added (Total late fees: ${loan.lateFeesDue:N0}).",
                    issuedUtc = DateTime.UtcNow.ToString("O")
                });
                changed = true;
            }

            if (changed)
            {
                if (autoSaveChanges) SaveFinanceState();
                EventBus.Publish(new LoansUpdatedEvent());
            }
        }

        public bool HasActiveLoanForPlot(string plotId)
        {
            if (string.IsNullOrEmpty(plotId)) return false;
            for (int i = 0; i < _activeLoans.Count; i++)
            {
                var l = _activeLoans[i];
                if (!l.isClosed && string.Equals(l.collateralPlotId, plotId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public FinancialStatementSnapshot GenerateFinancialStatement(
            FinancialDateFilter filter,
            DateTime? customStartUtc = null,
            DateTime? customEndUtc = null,
            bool saveSnapshot = false)
        {
            EnsureInitialized();
            DateTime now = DateTime.UtcNow;
            DateTime start = filter switch
            {
                FinancialDateFilter.Today => now.Date,
                FinancialDateFilter.ThisWeek => now.AddDays(-7),
                FinancialDateFilter.ThisMonth => now.AddDays(-30),
                FinancialDateFilter.ThisYear => now.AddDays(-365),
                FinancialDateFilter.CustomRange => customStartUtc ?? now.AddDays(-30),
                _ => DateTime.MinValue
            };
            DateTime end = filter == FinancialDateFilter.CustomRange ? (customEndUtc ?? now) : now.AddMinutes(1);

            double income = 0, expenses = 0, matCost = 0, wagesCost = 0, eqCost = 0, loanPayCost = 0, rentIncome = 0, propSales = 0;
            if (economy != null)
            {
                var txs = economy.TransactionHistory;
                for (int i = 0; i < txs.Count; i++)
                {
                    var tx = txs[i];
                    if (System.DateTime.TryParse(tx.timestampUtc, System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var ts) &&
                        (ts < start || ts > end)) continue;

                    if (tx.type == "CREDIT")
                    {
                        income += tx.amount;
                        if (tx.reason.Contains("Rent", StringComparison.OrdinalIgnoreCase)) rentIncome += tx.amount;
                        else if (tx.reason.Contains("Property Sale", StringComparison.OrdinalIgnoreCase)) propSales += tx.amount;
                    }
                    else if (tx.type == "DEBIT")
                    {
                        expenses += tx.amount;
                        if (tx.reason.Contains("Material", StringComparison.OrdinalIgnoreCase) || tx.reason.Contains("Marketplace Order", StringComparison.OrdinalIgnoreCase))
                            matCost += tx.amount;
                        else if (tx.reason.Contains("Wage", StringComparison.OrdinalIgnoreCase) || tx.reason.Contains("Salary", StringComparison.OrdinalIgnoreCase) || tx.reason.Contains("Hire Worker", StringComparison.OrdinalIgnoreCase))
                            wagesCost += tx.amount;
                        else if (tx.reason.Contains("Equipment", StringComparison.OrdinalIgnoreCase) || tx.reason.Contains("Machinery", StringComparison.OrdinalIgnoreCase))
                            eqCost += tx.amount;
                        else if (tx.reason.Contains("EMI", StringComparison.OrdinalIgnoreCase) || tx.reason.Contains("Loan", StringComparison.OrdinalIgnoreCase))
                            loanPayCost += tx.amount;
                    }
                }
            }

            double siteExp = 0;
            var sites = FindObjectsByType<ConstructionSite>(FindObjectsSortMode.None);
            for (int i = 0; i < sites.Length; i++)
            {
                if (sites[i] != null && sites[i].HasStarted && sites[i].Expenses != null)
                    siteExp += sites[i].Expenses.TotalExpenses;
            }

            double wallet = economy != null ? economy.CashBalance : 0.0;
            double propVal = economy != null ? economy.TotalPropertyAssetsValue : 0.0;

            double matYardVal = 0.0;
            var mkt = FindAnyObjectByType<MaterialsMarketManager>();
            if (mkt != null)
            {
                foreach (var kv in mkt.Catalog)
                    matYardVal += mkt.GetQuantity(kv.Key) * kv.Value.currentUnitPrice;
            }

            double eqAssetVal = 0.0;
            var flt = FindAnyObjectByType<VehicleFleetManager>();
            if (flt != null)
            {
                for (int i = 0; i < flt.Fleet.Count; i++)
                {
                    if (flt.Fleet[i] != null && flt.Fleet[i].IsOwned)
                        eqAssetVal += flt.Fleet[i].PurchasePrice * 0.85;
                }
            }

            double liabilities = 0.0;
            for (int i = 0; i < _activeLoans.Count; i++)
            {
                if (!_activeLoans[i].isClosed)
                    liabilities += _activeLoans[i].remainingPrincipal + _activeLoans[i].lateFeesDue;
            }

            double totalAssets = Math.Round(wallet + propVal + matYardVal + eqAssetVal, 2);
            var snap = new FinancialStatementSnapshot
            {
                statementId = $"FIN-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                filter = filter,
                rangeLabel = filter == FinancialDateFilter.CustomRange ? $"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}" : filter.ToString(),
                generatedUtc = now.ToString("O"),
                walletBalance = Math.Round(wallet, 2),
                totalPropertyValue = Math.Round(propVal, 2),
                materialsYardValue = Math.Round(matYardVal, 2),
                equipmentAssetsValue = Math.Round(eqAssetVal, 2),
                totalAssets = totalAssets,
                outstandingLiabilities = Math.Round(liabilities, 2),
                netWorth = Math.Round(totalAssets - liabilities, 2),
                periodIncome = Math.Round(income, 2),
                periodExpenses = Math.Round(expenses, 2),
                netProfitLoss = Math.Round(income - expenses, 2),
                materialPurchasesCost = Math.Round(matCost, 2),
                workerSalariesCost = Math.Round(wagesCost, 2),
                equipmentRentalCost = Math.Round(eqCost, 2),
                loanRepaymentsCost = Math.Round(loanPayCost, 2),
                constructionProjectExpenses = Math.Round(siteExp, 2),
                rentalIncomeTotal = Math.Round(rentIncome, 2),
                propertySalesIncome = Math.Round(propSales, 2)
            };

            if (saveSnapshot)
            {
                _statements.Add(snap);
                if (_statements.Count > 24) _statements.RemoveAt(0);
            }
            return snap;
        }

        public BankingFinanceSaveData ExportSaveData(BankingFinanceSaveData targetData = null)
        {
            EnsureInitialized();
            var data = targetData ?? new BankingFinanceSaveData();
            data.currentCycleIndex = _currentCycleIndex;
            data.creditScoreSnapshot = economy != null ? economy.CreditScore : 640;
            data.onTimeRepayments = _onTimeRepayments;
            data.lateRepayments = _lateRepayments;
            data.missedRepayments = _missedRepayments;
            data.autoPayEmis = _autoPayEmis;
            data.applications = new List<LoanApplicationRecord>(_applications);
            data.agreements = new List<LoanAgreement>(_agreements);
            data.loans = new List<LoanContract>(_activeLoans);
            data.schedules = new List<EmiScheduleEntry>(_schedules);
            data.paymentHistory = new List<EmiPaymentRecord>(_paymentHistory);
            data.recoveryNotices = new List<LoanRecoveryNotice>(_recoveryNotices);
            data.statements = new List<FinancialStatementSnapshot>(_statements);
            data.processedApplicationKeys = new List<string>(_processedApplicationKeys);
            data.settledPaymentKeys = new List<string>(_settledPaymentKeys);
            return data;
        }

        public void ApplySaveData(BankingFinanceSaveData data)
        {
            EnsureInitialized();
            if (data == null) return;
            _currentCycleIndex = Math.Max(1, data.currentCycleIndex);
            _onTimeRepayments = data.onTimeRepayments;
            _lateRepayments = data.lateRepayments;
            _missedRepayments = data.missedRepayments;
            _autoPayEmis = data.autoPayEmis;

            _applications.Clear(); if (data.applications != null) _applications.AddRange(data.applications);
            _agreements.Clear(); if (data.agreements != null) _agreements.AddRange(data.agreements);
            _activeLoans.Clear(); if (data.loans != null) _activeLoans.AddRange(data.loans);
            _schedules.Clear(); if (data.schedules != null) _schedules.AddRange(data.schedules);
            _paymentHistory.Clear(); if (data.paymentHistory != null) _paymentHistory.AddRange(data.paymentHistory);
            _recoveryNotices.Clear(); if (data.recoveryNotices != null) _recoveryNotices.AddRange(data.recoveryNotices);
            _statements.Clear(); if (data.statements != null) _statements.AddRange(data.statements);

            _processedApplicationKeys.Clear();
            if (data.processedApplicationKeys != null)
                for (int i = 0; i < data.processedApplicationKeys.Count; i++) _processedApplicationKeys.Add(data.processedApplicationKeys[i]);

            _settledPaymentKeys.Clear();
            if (data.settledPaymentKeys != null)
                for (int i = 0; i < data.settledPaymentKeys.Count; i++) _settledPaymentKeys.Add(data.settledPaymentKeys[i]);

            if (economy != null) economy.ApplyServerSnapshot(economy.CashBalance, data.creditScoreSnapshot, economy.PlayerXp);
            EventBus.Publish(new LoansUpdatedEvent());
        }

        public bool SaveFinanceState(string slotName = null)
        {
            _saveService ??= new BankingFinanceSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            _saveService.TryLoad(out var existing, slot);
            var data = ExportSaveData(existing);

            var props = FindAnyObjectByType<PropertyPortfolioManager>();
            if (props != null) props.ExportToSaveData(data);

            return _saveService.Save(data, slot);
        }

        public bool LoadFinanceState(string slotName = null)
        {
            _saveService ??= new BankingFinanceSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            if (!_saveService.TryLoad(out var data, slot)) return false;
            ApplySaveData(data);

            var props = FindAnyObjectByType<PropertyPortfolioManager>();
            if (props != null) props.RestoreFromSaveData(data);
            return true;
        }

        public BankProfile GetBank(string bankId)
        {
            EnsureInitialized();
            for (int i = 0; i < _banks.Count; i++)
            {
                if (_banks[i].bankId == bankId) return _banks[i];
            }
            return null;
        }

        private bool CheckEligibility(
            BankProfile bank,
            LoanProductType product,
            double amount,
            int months,
            PlayerCreditProfile profile,
            out string reason)
        {
            int reqScore = GetRequiredMinScore(bank, product);
            if (profile.creditScore < reqScore)
            {
                reason = $"Rejected: Credit score {profile.creditScore} below {bank.bankName} requirement ({reqScore}).";
                return false;
            }
            if (amount <= 0 || amount > bank.maxLoanAmount)
            {
                reason = $"Rejected: Amount ${amount:N0} outside $1–${bank.maxLoanAmount:N0} limit.";
                return false;
            }
            if (months <= 0 || months > bank.maxTenorMonths)
            {
                reason = $"Rejected: Tenor must be 1–{bank.maxTenorMonths} cycles.";
                return false;
            }
            if (amount > profile.availableCreditLimit + bank.maxLoanAmount * 0.5)
            {
                reason = $"Rejected: Requested amount exceeds combined debt-to-credit limit (${profile.availableCreditLimit:N0} remaining).";
                return false;
            }
            if (product == LoanProductType.BusinessExpansionLoan && profile.completedProjects < 1 && profile.creditScore < 650)
            {
                reason = "Rejected: Business Expansion Loans require 1 completed building or Credit Score >= 650.";
                return false;
            }
            reason = $"Eligible with {bank.bankName}";
            return true;
        }

        private void BuildAmortizationSchedule(LoanContract loan)
        {
            double bal = loan.principal;
            double monthlyRate = loan.annualInterestRate / 12.0 / 100.0;
            for (int m = 1; m <= loan.totalMonths; m++)
            {
                double interest = Math.Round(bal * monthlyRate, 2);
                double principalPart = m == loan.totalMonths
                    ? Math.Round(bal, 2)
                    : Math.Round(Math.Max(0.0, loan.monthlyEmi - interest), 2);
                bal = Math.Max(0.0, Math.Round(bal - principalPart, 2));
                _schedules.Add(new EmiScheduleEntry
                {
                    installmentKey = $"{loan.loanId}-M{m:D2}",
                    loanId = loan.loanId,
                    installmentNumber = m,
                    dueCycleIndex = _currentCycleIndex + m,
                    principalPart = principalPart,
                    interestPart = interest,
                    totalDue = Math.Round(principalPart + interest, 2),
                    isPaid = false
                });
            }
        }

        private void MarkRemainingSchedulePaid(string loanId)
        {
            for (int i = 0; i < _schedules.Count; i++)
            {
                if (_schedules[i].loanId == loanId && !_schedules[i].isPaid)
                {
                    _schedules[i].isPaid = true;
                    _schedules[i].amountPaid = _schedules[i].totalDue;
                    _schedules[i].paidUtc = DateTime.UtcNow.ToString("O");
                }
            }
        }

        private void SeedSixBanks()
        {
            _banks.Clear();
            _banks.AddRange(new[]
            {
                new BankProfile
                {
                    bankId = "apex_civic", bankName = "Apex Civic Bank", badgeCode = "ACB", logoColorHex = "#2563EB",
                    branchLocation = "Apex Bank HQ — Civic Center (20, -16)", specialty = "Starter & Residential Mortgages",
                    annualInterestRatePercent = 6.5, processingFeePercent = 0.8, maxLoanAmount = 250_000, maxTenorMonths = 36,
                    durationOptionsMonths = new[] { 6, 12, 24, 36 }, minCreditScore = 550,
                    customerServiceNpcName = "Evelyn Brooks", customerServiceNpcRole = "Branch Loan Officer"
                },
                new BankProfile
                {
                    bankId = "meridian_trade", bankName = "Meridian Trade Trust", badgeCode = "MTT", logoColorHex = "#0EA5E9",
                    branchLocation = "Metro Commercial Plaza — East Tower", specialty = "Commercial Plazas & Office Towers",
                    annualInterestRatePercent = 8.2, processingFeePercent = 1.0, maxLoanAmount = 750_000, maxTenorMonths = 48,
                    durationOptionsMonths = new[] { 12, 24, 36, 48 }, minCreditScore = 620,
                    customerServiceNpcName = "Arthur Vance", customerServiceNpcRole = "Commercial Credit Director"
                },
                new BankProfile
                {
                    bankId = "ironclad_industrial", bankName = "Ironclad Industrial Finance", badgeCode = "IIF", logoColorHex = "#D97706",
                    branchLocation = "Ironworks Industrial Sector 4", specialty = "Heavy Machinery & Factories",
                    annualInterestRatePercent = 9.5, processingFeePercent = 1.2, maxLoanAmount = 1_200_000, maxTenorMonths = 60,
                    durationOptionsMonths = new[] { 12, 24, 48, 60 }, minCreditScore = 650,
                    customerServiceNpcName = "Vikram Khanna", customerServiceNpcRole = "Equipment Asset Underwriter"
                },
                new BankProfile
                {
                    bankId = "vertex_micro", bankName = "Vertex MicroCredit", badgeCode = "VMC", logoColorHex = "#10B981",
                    branchLocation = "Crosstown Retail Kiosk 2", specialty = "Instant Working Capital",
                    annualInterestRatePercent = 12.8, processingFeePercent = 0.5, maxLoanAmount = 80_000, maxTenorMonths = 12,
                    durationOptionsMonths = new[] { 3, 6, 9, 12 }, minCreditScore = 450,
                    customerServiceNpcName = "Maya Lin", customerServiceNpcRole = "Micro-Finance Desk Officer"
                },
                new BankProfile
                {
                    bankId = "sovereign_guild", bankName = "Sovereign Infrastructure Guild", badgeCode = "SIG", logoColorHex = "#7C3AED",
                    branchLocation = "City Hall Financial Annex", specialty = "High-Rise Mega Developments",
                    annualInterestRatePercent = 5.4, processingFeePercent = 1.5, maxLoanAmount = 3_500_000, maxTenorMonths = 72,
                    durationOptionsMonths = new[] { 24, 36, 48, 72 }, minCreditScore = 760,
                    customerServiceNpcName = "Victor Sterling", customerServiceNpcRole = "Senior Guild Manager"
                },
                new BankProfile
                {
                    bankId = "horizon_coop", bankName = "Horizon Cooperative Savings", badgeCode = "HCS", logoColorHex = "#EC4899",
                    branchLocation = "Oakwood Neighborhood Branch", specialty = "Worker-to-Owner Transition Loans",
                    annualInterestRatePercent = 7.1, processingFeePercent = 0.6, maxLoanAmount = 160_000, maxTenorMonths = 24,
                    durationOptionsMonths = new[] { 6, 12, 18, 24 }, minCreditScore = 500,
                    customerServiceNpcName = "claire Moreau", customerServiceNpcRole = "Community Banker"
                }
            });
        }
    }
}
