using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Market
{
    public readonly struct OrdersUpdatedEvent : IGameEvent { }
    public readonly struct DeliveriesUpdatedEvent : IGameEvent { }

    [Serializable]
    public sealed class MaterialPricePoint
    {
        public string timestampLabel;
        public MaterialType material;
        public double unitPrice;
        public float deltaPercent;
    }

    [Serializable]
    public sealed class SupplierStockEntry
    {
        public MaterialType material;
        public int stock;
        public double customUnitPrice;
    }

    [Serializable]
    public sealed class CartItem
    {
        public string itemId;
        public MaterialType material;
        public MaterialQualityGrade grade = MaterialQualityGrade.Standard;
        public string supplierId = "civic_depot";
        public string supplierName = "Civic Bulk Depot";
        public int quantity = 1;
        public double lockedUnitPrice;
        public float bulkDiscountPercent;
    }

    [Serializable]
    public sealed class MarketOrderLine
    {
        public MaterialType material;
        public MaterialQualityGrade grade = MaterialQualityGrade.Standard;
        public string supplierId;
        public string supplierName;
        public int quantity;
        public double unitPrice;
        public float discountPercent;
        public double lineSubtotal;
    }

    [Serializable]
    public sealed class MarketOrder
    {
        public string orderId;
        public string invoiceNumber;
        public string idempotencyKey;
        public string buyerPlayerId = "local-player";
        public string targetPlotId = "WAREHOUSE";
        public bool deliverToPlot;
        public DeliveryVehicleClass deliveryVehicle = DeliveryVehicleClass.MediumCargoTruck;
        public MarketplaceOrderStatus status = MarketplaceOrderStatus.Confirmed;
        public double subtotal;
        public double bulkDiscountSavings;
        public double taxAmount;
        public double transportCharge;
        public double totalCharged;
        public double refundedAmount;
        public bool isPaid;
        public string paymentTransactionId;
        public string createdUtc;
        public float totalTransitSeconds = 8f;
        public float remainingTransitSeconds = 8f;
        public string statusNote = "Order confirmed";
        public List<MarketOrderLine> lines = new();

        public int TotalUnits
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < lines.Count; i++) sum += lines[i].quantity;
                return sum;
            }
        }
    }

    [Serializable]
    public sealed class MaterialConsumptionLog
    {
        public string logId;
        public string plotId;
        public MaterialType material;
        public int quantity;
        public string reason;
        public string timestampUtc;
    }

    [Serializable]
    public sealed class SupplierSaveRecord
    {
        public string supplierId;
        public List<SupplierStockEntry> stocks = new();
    }

    [Serializable]
    public sealed class PriceEntrySaveRecord
    {
        public MaterialType material;
        public double currentUnitPrice;
        public int marketStock;
    }

    [Serializable]
    public sealed class PlotMaterialStockRecord
    {
        public string plotId;
        public MaterialType material;
        public int quantity;
    }

    [Serializable]
    public sealed class EquipmentStateRecord
    {
        public string equipmentId;
        public string displayName;
        public VehicleType type;
        public bool isOwned;
        public bool isRented;
        public string assignedPlotId = string.Empty;
        public string rentalExpiryUtc = string.Empty;
        public float condition01 = 1f;
        public float durability01 = 1f;
        public int rentalDaysRemaining;
    }

    [Serializable]
    public sealed class MarketSystemSaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string savedUtc = string.Empty;
        public int warehouseCapacity = 2400;
        public int marketTickIndex = 1;
        public List<PriceEntrySaveRecord> catalogPrices = new();
        public List<SupplierSaveRecord> supplierStocks = new();
        public List<MaterialPricePoint> priceHistory = new();
        public List<PlotMaterialStockRecord> warehouseInventory = new();
        public List<PlotMaterialStockRecord> siteInventory = new();
        public List<PlotMaterialStockRecord> reservedInventory = new();
        public List<PlotMaterialStockRecord> usedInventory = new();
        public List<PlotMaterialStockRecord> damagedInventory = new();
        public List<CartItem> shoppingCart = new();
        public List<MarketOrder> orders = new();
        public List<string> processedOrderKeys = new();
        public List<MaterialConsumptionLog> consumptionLogs = new();
        public List<EquipmentStateRecord> equipmentRecords = new();
    }

    public sealed class MarketSaveService
    {
        public const string DefaultSlotName = "civil_empire_marketplace";
        private readonly LocalSaveService _io = new();

        public bool Save(MarketSystemSaveData data, string slotName = DefaultSlotName)
        {
            if (data == null) return false;
            data.saveVersion = MarketSystemSaveData.CurrentSchemaVersion;
            data.savedUtc = DateTime.UtcNow.ToString("O");
            string json = JsonUtility.ToJson(data, true);
            _io.SaveJson(slotName, json);
            return true;
        }

        public bool TryLoad(out MarketSystemSaveData data, string slotName = DefaultSlotName)
        {
            if (!_io.TryLoadJson(slotName, out string json) || string.IsNullOrEmpty(json))
            {
                data = new MarketSystemSaveData();
                return false;
            }
            data = JsonUtility.FromJson<MarketSystemSaveData>(json);
            if (data == null || data.saveVersion <= 0)
            {
                data = new MarketSystemSaveData();
                return false;
            }
            data.catalogPrices ??= new List<PriceEntrySaveRecord>();
            data.supplierStocks ??= new List<SupplierSaveRecord>();
            data.priceHistory ??= new List<MaterialPricePoint>();
            data.warehouseInventory ??= new List<PlotMaterialStockRecord>();
            data.siteInventory ??= new List<PlotMaterialStockRecord>();
            data.reservedInventory ??= new List<PlotMaterialStockRecord>();
            data.usedInventory ??= new List<PlotMaterialStockRecord>();
            data.damagedInventory ??= new List<PlotMaterialStockRecord>();
            data.shoppingCart ??= new List<CartItem>();
            data.orders ??= new List<MarketOrder>();
            data.processedOrderKeys ??= new List<string>();
            data.consumptionLogs ??= new List<MaterialConsumptionLog>();
            data.equipmentRecords ??= new List<EquipmentStateRecord>();
            data.warehouseCapacity = Math.Max(400, data.warehouseCapacity);
            return true;
        }

        public void Delete(string slotName = DefaultSlotName) => _io.DeleteSlot(slotName);
    }

    public static class MarketVisualCatalog
    {
        public static string GetMaterialResourcePath(MaterialType mat) => mat switch
        {
            MaterialType.Cement => "Construction/PFB_CementBagStack",
            MaterialType.Sand => "Construction/PFB_SandAggregatePile",
            MaterialType.Aggregate => "Construction/PFB_SandAggregatePile",
            MaterialType.Steel => "Construction/PFB_RebarBundle",
            MaterialType.Bricks => "Construction/PFB_MaterialPallet",
            MaterialType.Wood => "Construction/PFB_TimberStack",
            MaterialType.Glass => "Construction/PFB_GlassSheetRack",
            MaterialType.Tiles => "Construction/PFB_TileBoxPallet",
            MaterialType.Pipes => "Construction/PFB_ConcretePipeStack",
            MaterialType.Wires => "Construction/PFB_CableReelRack",
            MaterialType.Paint => "Construction/PFB_PaintBucketPallet",
            MaterialType.Concrete => "Construction/PFB_ConcreteFormwork",
            _ => "Construction/PFB_MaterialPallet"
        };

        public static string GetDeliveryVehicleResourcePath(DeliveryVehicleClass cls) => cls switch
        {
            DeliveryVehicleClass.SmallPickupTruck => "Vehicles/PFB_PickupDeliveryTruck",
            DeliveryVehicleClass.MediumCargoTruck => "Vehicles/PFB_CargoBoxTruck",
            DeliveryVehicleClass.HeavyConstructionTruck => "Vehicles/PFB_HeavyFreightTruck",
            DeliveryVehicleClass.ConcreteMixerTruck => "Vehicles/PFB_ConcreteMixer",
            DeliveryVehicleClass.FlatbedSteelTransporter => "Vehicles/PFB_FlatbedSteelTruck",
            _ => "Vehicles/PFB_CargoBoxTruck"
        };

        public static double GetDeliveryBaseFee(DeliveryVehicleClass cls) => cls switch
        {
            DeliveryVehicleClass.SmallPickupTruck => 35.0,
            DeliveryVehicleClass.MediumCargoTruck => 75.0,
            DeliveryVehicleClass.HeavyConstructionTruck => 140.0,
            DeliveryVehicleClass.ConcreteMixerTruck => 165.0,
            DeliveryVehicleClass.FlatbedSteelTransporter => 155.0,
            _ => 75.0
        };

        public static float GetDeliveryTransitSeconds(DeliveryVehicleClass cls) => cls switch
        {
            DeliveryVehicleClass.SmallPickupTruck => 4.5f,
            DeliveryVehicleClass.MediumCargoTruck => 6.0f,
            DeliveryVehicleClass.HeavyConstructionTruck => 8.0f,
            DeliveryVehicleClass.ConcreteMixerTruck => 7.5f,
            DeliveryVehicleClass.FlatbedSteelTransporter => 7.0f,
            _ => 6.0f
        };

        public static float GetGradePriceMultiplier(MaterialQualityGrade grade) => grade switch
        {
            MaterialQualityGrade.Economy => 0.86f,
            MaterialQualityGrade.Premium => 1.24f,
            _ => 1.00f
        };

        public static MaterialCategory GetCategory(MaterialType mat) => mat switch
        {
            MaterialType.Cement or MaterialType.Concrete => MaterialCategory.BindersAndConcrete,
            MaterialType.Sand or MaterialType.Aggregate => MaterialCategory.Aggregates,
            MaterialType.Steel => MaterialCategory.StructuralMetals,
            MaterialType.Bricks => MaterialCategory.Masonry,
            MaterialType.Wood => MaterialCategory.TimberAndBoards,
            MaterialType.Glass => MaterialCategory.GlazingAndAluminium,
            MaterialType.Tiles => MaterialCategory.FlooringAndTiles,
            MaterialType.Wires => MaterialCategory.Electrical,
            MaterialType.Pipes => MaterialCategory.Plumbing,
            MaterialType.Paint => MaterialCategory.FinishingPaints,
            _ => MaterialCategory.BindersAndConcrete
        };
    }
}
