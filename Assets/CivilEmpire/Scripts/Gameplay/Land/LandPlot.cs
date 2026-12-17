using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.World;
using UnityEngine;

namespace CivilEmpire.Land
{
    public readonly struct PlotSelectedEvent : IGameEvent
    {
        public readonly LandPlot Plot;
        public PlotSelectedEvent(LandPlot plot) => Plot = plot;
    }

    public readonly struct PlotPurchasedEvent : IGameEvent
    {
        public readonly LandPlot Plot;
        public readonly OwnershipCertificate Certificate;
        public PlotPurchasedEvent(LandPlot plot, OwnershipCertificate cert = null)
        {
            Plot = plot;
            Certificate = cert;
        }
    }

    public readonly struct PlotHighlightChangedEvent : IGameEvent
    {
        public readonly LandPlot Plot;
        public readonly bool IsHighlighted;
        public PlotHighlightChangedEvent(LandPlot plot, bool highlighted)
        {
            Plot = plot;
            IsHighlighted = highlighted;
        }
    }

    /// <summary>
    /// 3D world land plot supporting full metadata, ownership states (Available/Owned/Reserved/Unavailable),
    /// boundary highlighting, road access specs, zoning restrictions, and world/UI interaction.
    /// </summary>
    public sealed class LandPlot : MonoBehaviour, IInteractable
    {
        [Header("Plot Identity & Location")]
        [SerializeField] private string plotId = "PLOT-RES-01";
        [SerializeField] private string displayName = "Oakwood Lot 01";
        [SerializeField] private string districtName = "Oakwood Residential District";
        [SerializeField] private ZoneType zone = ZoneType.Residential;
        [SerializeField] private Vector2 dimensionsMeters = new(22f, 22f);
        [SerializeField] private int maxAllowedFloors = 4;

        [Header("Pricing & Ownership")]
        [SerializeField] private double basePrice = 42000.0;
        [SerializeField] private double currentMarketPrice = 42000.0;
        [SerializeField] private PlotOwnershipStatus ownershipStatus = PlotOwnershipStatus.Available;
        [SerializeField] private string ownerId = string.Empty;
        [SerializeField] private string ownerName = string.Empty;

        [Header("Access & Zoning")]
        [SerializeField] private string roadAccess = "Paved 2-Lane Boulevard Frontage";
        [SerializeField] private string buildingRestrictions = "Standard municipal setback & height limits";
        [SerializeField] private Transform interactionPoint;

        [Header("Visuals")]
        [SerializeField] private Renderer boundaryPadRenderer;
        [SerializeField] private List<Renderer> statusAccentRenderers = new();

        private LineRenderer _boundaryLine;
        private bool _isHighlighted;

        public string PlotId => plotId;
        public string DisplayName => displayName;
        public string DistrictName => districtName;
        public ZoneType Zone => zone;
        public Vector2 DimensionsMeters => dimensionsMeters;
        public float LengthMeters => dimensionsMeters.x;
        public float WidthMeters => dimensionsMeters.y;
        public double AreaSqm => Math.Round(Mathf.Max(1f, dimensionsMeters.x) * Mathf.Max(1f, dimensionsMeters.y), 1);
        public int MaxAllowedFloors => maxAllowedFloors;
        public double BasePrice => basePrice;
        public double MarketPrice => currentMarketPrice;
        public double LandPrice => currentMarketPrice;
        public PlotOwnershipStatus OwnershipStatus => ownershipStatus;
        public string OwnerId => ownerId;
        public string OwnerName => ownerName;
        public string RoadAccess => roadAccess;
        public string BuildingRestrictions => buildingRestrictions;
        public Transform InteractionPoint => interactionPoint != null ? interactionPoint : transform;
        public bool IsHighlighted => _isHighlighted;

        public bool IsOwned => ownershipStatus == PlotOwnershipStatus.Owned && !IsSold;
        public OwnershipCertificate Certificate { get; private set; }
        public bool IsRentedOut { get; private set; }
        public bool IsSold { get; private set; }

        public string InteractionPrompt
        {
            get
            {
                return ownershipStatus switch
                {
                    PlotOwnershipStatus.Available =>
                        $"[AVAILABLE] {plotId} ({displayName}) • {AreaSqm:N0} m² • {zone} • ${currentMarketPrice:N0}",
                    PlotOwnershipStatus.Owned =>
                        $"[OWNED: {ownerName}] {plotId} ({displayName}) • {AreaSqm:N0} m² • {zone}",
                    PlotOwnershipStatus.Reserved =>
                        $"[RESERVED] {plotId} ({displayName}) • {districtName} • Not purchasable",
                    _ =>
                        $"[UNAVAILABLE] {plotId} ({displayName}) • Municipal Reserve"
                };
            }
        }

        private void Awake()
        {
            EnsureBoundaryOutline();
            CollectStatusRenderersIfEmpty();
            UpdateVisualStatus();
        }

