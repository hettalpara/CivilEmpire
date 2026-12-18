using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Land;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Market
{
    /// <summary>
    /// Spawns and drives Blender delivery trucks from the city supply depot to owned plots or warehouse
    /// for in-transit orders, and renders delivered material stock piles on active construction plots.
    /// </summary>
    public sealed class DeliveryLogisticsController : MonoBehaviour
    {
        private readonly Dictionary<string, GameObject> _activeTrucks = new();
        private readonly Dictionary<string, GameObject> _siteStockRoots = new();

        private MaterialsMarketManager _market;
        private LandManager _land;
        private bool _pilesDirty = true;
        private readonly HashSet<string> _reusableActiveIds = new();
        private readonly List<string> _reusableRemoveIds = new();

        private static readonly Vector3 DepotOrigin = new(-20f, 0.05f, -12f);

        private void Awake()
        {
            _market = FindAnyObjectByType<MaterialsMarketManager>();
            _land = FindAnyObjectByType<LandManager>();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<DeliveriesUpdatedEvent>(OnDeliveriesChanged);
            EventBus.Subscribe<InventoryUpdatedEvent>(OnInventoryChanged);
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<DeliveriesUpdatedEvent>(OnDeliveriesChanged);
            EventBus.Unsubscribe<InventoryUpdatedEvent>(OnInventoryChanged);
        }

        private void Start()
        {
            SyncDeliveryTrucks();
            RebuildAllSiteMaterialPiles();
        }

        private void OnDeliveriesChanged(DeliveriesUpdatedEvent _) => SyncDeliveryTrucks();
        private void OnInventoryChanged(InventoryUpdatedEvent _) => _pilesDirty = true;

        private void Update()
        {
            if (_market == null) _market = FindAnyObjectByType<MaterialsMarketManager>();
            if (_land == null) _land = FindAnyObjectByType<LandManager>();
            if (_market == null) return;

            SyncDeliveryTrucks();

            if (_pilesDirty)
            {
                _pilesDirty = false;
                RebuildAllSiteMaterialPiles();
            }
        }

        public int ActiveTruckCount => _activeTrucks.Count;

        public void SyncDeliveryTrucks()
        {
            if (_market == null) return;
            if (_market.Orders.Count == 0 && _activeTrucks.Count == 0) return;
            _reusableActiveIds.Clear();

            for (int i = 0; i < _market.Orders.Count; i++)
            {
                var ord = _market.Orders[i];
                if (ord.status == MarketplaceOrderStatus.Cancelled ||
                    ord.status == MarketplaceOrderStatus.Delivered ||
                    ord.status == MarketplaceOrderStatus.Cart)
                {
                    continue;
                }

                _reusableActiveIds.Add(ord.orderId);
                if (!_activeTrucks.TryGetValue(ord.orderId, out var truck) || truck == null)
                {
                    truck = SpawnDeliveryTruck(ord);
                    _activeTrucks[ord.orderId] = truck;
                }

                Vector3 dest = ResolveDestination(ord);
                float t = 1f - (ord.remainingTransitSeconds / Mathf.Max(0.5f, ord.totalTransitSeconds));
                t = Mathf.Clamp01(t);

                // Travel via city crossroad waypoint when crossing quadrants cleanly
                Vector3 wp = new(DepotOrigin.x, 0.05f, dest.z);
                Vector3 pos = t < 0.5f
                    ? Vector3.Lerp(DepotOrigin, wp, t * 2f)
                    : Vector3.Lerp(wp, dest, (t - 0.5f) * 2f);
                Vector3 tangent = t < 0.5f ? (wp - DepotOrigin) : (dest - wp);
                tangent.y = 0f;

                truck.transform.position = pos;
                if (tangent.sqrMagnitude > 0.01f)
                {
                    truck.transform.rotation = Quaternion.Slerp(
                        truck.transform.rotation,
                        Quaternion.LookRotation(tangent.normalized, Vector3.up),
                        8f * Time.deltaTime);
                }
            }

            _reusableRemoveIds.Clear();
            foreach (var kv in _activeTrucks)
            {
                if (!_reusableActiveIds.Contains(kv.Key)) _reusableRemoveIds.Add(kv.Key);
            }
            for (int i = 0; i < _reusableRemoveIds.Count; i++)
            {
                string id = _reusableRemoveIds[i];
                if (_activeTrucks[id] != null) Destroy(_activeTrucks[id]);
                _activeTrucks.Remove(id);
            }
        }

        public void RebuildAllSiteMaterialPiles()
        {
            if (_market == null || _land == null) return;
            for (int i = 0; i < _land.Plots.Count; i++)
            {
                var plot = _land.Plots[i];
                if (plot == null) continue;
                RebuildSiteMaterialPilesForPlot(plot);
            }
        }

        public void RebuildSiteMaterialPilesForPlot(LandPlot plot)
        {
            if (plot == null || _market == null) return;

            if (_siteStockRoots.TryGetValue(plot.PlotId, out var oldRoot) && oldRoot != null)
            {
                Destroy(oldRoot);
            }

            var stocked = new List<MaterialType>();
            foreach (MaterialType mat in System.Enum.GetValues(typeof(MaterialType)))
            {
                if (_market.GetSiteQuantity(plot.PlotId, mat) > 0) stocked.Add(mat);
            }
            if (stocked.Count == 0) return;

            var root = new GameObject($"DeliveredMaterials_{plot.PlotId}");
            root.transform.SetParent(plot.transform, false);
            _siteStockRoots[plot.PlotId] = root;

            float halfX = Mathf.Max(6f, plot.WidthMeters * 0.5f - 1.6f);
            float halfZ = Mathf.Max(6f, plot.LengthMeters * 0.5f - 2.2f);

            for (int idx = 0; idx < stocked.Count; idx++)
            {
                MaterialType mat = stocked[idx];
                string resPath = MarketVisualCatalog.GetMaterialResourcePath(mat);
                var prefab = Resources.Load<GameObject>(resPath);

                int row = idx / 4;
                int col = idx % 4;
                Vector3 localPos = new(-halfX + 1.6f + col * 2.1f, 0.08f, -halfZ + row * 1.9f);

                GameObject prop;
                if (prefab != null)
                {
                    prop = Instantiate(prefab, root.transform);
                }
                else
                {
                    prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Destroy(prop.GetComponent<Collider>());
                    prop.transform.SetParent(root.transform, false);
                    prop.transform.localScale = new Vector3(1.2f, 0.7f, 1.2f);
                }
                prop.name = $"SiteStock_{mat}";
                prop.transform.localPosition = localPos;
            }
        }

        private Vector3 ResolveDestination(MarketOrder ord)
        {
            if (ord.deliverToPlot && _land != null)
            {
                var plot = _land.GetPlotById(ord.targetPlotId);
                if (plot != null)
                {
                    return plot.transform.position + new Vector3(0f, 0.05f, -(plot.LengthMeters * 0.5f + 2.2f));
                }
            }
            return new Vector3(-18f, 0.05f, -8f);
        }

        private static GameObject SpawnDeliveryTruck(MarketOrder ord)
        {
            string resPath = MarketVisualCatalog.GetDeliveryVehicleResourcePath(ord.deliveryVehicle);
            var prefab = Resources.Load<GameObject>(resPath);
            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(go.GetComponent<Collider>());
                go.transform.localScale = new Vector3(2.2f, 1.8f, 5.2f);
            }
            go.name = $"DeliveryTruck_{ord.orderId}_{ord.deliveryVehicle}";
            go.transform.position = DepotOrigin;
            return go;
        }
    }
}
