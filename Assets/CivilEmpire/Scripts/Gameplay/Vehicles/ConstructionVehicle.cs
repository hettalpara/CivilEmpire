using System;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Player;
using CivilEmpire.Workers;
using CivilEmpire.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CivilEmpire.Vehicles
{
    /// <summary>
    /// Drivable & rentable construction equipment (Excavator, Bulldozer, Crane, ConcreteMixer,
    /// DumpTruck, Forklift, RoadRoller, WaterTanker, ScaffoldingRig, Generator) with condition,
    /// durability, fuel consumption, operating cost, operator profession check & site boosts.
    /// </summary>
    public sealed class ConstructionVehicle : MonoBehaviour, IInteractable
    {
        [SerializeField] private VehicleType vehicleType = VehicleType.Excavator;
        [SerializeField] private string displayName = "CAT-320 Excavator";
        [SerializeField] private double purchasePrice = 38000;
        [SerializeField] private float moveSpeed = 10f;
        [SerializeField] private float turnSpeed = 75f;
        [SerializeField] private float boostRadiusMeters = 26f;
        [SerializeField] private float siteSpeedBoost = 0.65f;
        [SerializeField] private Transform seatExitPoint;

        private PlayerController _driver;
        private CameraRigController _camRig;
        private Vector2 _virtualInput;
        private float _boostPulseTimer;
        private float _workAnimTimer;
        private float _animPhase;

        public string EquipmentId { get; private set; } = string.Empty;
        public VehicleType Type => vehicleType;
        public string DisplayName => displayName;
        public double PurchasePrice => purchasePrice;
        public double RentalRatePerTask => Math.Round(purchasePrice * 0.015, 0);
        public double RentalRatePerDay => Math.Max(180.0, Math.Round(purchasePrice * 0.025, 0));
        public float FuelConsumptionPerHour { get; private set; } = 14.5f;
        public double OperatingCostPerUse { get; private set; } = 95.0;
        public float Condition01 { get; private set; } = 1.0f;
        public float Durability01 { get; private set; } = 1.0f;
        public WorkerProfession RequiredProfession { get; private set; } = WorkerProfession.ExcavatorOperator;
        public string AssignedPlotId { get; private set; } = string.Empty;
        public bool IsRented { get; private set; }
        public int RentalDaysRemaining { get; private set; }
        public bool IsOwned { get; private set; } = true;
        public bool IsWorkingTask => _workAnimTimer > 0f;
        public bool HasDriver => _driver != null;
        public bool IsAvailable => !IsWorkingTask && Condition01 > 0.12f;

        public EquipmentConditionState ConditionState => Condition01 switch
        {
            >= 0.80f => EquipmentConditionState.Optimal,
            >= 0.45f => EquipmentConditionState.Good,
            >= 0.12f => EquipmentConditionState.NeedsMaintenance,
            _ => EquipmentConditionState.UnderRepair
        };

        public string InteractionPrompt => HasDriver
            ? $"Exit {displayName}"
            : (IsOwned || IsRented
                ? $"Operate / Drive {displayName} (+{siteSpeedBoost * 100f:F0}% site speed)"
                : $"Rent (${RentalRatePerDay:N0}/d) or Buy {displayName} (${purchasePrice:N0})");

        private void Awake()
        {
            if (string.IsNullOrEmpty(EquipmentId))
            {
                EquipmentId = $"EQ-{vehicleType}-{displayName.Replace(" ", string.Empty).ToUpperInvariant()}";
            }
            ApplySpecsForType(vehicleType);
        }

        public void Configure(VehicleType type, string title, double price, bool owned = true)
        {
            vehicleType = type;
            displayName = title;
            purchasePrice = price;
            IsOwned = owned;
            EquipmentId = $"EQ-{type}-{title.Replace(" ", string.Empty).ToUpperInvariant()}";
            ApplySpecsForType(type);
        }

        private void ApplySpecsForType(VehicleType type)
        {
            moveSpeed = (type == VehicleType.TowerCrane || type == VehicleType.ScaffoldingRig || type == VehicleType.Generator)
                ? 0f
                : (type == VehicleType.Excavator || type == VehicleType.Bulldozer || type == VehicleType.RoadRoller ? 7.5f : 12.5f);

            siteSpeedBoost = type switch
            {
                VehicleType.Excavator => 0.70f,
                VehicleType.ConcreteMixer => 0.75f,
                VehicleType.DumpTruck => 0.50f,
                VehicleType.TowerCrane => 0.95f,
                VehicleType.Bulldozer => 0.70f,
                VehicleType.Forklift => 0.45f,
                VehicleType.RoadRoller => 0.55f,
                VehicleType.WaterTanker => 0.40f,
                VehicleType.ScaffoldingRig => 0.50f,
                VehicleType.Generator => 0.45f,
                _ => 0.40f
            };

            FuelConsumptionPerHour = type switch
            {
                VehicleType.Excavator or VehicleType.Bulldozer => 18.5f,
                VehicleType.ConcreteMixer or VehicleType.DumpTruck or VehicleType.WaterTanker => 15.0f,
                VehicleType.TowerCrane or VehicleType.Generator => 9.5f,
                VehicleType.RoadRoller => 13.0f,
                VehicleType.Forklift => 6.5f,
                VehicleType.ScaffoldingRig => 0f,
                _ => 10f
            };

            OperatingCostPerUse = Math.Max(35.0, Math.Round(purchasePrice * 0.004 + FuelConsumptionPerHour * 2.5, 0));

            RequiredProfession = type switch
            {
                VehicleType.Excavator or VehicleType.Bulldozer or VehicleType.RoadRoller => WorkerProfession.ExcavatorOperator,
                VehicleType.TowerCrane => WorkerProfession.SteelFixer,
                VehicleType.ConcreteMixer => WorkerProfession.Mason,
                VehicleType.DumpTruck or VehicleType.WaterTanker or VehicleType.Forklift => WorkerProfession.GeneralLabourer,
                VehicleType.ScaffoldingRig => WorkerProfession.Carpenter,
                VehicleType.Generator => WorkerProfession.Electrician,
                _ => WorkerProfession.SiteSupervisor
            };
        }

        public void TriggerTaskAnimation(float durationSeconds = 12f)
        {
            _workAnimTimer = Mathf.Max(_workAnimTimer, durationSeconds);
        }

        public bool TryAssignAndOperateForSite(ConstructionSite site, PlayerEconomyManager economy, out string msg)
        {
            if (site == null || site.Plot == null)
            {
                msg = "No active construction site selected.";
                return false;
            }
            if (Condition01 < 0.12f)
            {
                msg = $"{displayName} requires maintenance before operation (Condition {Condition01 * 100f:F0}%).";
                return false;
            }

            if (!IsOwned && !IsRented)
            {
                double rental = RentalRatePerTask;
                if (economy == null || !economy.TryDebit(rental, $"Equipment Rental: {displayName} ({site.Plot.PlotId})"))
                {
                    msg = $"Insufficient funds to rent {displayName} (${rental:N0}).";
                    return false;
                }
                site.RecordProjectExpense(ConstructionExpenseCategory.EquipmentRental, rental);
            }
            else if (OperatingCostPerUse > 0 && economy != null && economy.ActiveMode != GameModeType.FreeBuild)
            {
                if (!economy.TryDebit(OperatingCostPerUse, $"Equipment Fuel/Op: {displayName}"))
                {
                    msg = $"Insufficient funds for operating/fuel cost (${OperatingCostPerUse:N0}).";
                    return false;
                }
                site.RecordProjectExpense(ConstructionExpenseCategory.EquipmentRental, OperatingCostPerUse);
            }

            AssignedPlotId = site.Plot.PlotId;
            Condition01 = Mathf.Max(0.05f, Condition01 - 0.04f);
            Durability01 = Mathf.Max(0.15f, Durability01 - 0.015f);
            TriggerTaskAnimation(15f);

            var workers = FindAnyObjectByType<WorkerManager>();
            bool hasCertifiedOp = workers != null &&
                                  workers.GetAssignedWorkersForPlot(site.Plot.PlotId)
                                      .Exists(w => w.profession == RequiredProfession || w.profession == WorkerProfession.SiteSupervisor);
            float effectiveBoost = hasCertifiedOp ? siteSpeedBoost : siteSpeedBoost * 0.70f;
            site.SetMachineryMultiplier(Mathf.Max(site.MachineryMultiplier, 1.0f + effectiveBoost));

            msg = hasCertifiedOp
                ? $"{displayName} operating with {RequiredProfession} (+{effectiveBoost * 100f:F0}% speed boost)!"
                : $"{displayName} operating (+{effectiveBoost * 100f:F0}% boost — assign {RequiredProfession} for full speed)!";
            return true;
        }

        public void SetOwned(bool owned) => IsOwned = owned;

        public void SetRentalState(bool rented, int days, string plotId)
        {
            IsRented = rented;
            RentalDaysRemaining = Math.Max(0, days);
            AssignedPlotId = rented ? (plotId ?? string.Empty) : string.Empty;
        }

        public void AssignToPlot(string plotId) => AssignedPlotId = plotId ?? string.Empty;

        public void RestoreCondition(float condition, float durability)
        {
            Condition01 = Mathf.Clamp01(condition);
            Durability01 = Mathf.Clamp01(durability);
        }

        public void RepairFully()
        {
            Condition01 = 1.0f;
            Durability01 = Mathf.Min(1.0f, Durability01 + 0.25f);
        }

        public void SetVirtualDriveInput(Vector2 input) => _virtualInput = input;

        public void Interact(GameObject interactor)
        {
            if (!IsOwned && !IsRented) return;
            var pc = interactor != null ? interactor.GetComponent<PlayerController>() : null;
            if (pc == null) return;

            if (_driver == null) Mount(pc);
            else if (_driver == pc) Dismount();
        }

        public void Mount(PlayerController pc)
        {
            _driver = pc;
            _driver.SetDrivingState(true);
            _camRig = FindAnyObjectByType<CameraRigController>();
            if (_camRig != null) _camRig.BindTarget(transform);
        }

        public void Dismount()
        {
            if (_driver == null) return;
            Vector3 exitPos = seatExitPoint != null
                ? seatExitPoint.position
                : transform.position + transform.right * 3.2f;
            _driver.transform.position = exitPos;
            _driver.SetDrivingState(false);
            if (_camRig != null) _camRig.BindTarget(_driver.transform);
            _driver = null;
        }

        private void Update()
        {
            if (_driver != null && moveSpeed > 0.01f)
            {
                Vector2 input = _virtualInput;
                if (Keyboard.current != null)
                {
                    if (Keyboard.current.wKey.isPressed) input.y += 1f;
                    if (Keyboard.current.sKey.isPressed) input.y -= 1f;
                    if (Keyboard.current.dKey.isPressed) input.x += 1f;
                    if (Keyboard.current.aKey.isPressed) input.x -= 1f;
                }
                input = Vector2.ClampMagnitude(input, 1f);

                transform.position += transform.forward * (input.y * moveSpeed * Time.deltaTime);
                if (Mathf.Abs(input.x) > 0.05f)
                {
                    float dir = input.y < -0.1f ? -1f : 1f;
                    transform.Rotate(Vector3.up, input.x * dir * turnSpeed * Time.deltaTime);
                }

                if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
                {
                    Dismount();
                }
            }

            if (_workAnimTimer > 0f)
            {
                _workAnimTimer -= Time.deltaTime;
                _animPhase += Time.deltaTime;
                Transform model = transform.Find("Model");
                if (model != null)
                {
                    if (vehicleType == VehicleType.TowerCrane || vehicleType == VehicleType.Excavator)
                    {
                        model.localRotation = Quaternion.Euler(0f, Mathf.Sin(_animPhase * 1.1f) * 18f, 0f);
                    }
                    else
                    {
                        model.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(_animPhase * 14f)) * 0.03f, 0f);
                    }
                }
            }

            _boostPulseTimer += Time.deltaTime;
            if (_boostPulseTimer >= 1.5f)
            {
                _boostPulseTimer = 0f;
                ApplyMachineryBoostToNearbySites();
            }
        }

        private void ApplyMachineryBoostToNearbySites()
        {
            if (!IsOwned && !IsRented) return;
            var sites = FindObjectsByType<ConstructionSite>(FindObjectsSortMode.None);
            for (int i = 0; i < sites.Length; i++)
            {
                float d = Vector3.Distance(transform.position, sites[i].transform.position);
                if (d <= boostRadiusMeters ||
                    (sites[i].Plot != null && sites[i].Plot.PlotId == AssignedPlotId))
                {
                    sites[i].SetMachineryMultiplier(Mathf.Max(sites[i].MachineryMultiplier, 1.0f + siteSpeedBoost));
                }
            }
        }
    }
}
