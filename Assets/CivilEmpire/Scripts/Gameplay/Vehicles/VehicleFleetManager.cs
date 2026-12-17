using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using UnityEngine;

namespace CivilEmpire.Vehicles
{
    [Serializable]
    public sealed class VehicleCatalogEntry
    {
        public VehicleType type;
        public string name;
        public double price;
        public string stageBonusSummary;
    }

    public sealed class VehicleFleetManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        private readonly List<VehicleCatalogEntry> _catalog = new();
        private readonly List<ConstructionVehicle> _fleet = new();

        public IReadOnlyList<VehicleCatalogEntry> Catalog => _catalog;
        public IReadOnlyList<ConstructionVehicle> Fleet => _fleet;

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            SeedCatalog();
            RefreshSceneFleet();
        }

        public void RefreshSceneFleet()
        {
            _fleet.Clear();
            _fleet.AddRange(FindObjectsByType<ConstructionVehicle>(FindObjectsSortMode.None));
        }

        public bool TryPurchaseVehicle(ConstructionVehicle vehicle)
        {
            if (vehicle == null || vehicle.IsOwned || economy == null) return false;
            if (!economy.TryDebit(vehicle.PurchasePrice, $"Machinery Purchase: {vehicle.DisplayName}")) return false;
            vehicle.SetOwned(true);
            economy.AddPlayerXp(90);
            return true;
        }

        private void SeedCatalog()
        {
            _catalog.Clear();
            _catalog.AddRange(new[]
            {
                new VehicleCatalogEntry { type = VehicleType.Excavator, name = "CAT-320 Excavator", price = 38000, stageBonusSummary = "+70% Excavation & Site Prep" },
                new VehicleCatalogEntry { type = VehicleType.ConcreteMixer, name = "Titan 6x4 Concrete Mixer", price = 44000, stageBonusSummary = "+75% Concrete Pour Speed" },
                new VehicleCatalogEntry { type = VehicleType.DumpTruck, name = "HaulMaster Dump Truck", price = 34000, stageBonusSummary = "+50% Bulk Material Supply" },
                new VehicleCatalogEntry { type = VehicleType.TowerCrane, name = "Liebherr SkyCrane 180", price = 82000, stageBonusSummary = "+95% High-Rise Structural Lift" },
                new VehicleCatalogEntry { type = VehicleType.Bulldozer, name = "CAT D6 Site Bulldozer", price = 42000, stageBonusSummary = "+70% Site Prep & Earthworks" }
            });
        }
    }
}
