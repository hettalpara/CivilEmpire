using System;
using System.Collections.Generic;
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
    /// Handles valuation, selling, passive rental income collection, and company expansion valuation.
    /// </summary>
    public sealed class PropertyPortfolioManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private PermitInspectionManager permits;
        [SerializeField] private float rentCycleSeconds = 50f;

        private readonly Dictionary<string, PropertyPortfolioItem> _portfolio = new();
        private float _rentTimer;

        public IReadOnlyDictionary<string, PropertyPortfolioItem> Portfolio => _portfolio;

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

        public PropertyPortfolioItem RegisterOrEvaluate(ConstructionSite site)
        {
            if (site == null || !site.IsConstructionComplete || site.Plot == null) return null;

            float quality = permits != null ? permits.GetRecord(site.Plot.PlotId).structuralQualityScore01 : 0.9f;
            int floors = site.ActiveBlueprint != null ? site.ActiveBlueprint.floors : 1;
            double value = EconomyMath.CalculatePropertyMarketValue(site.Plot.LandPrice, site.MaterialCostSpent, floors, site.Plot.Zone, quality);
            double rent = EconomyMath.CalculateMonthlyRent(value, site.Plot.Zone);

            if (!_portfolio.TryGetValue(site.Plot.PlotId, out var item))
            {
                item = new PropertyPortfolioItem
                {
                    plotId = site.Plot.PlotId,
                    buildingName = site.ActiveBlueprint != null ? site.ActiveBlueprint.projectName : site.Plot.DisplayName,
                    zone = site.Plot.Zone
                };
                _portfolio[site.Plot.PlotId] = item;
            }
            item.marketValue = value;
            item.monthlyRent = rent;
            RecalculatePortfolioTotal();
            EventBus.Publish(new PropertiesUpdatedEvent());
            return item;
        }

        public bool TrySellProperty(ConstructionSite site, out double saleProceeds, out string message)
        {
            saleProceeds = 0;
            message = string.Empty;
            if (site == null || !site.IsConstructionComplete)
            {
                message = "Complete all 10 construction stages before selling.";
                return false;
            }

            if (economy != null && economy.ActiveMode != GameModeType.FreeBuild && permits != null)
            {
                var rec = permits.GetRecord(site.Plot.PlotId);
                if (rec.inspectionStatus != InspectionStatus.OccupancyCertified)
                {
                    message = "Final Occupancy Inspection required before selling or renting.";
                    return false;
                }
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
            site.Plot.MarkSold();
            if (economy != null)
            {
                economy.Credit(saleProceeds, $"Property Sale: {item.buildingName}");
                economy.AddPlayerXp(300);
            }
            RecalculatePortfolioTotal();
            EventBus.Publish(new PropertiesUpdatedEvent());
            message = $"Sold {item.buildingName} for ${saleProceeds:N0}!";
            return true;
        }

        public bool TryLeaseProperty(ConstructionSite site, out double monthlyRent, out string message)
        {
            monthlyRent = 0;
            message = string.Empty;
            if (site == null || !site.IsConstructionComplete)
            {
                message = "Complete construction first.";
                return false;
            }

            if (economy != null && economy.ActiveMode != GameModeType.FreeBuild && permits != null)
            {
                var rec = permits.GetRecord(site.Plot.PlotId);
                if (rec.inspectionStatus != InspectionStatus.OccupancyCertified)
                {
                    message = "Final Occupancy Inspection required before leasing.";
                    return false;
                }
            }

            var item = RegisterOrEvaluate(site);
            if (item == null || item.isSold)
            {
                message = "Cannot lease a sold property.";
                return false;
            }

            item.isRented = true;
            monthlyRent = item.monthlyRent;
            site.Plot.SetRentalState(true);
            EventBus.Publish(new PropertiesUpdatedEvent());
            message = $"Leased {item.buildingName} at ${monthlyRent:N0}/cycle.";
            return true;
        }

        public void CollectRentalYields()
        {
            if (economy == null) return;
            double total = 0;
            foreach (var kv in _portfolio)
            {
                if (kv.Value.isRented && !kv.Value.isSold) total += kv.Value.monthlyRent;
            }
            if (total > 0)
            {
                economy.Credit(total, "Rental Portfolio Yield");
            }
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
