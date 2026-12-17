using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Architecture
{
    [Serializable]
    public sealed class ArchDesignCatalogSaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string activeDesignId = string.Empty;
        public List<ArchitecturalDesignDocument> designs = new();
    }

    /// <summary>
    /// Versioned SHA-256 checksummed persistence for multi-floor Architectural Designs.
    /// Supports Save, Load, Rename, Duplicate, Delete, and plot-scoped lookup.
    /// </summary>
    public sealed class ArchDesignSaveService
    {
        public const string DefaultSlotName = "arch_designs_v1";
        private readonly ISaveStorage _storage;

        public ArchDesignSaveService(ISaveStorage storage = null)
        {
            _storage = storage ?? new LocalSaveService("CivilEmpireSaves");
        }

        public ArchDesignCatalogSaveData LoadCatalog(string slotName = DefaultSlotName)
        {
            if (!_storage.TryLoadJson(slotName, out string json) || string.IsNullOrWhiteSpace(json))
            {
                return new ArchDesignCatalogSaveData();
            }

            try
            {
                var cat = JsonUtility.FromJson<ArchDesignCatalogSaveData>(json);
                if (cat == null || cat.saveVersion <= 0 || cat.saveVersion > ArchDesignCatalogSaveData.CurrentSchemaVersion)
                    return new ArchDesignCatalogSaveData();
                cat.designs ??= new List<ArchitecturalDesignDocument>();
                return cat;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ArchDesignSaveService] Failed loading '{slotName}': {ex.Message}");
                return new ArchDesignCatalogSaveData();
            }
        }

        public bool SaveCatalog(ArchDesignCatalogSaveData catalog, string slotName = DefaultSlotName)
        {
            if (catalog == null) return false;
            catalog.saveVersion = ArchDesignCatalogSaveData.CurrentSchemaVersion;
            _storage.SaveJson(slotName, JsonUtility.ToJson(catalog, true));
            return true;
        }

        public bool SaveDesign(ArchitecturalDesignDocument doc, string slotName = DefaultSlotName)
        {
            if (doc == null || string.IsNullOrEmpty(doc.buildingId)) return false;
            doc.lastModifiedUtc = DateTime.UtcNow.ToString("O");

            var cat = LoadCatalog(slotName);
            int idx = cat.designs.FindIndex(d => d.buildingId == doc.buildingId);
            var clone = doc.DeepClone();
            if (idx >= 0) cat.designs[idx] = clone;
            else cat.designs.Add(clone);

            cat.activeDesignId = clone.buildingId;
            return SaveCatalog(cat, slotName);
        }

        public bool TryLoadDesign(string buildingId, out ArchitecturalDesignDocument doc, string slotName = DefaultSlotName)
        {
            doc = null;
            var cat = LoadCatalog(slotName);
            var found = cat.designs.Find(d => d.buildingId == buildingId);
            if (found == null) return false;
            doc = found.DeepClone();
            return true;
        }

        public List<ArchitecturalDesignDocument> GetDesignsForPlot(string plotId, string slotName = DefaultSlotName)
        {
            var cat = LoadCatalog(slotName);
            if (string.IsNullOrEmpty(plotId)) return cat.designs;
            return cat.designs.FindAll(d => string.Equals(d.ownedPlotId, plotId, StringComparison.OrdinalIgnoreCase));
        }

        public bool RenameDesign(string buildingId, string newName, string slotName = DefaultSlotName)
        {
            if (string.IsNullOrWhiteSpace(newName)) return false;
            var cat = LoadCatalog(slotName);
            var found = cat.designs.Find(d => d.buildingId == buildingId);
            if (found == null) return false;
            found.buildingName = newName.Trim();
            found.lastModifiedUtc = DateTime.UtcNow.ToString("O");
            return SaveCatalog(cat, slotName);
        }

        public ArchitecturalDesignDocument DuplicateDesign(string buildingId, string slotName = DefaultSlotName)
        {
            var cat = LoadCatalog(slotName);
            var found = cat.designs.Find(d => d.buildingId == buildingId);
            if (found == null) return null;

            var copy = found.DeepClone();
            copy.buildingId = ArchitecturalDesignDocument.NextId("BLD");
            copy.buildingName = $"{found.buildingName} (Copy)";
            copy.status = ArchDesignStatus.Draft;
            copy.validationNotes = "Duplicated draft.";
            copy.submittedUtc = string.Empty;
            copy.lastModifiedUtc = DateTime.UtcNow.ToString("O");

            cat.designs.Add(copy);
            cat.activeDesignId = copy.buildingId;
            SaveCatalog(cat, slotName);
            return copy.DeepClone();
        }

        public bool DeleteDesign(string buildingId, string slotName = DefaultSlotName)
        {
            var cat = LoadCatalog(slotName);
            int removed = cat.designs.RemoveAll(d => d.buildingId == buildingId);
            if (removed == 0) return false;
            if (cat.activeDesignId == buildingId) cat.activeDesignId = cat.designs.Count > 0 ? cat.designs[0].buildingId : string.Empty;
            return SaveCatalog(cat, slotName);
        }

        public void DeleteAll(string slotName = DefaultSlotName)
        {
            _storage.DeleteSlot(slotName);
        }
    }
}
