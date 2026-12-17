using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using UnityEngine;

namespace CivilEmpire.Land
{
    /// <summary>
    /// Manages all city land plots, purchases, and server-compatible Ownership Certificates.
    /// </summary>
    public sealed class LandManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        private readonly List<LandPlot> _plots = new();

        public IReadOnlyList<LandPlot> Plots => _plots;
        public LandPlot SelectedPlot { get; private set; }

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            RefreshScenePlots();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<PlotSelectedEvent>(OnPlotSelected);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<PlotSelectedEvent>(OnPlotSelected);
        }

        public void RefreshScenePlots()
        {
            _plots.Clear();
            _plots.AddRange(FindObjectsByType<LandPlot>(FindObjectsSortMode.None));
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
            SelectedPlot = plot;
        }

        public LandPlot GetPlotById(string plotId)
        {
            for (int i = 0; i < _plots.Count; i++)
            {
                if (_plots[i].PlotId == plotId) return _plots[i];
            }
            return null;
        }

        public bool TryPurchasePlot(LandPlot plot, string ownerId = "local-player", string ownerName = "Owner")
        {
            if (plot == null || plot.IsOwned || economy == null) return false;
            if (!economy.TryDebit(plot.LandPrice, $"Land Purchase: {plot.PlotId}")) return false;

            var cert = new OwnershipCertificate
            {
                deedId = $"CE-DEED-{DateTime.UtcNow:yyyy}-{UnityEngine.Random.Range(1000, 9999)}",
                ownerId = ownerId,
                ownerName = ownerName,
                plotId = plot.PlotId,
                zone = plot.Zone,
                purchasePrice = plot.LandPrice,
                issuedUtc = DateTime.UtcNow.ToString("O"),
                isMortgaged = false
            };

            plot.AssignOwnership(cert);
            SelectedPlot = plot;
            economy.AddPlayerXp(80);
            return true;
        }

        private void OnPlotSelected(PlotSelectedEvent evt)
        {
            SelectedPlot = evt.Plot;
        }
    }
}