        public void Configure(string id, string title, ZoneType zoneType, Vector2 dims, int maxFloors, double price, Renderer padRenderer)
        {
            string defaultDistrict = DefaultDistrictForZone(zoneType);
            string defaultAccess = "Paved City Avenue Frontage";
            string defaultRestr = $"Max {maxFloors} floors • {zoneType} zoning code";
            ConfigureDetailed(id, title, defaultDistrict, zoneType, dims, maxFloors, price, price,
                PlotOwnershipStatus.Available, string.Empty, string.Empty, defaultAccess, defaultRestr, padRenderer);
        }

        public void ConfigureDetailed(
            string id,
            string title,
            string district,
            ZoneType zoneType,
            Vector2 dims,
            int maxFloors,
            double plotBasePrice,
            double marketPrice,
            PlotOwnershipStatus initialStatus,
            string initialOwnerId,
            string initialOwnerName,
            string accessDesc,
            string restrictionsDesc,
            Renderer padRenderer)
        {
            plotId = id;
            displayName = title;
            districtName = string.IsNullOrWhiteSpace(district) ? DefaultDistrictForZone(zoneType) : district;
            zone = zoneType;
            dimensionsMeters = new Vector2(Mathf.Max(4f, dims.x), Mathf.Max(4f, dims.y));
            maxAllowedFloors = Mathf.Max(1, maxFloors);
            basePrice = Math.Max(1000.0, plotBasePrice);
            currentMarketPrice = Math.Max(1000.0, marketPrice);
            ownershipStatus = initialStatus;
            ownerId = initialOwnerId ?? string.Empty;
            ownerName = initialOwnerName ?? string.Empty;
            roadAccess = string.IsNullOrWhiteSpace(accessDesc) ? "Paved Boulevard Frontage" : accessDesc;
            buildingRestrictions = string.IsNullOrWhiteSpace(restrictionsDesc)
                ? $"Max {maxAllowedFloors} floors • {zone} setback & height limits"
                : restrictionsDesc;
            boundaryPadRenderer = padRenderer;

            EnsureBoundaryOutline();
            CollectStatusRenderersIfEmpty();
            UpdateVisualStatus();
        }

        public bool IsOwnedBy(string playerId)
        {
            return ownershipStatus == PlotOwnershipStatus.Owned && !IsSold &&
                   !string.IsNullOrEmpty(ownerId) &&
                   string.Equals(ownerId, playerId, StringComparison.OrdinalIgnoreCase);
        }

        public void Interact(GameObject interactor)
        {
            SetHighlighted(true);
            EventBus.Publish(new PlotSelectedEvent(this));
        }

        public void SetHighlighted(bool highlighted)
        {
            if (_isHighlighted == highlighted) return;
            _isHighlighted = highlighted;
            UpdateVisualStatus();
            EventBus.Publish(new PlotHighlightChangedEvent(this, highlighted));
        }

        public void AssignOwnership(OwnershipCertificate cert)
        {
            Certificate = cert;
            if (cert != null)
            {
                ownershipStatus = PlotOwnershipStatus.Owned;
                ownerId = cert.ownerId ?? "local-player";
                ownerName = string.IsNullOrWhiteSpace(cert.ownerName) ? "Owner" : cert.ownerName;
                IsSold = false;
            }
            else
            {
                ownershipStatus = PlotOwnershipStatus.Available;
                ownerId = string.Empty;
                ownerName = string.Empty;
            }
            UpdateVisualStatus();
            if (IsOwned)
            {
                EventBus.Publish(new PlotPurchasedEvent(this, cert));
            }
        }

        public void ApplySavedState(LandPlotSaveRecord record, OwnershipCertificate cert)
        {
            if (record == null) return;
            ownershipStatus = record.ownershipStatus;
            ownerId = record.ownerId ?? string.Empty;
            ownerName = record.ownerName ?? string.Empty;
            IsRentedOut = record.isRented;
            IsSold = record.isSold;
            Certificate = cert;
            if (Certificate != null) Certificate.isMortgaged = record.isMortgaged;
            UpdateVisualStatus();
        }

        public void SetStatus(PlotOwnershipStatus status, string newOwnerId = "", string newOwnerName = "")
        {
            ownershipStatus = status;
            ownerId = newOwnerId ?? string.Empty;
            ownerName = newOwnerName ?? string.Empty;
            if (status != PlotOwnershipStatus.Owned)
            {
                Certificate = null;
            }
            UpdateVisualStatus();
        }

        public void MarkMortgaged(bool mortgaged)
        {
            if (Certificate != null) Certificate.isMortgaged = mortgaged;
        }

        public void SetRentalState(bool rented)
        {
            IsRentedOut = rented;
            UpdateVisualStatus();
        }

        public void MarkSold()
        {
            IsSold = true;
            IsRentedOut = false;
            ownershipStatus = PlotOwnershipStatus.Available;
            ownerId = string.Empty;
            ownerName = string.Empty;
            Certificate = null;
            UpdateVisualStatus();
        }

