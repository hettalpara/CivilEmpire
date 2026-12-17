using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Banking;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Property;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly 9-Tab Phase 9 Banking & Financial Management Dashboard:
    /// Banks, Loan Marketplace, My Loans, EMI Calendar, Credit Profile,
    /// Financial Dashboard (with Charts & Date Filters), Property Portfolio, Rental Income, Transaction History.
    /// Also hosts interactive Bank NPC Staff dialogue.
    /// </summary>
    public sealed class FinancialBankingPanel
    {
        public enum FinanceSubTab
        {
            Banks = 0,
            LoanMarketplace = 1,
            MyLoans = 2,
            EmiCalendar = 3,
            CreditProfile = 4,
            FinancialDashboard = 5,
            PropertyPortfolio = 6,
            RentalIncome = 7,
            TransactionHistory = 8
        }

        private readonly BankingManager _banking;
        private readonly PlayerEconomyManager _economy;
        private readonly PropertyPortfolioManager _properties;
        private readonly LandManager _land;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildRequested;

        private FinanceSubTab _subTab = FinanceSubTab.Banks;
        private string _selectedBankId = "apex_civic";
        private LoanProductType _selectedProduct = LoanProductType.ConstructionLoan;
        private double _requestedAmount = 60000;
        private int _requestedMonths = 24;
        private string _collateralPlotId = string.Empty;
        private FinancialDateFilter _dateFilter = FinancialDateFilter.ThisMonth;

        // NPC Dialogue context
        private string _activeNpcName = string.Empty;
        private BankNpcRole _activeNpcRole = BankNpcRole.Receptionist;
        private string _activeNpcGreeting = string.Empty;
        private bool _npcDialogueVisible;

        public FinanceSubTab ActiveSubTab => _subTab;

        public FinancialBankingPanel(
            BankingManager banking,
            PlayerEconomyManager economy,
            PropertyPortfolioManager properties,
            LandManager land,
            Action<string> setBanner,
            Action rebuildRequested)
        {
            _banking = banking;
            _economy = economy;
            _properties = properties;
            _land = land;
            _setBanner = setBanner;
            _rebuildRequested = rebuildRequested;
        }

        public void OpenSubTab(FinanceSubTab tab)
        {
            _subTab = tab;
            _rebuildRequested?.Invoke();
        }

        public void OpenForBankNpc(BankStaffNpc npc)
        {
            if (npc == null) return;
            _selectedBankId = string.IsNullOrEmpty(npc.BankId) ? "apex_civic" : npc.BankId;
            _activeNpcName = npc.StaffName;
            _activeNpcRole = npc.Role;
            _activeNpcGreeting = npc.GreetingMessage;
            _npcDialogueVisible = true;
            _subTab = npc.Role switch
            {
                BankNpcRole.LoanOfficer => FinanceSubTab.LoanMarketplace,
                BankNpcRole.BankManager => FinanceSubTab.CreditProfile,
                BankNpcRole.Cashier => FinanceSubTab.MyLoans,
                _ => FinanceSubTab.Banks
            };
            _rebuildRequested?.Invoke();
        }

        public void BuildDashboard(Transform contentRoot, Text headerText)
        {
            if (headerText != null)
                headerText.text = "FICTIONAL BANKING, LOANS, PROPERTY VALUATION & FINANCIAL MANAGEMENT";

            if (_banking == null)
            {
                UIBuilderHelper.CreateText("NoBank", contentRoot, "BankingManager unavailable.", 18, Color.white);
                return;
            }

            // 1. 9-Tab Financial Sub-Navigation Bar
            var strip = UIBuilderHelper.CreatePanel("FinanceSubTabs", contentRoot, new Color(0.11f, 0.15f, 0.22f, 1f),
                new Vector2(0.01f, 0.885f), new Vector2(0.99f, 0.985f), Vector2.zero, Vector2.zero);
            var hlg = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4;
            hlg.padding = new RectOffset(4, 4, 4, 4);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddTabBtn(strip, "Banks (6)", FinanceSubTab.Banks);
            AddTabBtn(strip, "Loan Market", FinanceSubTab.LoanMarketplace);
            AddTabBtn(strip, $"My Loans ({_banking.ActiveLoans.Count})", FinanceSubTab.MyLoans);
            AddTabBtn(strip, "EMI Calendar", FinanceSubTab.EmiCalendar);
            AddTabBtn(strip, "Credit", FinanceSubTab.CreditProfile);
            AddTabBtn(strip, "Dashboard", FinanceSubTab.FinancialDashboard);
            AddTabBtn(strip, "Portfolio", FinanceSubTab.PropertyPortfolio);
            AddTabBtn(strip, "Rentals", FinanceSubTab.RentalIncome);
            AddTabBtn(strip, "Ledger", FinanceSubTab.TransactionHistory);

            float topY = _npcDialogueVisible ? 0.72f : 0.87f;
            if (_npcDialogueVisible)
            {
                BuildNpcDialogueBanner(contentRoot);
            }

            switch (_subTab)
            {
                case FinanceSubTab.Banks: BuildBanksTab(contentRoot, topY); break;
                case FinanceSubTab.LoanMarketplace: BuildLoanMarketplaceTab(contentRoot, topY); break;
                case FinanceSubTab.MyLoans: BuildMyLoansTab(contentRoot, topY); break;
                case FinanceSubTab.EmiCalendar: BuildEmiCalendarTab(contentRoot, topY); break;
                case FinanceSubTab.CreditProfile: BuildCreditProfileTab(contentRoot, topY); break;
                case FinanceSubTab.FinancialDashboard: BuildFinancialDashboardTab(contentRoot, topY); break;
                case FinanceSubTab.PropertyPortfolio: BuildPropertyPortfolioTab(contentRoot, topY); break;
                case FinanceSubTab.RentalIncome: BuildRentalIncomeTab(contentRoot, topY); break;
                case FinanceSubTab.TransactionHistory: BuildTransactionHistoryTab(contentRoot, topY); break;
            }
        }

        private void BuildNpcDialogueBanner(Transform root)
        {
            var box = UIBuilderHelper.CreatePanel("BankNpcDialogue", root, new Color(0.14f, 0.24f, 0.36f, 0.98f),
                new Vector2(0.01f, 0.735f), new Vector2(0.99f, 0.875f), Vector2.zero, Vector2.zero);

            string extra = string.Empty;
            if (_activeNpcRole == BankNpcRole.BankManager)
            {
                int rej = 0;
                for (int i = 0; i < _banking.Applications.Count; i++)
                    if (_banking.Applications[i].status == LoanApplicationStatus.Rejected) rej++;
                extra = rej > 0
                    ? $" (Rejected applications on file: {rej} — check Credit Profile for exact thresholds)"
                    : " (No rejected applications on record)";
            }

            var txt = UIBuilderHelper.CreateText("NpcTalkTxt", box,
                $"<b>{_activeNpcName} [{_activeNpcRole}]:</b> \"{_activeNpcGreeting}\"{extra}",
                13, Color.white);
            var tRt = txt.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.015f, 0.08f);
            tRt.anchorMax = new Vector2(0.82f, 0.92f);
            tRt.offsetMin = Vector2.zero;
            tRt.offsetMax = Vector2.zero;

            var closeBtn = UIBuilderHelper.CreateButton("CloseNpcTalk", box, "Close NPC", new Color(0.56f, 0.20f, 0.20f), () =>
            {
                _npcDialogueVisible = false;
                _rebuildRequested?.Invoke();
            }, 13);
            var bRt = closeBtn.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.84f, 0.18f);
            bRt.anchorMax = new Vector2(0.985f, 0.82f);
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;
        }

        private void BuildBanksTab(Transform root, float topY)
        {
            var left = UIBuilderHelper.CreateScrollColumn("BankCards", root, new Vector2(0.01f, 0.02f), new Vector2(0.52f, topY), 6);
            var right = UIBuilderHelper.CreateScrollColumn("BankInfo", root, new Vector2(0.535f, 0.02f), new Vector2(0.99f, topY), 6);

            for (int i = 0; i < _banking.Banks.Count; i++)
            {
                var b = _banking.Banks[i];
                bool sel = b.bankId == _selectedBankId;
                AddBtn($"Bank_{b.bankId}", left,
                    $"[{b.badgeCode}] {b.bankName}  |  APR {b.annualInterestRatePercent:F1}%  |  Min Score {b.minCreditScore}\n" +
                    $"Max ${b.maxLoanAmount:N0} | Fee {b.processingFeePercent:F1}% | {b.branchLocation}",
                    sel ? new Color(0.20f, 0.48f, 0.68f) : new Color(0.15f, 0.21f, 0.29f), () =>
                    {
                        _selectedBankId = b.bankId;
                        _rebuildRequested?.Invoke();
                    }, 13, 50f);
            }

            var active = _banking.GetBank(_selectedBankId);
            if (active == null) return;

            AddText("BankBio", right,
                $"<b>[{active.badgeCode}] {active.bankName}</b>\n" +
                $"Branch: {active.branchLocation}\n" +
                $"Specialty: {active.specialty}\n" +
                $"Base APR: {active.annualInterestRatePercent:F1}% | Processing Fee: {active.processingFeePercent:F1}%\n" +
                $"Loan Limit: ${active.maxLoanAmount:N0} | Max Tenor: {active.maxTenorMonths} cycles\n" +
                $"Customer Officer: {active.customerServiceNpcName} ({active.customerServiceNpcRole})\n" +
                $"<i>Fictional in-game banking institution.</i>",
                13, Color.white, 138f);

            AddBtn("TalkOfficerBtn", right, $"Speak with {active.customerServiceNpcName} ({active.customerServiceNpcRole})",
                new Color(0.18f, 0.46f, 0.64f), () =>
                {
                    _activeNpcName = active.customerServiceNpcName;
                    _activeNpcRole = BankNpcRole.LoanOfficer;
                    _activeNpcGreeting = $"Welcome to {active.bankName}! I can help evaluate your loan eligibility right away.";
                    _npcDialogueVisible = true;
                    _rebuildRequested?.Invoke();
                }, 13, 38f);

            AddBtn("TalkMgrBtn", right, "Consult Bank Manager (Rejected Loans & Appeals)",
                new Color(0.28f, 0.34f, 0.50f), () =>
                {
                    _activeNpcName = "Victor Sterling";
                    _activeNpcRole = BankNpcRole.BankManager;
                    _activeNpcGreeting = "Complete more buildings or make timely EMIs to boost credit and unlock Prime loans.";
                    _npcDialogueVisible = true;
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            AddBtn("GoLoanMktBtn", right, $"Apply for Loan with {active.bankName} ->",
                new Color(0.16f, 0.58f, 0.30f), () =>
                {
                    _subTab = FinanceSubTab.LoanMarketplace;
                    _rebuildRequested?.Invoke();
                }, 14, 40f);
        }

        private void BuildLoanMarketplaceTab(Transform root, float topY)
        {
            var left = UIBuilderHelper.CreateScrollColumn("LoanConfig", root, new Vector2(0.01f, 0.02f), new Vector2(0.46f, topY), 6);
            var right = UIBuilderHelper.CreateScrollColumn("OfferCompare", root, new Vector2(0.475f, 0.02f), new Vector2(0.99f, topY), 6);

            AddText("ProdHdr", left, "Configure Fictional Loan Application", 14, new Color(0.95f, 0.84f, 0.35f), 26f);

            AddBtn("CycleProductBtn", left, $"Product Type: {_selectedProduct} (Tap to Switch 5 Types)",
                new Color(0.20f, 0.38f, 0.58f), () =>
                {
                    _selectedProduct = (LoanProductType)(((int)_selectedProduct + 1) % 5);
                    _rebuildRequested?.Invoke();
                }, 13, 38f);

            AddBtn("CycleAmountBtn", left, $"Requested Amount: ${_requestedAmount:N0} (Tap to Cycle)",
                new Color(0.24f, 0.34f, 0.50f), () =>
                {
                    double[] amts = { 25000, 60000, 120000, 220000, 450000 };
                    int idx = Array.IndexOf(amts, _requestedAmount);
                    _requestedAmount = amts[(idx + 1) % amts.Length];
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            AddBtn("CycleTenorBtn", left, $"Duration: {_requestedMonths} Cycles (Tap to Cycle)",
                new Color(0.24f, 0.34f, 0.50f), () =>
                {
                    int[] tenors = { 6, 12, 24, 36, 48 };
                    int idx = Array.IndexOf(tenors, _requestedMonths);
                    _requestedMonths = tenors[(idx + 1) % tenors.Length];
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            AddBtn("CycleCollateralBtn", left,
                $"Collateral Plot: {(string.IsNullOrEmpty(_collateralPlotId) ? "Unsecured (None)" : _collateralPlotId)}",
                new Color(0.22f, 0.32f, 0.44f), () =>
                {
                    CycleCollateralPlot();
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            var selBank = _banking.GetBank(_selectedBankId);
            if (selBank != null)
            {
                double apr = _banking.GetEffectiveApr(selBank, _selectedProduct);
                double fee = Math.Round(_requestedAmount * (selBank.processingFeePercent / 100.0), 2);
                double emi = EconomyMath.CalculateMonthlyEmi(_requestedAmount, apr, _requestedMonths);

                AddText("QuoteSum", left,
                    $"Selected: <b>{selBank.bankName}</b>\n" +
                    $"Effective APR: {apr:F2}% | Processing Fee: ${fee:N0}\n" +
                    $"Estimated EMI: <color=#FFD166>${emi:N2}</color>/cycle\n" +
                    $"Net Disbursed: ${_requestedAmount - fee:N0}",
                    13, Color.white, 84f);

                AddBtn("SubmitLoanBtn", left, $"SUBMIT APPLICATION TO {selBank.customerServiceNpcName.ToUpperInvariant()}",
                    new Color(0.16f, 0.58f, 0.30f), () =>
                    {
                        string key = $"UI-APP-{selBank.bankId}-{DateTime.UtcNow.Ticks}";
                        bool ok = _banking.TrySubmitAndReviewApplication(
                            selBank.bankId, _selectedProduct, _requestedAmount, _requestedMonths, _collateralPlotId,
                            key, out _, out _, out string msg);
                        _setBanner?.Invoke(msg);
                        if (ok) _subTab = FinanceSubTab.MyLoans;
                        _rebuildRequested?.Invoke();
                    }, 13, 42f);
            }

            AddText("CmpHdr", right, $"Compare Offers ({_selectedProduct} • ${_requestedAmount:N0} / {_requestedMonths}m):", 14, new Color(0.95f, 0.84f, 0.35f), 26f);
            var offers = _banking.CompareLoanOffers(_selectedProduct, _requestedAmount, _requestedMonths);
            for (int i = 0; i < offers.Count; i++)
            {
                var off = offers[i];
                Color col = !off.IsEligible
                    ? new Color(0.36f, 0.18f, 0.18f)
                    : (off.Bank.bankId == _selectedBankId ? new Color(0.18f, 0.50f, 0.68f) : new Color(0.16f, 0.28f, 0.38f));
                AddBtn($"Offer_{off.Bank.bankId}", right,
                    $"{off.Bank.bankName} — APR {off.EffectiveApr:F2}% | EMI ${off.MonthlyEmi:N0} | Fee ${off.ProcessingFee:N0}\n" +
                    $"{(off.IsEligible ? "ELIGIBLE (Tap to Select)" : off.EligibilityReason)}",
                    col, () =>
                    {
                        _selectedBankId = off.Bank.bankId;
                        _rebuildRequested?.Invoke();
                    }, 12, 48f);
            }
        }

        private void BuildMyLoansTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("MyLoansCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            if (_banking.ActiveLoans.Count == 0 && _banking.Applications.Count == 0)
            {
                AddText("NoLoans", col, "No active loans or applications yet. Visit Loan Market to compare bank offers!", 15, Color.gray, 40f);
                return;
            }

            for (int i = _banking.ActiveLoans.Count - 1; i >= 0; i--)
            {
                var l = _banking.ActiveLoans[i];
                AddText($"Loan_{l.loanId}", col,
                    $"<b>{l.loanId}</b> [{l.bankName}] • {l.productType} • Status: <b>{l.status}</b>\n" +
                    $"Principal: ${l.principal:N0} | Remaining: <color=#FFD166>${l.remainingPrincipal:N2}</color> | Late Fees: ${l.lateFeesDue:N2} | EMI: ${l.monthlyEmi:N2} ({l.remainingMonths}/{l.totalMonths} left)",
                    13, l.isClosed ? Color.gray : Color.white, 48f);

                if (!l.isClosed)
                {
                    AddBtn($"PayEmi_{l.loanId}", col, $"Pay Next EMI (${l.monthlyEmi + l.lateFeesDue:N2})",
                        new Color(0.18f, 0.54f, 0.34f), () =>
                        {
                            _banking.TryPayNextDueEmi(l.loanId, string.Empty, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);

                    AddBtn($"Part_{l.loanId}", col, "Make $5,000 Partial Repayment",
                        new Color(0.22f, 0.44f, 0.62f), () =>
                        {
                            _banking.TryMakePartialRepayment(l.loanId, 5000.0, string.Empty, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);

                    AddBtn($"CloseEarly_{l.loanId}", col, $"Early Loan Closure (Settle ${l.remainingPrincipal + l.lateFeesDue:N2})",
                        new Color(0.68f, 0.42f, 0.14f), () =>
                        {
                            _banking.TryCloseLoanEarly(l.loanId, string.Empty, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 34f);
                }
            }

            if (_banking.RecoveryNotices.Count > 0)
            {
                AddText("RecHdr", col, "Late-Payment & Recovery Notices:", 14, new Color(1f, 0.58f, 0.52f), 26f);
                for (int i = _banking.RecoveryNotices.Count - 1; i >= 0; i--)
                {
                    var n = _banking.RecoveryNotices[i];
                    AddText($"Rec_{n.noticeId}", col, $"[{n.severity}] {n.bankName}: {n.message}", 12, new Color(1f, 0.72f, 0.66f), 26f);
                }
            }
        }

        private void BuildEmiCalendarTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("EmiCalCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 5);
            AddBtn("AutoPayToggleBtn", col,
                $"Auto-Pay Due EMIs: {(_banking.AutoPayEmis ? "ENABLED" : "MANUAL ONLY")} (Tap to Toggle)",
                _banking.AutoPayEmis ? new Color(0.18f, 0.50f, 0.34f) : new Color(0.45f, 0.32f, 0.18f), () =>
                {
                    _banking.AutoPayEmis = !_banking.AutoPayEmis;
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            AddBtn("RunDueCycleBtn", col, $"Process Next EMI Cycle Now (Cycle #{_banking.CurrentCycleIndex})",
                new Color(0.22f, 0.42f, 0.62f), () =>
                {
                    _banking.ProcessAllDueEmis();
                    _setBanner?.Invoke($"Processed EMI Cycle #{_banking.CurrentCycleIndex}.");
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            for (int i = 0; i < _banking.RepaymentSchedule.Count && i < 40; i++)
            {
                var s = _banking.RepaymentSchedule[i];
                Color c = s.isPaid ? new Color(0.55f, 0.92f, 0.68f) : Color.white;
                AddText($"Sch_{s.installmentKey}", col,
                    $"{s.installmentKey} (Due Cycle #{s.dueCycleIndex}): Total ${s.totalDue:N2} (Prin ${s.principalPart:N0} + Int ${s.interestPart:N0}) — {(s.isPaid ? "PAID" : "UPCOMING")}",
                    12, c, 24f);
            }
        }

        private void BuildCreditProfileTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("CreditCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            var cp = _banking.GetCreditProfile();
            float scorePct = Mathf.Clamp01((cp.creditScore - 300f) / 600f);
            Color barCol = cp.creditScore >= 720 ? new Color(0.16f, 0.68f, 0.36f)
                : (cp.creditScore >= 580 ? new Color(0.88f, 0.68f, 0.14f) : new Color(0.82f, 0.24f, 0.22f));

            AddText("CredNotice", col, $"<i>{PlayerCreditProfile.FictionalNotice}</i>", 12, Color.gray, 22f);
            AddBarChartRow(col, $"Game Credit Score: {cp.creditScore}/900 [{cp.eligibilityStatus}]", scorePct, barCol);

            AddText("CredStats", col,
                $"Completed Projects: {cp.completedProjects}\n" +
                $"Repayment History: On-Time {cp.onTimeRepayments} | Late {cp.lateRepayments} | Missed {cp.missedRepayments}\n" +
                $"Outstanding Loan Debt: ${cp.outstandingLoanAmount:N2}\n" +
                $"Est. Monthly Income: ${cp.estimatedMonthlyIncome:N2} | Est. Obligations: ${cp.estimatedMonthlyExpenses:N2}\n" +
                $"Available Credit Limit: <color=#80ED99>${cp.availableCreditLimit:N2}</color>",
                14, Color.white, 118f);
        }

        private void BuildFinancialDashboardTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("FinDashCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            AddBtn("DateFilterBtn", col, $"Report Period Filter: {_dateFilter} (Tap: Today / Week / Month / Year)",
                new Color(0.22f, 0.42f, 0.62f), () =>
                {
                    _dateFilter = (FinancialDateFilter)(((int)_dateFilter + 1) % 4);
                    _rebuildRequested?.Invoke();
                }, 13, 36f);

            var s = _banking.GenerateFinancialStatement(_dateFilter);
            AddText("FinKpis", col,
                $"<b>Balance Sheet ({s.rangeLabel}):</b>\n" +
                $"Wallet Cash: ${s.walletBalance:N0} | Property Value: ${s.totalPropertyValue:N0} | Materials: ${s.materialsYardValue:N0} | Equipment: ${s.equipmentAssetsValue:N0}\n" +
                $"Total Assets: <color=#80ED99>${s.totalAssets:N0}</color> | Liabilities: <color=#FF8A80>${s.outstandingLiabilities:N0}</color> | <b>Net Worth: ${s.netWorth:N0}</b>\n" +
                $"Income: ${s.periodIncome:N0} | Expenses: ${s.periodExpenses:N0} | Net Profit/Loss: ${(s.netProfitLoss >= 0 ? "<color=#80ED99>" : "<color=#FF8A80>")}${s.netProfitLoss:N0}</color>",
                13, Color.white, 92f);

            double maxFlow = Math.Max(1.0, Math.Max(s.periodIncome, s.periodExpenses));
            AddBarChartRow(col, $"Period Income (${s.periodIncome:N0})", (float)(s.periodIncome / maxFlow), new Color(0.18f, 0.66f, 0.36f));
            AddBarChartRow(col, $"Period Expenses (${s.periodExpenses:N0})", (float)(s.periodExpenses / maxFlow), new Color(0.84f, 0.34f, 0.24f));

            double maxBal = Math.Max(1.0, Math.Max(s.totalAssets, s.outstandingLiabilities));
            AddBarChartRow(col, $"Total Assets (${s.totalAssets:N0})", (float)(s.totalAssets / maxBal), new Color(0.20f, 0.56f, 0.86f));
            AddBarChartRow(col, $"Liabilities (${s.outstandingLiabilities:N0})", (float)(s.outstandingLiabilities / maxBal), new Color(0.88f, 0.58f, 0.14f));

            AddText("ExpSplit", col,
                $"Expense Breakdown -> Materials: ${s.materialPurchasesCost:N0} | Salaries: ${s.workerSalariesCost:N0} | " +
                $"Equipment: ${s.equipmentRentalCost:N0} | Loan Repayments: ${s.loanRepaymentsCost:N0} | Active Project Costs: ${s.constructionProjectExpenses:N0}",
                12, new Color(0.88f, 0.92f, 0.98f), 36f);
        }

        private void BuildPropertyPortfolioTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("PortCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            AddText("ValNote", col, $"<i>{PropertyValuationSnapshot.FictionalValuationNotice}</i>", 12, Color.gray, 22f);

            var sel = _land?.SelectedPlot;
            var site = sel != null ? sel.GetComponent<ConstructionSite>() : null;
            if (site != null)
            {
                string blockMsg = "Property portfolio unavailable.";
                bool canSell = _properties != null && _properties.CanSellProperty(site, out blockMsg);
                AddBtn("SellSelBtn", col,
                    canSell ? $"Sell {sel.DisplayName}" : $"Sell Locked: {blockMsg}",
                    canSell ? new Color(0.18f, 0.56f, 0.30f) : new Color(0.42f, 0.24f, 0.24f), () =>
                    {
                        if (_properties != null && _properties.TrySellProperty(site, out _, out string msg))
                            _setBanner?.Invoke(msg);
                        else
                            _setBanner?.Invoke(blockMsg);
                        _rebuildRequested?.Invoke();
                    }, 13, 38f);
            }

            if (_properties != null)
            {
                foreach (var kv in _properties.Portfolio)
                {
                    var p = kv.Value;
                    string tag = p.isSold ? "SOLD" : (p.isRented ? $"RENTED (${p.monthlyRent:N0}/cyc)" : "OWNED");
                    AddText($"Port_{p.plotId}", col, $"{p.buildingName} ({p.plotId}, {p.zone}): Est. Value ${p.marketValue:N0} [{tag}]", 13, Color.white, 28f);
                }
                for (int i = _properties.ValuationHistory.Count - 1; i >= 0 && i >= _properties.ValuationHistory.Count - 10; i--)
                {
                    var v = _properties.ValuationHistory[i];
                    AddText($"VH_{v.snapshotId}", col,
                        $"Valuation {v.plotId}: ${v.totalEstimatedValue:N0} (Area {v.builtUpAreaSqm:F0}m², {v.floors}F, Qual {v.constructionQuality01 * 100f:F0}%, Fac {v.facilitiesScore01 * 100f:F0}%)",
                        12, new Color(0.75f, 0.90f, 1f), 24f);
                }
            }
        }

        private void BuildRentalIncomeTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("RentCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 6);
            if (_properties != null)
            {
                AddText("RepInfo", col,
                    $"<b>Business Reputation:</b> {_properties.BusinessReputationScore}/100  |  <b>Company Tier:</b> {(_economy != null ? _economy.CurrentTier : CompanyTier.SoloContractor)}  |  <b>Total Rent Earned:</b> <color=#80ED99>${_properties.TotalRentalIncomeCollected:N0}</color>",
                    13, Color.white, 30f);

                var sel = _land?.SelectedPlot;
                var site = sel != null ? sel.GetComponent<ConstructionSite>() : null;
                if (site != null)
                {
                    AddBtn("LeaseSelBtn", col, $"Lease {sel.DisplayName} to Fictional NPC Tenant",
                        new Color(0.16f, 0.48f, 0.66f), () =>
                        {
                            _properties.TryLeaseProperty(site, out _, out string msg);
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        }, 13, 38f);
                }

                AddBtn("CollectRentBtn", col, "Collect Rental Yield Cycle Now",
                    new Color(0.18f, 0.56f, 0.30f), () =>
                    {
                        _properties.CollectRentalYields();
                        _setBanner?.Invoke($"Collected Rental Cycle #{_properties.CurrentRentCycleIndex}.");
                        _rebuildRequested?.Invoke();
                    }, 13, 36f);

                for (int i = _properties.RentalAgreements.Count - 1; i >= 0; i--)
                {
                    var r = _properties.RentalAgreements[i];
                    AddText($"Rnt_{r.agreementId}", col,
                        $"{r.buildingName} ({r.plotId}) • Tenant: <b>{r.tenantName}</b> • ${r.monthlyRent:N0}/cyc | Collected ${r.totalRentCollected:N0} [{(r.isActive ? "ACTIVE" : "ENDED")}]",
                        12, r.isActive ? Color.white : Color.gray, 26f);
                }
            }
        }

        private void BuildTransactionHistoryTab(Transform root, float topY)
        {
            var col = UIBuilderHelper.CreateScrollColumn("TxCol", root, new Vector2(0.01f, 0.02f), new Vector2(0.99f, topY), 4);
            if (_economy == null || _economy.TransactionHistory.Count == 0)
            {
                AddText("NoTx", col, "No wallet transactions recorded yet.", 14, Color.gray, 30f);
                return;
            }
            var txs = _economy.TransactionHistory;
            for (int i = txs.Count - 1; i >= 0 && i >= txs.Count - 40; i--)
            {
                var t = txs[i];
                Color c = t.type == "CREDIT" ? new Color(0.60f, 0.96f, 0.72f) : new Color(1f, 0.72f, 0.68f);
                AddText($"Tx_{t.transactionId}_{i}", col,
                    $"[{t.type}] ${(t.amount):N2} — {t.reason} (Bal: ${t.balanceAfter:N0})",
                    12, c, 22f);
            }
        }

        private void CycleCollateralPlot()
        {
            var opts = new List<string> { string.Empty };
            if (_land != null)
            {
                for (int i = 0; i < _land.Plots.Count; i++)
                    if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId)) opts.Add(_land.Plots[i].PlotId);
            }
            int idx = opts.IndexOf(_collateralPlotId);
            _collateralPlotId = opts[(idx + 1) % opts.Count];
        }

        private void AddBarChartRow(Transform parent, string label, float fill01, Color barCol)
        {
            var row = new GameObject("BarRow", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            row.GetComponent<Image>().color = new Color(0.14f, 0.18f, 0.26f, 1f);
            var le = row.GetComponent<LayoutElement>();
            le.minHeight = 30f;
            le.preferredHeight = 30f;

            var fill = UIBuilderHelper.CreatePanel("Fill", row.transform, barCol,
                Vector2.zero, new Vector2(Mathf.Clamp(fill01, 0.02f, 1f), 1f), Vector2.zero, Vector2.zero);
            fill.GetComponent<Image>().raycastTarget = false;

            var txt = UIBuilderHelper.CreateText("BarLbl", row.transform, label, 12, Color.white);
            txt.raycastTarget = false;
        }

        private void AddTabBtn(Transform parent, string label, FinanceSubTab tab)
        {
            Color col = _subTab == tab ? new Color(0.18f, 0.50f, 0.68f) : new Color(0.16f, 0.22f, 0.30f);
            UIBuilderHelper.CreateButton($"FTab_{tab}", parent, label, col, () =>
            {
                _subTab = tab;
                _rebuildRequested?.Invoke();
            }, 11);
        }

        private static Button AddBtn(string name, Transform parent, string label, Color col, UnityEngine.Events.UnityAction onClick, int fontSize, float height)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, fontSize);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return btn;
        }

        private static Text AddText(string name, Transform parent, string text, int fontSize, Color col, float height)
        {
            var txt = UIBuilderHelper.CreateText(name, parent, text, fontSize, col);
            var le = txt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return txt;
        }
    }
}
