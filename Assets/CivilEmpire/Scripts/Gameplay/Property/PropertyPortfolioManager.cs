using System;
using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Banking;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using UnityEngine;

namespace CivilEmpire.Property
{
    public readonly struct PropertiesUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class PropertyPortfolioItem
    {
        public string plotId;
        public string buildingName;
        public ZoneType zone;
        public double marketValue;
        public double monthlyRent;
        public bool isRented;
        public bool isSold;
    }

    /// <summary>
    /// Phase 9 Business Expansion, Multi-Factor Fictional Property Valuation,
    /// NPC Tenant Rental Agreements (duplicate-rent protected), and Loan/Ownership Sale Restrictions.
    /// </summary>
    public sealed class PropertyPortfolioManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private PermitInspectionManager permits;
        [SerializeField] private float rentCycleSeconds = 50f;

        private readonly Dictionary<string, PropertyPortfolioItem> _portfolio = new();
        private readonly List<PropertyValuationSnapshot> _valuationHistory = new();
        private readonly List<PropertyRentalAgreement> _rentalAgreements = new();
        private readonly HashSet<string> _settledRentKeys = new();

        private float _rentTimer;
        private int _rentCycleIndex = 1;

        public float MarketConditionMultiplier { get; private set; } = 1.04f;
        public int BusinessReputationScore { get; private set; } = 50;
        public double TotalRentalIncomeCollected { get; private set; }
        public int CurrentRentCycleIndex => _rentCycleIndex;