        public Color GetStatusColor()
        {
            return ownershipStatus switch
            {
                PlotOwnershipStatus.Available => new Color(0.14f, 0.80f, 0.34f, 1f),   // Green
                PlotOwnershipStatus.Owned => new Color(0.86f, 0.20f, 0.20f, 1f),       // Red
                PlotOwnershipStatus.Reserved => new Color(0.96f, 0.76f, 0.10f, 1f),    // Yellow
                _ => new Color(0.45f, 0.48f, 0.52f, 1f)                                // Grey
            };
        }

        private void EnsureBoundaryOutline()
        {
            if (_boundaryLine == null)
            {
                var lineGo = transform.Find("BoundaryHighlightLine")?.gameObject;
                if (lineGo == null)
                {
                    lineGo = new GameObject("BoundaryHighlightLine");
                    lineGo.transform.SetParent(transform, false);
                }
                _boundaryLine = lineGo.GetComponent<LineRenderer>();
                if (_boundaryLine == null)
                {
                    _boundaryLine = lineGo.AddComponent<LineRenderer>();
                }
                _boundaryLine.useWorldSpace = false;
                _boundaryLine.loop = true;
                _boundaryLine.positionCount = 4;
                _boundaryLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _boundaryLine.receiveShadows = false;
                if (_boundaryLine.sharedMaterial == null)
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                    if (sh != null) _boundaryLine.sharedMaterial = new Material(sh);
                }
            }

            float hx = dimensionsMeters.x * 0.5f + 0.15f;
            float hz = dimensionsMeters.y * 0.5f + 0.15f;
            _boundaryLine.SetPosition(0, new Vector3(-hx, 0.16f, -hz));
            _boundaryLine.SetPosition(1, new Vector3(-hx, 0.16f, hz));
            _boundaryLine.SetPosition(2, new Vector3(hx, 0.16f, hz));
            _boundaryLine.SetPosition(3, new Vector3(hx, 0.16f, -hz));
        }

        private void CollectStatusRenderersIfEmpty()
        {
            if (statusAccentRenderers != null && statusAccentRenderers.Count > 0) return;
            statusAccentRenderers = new List<Renderer>();
            var all = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].gameObject.name;
                if (n.IndexOf("Status", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Beacon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("TopSafetyRail", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    statusAccentRenderers.Add(all[i]);
                }
            }
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private MaterialPropertyBlock _mpb;

        private void UpdateVisualStatus()
        {
            Color statusColor = GetStatusColor();
            Color padTint = ownershipStatus switch
            {
                PlotOwnershipStatus.Available => new Color(0.32f, 0.62f, 0.38f, 1f),
                PlotOwnershipStatus.Owned => IsRentedOut ? new Color(0.68f, 0.30f, 0.36f, 1f) : new Color(0.65f, 0.24f, 0.24f, 1f),
                PlotOwnershipStatus.Reserved => new Color(0.68f, 0.58f, 0.22f, 1f),
                _ => new Color(0.40f, 0.42f, 0.44f, 1f)
            };
            if (_isHighlighted) padTint = Color.Lerp(padTint, statusColor, 0.42f);

            _mpb ??= new MaterialPropertyBlock();

            if (boundaryPadRenderer != null && boundaryPadRenderer.sharedMaterial != null)
            {
                boundaryPadRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, padTint);
                _mpb.SetColor(ColorId, padTint);
                boundaryPadRenderer.SetPropertyBlock(_mpb);
            }

            if (statusAccentRenderers != null)
            {
                for (int i = 0; i < statusAccentRenderers.Count; i++)
                {
                    var r = statusAccentRenderers[i];
                    if (r == null || r.sharedMaterial == null) continue;
                    r.GetPropertyBlock(_mpb);
                    _mpb.SetColor(BaseColorId, statusColor);
                    _mpb.SetColor(ColorId, statusColor);
                    _mpb.SetColor(EmissionColorId, _isHighlighted ? statusColor * 1.15f : statusColor * 0.2f);
                    r.SetPropertyBlock(_mpb);
                }
            }

            if (_boundaryLine != null)
            {
                float width = _isHighlighted ? 0.42f : 0.22f;
                _boundaryLine.startWidth = width;
                _boundaryLine.endWidth = width;
                Color lineCol = _isHighlighted ? Color.Lerp(statusColor, Color.white, 0.22f) : statusColor * 0.85f;
                _boundaryLine.startColor = lineCol;
                _boundaryLine.endColor = lineCol;
                if (_boundaryLine.sharedMaterial != null)
                {
                    _boundaryLine.GetPropertyBlock(_mpb);
                    _mpb.SetColor(BaseColorId, lineCol);
                    _mpb.SetColor(ColorId, lineCol);
                    _boundaryLine.SetPropertyBlock(_mpb);
                }
            }
        }

        private static string DefaultDistrictForZone(ZoneType zoneType)
        {
            return zoneType switch
            {
                ZoneType.Residential => "Oakwood Residential District",
                ZoneType.Commercial => "Metro Commercial Plaza",
                ZoneType.Industrial => "Ironworks Industrial Park",
                ZoneType.Agricultural => "Greenbelt Agricultural Belt",
                ZoneType.MixedUse => "Crosstown Mixed-Use Corridor",
                _ => "Civil City Central"
            };
        }
    }
}
