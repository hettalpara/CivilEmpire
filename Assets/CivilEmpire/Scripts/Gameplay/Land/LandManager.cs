using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Network;
using UnityEngine;

namespace CivilEmpire.Land
{
    public readonly struct LandRegistryUpdatedEvent : IGameEvent { }

    /// <summary>
    /// Centralized Land Marketplace, Purchasing, Certificate Generation & Persistence Manager.
    /// Guarantees single ownership, balance checks, duplicate-tap idempotency, and server-compatible contracts.
    /// </summary>
    public sealed class LandManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private BackendApiClient backendApi;
        [SerializeField] private bool autoLoadAndPersist = true;

        private readonly List<LandPlot> _plots = new();
        private readonly List<OwnershipCertificate> _certificates = new();
        private readonly HashSet<string> _inFlightPlotPurchases = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _processedIdempotencyKeys = new(StringComparer.OrdinalIgnoreCase);

        private LandRegistrySaveService _saveService;
        private ILandMarketplaceGateway _gateway;
        private string _activeSaveSlot = LandRegistrySaveService.DefaultSlotName;

        public string LocalPlayerId => backendApi != null && !string.IsNullOrEmpty(backendApi.PlayerId) ? backendApi.PlayerId : "local-player";
        public IReadOnlyList<LandPlot> Plots => _plots;
        public IReadOnlyList<OwnershipCertificate> Certificates => _certificates;
        public LandPlot SelectedPlot { get; private set; }
        public OwnershipCertificate LatestCertificate { get; private set; }

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (backendApi == null) backendApi = FindAnyObjectByType<BackendApiClient>();
            _saveService = new LandRegistrySaveService();
            _gateway = new BackendLandGateway(backendApi);
            RefreshScenePlots();
            if (autoLoadAndPersist)
            {
                LoadRegistry();
            }
        }

        private void OnEnable()
        {
            EventBus.Subscribe<PlotSelectedEvent>(OnPlotSelected);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<PlotSelectedEvent>(OnPlotSelected);
        }

        public void ConfigureSaveSlotForTests(string slotName, bool loadImmediately = false)
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            _saveService ??= new LandRegistrySaveService();
            if (!string.IsNullOrWhiteSpace(slotName)) _activeSaveSlot = slotName;
            if (loadImmediately) LoadRegistry(_activeSaveSlot);
        }

        public void RefreshScenePlots()
        {
            _plots.Clear();
            _plots.AddRange(FindObjectsByType<LandPlot>());
            if (SelectedPlot == null && _plots.Count > 0)
            {
                SelectedPlot = _plots[0];
            }
        }

        public void RegisterPlot(LandPlot plot)
        {
            if (plot != null && !_plots.Contains(plot))
            {
                _plots.Add(plot);
                if (SelectedPlot == null) SelectedPlot = plot;
            }
        }

        public void SelectPlot(LandPlot plot)
        {
            if (SelectedPlot != null && SelectedPlot != plot) SelectedPlot.SetHighlighted(false);
            SelectedPlot = plot;
            if (SelectedPlot != null) SelectedPlot.SetHighlighted(true);
            EventBus.Publish(new LandRegistryUpdatedEvent());
        }

        public LandPlot GetPlotById(string plotId)
        {
            if (string.IsNullOrEmpty(plotId)) return null;
            for (int i = 0; i < _plots.Count; i++)
            {
                if (string.Equals(_plots[i].PlotId, plotId, StringComparison.OrdinalIgnoreCase))
                    return _plots[i];
            }
            return null;
        }

        public OwnershipCertificate GetCertificateForPlot(string plotId)
        {
            for (int i = _certificates.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_certificates[i].plotId, plotId, StringComparison.OrdinalIgnoreCase))
                    return _certificates[i];
            }
            return null;
        }

        public bool CanPlayerBuildOnPlot(LandPlot plot, string playerId = null)
        {
            if (plot == null) return false;
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild)
                return plot.OwnershipStatus != PlotOwnershipStatus.Unavailable;
            string pid = string.IsNullOrEmpty(playerId) ? LocalPlayerId : playerId;
            return plot.IsOwnedBy(pid);
        }

        public List<string> GetDistrictNames()
        {
            var list = new List<string> { "All Districts" };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _plots.Count; i++)
            {
                string d = _plots[i].DistrictName;
                if (!string.IsNullOrWhiteSpace(d) && seen.Add(d)) list.Add(d);
            }
            return list;
        }

        public List<LandPlot> QueryPlots(
            LandFilterBucket bucket,
            string searchPlotId,
            string districtFilter,
            ZoneType? zoneFilter,
            LandSortOption sortOption,
            string ownerIdFilter = null)
        {
            string pid = string.IsNullOrEmpty(ownerIdFilter) ? LocalPlayerId : ownerIdFilter;
            string search = searchPlotId?.Trim() ?? string.Empty;
            bool filterDistrict = !string.IsNullOrEmpty(districtFilter) &&
                                  !string.Equals(districtFilter, "All Districts", StringComparison.OrdinalIgnoreCase);

            var results = new List<LandPlot>();
            for (int i = 0; i < _plots.Count; i++)
            {
                var p = _plots[i];
                if (p == null) continue;

                switch (bucket)
                {
                    case LandFilterBucket.Available:
                        if (p.OwnershipStatus != PlotOwnershipStatus.Available) continue;
                        break;
                    case LandFilterBucket.Owned:
                        if (!p.IsOwnedBy(pid) && p.OwnershipStatus != PlotOwnershipStatus.Owned) continue;
                        break;
                    case LandFilterBucket.Reserved:
                        if (p.OwnershipStatus != PlotOwnershipStatus.Reserved) continue;
                        break;
                    case LandFilterBucket.Unavailable:
                        if (p.OwnershipStatus != PlotOwnershipStatus.Unavailable) continue;
                        break;
                }

                if (!string.IsNullOrEmpty(search))
                {
                    bool idMatch = p.PlotId.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool nameMatch = p.DisplayName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!idMatch && !nameMatch) continue;
                }

                if (filterDistrict && !string.Equals(p.DistrictName, districtFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (zoneFilter.HasValue && p.Zone != zoneFilter.Value)
                    continue;

                results.Add(p);
            }

            results.Sort((a, b) => sortOption switch
            {
                LandSortOption.PriceAsc => a.MarketPrice.CompareTo(b.MarketPrice),
                LandSortOption.PriceDesc => b.MarketPrice.CompareTo(a.MarketPrice),
                LandSortOption.AreaDesc => b.AreaSqm.CompareTo(a.AreaSqm),
                LandSortOption.AreaAsc => a.AreaSqm.CompareTo(b.AreaSqm),
                _ => string.Compare(a.PlotId, b.PlotId, StringComparison.OrdinalIgnoreCase)
            });

            return results;
        }

        public List<LandPlot> GetOwnedPlots(string ownerId = null)
        {
            string pid = string.IsNullOrEmpty(ownerId) ? LocalPlayerId : ownerId;
            var owned = new List<LandPlot>();
            for (int i = 0; i < _plots.Count; i++)
            {
                if (_plots[i] != null && _plots[i].IsOwnedBy(pid)) owned.Add(_plots[i]);
            }
            return owned;
        }

        public void GetOwnedPortfolioMetrics(string ownerId, out int count, out double totalAreaSqm, out double totalPurchaseValue)
        {
            count = 0;
            totalAreaSqm = 0;
            totalPurchaseValue = 0;
            var owned = GetOwnedPlots(ownerId);
            count = owned.Count;
            for (int i = 0; i < owned.Count; i++)
            {
                totalAreaSqm += owned[i].AreaSqm;
                totalPurchaseValue += owned[i].Certificate != null ? owned[i].Certificate.purchasePrice : owned[i].MarketPrice;
            }
        }

        // Backward-compatible signature preserved for existing tests & callers
        public bool TryPurchasePlot(LandPlot plot, string ownerId = "local-player", string ownerName = "Owner")
        {
            return TryPurchasePlot(plot, ownerId, ownerName, out _, string.Empty).Success;
        }

        public LandPurchaseResult TryPurchasePlot(
            LandPlot plot,
            string ownerId,
            string ownerName,
            out OwnershipCertificate certificate,
            string idempotencyKey = "")
        {
            var res = TryPurchasePlot(plot, ownerId, ownerName, idempotencyKey);
            certificate = res.Certificate;
            return res;
        }

        public LandPurchaseResult TryPurchasePlot(LandPlot plot, string ownerId, string ownerName, string idempotencyKey)
        {
            var result = new LandPurchaseResult { Plot = plot };

            if (plot == null)
            {
                result.Message = "Select a valid land plot before purchasing.";
                return result;
            }

            if (economy == null)
            {
                result.Message = "Economy service unavailable.";
                return result;
            }

            string resolvedOwnerId = string.IsNullOrWhiteSpace(ownerId) ? LocalPlayerId : ownerId;
            string resolvedOwnerName = string.IsNullOrWhiteSpace(ownerName) ? "Alex Mercer" : ownerName.Trim();
            string resolvedKey = string.IsNullOrWhiteSpace(idempotencyKey)
                ? $"BUY-{plot.PlotId}-{resolvedOwnerId}-{DateTime.UtcNow:yyyyMMddHHmmssfff}"
                : idempotencyKey.Trim();

            // Prevent duplicate purchase from rapid repeated taps or replayed idempotency keys
            if (_inFlightPlotPurchases.Contains(plot.PlotId) || _processedIdempotencyKeys.Contains(resolvedKey))
            {
                result.Message = "Purchase already processing or completed for this request.";
                return result;
            }

            _inFlightPlotPurchases.Add(plot.PlotId);
            try
            {
                if (plot.OwnershipStatus == PlotOwnershipStatus.Reserved)
                {
                    result.Message = $"{plot.PlotId} is currently reserved and cannot be purchased.";
                    return result;
                }

                if (plot.OwnershipStatus == PlotOwnershipStatus.Unavailable)
                {
                    result.Message = $"{plot.PlotId} is marked unavailable by city zoning.";
                    return result;
                }

                if (plot.OwnershipStatus == PlotOwnershipStatus.Owned || !string.IsNullOrEmpty(plot.OwnerId))
                {
                    result.Message = $"{plot.PlotId} is already owned by {plot.OwnerName}.";
                    return result;
                }

                double price = plot.MarketPrice;
                if (price <= 0)
                {
                    result.Message = "Invalid plot price.";
                    return result;
                }

                if (!economy.CanAfford(price))
                {
                    result.Message = $"Insufficient funds! Need ${price:N0}, current balance is ${economy.CashBalance:N0}.";
                    return result;
                }

                if (!economy.TryDebit(price, $"Land Purchase: {plot.PlotId} ({plot.DisplayName})", out var tx, plot.PlotId, resolvedKey))
                {
                    result.Message = "Wallet debit declined due to insufficient funds.";
                    return result;
                }

                _processedIdempotencyKeys.Add(resolvedKey);

                string certNo = $"CERT-CE-{DateTime.UtcNow:yyyy}-{UnityEngine.Random.Range(100000, 999999)}";
                string deedId = $"CE-DEED-{DateTime.UtcNow:yyyy}-{UnityEngine.Random.Range(1000, 9999)}";
                string vCode = OwnershipCertificate.GenerateVerificationCode(certNo, plot.PlotId, resolvedOwnerId, tx.transactionId);

                var cert = new OwnershipCertificate
                {
                    deedId = deedId,
                    certificateNumber = certNo,
                    ownerId = resolvedOwnerId,
                    ownerName = resolvedOwnerName,
                    plotId = plot.PlotId,
                    plotName = plot.DisplayName,
                    districtName = plot.DistrictName,
                    landAreaSqm = plot.AreaSqm,
                    dimensionsText = $"{plot.LengthMeters:F0}m x {plot.WidthMeters:F0}m",
                    zone = plot.Zone,
                    purchasePrice = price,
                    issuedUtc = DateTime.UtcNow.ToString("O"),
                    transactionId = tx.transactionId,
                    verificationStatus = "VERIFIED (IN-GAME)",
                    verificationCode = vCode,
                    disclaimer = OwnershipCertificate.DefaultDisclaimer,
                    isMortgaged = false
                };

                _certificates.Add(cert);
                LatestCertificate = cert;
                plot.AssignOwnership(cert);
                if (SelectedPlot != null && SelectedPlot != plot) SelectedPlot.SetHighlighted(false);
                SelectedPlot = plot;
                SelectedPlot.SetHighlighted(true);
                economy.AddPlayerXp(80);

                if (autoLoadAndPersist)
                {
                    SaveRegistry(_activeSaveSlot);
                }

                // Server-authoritative multiplayer sync (never transmits client price)
                _gateway?.SubmitAuthoritativePurchase(plot.PlotId, resolvedOwnerId, resolvedKey, (serverOk, serverMsg) =>
                {
                    if (!serverOk && economy != null && economy.ActiveMode == GameModeType.Multiplayer)
                    {
                        economy.Credit(price, $"Rollback Rejected Land Purchase: {plot.PlotId}");
                        _certificates.Remove(cert);
                        plot.AssignOwnership(null);
                        EventBus.Publish(new LandRegistryUpdatedEvent());
                    }
                });

                EventBus.Publish(new LandRegistryUpdatedEvent());

                result.Success = true;
                result.Certificate = cert;
                result.Transaction = tx;
                result.Message = $"Purchased {plot.DisplayName} ({plot.PlotId}) for ${price:N0}! Certificate {certNo} issued.";
                return result;
            }
            finally
            {
                _inFlightPlotPurchases.Remove(plot.PlotId);
            }
        }

        public bool SaveRegistry(string slotName = null)
        {
            _saveService ??= new LandRegistrySaveService();
            string targetSlot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;

            var save = new LandRegistrySaveData
            {
                playerId = LocalPlayerId,
                localPrototypeCash = economy != null ? economy.CashBalance : 150000.0,
                localPrototypeXp = economy != null ? economy.PlayerXp : 0
            };

            for (int i = 0; i < _plots.Count; i++)
            {
                var p = _plots[i];
                if (p == null) continue;
                save.plots.Add(new LandPlotSaveRecord
                {
                    plotId = p.PlotId,
                    ownershipStatus = p.OwnershipStatus,
                    ownerId = p.OwnerId,
                    ownerName = p.OwnerName,
                    isMortgaged = p.Certificate != null && p.Certificate.isMortgaged,
                    isRented = p.IsRentedOut,
                    isSold = p.IsSold
                });
            }

            if (economy != null)
            {
                for (int i = 0; i < economy.TransactionHistory.Count; i++)
                {
                    save.transactions.Add(economy.TransactionHistory[i]);
                }
            }

            for (int i = 0; i < _certificates.Count; i++)
            {
                save.certificates.Add(_certificates[i]);
            }

            return _saveService.Save(save, targetSlot);
        }

        public bool LoadRegistry(string slotName = null)
        {
            _saveService ??= new LandRegistrySaveService();
            string targetSlot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;

            if (!_saveService.TryLoad(out var data, targetSlot)) return false;

            _certificates.Clear();
            var certByPlot = new Dictionary<string, OwnershipCertificate>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < data.certificates.Count; i++)
            {
                var c = data.certificates[i];
                if (c == null || string.IsNullOrEmpty(c.plotId)) continue;
                _certificates.Add(c);
                certByPlot[c.plotId] = c;
                LatestCertificate = c;
            }

            if (economy != null && economy.ActiveMode != GameModeType.Multiplayer)
            {
                economy.RestoreLocalPrototypeWallet(data.localPrototypeCash, data.localPrototypeXp, data.transactions);
            }

            for (int i = 0; i < data.plots.Count; i++)
            {
                var rec = data.plots[i];
                var plot = GetPlotById(rec.plotId);
                if (plot == null) continue;
                certByPlot.TryGetValue(rec.plotId, out var cert);
                plot.ApplySavedState(rec, cert);
            }

            EventBus.Publish(new LandRegistryUpdatedEvent());
            return true;
        }

        public void DeleteRegistrySave(string slotName = null)
        {
            _saveService ??= new LandRegistrySaveService();
            _saveService.Delete(string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName);
        }

        private void OnPlotSelected(PlotSelectedEvent evt)
        {
            SelectPlot(evt.Plot);
        }
    }
}
