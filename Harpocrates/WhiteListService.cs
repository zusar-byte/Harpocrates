using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Harpocrates
{
    public class WhitelistItem
    {
        public string ExecutablePath { get; set; } = string.Empty;
        public string ProcessName { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; } = DateTime.Now;
    }

    public static class WhitelistService
    {
        private static readonly string StoragePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Harpocrates",
            "whitelist.dat"
        );

        private static readonly string LegacyPlainPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Harpocrates",
            "whitelist.json"
        );

        public static HashSet<string> IgnoredExecutablePaths { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
        public static HashSet<string> IgnoredProcessNames { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

        static WhitelistService()
        {
            LoadWhitelist();
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
        }

        public static bool IsProcessWhitelisted(string processName, string? executablePath)
        {
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                return IgnoredExecutablePaths.Contains(NormalizePath(executablePath));
            }

            // Fallback only when MainModule path cannot be read (e.g. protected system processes)
            return IgnoredProcessNames.Contains(processName);
        }

        public static List<WhitelistItem> LoadWhitelist()
        {
            try
            {
                List<WhitelistItem>? items = null;

                if (File.Exists(StoragePath))
                {
                    byte[] protectedBytes = File.ReadAllBytes(StoragePath);
                    byte[] plainBytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                    try
                    {
                        string json = Encoding.UTF8.GetString(plainBytes);
                        items = JsonSerializer.Deserialize<List<WhitelistItem>>(json);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(plainBytes);
                    }
                }
                else if (File.Exists(LegacyPlainPath))
                {
                    string json = File.ReadAllText(LegacyPlainPath);
                    items = JsonSerializer.Deserialize<List<WhitelistItem>>(json);
                    if (items != null)
                    {
                        SaveWhitelist(items);
                        File.Delete(LegacyPlainPath);
                    }
                }

                items ??= new List<WhitelistItem>();
                RebuildLookupSets(items);
                return items;
            }
            catch
            {
                IgnoredExecutablePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                IgnoredProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                return new List<WhitelistItem>();
            }
        }

        public static void AddApplication(string exePath)
        {
            if (!File.Exists(exePath)) return;

            string normalizedPath = NormalizePath(exePath);
            var items = LoadWhitelist();
            string procName = Path.GetFileNameWithoutExtension(normalizedPath);

            if (!items.Exists(i => NormalizePath(i.ExecutablePath).Equals(normalizedPath, StringComparison.OrdinalIgnoreCase)))
            {
                items.Add(new WhitelistItem
                {
                    ExecutablePath = normalizedPath,
                    ProcessName = procName,
                    AddedAt = DateTime.Now
                });

                SaveWhitelist(items);
            }
        }

        public static void RemoveApplication(string procName)
        {
            var items = LoadWhitelist();
            items.RemoveAll(i => i.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase));
            SaveWhitelist(items);
        }

        private static void SaveWhitelist(List<WhitelistItem> items)
        {
            string dir = Path.GetDirectoryName(StoragePath)!;
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true });
            byte[] plainBytes = Encoding.UTF8.GetBytes(json);
            try
            {
                byte[] protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(StoragePath, protectedBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }

            RebuildLookupSets(items);
        }

        private static void RebuildLookupSets(List<WhitelistItem> items)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (!string.IsNullOrWhiteSpace(item.ExecutablePath))
                    paths.Add(NormalizePath(item.ExecutablePath));
                if (!string.IsNullOrWhiteSpace(item.ProcessName))
                    names.Add(item.ProcessName);
            }

            IgnoredExecutablePaths = paths;
            IgnoredProcessNames = names;
        }
    }
}