        public IReadOnlyDictionary<string, PropertyPortfolioItem> Portfolio => _portfolio;
        public IReadOnlyList<PropertyValuationSnapshot> ValuationHistory => _valuationHistory;
        public IReadOnlyList<PropertyRentalAgreement> RentalAgreements => _rentalAgreements;

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (permits == null) permits = FindAnyObjectByType<PermitInspectionManager>();
        }

        private void Update()
        {
            if (economy == null || economy.ActiveMode == GameModeType.FreeBuild || _portfolio.Count == 0) return;
            _rentTimer += Time.deltaTime;
            if (_rentTimer >= rentCycleSeconds)
            {
                _rentTimer = 0f;
                CollectRentalYields();
            }
        }

        public void SetMarketConditionMultiplier(float mult)
        {
            MarketConditionMultiplier = Mathf.Clamp(mult, 0.85f, 1.25f);
        }

        public PropertyValuationSnapshot EvaluatePropertyDetails(ConstructionSite site, bool recordSnapshot = true)
        {
            if (site == null || site.Plot == null) return null;

            float quality = permits != null ? permits.GetRecord(site.Plot.PlotId).structuralQualityScore01 : 0.90f;
            int floors = site.ActiveDesign != null ? site.ActiveDesign.FloorCount : (site.ActiveBlueprint != null ? site.ActiveBlueprint.floors : 1);
            float builtUpArea = site.ActiveDesign != null && site.ActiveDesign.TotalBuiltUpAreaSqm > 1f
                ? (float)site.ActiveDesign.TotalBuiltUpAreaSqm
                : (float)(site.Plot.AreaSqm * 0.55 * Math.Max(1, floors));

            float finishQuality = 0.82f;
            if (site.ActiveDesign?.materials != null)
            {
                finishQuality = site.ActiveDesign.materials.wallMaterial switch
                {
                    ArchMaterialPreset.Glass or ArchMaterialPreset.Stone => 0.98f,
                    ArchMaterialPreset.Wood or ArchMaterialPreset.Tiles => 0.92f,
                    ArchMaterialPreset.Brick => 0.88f,
                    _ => 0.82f
                };
            }

            float facilityScore = ComputeNearbyFacilitiesScore(site.transform.position);
            double baseVal = EconomyMath.CalculatePropertyMarketValue(site.Plot.LandPrice, site.MaterialCostSpent, floors, site.Plot.Zone, quality);
            double areaFactor = Mathf.Clamp(builtUpArea / 120f, 0.85f, 1.45f);
            double finishBonus = 0.92 + finishQuality * 0.14;
            double facilityBonus = 0.95 + facilityScore * 0.12;
            double totalValue = Math.Round(baseVal * (0.65 + 0.35 * areaFactor) * finishBonus * facilityBonus * MarketConditionMultiplier, 2);

            var snap = new PropertyValuationSnapshot
            {
                snapshotId = $"VAL-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                plotId = site.Plot.PlotId,
                buildingName = site.ActiveDesign != null && !string.IsNullOrEmpty(site.ActiveDesign.buildingName)
                    ? site.ActiveDesign.buildingName
                    : (site.ActiveBlueprint != null ? site.ActiveBlueprint.projectName : site.Plot.DisplayName),
                zone = site.Plot.Zone,
                areaSqm = (float)site.Plot.AreaSqm,
                builtUpAreaSqm = builtUpArea,
                floors = floors,
                constructionQuality01 = quality,
                finishingQuality01 = finishQuality,
                facilitiesScore01 = facilityScore,
                marketConditionMultiplier = MarketConditionMultiplier,
                landValue = site.Plot.LandPrice,
                structureValue = Math.Max(0.0, Math.Round(totalValue - site.Plot.LandPrice, 2)),
                totalEstimatedValue = totalValue,
                evaluatedUtc = DateTime.UtcNow.ToString("O")
            };

            if (recordSnapshot)
            {
                _valuationHistory.Add(snap);
                if (_valuationHistory.Count > 60) _valuationHistory.RemoveAt(0);
            }
            return snap;
        }

        public PropertyPortfolioItem RegisterOrEvaluate(ConstructionSite site)
        {
            if (site == null || !site.IsConstructionComplete || site.Plot == null) return null;

            var snap = EvaluatePropertyDetails(site, true);
            double value = snap != null ? snap.totalEstimatedValue : site.Plot.LandPrice;
            double rent = EconomyMath.CalculateMonthlyRent(value, site.Plot.Zone);

            if (!_portfolio.TryGetValue(site.Plot.PlotId, out var item))
            {
                item = new PropertyPortfolioItem
                {
                    plotId = site.Plot.PlotId,
                    buildingName = snap != null ? snap.buildingName : site.Plot.DisplayName,
                    zone = site.Plot.Zone
                };
                _portfolio[site.Plot.PlotId] = item;
                BusinessReputationScore = Mathf.Clamp(BusinessReputationScore + 6, 0, 100);
            }
            item.marketValue = value;
            item.monthlyRent = rent;
            RecalculatePortfolioTotal();
            EventBus.Publish(new PropertiesUpdatedEvent());
            return item;
        }

        public bool CanSellProperty(ConstructionSite site, out string reason)
        {
            reason = string.Empty;
            if (site == null || site.Plot == null)
            {
                reason = "No property plot selected.";
                return false;
            }

            var landMgr = FindAnyObjectByType<LandManager>();
            string localPlayer = landMgr != null ? landMgr.LocalPlayerId : "local-player";
            if (economy == null || economy.ActiveMode != GameModeType.FreeBuild)
            {
                if (!site.Plot.IsOwnedBy(localPlayer))
                {
                    reason = $"Sale blocked: you do not own {site.Plot.PlotId}.";
                    return false;
                }
            }

            if (site.HasStarted && !site.IsConstructionComplete)
            {
                reason = "Sale blocked: an active or paused construction project is still in progress.";
                return false;
            }
            if (!site.IsConstructionComplete)
            {
                reason = "Complete all 10 construction stages before selling.";
                return false;
            }

            if (economy != null && economy.ActiveMode != GameModeType.FreeBuild && permits != null)
            {
                var rec = permits.GetRecord(site.Plot.PlotId);
                if (rec.inspectionStatus != InspectionStatus.OccupancyCertified ||
                    permits.GetOccupancyCertificate(site.Plot.PlotId) == null)
                {
                    reason = "Final Occupancy Inspection & Certificate required before selling or renting.";
                    return false;
                }
            }

            var bank = FindAnyObjectByType<BankingManager>();
            if (bank != null && bank.HasActiveLoanForPlot(site.Plot.PlotId))
            {
                reason = $"Sale restricted: pay off active mortgage/collateral loan on {site.Plot.PlotId} first.";
                return false;
            }

            return true;
        }

        public bool TrySellProperty(ConstructionSite site, out double saleProceeds, out string message)
        {
            saleProceeds = 0;
            if (!CanSellProperty(site, out message))
            {
                return false;
            }

            var item = RegisterOrEvaluate(site);
            if (item == null || item.isSold)
            {
                message = "Property already sold.";
                return false;
            }

            saleProceeds = item.marketValue;
            item.isSold = true;
            item.isRented = false;

            var agr = _rentalAgreements.Find(a => a.plotId == site.Plot.PlotId && a.isActive);
            if (agr != null) agr.isActive = false;

            site.Plot.MarkSold();
            BusinessReputationScore = Mathf.Clamp(BusinessReputationScore + 8, 0, 100);
            if (economy != null)
            {
                economy.Credit(saleProceeds, $"Property Sale: {item.buildingName}", site.Plot.PlotId);
                economy.AddPlayerXp(300);
            }
            RecalculatePortfolioTotal();
            EventBus.Publish(new PropertiesUpdatedEvent());
            message = $"Sold {item.buildingName} for ${saleProceeds:N0}!";
            return true;
        }

        public bool TryLeaseProperty(ConstructionSite site, out double monthlyRent, out string message)
        {
            string[] defaultTenants = { "Aria Consulting Group", "Oakwood Family Residency", "Metro Urban Retail", "Harbor Tech Suites" };
            int idx = _rentalAgreements.Count % defaultTenants.Length;
            return TryLeasePropertyToTenant(site, defaultTenants[idx], site != null && site.Plot != null ? $"{site.Plot.Zone} Lease" : "Standard Lease", out monthlyRent, out message);
        }

        public bool TryLeasePropertyToTenant(ConstructionSite site, string tenantName, string businessSummary, out double monthlyRent, out string message)
        {
            monthlyRent = 0;
            message = string.Empty;
            if (site == null || site.Plot == null || !site.IsConstructionComplete)
            {
                message = "Complete construction first.";
                return false;
            }

            var landMgr = FindAnyObjectByType<LandManager>();
            string localPlayer = landMgr != null ? landMgr.LocalPlayerId : "local-player";
            if ((economy == null || economy.ActiveMode != GameModeType.FreeBuild) && !site.Plot.IsOwnedBy(localPlayer))
            {
                message = $"Cannot lease unowned plot {site.Plot.PlotId}.";
                return false;
            }

            if (economy != null && economy.ActiveMode != GameModeType.FreeBuild && permits != null)
            {
                var rec = permits.GetRecord(site.Plot.PlotId);
                if (rec.inspectionStatus != InspectionStatus.OccupancyCertified ||
                    permits.GetOccupancyCertificate(site.Plot.PlotId) == null)
                {
                    message = "Final Occupancy Inspection & Certificate required before leasing.";
                    return false;
                }
            }

            var item = RegisterOrEvaluate(site);
            if (item == null || item.isSold)
            {
                message = "Cannot lease a sold property.";
                return false;
            }
            if (item.isRented)
            {
                monthlyRent = item.monthlyRent;
                message = $"{item.buildingName} already has an active lease.";
                return false;
            }

            item.isRented = true;
            monthlyRent = item.monthlyRent;
            site.Plot.SetRentalState(true);

            _rentalAgreements.Add(new PropertyRentalAgreement
            {
                agreementId = $"RNT-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                plotId = site.Plot.PlotId,
                buildingName = item.buildingName,
                tenantName = string.IsNullOrWhiteSpace(tenantName) ? "Oakwood Resident" : tenantName.Trim(),
                tenantBusiness = businessSummary ?? "Long-Term Lease",
                monthlyRent = monthlyRent,
                startCycleIndex = _rentCycleIndex,
                lastCollectedCycleIndex = 0,
                isActive = true,
                startedUtc = DateTime.UtcNow.ToString("O")
            });

            BusinessReputationScore = Mathf.Clamp(BusinessReputationScore + 4, 0, 100);
            EventBus.Publish(new PropertiesUpdatedEvent());
            message = $"Leased {item.buildingName} to {tenantName} at ${monthlyRent:N0}/cycle.";
            return true;
        }

        public void CollectRentalYields()
        {
            _rentCycleIndex++;
            CollectRentalYieldsForCycle(_rentCycleIndex, out _);
        }

        public bool CollectRentalYieldsForCycle(int cycleIndex, out double collectedAmount)
        {
            collectedAmount = 0;
            if (economy == null) return false;

            for (int i = 0; i < _rentalAgreements.Count; i++)
            {
                var agr = _rentalAgreements[i];
                if (!agr.isActive) continue;
                if (!_portfolio.TryGetValue(agr.plotId, out var item) || item.isSold || !item.isRented) continue;

                string key = $"{agr.agreementId}:CYCLE-{cycleIndex}";
                if (_settledRentKeys.Contains(key)) continue;

                _settledRentKeys.Add(key);
                agr.lastCollectedCycleIndex = cycleIndex;
                agr.totalRentCollected = Math.Round(agr.totalRentCollected + item.monthlyRent, 2);
                collectedAmount += item.monthlyRent;
            }

            if (collectedAmount > 0)
            {
                collectedAmount = Math.Round(collectedAmount, 2);
                TotalRentalIncomeCollected = Math.Round(TotalRentalIncomeCollected + collectedAmount, 2);
                economy.Credit(collectedAmount, $"Rental Portfolio Yield (Cycle #{cycleIndex})");
                EventBus.Publish(new PropertiesUpdatedEvent());
                return true;
            }
            return false;
        }

        public void ExportToSaveData(BankingFinanceSaveData data)
        {
            if (data == null) return;
            data.businessReputationScore = BusinessReputationScore;
            data.totalRentalIncomeCollected = TotalRentalIncomeCollected;
            data.valuationHistory = new List<PropertyValuationSnapshot>(_valuationHistory);
            data.rentalAgreements = new List<PropertyRentalAgreement>(_rentalAgreements);
            data.settledRentKeys = new List<string>(_settledRentKeys);
        }

        public void RestoreFromSaveData(BankingFinanceSaveData data)
        {
            if (data == null) return;
            BusinessReputationScore = Mathf.Clamp(data.businessReputationScore, 0, 100);
            TotalRentalIncomeCollected = Math.Max(0.0, data.totalRentalIncomeCollected);

            _valuationHistory.Clear();
            if (data.valuationHistory != null) _valuationHistory.AddRange(data.valuationHistory);

            _rentalAgreements.Clear();
            if (data.rentalAgreements != null) _rentalAgreements.AddRange(data.rentalAgreements);

            _settledRentKeys.Clear();
            if (data.settledRentKeys != null)
                for (int i = 0; i < data.settledRentKeys.Count; i++) _settledRentKeys.Add(data.settledRentKeys[i]);

            // Sync rental state back onto portfolio/plots when restored
            for (int i = 0; i < _rentalAgreements.Count; i++)
            {
                var agr = _rentalAgreements[i];
                if (!agr.isActive) continue;
                if (!_portfolio.TryGetValue(agr.plotId, out var item))
                {
                    item = new PropertyPortfolioItem
                    {
                        plotId = agr.plotId,
                        buildingName = agr.buildingName,
                        monthlyRent = agr.monthlyRent,
                        marketValue = Math.Round(agr.monthlyRent / 0.014, 2),
                        isRented = true
                    };
                    _portfolio[agr.plotId] = item;
                }
                else
                {
                    item.isRented = true;
                    item.monthlyRent = agr.monthlyRent;
                }
            }
            RecalculatePortfolioTotal();
            EventBus.Publish(new PropertiesUpdatedEvent());
        }

        private float ComputeNearbyFacilitiesScore(Vector3 plotPos)
        {
            string[] landmarks = { "CityHall_Permits", "ApexBank_HQ", "MaterialsSupplyDepot" };
            int hits = 0;
            for (int i = 0; i < landmarks.Length; i++)
            {
                var go = GameObject.Find(landmarks[i]);
                if (go != null && Vector3.Distance(plotPos, go.transform.position) <= 115f)
                    hits++;
            }
            return hits switch
            {
                3 => 1.0f,
                2 => 0.85f,
                1 => 0.72f,
                _ => 0.58f
            };
        }

        private void RecalculatePortfolioTotal()
        {
            if (economy == null) return;
            double total = 0;
            foreach (var kv in _portfolio)
            {
                if (!kv.Value.isSold) total += kv.Value.marketValue;
            }
            economy.UpdatePropertyAssetTotal(total);
        }
    }
}
