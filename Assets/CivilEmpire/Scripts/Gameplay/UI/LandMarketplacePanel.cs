using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Player;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly Land Marketplace (search, district/zone/status filters, price/area sort, plot details)
    /// and Owned Land Management Dashboard (portfolio totals, certificates, construction entry, tx history).
    /// </summary>
    public sealed class LandMarketplacePanel
    {
        private readonly LandManager _land;
        private readonly PlayerEconomyManager _economy;
        private readonly PermitInspectionManager _permits;
        private readonly PlayerController _player;
        private readonly LandSystemModals _modals;
        private readonly Action<string> _setBanner;
        private readonly Action _closeDrawer;
        private readonly Action<LandPlot> _enterConstructionMode;
        private readonly Action<LandPlot> _openArchStudio;
        private readonly Action _rebuildRequested;

        // Marketplace query state
        private LandFilterBucket _filterBucket = LandFilterBucket.All;
        private string _searchQuery = string.Empty;
        private string _districtFilter = "All Districts";
        private ZoneType? _zoneFilter;
        private LandSortOption _sortOption = LandSortOption.PlotIdAsc;

        public LandMarketplacePanel(
            LandManager land,
            PlayerEconomyManager economy,
            PermitInspectionManager permits,
            PlayerController player,
            LandSystemModals modals,
            Action<string> setBanner,
            Action closeDrawer,
            Action<LandPlot> enterConstructionMode,
            Action rebuildRequested,
            Action<LandPlot> openArchStudio = null)
        {
            _land = land;
            _economy = economy;
            _permits = permits;
            _player = player;
            _modals = modals;
            _setBanner = setBanner;
            _closeDrawer = closeDrawer;
            _enterConstructionMode = enterConstructionMode;
            _rebuildRequested = rebuildRequested;
            _openArchStudio = openArchStudio;
        }

        public void BuildMarketplaceTab(Transform contentRoot, Text headerText)
        {
            headerText.text = "CIVIL EMPIRE LAND MARKETPLACE — DISTRICTS, ZONING & OWNERSHIP";
            if (_land == null)
            {
                UIBuilderHelper.CreateText("NoLandMgr", contentRoot, "LandManager unavailable.", 18, Color.white);
                return;
            }

            string ownerId = _land.LocalPlayerId;
            string ownerName = _player != null ? _player.PlayerName : "Alex Mercer";

            // 1. Top Toolbar: Status Buckets + Search + Filters + Sort
            var bar = UIBuilderHelper.CreatePanel("MarketToolbar", contentRoot, new Color(0.12f, 0.16f, 0.23f, 0.96f),
                new Vector2(0.01f, 0.80f), new Vector2(0.99f, 0.98f), Vector2.zero, Vector2.zero);

            // Row 1: Bucket Buttons + Search Box
            var row1 = UIBuilderHelper.CreatePanel("Row1", bar, new Color(0, 0, 0, 0),
                new Vector2(0.01f, 0.52f), new Vector2(0.99f, 0.96f), Vector2.zero, Vector2.zero);
            var h1 = row1.gameObject.AddComponent<HorizontalLayoutGroup>();
            h1.spacing = 6;
            h1.childForceExpandWidth = true;
            h1.childForceExpandHeight = true;

            AddBucketBtn(row1, "All Plots", LandFilterBucket.All);
            AddBucketBtn(row1, "Available", LandFilterBucket.Available);
            AddBucketBtn(row1, "Owned", LandFilterBucket.Owned);
            AddBucketBtn(row1, "Reserved", LandFilterBucket.Reserved);

            var searchField = UIBuilderHelper.CreateInputField("SearchPlotId", row1, "Search Plot ID...", _searchQuery, 15);
            searchField.onEndEdit.AddListener(val =>
            {
                _searchQuery = val ?? string.Empty;
                _rebuildRequested?.Invoke();
            });
            UIBuilderHelper.CreateButton("ClearSearchBtn", row1, "Clear", new Color(0.28f, 0.34f, 0.42f), () =>
            {
                _searchQuery = string.Empty;
                _districtFilter = "All Districts";
                _zoneFilter = null;
                _filterBucket = LandFilterBucket.All;
                _rebuildRequested?.Invoke();
            }, 14);

            // Row 2: District Filter + Zoning Filter + Sort Cycle + Wallet Summary
            var row2 = UIBuilderHelper.CreatePanel("Row2", bar, new Color(0, 0, 0, 0),
                new Vector2(0.01f, 0.04f), new Vector2(0.99f, 0.48f), Vector2.zero, Vector2.zero);
            var h2 = row2.gameObject.AddComponent<HorizontalLayoutGroup>();
            h2.spacing = 6;
            h2.childForceExpandWidth = true;
            h2.childForceExpandHeight = true;

            UIBuilderHelper.CreateButton("DistrictCycleBtn", row2, $"District: {Shorten(_districtFilter, 18)}",
                new Color(0.20f, 0.30f, 0.44f), CycleDistrictFilter, 14);

            string zoneLabel = _zoneFilter.HasValue ? _zoneFilter.Value.ToString() : "All Zones";
            UIBuilderHelper.CreateButton("ZoneCycleBtn", row2, $"Zone: {zoneLabel}",
                new Color(0.24f, 0.32f, 0.46f), CycleZoneFilter, 14);

            UIBuilderHelper.CreateButton("SortCycleBtn", row2, $"Sort: {SortLabel(_sortOption)}",
                new Color(0.28f, 0.34f, 0.48f), CycleSortOption, 14);

            double cash = _economy != null ? _economy.CashBalance : 0;
            var cashLbl = UIBuilderHelper.CreateText("WalletLbl", row2, $"Wallet: <color=#6CE59A>${cash:N0}</color>", 15, Color.white, TextAnchor.MiddleRight);
            cashLbl.gameObject.AddComponent<LayoutElement>().minWidth = 170f;

            // 2. Left Scroll List: Filtered Plots
            var listContent = UIBuilderHelper.CreateScrollColumn("PlotList", contentRoot, new Vector2(0.01f, 0.02f), new Vector2(0.47f, 0.78f), 6);
            var filtered = _land.QueryPlots(_filterBucket, _searchQuery, _districtFilter, _zoneFilter, _sortOption, ownerId);

            if (filtered.Count == 0)
            {
                UIBuilderHelper.CreateText("EmptyFilter", listContent, "No land plots match current filters.", 16, Color.gray);
            }
            else
            {
                for (int i = 0; i < filtered.Count; i++)
                {
                    var p = filtered[i];
                    string tag = StatusShortTag(p, ownerId);
                    Color btnColor = _land.SelectedPlot == p ? new Color(0.18f, 0.44f, 0.66f) : RowBgColor(p);
                    var btn = UIBuilderHelper.CreateButton($"Item_{p.PlotId}", listContent,
                        $"<b>{p.PlotId}</b> — {p.DisplayName}\n{p.Zone} • {p.AreaSqm:N0} m² • ${p.MarketPrice:N0} [{tag}]",
                        btnColor, () =>
                        {
                            _land.SelectPlot(p);
                            _rebuildRequested?.Invoke();
                        }, 14);
                    var le = btn.gameObject.AddComponent<LayoutElement>();
                    le.minHeight = 56f;
                }
            }

            // 3. Right Panel: Selected Plot Full Details & Purchase
            var detailCol = UIBuilderHelper.CreateScrollColumn("PlotDetails", contentRoot, new Vector2(0.49f, 0.02f), new Vector2(0.99f, 0.78f), 8);
            var sel = _land.SelectedPlot;
            if (sel == null && filtered.Count > 0) sel = filtered[0];
            if (sel == null)
            {
                UIBuilderHelper.CreateText("None", detailCol, "Select a plot on the left to view full parcel data.", 17, Color.white);
                return;
            }

            var statusCol = sel.GetStatusColor();
            string statusHex = ColorUtility.ToHtmlStringRGB(statusCol);
            var sb = new StringBuilder();
            sb.AppendLine($"<b><size=19>{sel.DisplayName} ({sel.PlotId})</size></b>");
            sb.AppendLine($"<b>Status:</b> <color=#{statusHex}>{sel.OwnershipStatus.ToString().ToUpperInvariant()}</color>" +
                          (sel.OwnershipStatus == PlotOwnershipStatus.Owned ? $"  (Owner: {sel.OwnerName})" : ""));
            sb.AppendLine($"<b>District:</b> {sel.DistrictName}");
            sb.AppendLine($"<b>Zoning Category:</b> {sel.Zone}  |  <b>Max Floors:</b> {sel.MaxAllowedFloors}");
            sb.AppendLine($"<b>Dimensions & Area:</b> {sel.LengthMeters:F0}m x {sel.WidthMeters:F0}m  (<b>{sel.AreaSqm:N0} m²</b>)");
            sb.AppendLine($"<b>Base Valuation:</b> ${sel.BasePrice:N0}");
            sb.AppendLine($"<b>Current Market Price:</b> <color=#FFD166>${sel.MarketPrice:N0}</color>");
            sb.AppendLine($"<b>Road Access:</b> {sel.RoadAccess}");
            sb.AppendLine($"<b>Building Restrictions:</b> {sel.BuildingRestrictions}");

            if (sel.Certificate != null)
            {
                sb.AppendLine($"<b>Certificate:</b> {sel.Certificate.certificateNumber} ({sel.Certificate.verificationCode})");
            }

            var infoTxt = UIBuilderHelper.CreateText("PlotDetailText", detailCol, sb.ToString(), 15, new Color(0.92f, 0.96f, 1f), TextAnchor.UpperLeft);
            infoTxt.gameObject.AddComponent<LayoutElement>().minHeight = 205f;

            bool isAvailable = sel.OwnershipStatus == PlotOwnershipStatus.Available && string.IsNullOrEmpty(sel.OwnerId);
            if (isAvailable)
            {
                bool affordable = _economy != null && _economy.CanAfford(sel.MarketPrice);
                string label = affordable
                    ? $"PURCHASE PLOT (${sel.MarketPrice:N0})"
                    : $"INSUFFICIENT FUNDS (Need ${sel.MarketPrice:N0})";
                Color c = affordable ? new Color(0.15f, 0.58f, 0.30f) : new Color(0.55f, 0.32f, 0.16f);
                AddDetailBtn(detailCol, "BuyPlotBtn", label, c, () =>
                {
                    if (_modals != null)
                    {
                        _modals.OpenPurchaseConfirm(sel, ownerId, ownerName);
                    }
                    else
                    {
                        var res = _land.TryPurchasePlot(sel, ownerId, ownerName, string.Empty);
                        _setBanner?.Invoke(res.Message);
                        _rebuildRequested?.Invoke();
                    }
                });
            }
            else if (sel.OwnershipStatus == PlotOwnershipStatus.Owned)
            {
                bool mine = sel.IsOwnedBy(ownerId);
                if (mine)
                {
                    if (sel.Certificate != null && _modals != null)
                    {
                        AddDetailBtn(detailCol, "ViewCertBtn", $"VIEW OWNERSHIP CERTIFICATE ({sel.Certificate.certificateNumber})",
                            new Color(0.16f, 0.46f, 0.70f), () => _modals.OpenCertificate(sel.Certificate));
                    }
                    AddDetailBtn(detailCol, "DesignStudioBtn", "2D / 3D ARCHITECTURE DESIGN EDITOR",
                        new Color(0.18f, 0.44f, 0.68f), () => _openArchStudio?.Invoke(sel));
                    AddDetailBtn(detailCol, "EnterConstructBtn", "ENTER CONSTRUCTION MODE ON THIS PLOT",
                        new Color(0.80f, 0.44f, 0.10f), () => _enterConstructionMode?.Invoke(sel));
                }
                else
                {
                    AddDetailBtn(detailCol, "BlockedOwnedBtn", $"OWNED BY {sel.OwnerName.ToUpperInvariant()} — CANNOT BUY OR BUILD",
                        new Color(0.45f, 0.18f, 0.18f), () =>
                        {
                            _setBanner?.Invoke($"{sel.PlotId} belongs to {sel.OwnerName}. Purchase & construction are blocked.");
                        });
                }
            }
            else
            {
                AddDetailBtn(detailCol, "UnavailablePlotBtn", $"PLOT {sel.OwnershipStatus.ToString().ToUpperInvariant()} — NOT FOR SALE",
                    new Color(0.36f, 0.38f, 0.42f), () =>
                    {
                        _setBanner?.Invoke($"{sel.PlotId} is {sel.OwnershipStatus} and cannot be purchased.");
                    });
            }

            AddDetailBtn(detailCol, "NavPlotBtn", $"WALK / NAVIGATE TO {sel.PlotId}",
                new Color(0.20f, 0.38f, 0.58f), () => NavigatePlayerToPlot(sel));
        }

        public void BuildOwnedLandDashboardTab(Transform contentRoot, Text headerText)
        {
            headerText.text = "OWNED LAND PORTFOLIO, CERTIFICATES & TRANSACTION LEDGER";
            if (_land == null)
            {
                UIBuilderHelper.CreateText("NoLandMgr", contentRoot, "LandManager unavailable.", 18, Color.white);
                return;
            }

            string ownerId = _land.LocalPlayerId;
            _land.GetOwnedPortfolioMetrics(ownerId, out int totalOwned, out double totalSqm, out double totalValue);
            double cash = _economy != null ? _economy.CashBalance : 0.0;

            // Top KPI Summary Strip
            var kpiBar = UIBuilderHelper.CreatePanel("OwnedKpiStrip", contentRoot, new Color(0.11f, 0.17f, 0.24f, 0.96f),
                new Vector2(0.01f, 0.84f), new Vector2(0.99f, 0.98f), Vector2.zero, Vector2.zero);
            var h = kpiBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 10;
            h.padding = new RectOffset(10, 10, 6, 6);
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;

            CreateKpiCard(kpiBar, "Total Plots Owned", $"{totalOwned}", new Color(0.14f, 0.42f, 0.28f));
            CreateKpiCard(kpiBar, "Total Land Area", $"{totalSqm:N0} m²", new Color(0.16f, 0.34f, 0.52f));
            CreateKpiCard(kpiBar, "Total Purchase Value", $"${totalValue:N0}", new Color(0.46f, 0.34f, 0.14f));
            CreateKpiCard(kpiBar, "Wallet Balance", $"${cash:N0}", new Color(0.18f, 0.28f, 0.40f));

            // Left: Owned Land Cards
            var ownedCol = UIBuilderHelper.CreateScrollColumn("OwnedPlotsList", contentRoot,
                new Vector2(0.01f, 0.02f), new Vector2(0.56f, 0.82f), 8);

            var owned = _land.GetOwnedPlots(ownerId);
            if (owned.Count == 0)
            {
                UIBuilderHelper.CreateText("NoOwned", ownedCol,
                    "You do not own any plots yet.\nOpen 'Land Market' to purchase an Available (Green) plot.",
                    17, new Color(0.86f, 0.90f, 0.96f), TextAnchor.UpperLeft);
            }
            else
            {
                for (int i = 0; i < owned.Count; i++)
                {
                    var p = owned[i];
                    var site = p.GetComponent<ConstructionSite>();
                    var rec = _permits != null ? _permits.GetRecord(p.PlotId) : null;
                    string buildState = site != null && site.IsConstructionComplete
                        ? "Completed"
                        : (site != null && site.HasStarted
                            ? $"Building: {site.CurrentStage} ({site.StageProgress01 * 100f:F0}%)"
                            : (rec != null && rec.permitStatus == PermitStatus.Approved ? "Permit Approved — Ready to Build" : "Ready for Permit & Build"));

                    var card = UIBuilderHelper.CreatePanel($"OwnedCard_{p.PlotId}", ownedCol, new Color(0.14f, 0.19f, 0.26f, 0.98f),
                        Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                    var cardLe = card.gameObject.AddComponent<LayoutElement>();
                    cardLe.minHeight = 128f;

                    var info = UIBuilderHelper.CreateText("Info", card,
                        $"<b>{p.PlotId} — {p.DisplayName}</b>  [{p.Zone}]\n" +
                        $"{p.DistrictName} • {p.AreaSqm:N0} m² • Paid: ${(p.Certificate != null ? p.Certificate.purchasePrice : p.MarketPrice):N0}\n" +
                        $"Construction: <color=#FFD166>{buildState}</color>",
                        14, Color.white, TextAnchor.UpperLeft);
                    var infoRt = info.GetComponent<RectTransform>();
                    infoRt.anchorMin = new Vector2(0.02f, 0.42f);
                    infoRt.anchorMax = new Vector2(0.98f, 0.96f);
                    infoRt.offsetMin = Vector2.zero;
                    infoRt.offsetMax = Vector2.zero;

                    var btnRow = UIBuilderHelper.CreatePanel("Actions", card, new Color(0, 0, 0, 0),
                        new Vector2(0.02f, 0.06f), new Vector2(0.98f, 0.38f), Vector2.zero, Vector2.zero);
                    var bh = btnRow.gameObject.AddComponent<HorizontalLayoutGroup>();
                    bh.spacing = 6;
                    bh.childForceExpandWidth = true;
                    bh.childForceExpandHeight = true;

                    if (p.Certificate != null && _modals != null)
                    {
                        UIBuilderHelper.CreateButton("CertBtn", btnRow, "CERTIFICATE / PDF", new Color(0.16f, 0.46f, 0.70f),
                            () => _modals.OpenCertificate(p.Certificate), 13);
                    }
                    UIBuilderHelper.CreateButton("ArchBtn", btnRow, "2D/3D DESIGN", new Color(0.22f, 0.38f, 0.64f),
                        () => _openArchStudio?.Invoke(p), 13);
                    UIBuilderHelper.CreateButton("BuildBtn", btnRow, "BUILD", new Color(0.80f, 0.44f, 0.10f),
                        () => _enterConstructionMode?.Invoke(p), 13);
                    UIBuilderHelper.CreateButton("GoBtn", btnRow, "GO TO PLOT", new Color(0.20f, 0.50f, 0.36f),
                        () => NavigatePlayerToPlot(p), 13);
                }
            }

            // Right: Immutable Transaction Ledger
            var txCol = UIBuilderHelper.CreateScrollColumn("TransactionLedger", contentRoot,
                new Vector2(0.58f, 0.02f), new Vector2(0.99f, 0.82f), 6);
            var txHeader = UIBuilderHelper.CreateText("TxHdr", txCol, "<b>WALLET TRANSACTION HISTORY (IMMUTABLE)</b>", 15, new Color(0.98f, 0.84f, 0.30f));
            txHeader.gameObject.AddComponent<LayoutElement>().minHeight = 28f;

            var txs = _economy != null ? _economy.TransactionHistory : null;
            if (txs == null || txs.Count == 0)
            {
                UIBuilderHelper.CreateText("NoTx", txCol, "No transactions recorded in this session yet.", 14, Color.gray);
            }
            else
            {
                for (int i = txs.Count - 1; i >= 0; i--)
                {
                    var tx = txs[i];
                    string color = tx.type == "DEBIT" ? "#FF8A80" : "#6CE59A";
                    string sign = tx.type == "DEBIT" ? "-" : "+";
                    var row = UIBuilderHelper.CreatePanel($"Tx_{i}", txCol, new Color(0.13f, 0.16f, 0.22f, 0.92f),
                        Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                    row.gameObject.AddComponent<LayoutElement>().minHeight = 52f;
                    UIBuilderHelper.CreateText("Txt", row,
                        $"<b>{tx.reason}</b>\n<color={color}>{sign}${tx.amount:N0}</color>  |  Bal: ${tx.balanceAfter:N0}  |  {tx.transactionId}",
                        13, new Color(0.90f, 0.94f, 0.98f), TextAnchor.MiddleLeft);
                }
            }
        }

        private void NavigatePlayerToPlot(LandPlot plot)
        {
            if (plot == null || _player == null) return;
            var cc = _player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            Vector3 target = plot.InteractionPoint.position + new Vector3(0f, 0.25f, -12.5f);
            _player.transform.SetPositionAndRotation(target, Quaternion.identity);
            if (cc != null) cc.enabled = true;
            _land.SelectPlot(plot);
            _setBanner?.Invoke($"Arrived at {plot.DisplayName} ({plot.PlotId}) — Status: {plot.OwnershipStatus}");
            _closeDrawer?.Invoke();
        }

        private void AddBucketBtn(Transform parent, string label, LandFilterBucket bucket)
        {
            bool active = _filterBucket == bucket;
            UIBuilderHelper.CreateButton($"Bucket_{bucket}", parent, label,
                active ? new Color(0.16f, 0.54f, 0.34f) : new Color(0.20f, 0.26f, 0.34f), () =>
                {
                    _filterBucket = bucket;
                    _rebuildRequested?.Invoke();
                }, 14);
        }

        private void CycleDistrictFilter()
        {
            var districts = _land.GetDistrictNames();
            int idx = districts.FindIndex(d => string.Equals(d, _districtFilter, StringComparison.OrdinalIgnoreCase));
            idx = (idx + 1) % Mathf.Max(1, districts.Count);
            _districtFilter = districts[idx];
            _rebuildRequested?.Invoke();
        }

        private void CycleZoneFilter()
        {
            if (!_zoneFilter.HasValue) _zoneFilter = ZoneType.Residential;
            else
            {
                int next = (int)_zoneFilter.Value + 1;
                int count = Enum.GetValues(typeof(ZoneType)).Length;
                _zoneFilter = next >= count ? (ZoneType?)null : (ZoneType)next;
            }
            _rebuildRequested?.Invoke();
        }

        private void CycleSortOption()
        {
            int next = ((int)_sortOption + 1) % Enum.GetValues(typeof(LandSortOption)).Length;
            _sortOption = (LandSortOption)next;
            _rebuildRequested?.Invoke();
        }

        private static void CreateKpiCard(Transform parent, string title, string value, Color bg)
        {
            var panel = UIBuilderHelper.CreatePanel($"Kpi_{title}", parent, bg, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UIBuilderHelper.CreateText("Txt", panel, $"<size=13>{title}</size>\n<b><size=19>{value}</size></b>", 15, Color.white, TextAnchor.MiddleCenter);
        }

        private static void AddDetailBtn(Transform parent, string name, string label, Color col, UnityEngine.Events.UnityAction onClick)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, 15);
            btn.gameObject.AddComponent<LayoutElement>().minHeight = 46f;
        }

        private static Color RowBgColor(LandPlot p)
        {
            return p.OwnershipStatus switch
            {
                PlotOwnershipStatus.Available => new Color(0.14f, 0.24f, 0.20f),
                PlotOwnershipStatus.Owned => new Color(0.28f, 0.16f, 0.18f),
                PlotOwnershipStatus.Reserved => new Color(0.30f, 0.26f, 0.14f),
                _ => new Color(0.20f, 0.22f, 0.25f)
            };
        }

        private static string StatusShortTag(LandPlot p, string localOwnerId)
        {
            if (p.OwnershipStatus == PlotOwnershipStatus.Owned)
            {
                return p.IsOwnedBy(localOwnerId) ? "YOUR PLOT" : "OWNED";
            }
            return p.OwnershipStatus.ToString().ToUpperInvariant();
        }

        private static string SortLabel(LandSortOption opt) => opt switch
        {
            LandSortOption.PriceAsc => "Price ↑",
            LandSortOption.PriceDesc => "Price ↓",
            LandSortOption.AreaDesc => "Area ↓",
            LandSortOption.AreaAsc => "Area ↑",
            _ => "Plot ID"
        };

        private static string Shorten(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..Mathf.Max(3, max - 2)] + "..";
    }
}
