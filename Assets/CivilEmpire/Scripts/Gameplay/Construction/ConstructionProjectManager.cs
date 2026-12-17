using System;
using System.Collections.Generic;
using CivilEmpire.Banking;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Market;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Construction
{
    /// <summary>
    /// Coordinates Save & Resume persistence for all active ConstructionSites,
    /// material inventory, worker assignments, equipment status, and expenses.
    /// </summary>
    public sealed class ConstructionProjectManager : MonoBehaviour
    {
        [SerializeField] private bool autoLoadOnStart = true;

        private ConstructionSaveService _saveService;
        private string _activeSlot = ConstructionSaveService.DefaultSlotName;

        private void Awake()
        {
            _saveService = new ConstructionSaveService();
        }

        private void Start()
        {
            if (autoLoadOnStart)
            {
                LoadAllProjects(_activeSlot);
            }
        }

        public void ConfigureSaveSlotForTests(string slotName)
        {
            _saveService ??= new ConstructionSaveService();
            if (!string.IsNullOrWhiteSpace(slotName)) _activeSlot = slotName;
        }

        public bool SaveAllProjects(string slotName = null)
        {
            _saveService ??= new ConstructionSaveService();
            string target = string.IsNullOrWhiteSpace(slotName) ? _activeSlot : slotName;

            var data = new ConstructionWorldSaveData();
            var economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (economy != null) data.offlineWalletSnapshot = economy.CashBalance;

            var market = FindAnyObjectByType<MaterialsMarketManager>();
            if (market != null)
            {
                foreach (var kv in market.GetInventorySnapshot())
                {
                    data.inventory.Add(new ConstructionInventoryEntry { material = kv.Key, quantity = kv.Value });
                }
                var mData = market.ExportSystemSaveData();
                var fleetSnap = FindAnyObjectByType<VehicleFleetManager>();
                if (fleetSnap != null) mData.equipmentRecords = fleetSnap.ExportEquipmentRecords();
                new MarketSaveService().Save(mData, $"{target}_market");
            }

            var workers = FindAnyObjectByType<WorkerManager>();
            if (workers != null)
            {
                data.workerAssignments = workers.ExportAssignments();
                workers.SaveWorkerState($"{target}_workers");
            }

            var fleet = FindAnyObjectByType<VehicleFleetManager>();
            if (fleet != null)
            {
                for (int i = 0; i < fleet.Fleet.Count; i++)
                {
                    var v = fleet.Fleet[i];
                    if (v == null) continue;
                    data.equipmentStates.Add(new EquipmentStateSaveRecord
                    {
                        vehicleName = v.DisplayName,
                        isOwned = v.IsOwned,
                        isActiveOnSite = v.IsWorkingTask
                    });
                }
            }

            var sites = FindObjectsByType<ConstructionSite>();
            for (int i = 0; i < sites.Length; i++)
            {
                if (sites[i] == null || !sites[i].HasStarted) continue;
                data.projects.Add(sites[i].ExportSaveRecord());
            }

            var banking = FindAnyObjectByType<BankingManager>();
            if (banking != null) banking.SaveFinanceState($"{target}_banking");

            var permits = FindAnyObjectByType<PermitInspectionManager>();
            if (permits != null) permits.SaveGovernmentState($"{target}_govt");

            return _saveService.Save(data, target);
        }

        public bool LoadAllProjects(string slotName = null)
        {
            _saveService ??= new ConstructionSaveService();
            string target = string.IsNullOrWhiteSpace(slotName) ? _activeSlot : slotName;
            if (!_saveService.TryLoad(out var data, target)) return false;

            var market = FindAnyObjectByType<MaterialsMarketManager>();
            if (market != null)
            {
                if (new MarketSaveService().TryLoad(out var mData, $"{target}_market"))
                {
                    market.ApplySystemSaveData(mData);
                    var fleetRestore = FindAnyObjectByType<VehicleFleetManager>();
                    if (fleetRestore != null && mData.equipmentRecords != null && mData.equipmentRecords.Count > 0)
                        fleetRestore.RestoreEquipmentRecords(mData.equipmentRecords);
                }
                else if (data.inventory.Count > 0)
                {
                    var stock = new Dictionary<MaterialType, int>();
                    for (int i = 0; i < data.inventory.Count; i++)
                        stock[data.inventory[i].material] = data.inventory[i].quantity;
                    market.ApplyAuthoritativeInventory(stock);
                }
            }

            var workers = FindAnyObjectByType<WorkerManager>();
            if (workers != null)
            {
                workers.LoadWorkerState($"{target}_workers");
                if (data.workerAssignments.Count > 0)
                {
                    workers.RestoreAssignments(data.workerAssignments);
                }
            }

            var fleet = FindAnyObjectByType<VehicleFleetManager>();
            if (fleet != null && data.equipmentStates.Count > 0)
            {
                for (int i = 0; i < data.equipmentStates.Count; i++)
                {
                    var eq = data.equipmentStates[i];
                    for (int f = 0; f < fleet.Fleet.Count; f++)
                    {
                        if (fleet.Fleet[f] != null && fleet.Fleet[f].DisplayName == eq.vehicleName)
                        {
                            fleet.Fleet[f].SetOwned(eq.isOwned);
                            if (eq.isActiveOnSite) fleet.Fleet[f].TriggerTaskAnimation();
                        }
                    }
                }
            }

            var banking = FindAnyObjectByType<BankingManager>();
            if (banking != null) banking.LoadFinanceState($"{target}_banking");

            var permits = FindAnyObjectByType<PermitInspectionManager>();
            if (permits != null) permits.LoadGovernmentState($"{target}_govt");

            var sites = FindObjectsByType<ConstructionSite>();
            for (int i = 0; i < data.projects.Count; i++)
            {
                var rec = data.projects[i];
                if (rec?.metadata == null) continue;
                for (int s = 0; s < sites.Length; s++)
                {
                    if (sites[s].Plot != null && string.Equals(sites[s].Plot.PlotId, rec.metadata.plotId, StringComparison.OrdinalIgnoreCase))
                    {
                        sites[s].ApplySaveRecord(rec);
                        break;
                    }
                }
            }

            return true;
        }

        public void DeleteSave(string slotName = null)
        {
            _saveService ??= new ConstructionSaveService();
            _saveService.Delete(string.IsNullOrWhiteSpace(slotName) ? _activeSlot : slotName);
        }
    }
}
