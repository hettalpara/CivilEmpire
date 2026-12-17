using System;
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
        public PlotPurchasedEvent(LandPlot plot) => Plot = plot;
    }

    [Serializable]
    public sealed class OwnershipCertificate
    {
        public string deedId;
        public string ownerId;
        public string ownerName;
        public string plotId;
        public ZoneType zone;
        public double purchasePrice;
        public string issuedUtc;
        public bool isMortgaged;
    }

    /// <summary>
    /// 3D world construction plot supporting purchase, deed certificate, zoning limits, and interaction.
    /// </summary>
    public sealed class LandPlot : MonoBehaviour, IInteractable
    {
        [Header("Plot Identity & Zoning")]
        [SerializeField] private string plotId = "PLOT-RES-01";
        [SerializeField] private string displayName = "Oakwood Lot 01";
        [SerializeField] private ZoneType zone = ZoneType.Residential;
        [SerializeField] private Vector2 dimensionsMeters = new(24f, 24f);
        [SerializeField] private int maxAllowedFloors = 4;
        [SerializeField] private double landPrice = 42000.0;

        [Header("Visuals")]
        [SerializeField] private Renderer boundaryPadRenderer;

        public string PlotId => plotId;
        public string DisplayName => displayName;
        public ZoneType Zone => zone;
        public Vector2 DimensionsMeters => dimensionsMeters;
        public int MaxAllowedFloors => maxAllowedFloors;
        public double LandPrice => landPrice;
        public bool IsOwned { get; private set; }
        public OwnershipCertificate Certificate { get; private set; }
        public bool IsRentedOut { get; private set; }
        public bool IsSold { get; private set; }

        public string InteractionPrompt => IsOwned
            ? $"Inspect {displayName} ({zone}) [Deed: {Certificate?.deedId}]"
            : $"Select {displayName} ({zone}) - ${landPrice:N0}";

        public void Configure(string id, string title, ZoneType zoneType, Vector2 dims, int maxFloors, double price, Renderer padRenderer)
        {
            plotId = id;
            displayName = title;
            zone = zoneType;
            dimensionsMeters = dims;
            maxAllowedFloors = maxFloors;
            landPrice = price;
            boundaryPadRenderer = padRenderer;
            UpdateVisualStatus();
        }

        public void Interact(GameObject interactor)
        {
            EventBus.Publish(new PlotSelectedEvent(this));
        }

        public void AssignOwnership(OwnershipCertificate cert)
        {
            Certificate = cert;
            IsOwned = cert != null;
            IsSold = false;
            UpdateVisualStatus();
            if (IsOwned)
            {
                EventBus.Publish(new PlotPurchasedEvent(this));
            }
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
            IsOwned = false;
            Certificate = null;
            UpdateVisualStatus();
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private MaterialPropertyBlock _mpb;

        private void UpdateVisualStatus()
        {
            if (boundaryPadRenderer == null || boundaryPadRenderer.sharedMaterial == null) return;
            Color tint = IsOwned
                ? (IsRentedOut ? new Color(0.2f, 0.72f, 0.85f) : new Color(0.24f, 0.75f, 0.35f))
                : zone switch
                {
                    ZoneType.Residential => new Color(0.55f, 0.74f, 0.52f),
                    ZoneType.Commercial => new Color(0.45f, 0.60f, 0.82f),
                    ZoneType.Industrial => new Color(0.75f, 0.64f, 0.42f),
                    _ => Color.gray
                };
            _mpb ??= new MaterialPropertyBlock();
            boundaryPadRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, tint);
            _mpb.SetColor(ColorId, tint);
            boundaryPadRenderer.SetPropertyBlock(_mpb);
        }
    }
}
