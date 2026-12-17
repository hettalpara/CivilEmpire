using System;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Player;
using CivilEmpire.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CivilEmpire.Vehicles
{
    /// <summary>
    /// Drivable heavy construction machinery (Excavator, ConcreteMixer, DumpTruck, TowerCrane)
    /// that physically drives around the city and boosts nearby active construction sites.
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

        public VehicleType Type => vehicleType;
        public string DisplayName => displayName;
        public double PurchasePrice => purchasePrice;
        public double RentalRatePerTask => Math.Round(purchasePrice * 0.015, 0);
        public bool IsOwned { get; private set; } = true;
        public bool IsWorkingTask => _workAnimTimer > 0f;
        public bool HasDriver => _driver != null;

        public string InteractionPrompt => HasDriver
            ? $"Exit {displayName}"
            : (IsOwned ? $"Operate / Drive {displayName} (+{siteSpeedBoost * 100f:F0}% site speed)" : $"Rent/Buy {displayName} (${purchasePrice:N0})");

        public void Configure(VehicleType type, string title, double price, bool owned = true)
        {
            vehicleType = type;
            displayName = title;
            purchasePrice = price;
            IsOwned = owned;
            moveSpeed = type == VehicleType.TowerCrane ? 0f : (type == VehicleType.Excavator || type == VehicleType.Bulldozer ? 7.5f : 12.5f);
            siteSpeedBoost = type switch
            {
                VehicleType.Excavator => 0.70f,
                VehicleType.ConcreteMixer => 0.75f,
                VehicleType.DumpTruck => 0.50f,
                VehicleType.TowerCrane => 0.95f,
                VehicleType.Bulldozer => 0.70f,
                _ => 0.50f
            };
        }

        public void TriggerTaskAnimation(float durationSeconds = 12f)
        {
            _workAnimTimer = Mathf.Max(_workAnimTimer, durationSeconds);
        }

        public bool TryAssignAndOperateForSite(ConstructionSite site, CivilEmpire.Economy.PlayerEconomyManager economy, out string msg)
        {
            if (site == null)
            {
                msg = "No active construction site selected.";
                return false;
            }
            if (!IsOwned)
            {
                double rental = RentalRatePerTask;
                if (economy == null || !economy.TryDebit(rental, $"Equipment Rental: {displayName} ({site.Plot.PlotId})"))
                {
                    msg = $"Insufficient funds to rent {displayName} (${rental:N0}).";
                    return false;
                }
                site.RecordProjectExpense(ConstructionExpenseCategory.EquipmentRental, rental);
            }
            TriggerTaskAnimation(15f);
            site.SetMachineryMultiplier(Mathf.Max(site.MachineryMultiplier, 1.0f + siteSpeedBoost));
            msg = $"{displayName} operating on {site.Plot.PlotId} (+{siteSpeedBoost * 100f:F0}% speed boost)!";
            return true;
        }

        public void SetOwned(bool owned) => IsOwned = owned;
        public void SetVirtualDriveInput(Vector2 input) => _virtualInput = input;

        public void Interact(GameObject interactor)
        {
            if (!IsOwned) return;
            var pc = interactor != null ? interactor.GetComponent<PlayerController>() : null;
            if (pc == null) return;

            if (_driver == null)
            {
                Mount(pc);
            }
            else if (_driver == pc)
            {
                Dismount();
            }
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
            if (_driver != null && vehicleType != VehicleType.TowerCrane)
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
            if (!IsOwned) return;
            var sites = FindObjectsByType<ConstructionSite>(FindObjectsSortMode.None);
            for (int i = 0; i < sites.Length; i++)
            {
                float d = Vector3.Distance(transform.position, sites[i].transform.position);
                if (d <= boostRadiusMeters)
                {
                    sites[i].SetMachineryMultiplier(1.0f + siteSpeedBoost);
                }
            }
        }
    }
}
