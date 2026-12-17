using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace CivilEmpire.Core
{
    public interface ISaveStorage
    {
        void SaveJson(string slotName, string json);
        bool TryLoadJson(string slotName, out string json);
        void DeleteSlot(string slotName);
    }

    public sealed class LocalSaveService : ISaveStorage
    {
        private readonly string _rootDir;

        public LocalSaveService(string subFolder = "CivilEmpireSaves")
        {
            _rootDir = Path.Combine(Application.persistentDataPath, subFolder);
            if (!Directory.Exists(_rootDir))
            {
                Directory.CreateDirectory(_rootDir);
            }
        }

        public void SaveJson(string slotName, string json)
        {
            string filePath = GetPath(slotName);
            string hashPath = filePath + ".sha256";
            File.WriteAllText(filePath, json, Encoding.UTF8);
            File.WriteAllText(hashPath, ComputeSha256(json), Encoding.UTF8);
        }

        public bool TryLoadJson(string slotName, out string json)
        {
            json = null;
            string filePath = GetPath(slotName);
            string hashPath = filePath + ".sha256";
            if (!File.Exists(filePath)) return false;

            string content = File.ReadAllText(filePath, Encoding.UTF8);
            if (File.Exists(hashPath))
            {
                string expected = File.ReadAllText(hashPath, Encoding.UTF8).Trim();
                string actual = ComputeSha256(content);
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogWarning($"[LocalSaveService] Checksum mismatch for slot '{slotName}'.");
                    return false;
                }
            }

            json = content;
            return true;
        }

        public void DeleteSlot(string slotName)
        {
            string filePath = GetPath(slotName);
            string hashPath = filePath + ".sha256";
            if (File.Exists(filePath)) File.Delete(filePath);
            if (File.Exists(hashPath)) File.Delete(hashPath);
        }

        private string GetPath(string slotName)
        {
            string safe = string.Join("_", slotName.Split(Path.GetInvalidFileNameChars()));
            return Path.Combine(_rootDir, $"{safe}.json");
        }

        private static string ComputeSha256(string input)
        {
            using var sha = SHA256.Create();
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
