using System;
using System.Collections.Generic;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Vehicles
{
    public readonly struct EquipmentUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class VehicleCatalogEntry
    {
        public VehicleType type;
        public string name;
        public double price;
        public double dailyRentalRate;
        public WorkerProfession requiredOperator;
        public string stageBonusSummary;
    }

    /// <summary>
    /// Expanded 10-machine Equipment Marketplace & Fleet Manager supporting buying, renting,
    /// maintenance repairs, operator profession requirements, plot assignment & state persistence.
    /// </summary>
    public sealed class VehicleFleetManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        private readonly List<VehicleCatalogEntry> _catalog = new();
        private readonly List<ConstructionVehicle> _fleet = new();
        private bool _initialized;

        public IReadOnlyList<VehicleCatalogEntry> Catalog { get { EnsureInitialized(); return _catalog; } }
        public IReadOnlyList<ConstructionVehicle> Fleet { get { EnsureInitialized(); return _fleet; } }

        private void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (!_initialized)
            {
                _initialized = true;
                SeedCatalog();
                RefreshSceneFleet();
            }
        }

        public void RefreshSceneFleet()
        {
            _fleet.Clear();
            _fleet.AddRange(FindObjectsByType<ConstructionVehicle>(FindObjectsSortMode.None));
            EnsureExpandedEquipmentInstancesExist();
            _fleet.Sort((a, b) => (a != null ? (int)a.Type : 99).CompareTo(b != null ? (int)b.Type : 99));
        }

        private void EnsureExpandedEquipmentInstancesExist()
        {
            var host = GameObject.Find("VehiclesRoot") ?? gameObject;
            var needed = new (VehicleType type, string name, double price, string resPath, Vector3 offset)[]
            {
                (VehicleType.Forklift, "YardLift 3T Forklift", 24000, "Vehicles/PFB_Forklift", new Vector3(-24, 0, -10)),
                (VehicleType.RoadRoller, "CompacPro 10T Road Roller", 46000, "Vehicles/PFB_RoadRoller", new Vector3(16, 0, -24)),
                (VehicleType.WaterTanker, "AquaBowser 12KL Water Tanker", 36000, "Vehicles/PFB_WaterTanker", new Vector3(24, 0, -12)),
                (VehicleType.ScaffoldingRig, "MultiTier Steel Scaffolding Rig", 9500, "Construction/PFB_ScaffoldingTower", new Vector3(-26, 0, -22)),
                (VehicleType.Generator, "PowerCore 65kVA Site Generator", 14500, "Vehicles/PFB_SiteGenerator", new Vector3(-18, 0, -22))
            };

            for (int i = 0; i < needed.Length; i++)
            {
                var spec = needed[i];
                if (_fleet.Exists(v => v != null && v.Type == spec.type)) continue;

                var prefab = Resources.Load<GameObject>(spec.resPath);
                var go = prefab != null ? Instantiate(prefab, host.transform) : new GameObject(spec.name);
                if (prefab == null) go.transform.SetParent(host.transform, false);
                go.name = spec.name;
                go.transform.position = spec.offset;
                var veh = go.GetComponent<ConstructionVehicle>() ?? go.AddComponent<ConstructionVehicle>();
                veh.Configure(spec.type, spec.name, spec.price, false);
                _fleet.Add(veh);
            }
        }

        public bool TryPurchaseVehicle(ConstructionVehicle vehicle)
        {
            EnsureInitialized();
            if (vehicle == null || vehicle.IsOwned || economy == null) return false;
            if (!economy.TryDebit(vehicle.PurchasePrice, $"Machinery Purchase: {vehicle.DisplayName}")) return false;
            vehicle.SetOwned(true);
            vehicle.SetRentalState(false, 0, vehicle.AssignedPlotId);
            economy.AddPlayerXp(90);
            EventBus.Publish(new EquipmentUpdatedEvent());
            return true;
        }

        public bool TryRentEquipment(ConstructionVehicle vehicle, string plotId, int days, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            if (vehicle == null)
            {
                message = "Select equipment first.";
                return false;
            }
            if (days <= 0)
            {
                message = "Rental duration must be at least 1 day.";
                return false;
            }
            if (vehicle.IsOwned)
            {
                message = $"{vehicle.DisplayName} is already owned—assign directly without renting.";
                return false;
            }
            if (vehicle.IsRented)
            {
                message = $"{vehicle.DisplayName} is already actively rented.";
                return false;
            }

            if (!string.IsNullOrEmpty(plotId))
            {
                var land = FindAnyObjectByType<LandManager>();
                if (land != null)
                {
                    var p = land.GetPlotById(plotId);
                    if (p == null || !p.IsOwnedBy(land.LocalPlayerId))
                    {
                        message = $"Cannot assign rented equipment to unowned plot '{plotId}'.";
                        return false;
                    }
                }
            }

            double cost = Math.Round(vehicle.RentalRatePerDay * days, 2);
            if (economy == null || !economy.TryDebit(cost, $"Equipment Rental ({days}d): {vehicle.DisplayName}", out _, plotId ?? string.Empty))
            {
                message = $"Insufficient funds for {days}-day rental (${cost:N0}).";
                return false;
            }

            vehicle.SetRentalState(true, days, plotId);

            if (!string.IsNullOrEmpty(plotId))
            {
                var sites = FindObjectsByType<ConstructionSite>(FindObjectsSortMode.None);
                for (int i = 0; i < sites.Length; i++)
                {
                    if (sites[i].Plot != null && sites[i].Plot.PlotId == plotId && sites[i].HasStarted)
                    {
                        sites[i].RecordProjectExpense(ConstructionExpenseCategory.EquipmentRental, cost);
                        break;
                    }
                }
            }

            EventBus.Publish(new EquipmentUpdatedEvent());
            message = $"Rented {vehicle.DisplayName} for {days} day(s) (${cost:N0}).";
            return true;
        }

        public bool TryReturnRentedEquipment(ConstructionVehicle vehicle, out string message)
        {
            if (vehicle == null || !vehicle.IsRented)
            {
                message = "Equipment has no active rental contract.";
                return false;
            }
            vehicle.SetRentalState(false, 0, string.Empty);
            EventBus.Publish(new EquipmentUpdatedEvent());
            message = $"Returned rented {vehicle.DisplayName}.";
            return true;
        }

        public bool TryMaintainEquipment(ConstructionVehicle vehicle, out string message)
        {
            if (vehicle == null || economy == null)
            {
                message = "Equipment or economy unavailable.";
                return false;
            }
            if (vehicle.Condition01 >= 0.99f)
            {
                message = $"{vehicle.DisplayName} is already at 100% optimal condition.";
                return false;
            }
            double cost = Math.Max(120.0, Math.Round((1.0 - vehicle.Condition01) * vehicle.PurchasePrice * 0.03, 0));
            if (!economy.TryDebit(cost, $"Equipment Maintenance: {vehicle.DisplayName}"))
            {
                message = $"Insufficient funds for service (${cost:N0}).";
                return false;
            }
            vehicle.RepairFully();
            EventBus.Publish(new EquipmentUpdatedEvent());
            message = $"Serviced {vehicle.DisplayName} to 100% condition (${cost:N0}).";
            return true;
        }

        public List<EquipmentStateRecord> ExportEquipmentRecords()
        {
            var list = new List<EquipmentStateRecord>();
            for (int i = 0; i < _fleet.Count; i++)
            {
                var v = _fleet[i];
                if (v == null) continue;
                list.Add(new EquipmentStateRecord
                {
                    equipmentId = v.EquipmentId,
                    displayName = v.DisplayName,
                    type = v.Type,
                    isOwned = v.IsOwned,
                    isRented = v.IsRented,
                    assignedPlotId = v.AssignedPlotId,
                    condition01 = v.Condition01,
                    durability01 = v.Durability01,
                    rentalDaysRemaining = v.RentalDaysRemaining
                });
            }
            return list;
        }

        public void RestoreEquipmentRecords(List<EquipmentStateRecord> records)
        {
            if (records == null) return;
            for (int i = 0; i < records.Count; i++)
            {
                var rec = records[i];
                var v = _fleet.Find(x => x != null && (x.DisplayName == rec.displayName || x.Type == rec.type));
                if (v == null) continue;
                v.SetOwned(rec.isOwned);
                v.SetRentalState(rec.isRented, rec.rentalDaysRemaining, rec.assignedPlotId);
                v.RestoreCondition(rec.condition01, rec.durability01);
            }
            EventBus.Publish(new EquipmentUpdatedEvent());
        }

        private void SeedCatalog()
        {
            _catalog.Clear();
            _catalog.AddRange(new[]
            {
                new VehicleCatalogEntry { type = VehicleType.Excavator, name = "CAT-320 Excavator", price = 38000, dailyRentalRate = 950, requiredOperator = WorkerProfession.ExcavatorOperator, stageBonusSummary = "+70% Excavation & Trenching" },
                new VehicleCatalogEntry { type = VehicleType.Bulldozer, name = "CAT D6 Site Bulldozer", price = 42000, dailyRentalRate = 1050, requiredOperator = WorkerProfession.ExcavatorOperator, stageBonusSummary = "+70% Site Clearing & Grading" },
                new VehicleCatalogEntry { type = VehicleType.TowerCrane, name = "Liebherr SkyCrane 180", price = 82000, dailyRentalRate = 2050, requiredOperator = WorkerProfession.SteelFixer, stageBonusSummary = "+95% Structural Lift" },
                new VehicleCatalogEntry { type = VehicleType.ConcreteMixer, name = "Titan 6x4 Concrete Mixer", price = 44000, dailyRentalRate = 1100, requiredOperator = WorkerProfession.Mason, stageBonusSummary = "+75% Concrete Pour Speed" },
                new VehicleCatalogEntry { type = VehicleType.DumpTruck, name = "HaulMaster Dump Truck", price = 34000, dailyRentalRate = 850, requiredOperator = WorkerProfession.GeneralLabourer, stageBonusSummary = "+50% Earth & Debris Haul" },
                new VehicleCatalogEntry { type = VehicleType.Forklift, name = "YardLift 3T Forklift", price = 24000, dailyRentalRate = 600, requiredOperator = WorkerProfession.GeneralLabourer, stageBonusSummary = "+45% Pallet Handling" },
                new VehicleCatalogEntry { type = VehicleType.RoadRoller, name = "CompacPro 10T Road Roller", price = 46000, dailyRentalRate = 1150, requiredOperator = WorkerProfession.ExcavatorOperator, stageBonusSummary = "+55% Soil Bed Compaction" },
                new VehicleCatalogEntry { type = VehicleType.WaterTanker, name = "AquaBowser 12KL Water Tanker", price = 36000, dailyRentalRate = 900, requiredOperator = WorkerProfession.GeneralLabourer, stageBonusSummary = "+40% Curing & Dust Suppression" },
                new VehicleCatalogEntry { type = VehicleType.ScaffoldingRig, name = "MultiTier Steel Scaffolding Rig", price = 9500, dailyRentalRate = 240, requiredOperator = WorkerProfession.Carpenter, stageBonusSummary = "+50% Brickwork & Plaster Access" },
                new VehicleCatalogEntry { type = VehicleType.Generator, name = "PowerCore 65kVA Site Generator", price = 14500, dailyRentalRate = 360, requiredOperator = WorkerProfession.Electrician, stageBonusSummary = "+45% Tool & Night Lighting Power" }
            });
        }
    }
}
