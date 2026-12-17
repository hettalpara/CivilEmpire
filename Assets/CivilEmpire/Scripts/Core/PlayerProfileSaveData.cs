using System;
using UnityEngine;

namespace CivilEmpire.Core
{
    /// <summary>
    /// Versioned local player persistence payload.
    /// Intentionally excludes authoritative multiplayer currency or property ownership data.
    /// </summary>
    [Serializable]
    public sealed class PlayerProfileSaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string playerName = "Alex Mercer";
        public int playerLevel = 1;
        public int playerXp = 0;
        public string cameraMode = "ThirdPerson";
        public string sceneName = "Phase1_ConstructionSite";
        public float posX = 0f;
        public float posY = 0.12f;
        public float posZ = -1.8f;
        public float yaw = 0f;
        public string role = "OwnerEngineer";
        public string savedUtc = "";
    }

    /// <summary>
    /// Safe versioned persistence service for local player profile, level/XP, camera preference, and position.
    /// </summary>
    public static class PlayerProfileSaveService
    {
        public const string DefaultSlotName = "player_profile_v1";

        public static bool Save(PlayerProfileSaveData data, string slotName = DefaultSlotName)
        {
            if (data == null) return false;
            try
            {
                Sanitize(data);
                data.saveVersion = PlayerProfileSaveData.CurrentSchemaVersion;
                data.savedUtc = DateTime.UtcNow.ToString("O");

                var storage = new LocalSaveService();
                string json = JsonUtility.ToJson(data, prettyPrint: false);
                storage.SaveJson(slotName, json);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PlayerProfileSaveService] Failed to save player profile: {ex.Message}");
                return false;
            }
        }

        public static bool TryLoad(out PlayerProfileSaveData data, string slotName = DefaultSlotName)
        {
            data = null;
            try
            {
                var storage = new LocalSaveService();
                if (!storage.TryLoadJson(slotName, out string json) || string.IsNullOrWhiteSpace(json))
                {
                    return false;
                }

                var parsed = JsonUtility.FromJson<PlayerProfileSaveData>(json);
                if (parsed == null)
                {
                    return false;
                }

                if (parsed.saveVersion <= 0 || parsed.saveVersion > PlayerProfileSaveData.CurrentSchemaVersion)
                {
                    Debug.LogWarning($"[PlayerProfileSaveService] Unsupported save version {parsed.saveVersion}; migrating safely.");
                    parsed.saveVersion = PlayerProfileSaveData.CurrentSchemaVersion;
                }

                Sanitize(parsed);
                data = parsed;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PlayerProfileSaveService] Corrupted or unreadable save slot '{slotName}': {ex.Message}");
                return false;
            }
        }

        public static void Delete(string slotName = DefaultSlotName)
        {
            try
            {
                new LocalSaveService().DeleteSlot(slotName);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PlayerProfileSaveService] Failed to delete save slot '{slotName}': {ex.Message}");
            }
        }

        public static void GetLevelProgress(int totalXp, out int level, out int xpIntoLevel, out int xpForNextLevel, out float progress01)
        {
            int clampedXp = Math.Max(0, totalXp);
            level = 1;
            int threshold = 100;
            int remaining = clampedXp;
            while (remaining >= threshold && level < 50)
            {
                remaining -= threshold;
                level++;
                threshold += 100;
            }

            xpIntoLevel = remaining;
            xpForNextLevel = threshold;
            progress01 = threshold > 0 ? Mathf.Clamp01((float)remaining / threshold) : 1f;
        }

        private static void Sanitize(PlayerProfileSaveData d)
        {
            d.playerName = string.IsNullOrWhiteSpace(d.playerName) ? "Alex Mercer" : d.playerName.Trim();
            if (d.playerName.Length > 32) d.playerName = d.playerName.Substring(0, 32);

            d.playerXp = Math.Max(0, d.playerXp);
            d.playerLevel = EconomyMath.CalculateWorkerLevel(d.playerXp);

            if (!Enum.TryParse<CameraViewMode>(d.cameraMode, out _))
            {
                d.cameraMode = CameraViewMode.ThirdPerson.ToString();
            }

            if (!Enum.TryParse<PlayerRole>(d.role, out _))
            {
                d.role = PlayerRole.OwnerEngineer.ToString();
            }

            if (string.IsNullOrWhiteSpace(d.sceneName))
            {
                d.sceneName = CitySceneLoader.Phase1SceneName;
            }

            if (!IsFinite(d.posX) || !IsFinite(d.posY) || !IsFinite(d.posZ))
            {
                d.posX = 0f;
                d.posY = 0.12f;
                d.posZ = -1.8f;
            }
            d.posX = Mathf.Clamp(d.posX, -140f, 140f);
            d.posY = Mathf.Clamp(d.posY, -5f, 60f);
            d.posZ = Mathf.Clamp(d.posZ, -140f, 140f);
            d.yaw = IsFinite(d.yaw) ? Mathf.Repeat(d.yaw, 360f) : 0f;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
