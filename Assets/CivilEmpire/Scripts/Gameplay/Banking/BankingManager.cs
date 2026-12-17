using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using UnityEngine;

namespace CivilEmpire.Banking
{
    public readonly struct LoansUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class BankProfile
    {
        public string bankId;
        public string bankName;
        public string specialty;
        public double annualInterestRatePercent;
        public double maxLoanAmount;
        public int maxTenorMonths;
        public int minCreditScore;
    }

    [Serializable]
    public sealed class LoanContract
    {
        public string loanId;
        public string bankId;
        public string bankName;
        public double principal;
        public double annualInterestRate;
        public int totalMonths;
        public int remainingMonths;
        public double monthlyEmi;
        public double remainingPrincipal;
        public int missedPayments;
        public bool isClosed;
    }

    /// <summary>
    /// Six fictional banks with distinct APRs, credit thresholds, tenors, and EMI amortization.
    /// </summary>
    public sealed class BankingManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private float emiCycleSeconds = 60f;

        private readonly List<BankProfile> _banks = new();
        private readonly List<LoanContract> _activeLoans = new();
        private float _emiTimer;

        public IReadOnlyList<BankProfile> Banks => _banks;
        public IReadOnlyList<LoanContract> ActiveLoans => _activeLoans;

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            SeedSixBanks();
        }

        private void Update()
        {
            if (economy == null || economy.ActiveMode == GameModeType.FreeBuild || _activeLoans.Count == 0) return;

            _emiTimer += Time.deltaTime;
            if (_emiTimer >= emiCycleSeconds)
            {
                _emiTimer = 0f;
                ProcessAllDueEmis();
            }
        }

        public bool TryTakeLoan(string bankId, double amount, int months, out LoanContract createdLoan, out string error)
        {
            createdLoan = null;
            error = string.Empty;

            if (economy == null)
            {
                error = "Economy service unavailable.";
                return false;
            }

            BankProfile bank = GetBank(bankId);
            if (bank == null)
            {
                error = "Bank not found.";
                return false;
            }
            if (economy.CreditScore < bank.minCreditScore)
            {
                error = $"Credit score {economy.CreditScore} below {bank.bankName} minimum ({bank.minCreditScore}).";
                return false;
            }
            if (amount <= 0 || amount > bank.maxLoanAmount)
            {
                error = $"Loan amount must be between $1 and ${bank.maxLoanAmount:N0}.";
                return false;
            }
            if (months <= 0 || months > bank.maxTenorMonths)
            {
                error = $"Tenor must be 1–{bank.maxTenorMonths} cycles.";
                return false;
            }

            double emi = EconomyMath.CalculateMonthlyEmi(amount, bank.annualInterestRatePercent, months);
            createdLoan = new LoanContract
            {
                loanId = $"LN-{DateTime.UtcNow:HHmmss}-{UnityEngine.Random.Range(100, 999)}",
                bankId = bank.bankId,
                bankName = bank.bankName,
                principal = amount,
                annualInterestRate = bank.annualInterestRatePercent,
                totalMonths = months,
                remainingMonths = months,
                monthlyEmi = emi,
                remainingPrincipal = amount,
                missedPayments = 0,
                isClosed = false
            };

            _activeLoans.Add(createdLoan);
            economy.Credit(amount, $"Loan Disbursed: {bank.bankName}");
            EventBus.Publish(new LoansUpdatedEvent());
            return true;
        }

        public void ProcessAllDueEmis()
        {
            if (economy == null) return;
            bool changed = false;

            for (int i = 0; i < _activeLoans.Count; i++)
            {
                LoanContract loan = _activeLoans[i];
                if (loan.isClosed || loan.remainingMonths <= 0) continue;

                double monthlyInterest = loan.remainingPrincipal * (loan.annualInterestRate / 12.0 / 100.0);
                double principalComponent = Math.Max(0, loan.monthlyEmi - monthlyInterest);

                if (economy.TryDebit(loan.monthlyEmi, $"EMI Payment ({loan.bankName})"))
                {
                    loan.remainingPrincipal = Math.Max(0, Math.Round(loan.remainingPrincipal - principalComponent, 2));
                    loan.remainingMonths--;
                    economy.AdjustCreditScore(+4);
                    if (loan.remainingMonths == 0 || loan.remainingPrincipal <= 0.01)
                    {
                        loan.remainingPrincipal = 0;
                        loan.isClosed = true;
                        economy.AdjustCreditScore(+18);
                    }
                }
                else
                {
                    loan.missedPayments++;
                    economy.AdjustCreditScore(-22);
                }
                changed = true;
            }

            if (changed) EventBus.Publish(new LoansUpdatedEvent());
        }

        public bool TryPayOffLoan(string loanId)
        {
            if (economy == null) return false;
            for (int i = 0; i < _activeLoans.Count; i++)
            {
                LoanContract loan = _activeLoans[i];
                if (loan.loanId != loanId || loan.isClosed) continue;
                if (!economy.TryDebit(loan.remainingPrincipal, $"Loan Payoff: {loan.bankName}")) return false;

                loan.remainingPrincipal = 0;
                loan.remainingMonths = 0;
                loan.isClosed = true;
                economy.AdjustCreditScore(+25);
                EventBus.Publish(new LoansUpdatedEvent());
                return true;
            }
            return false;
        }

        public BankProfile GetBank(string bankId)
        {
            for (int i = 0; i < _banks.Count; i++)
            {
                if (_banks[i].bankId == bankId) return _banks[i];
            }
            return null;
        }

        private void SeedSixBanks()
        {
            _banks.Clear();
            _banks.AddRange(new[]
            {
                new BankProfile
                {
                    bankId = "apex_civic",
                    bankName = "Apex Civic Bank",
                    specialty = "Starter & Residential Mortgages",
                    annualInterestRatePercent = 6.5,
                    maxLoanAmount = 250_000,
                    maxTenorMonths = 36,
                    minCreditScore = 550
                },
                new BankProfile
                {
                    bankId = "meridian_trade",
                    bankName = "Meridian Trade Trust",
                    specialty = "Commercial Plazas & Office Towers",
                    annualInterestRatePercent = 8.2,
                    maxLoanAmount = 750_000,
                    maxTenorMonths = 48,
                    minCreditScore = 620
                },
                new BankProfile
                {
                    bankId = "ironclad_industrial",
                    bankName = "Ironclad Industrial Finance",
                    specialty = "Heavy Machinery & Factories",
                    annualInterestRatePercent = 9.5,
                    maxLoanAmount = 1_200_000,
                    maxTenorMonths = 60,
                    minCreditScore = 650
                },
                new BankProfile
                {
                    bankId = "vertex_micro",
                    bankName = "Vertex MicroCredit",
                    specialty = "Instant Working Capital",
                    annualInterestRatePercent = 12.8,
                    maxLoanAmount = 80_000,
                    maxTenorMonths = 12,
                    minCreditScore = 450
                },
                new BankProfile
                {
                    bankId = "sovereign_guild",
                    bankName = "Sovereign Infrastructure Guild",
                    specialty = "High-Rise Mega Developments",
                    annualInterestRatePercent = 5.4,
                    maxLoanAmount = 3_500_000,
                    maxTenorMonths = 72,
                    minCreditScore = 760
                },
                new BankProfile
                {
                    bankId = "horizon_coop",
                    bankName = "Horizon Cooperative Savings",
                    specialty = "Worker-to-Owner Transition Loans",
                    annualInterestRatePercent = 7.1,
                    maxLoanAmount = 160_000,
                    maxTenorMonths = 24,
                    minCreditScore = 500
                }
            });
        }
    }
}
