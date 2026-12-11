using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Terraria;

namespace TerraTCGNaturiumAddOn.Common
{
    /// <summary>
    /// Stores the Xyz Creatures tab's three-state test-summon preference.
    ///  1 = green Y (included by XYZ Test Summon)
    ///  0 = blank (normal)
    /// -1 = red X (not included by XYZ Test Summon)
    /// </summary>
    internal static class XyzTestPreferenceStore
    {
        private static readonly object Sync = new();
        private static readonly Dictionary<string, int> Preferences = new(StringComparer.Ordinal);
        private static bool _loaded;

        private static string SavePath => Path.Combine(
            Main.SavePath, "ModLoader", "ModConfigs",
            "TerraTCGNaturiumAddOn_XyzTestPreferences.txt");

        public static int GetPreference(string cardInternalName)
        {
            if (string.IsNullOrWhiteSpace(cardInternalName))
                return 0;
            lock (Sync)
            {
                EnsureLoaded();
                return Preferences.TryGetValue(cardInternalName, out int value) ? value : 0;
            }
        }

        public static void CyclePreference(string cardInternalName)
        {
            if (string.IsNullOrWhiteSpace(cardInternalName))
                return;
            lock (Sync)
            {
                EnsureLoaded();
                int current = Preferences.TryGetValue(cardInternalName, out int value) ? value : 0;
                int next = current switch { 0 => 1, 1 => -1, _ => 0 };
                if (next == 0)
                    Preferences.Remove(cardInternalName);
                else
                    Preferences[cardInternalName] = next;
                SaveUnsafe();
            }
        }

        public static string[] GetYMarkedXyzNames()
        {
            lock (Sync)
            {
                EnsureLoaded();
                return Preferences.Where(pair => pair.Value > 0)
                    .Select(pair => pair.Key)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        private static void EnsureLoaded()
        {
            if (_loaded)
                return;
            _loaded = true;
            try
            {
                if (!File.Exists(SavePath))
                    return;
                foreach (string rawLine in File.ReadAllLines(SavePath))
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                        continue;
                    int separator = rawLine.LastIndexOf('=');
                    if (separator <= 0 || separator >= rawLine.Length - 1)
                        continue;
                    string name = rawLine[..separator].Trim();
                    if (name.Length > 0 && int.TryParse(rawLine[(separator + 1)..].Trim(), out int value) &&
                        value is 1 or -1)
                        Preferences[name] = value;
                }
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Could not load XYZ Test Summon preferences: {exception.Message}");
            }
        }

        private static void SaveUnsafe()
        {
            try
            {
                string path = SavePath;
                string directory = Path.GetDirectoryName(path);
                if (string.IsNullOrWhiteSpace(directory))
                    return;
                Directory.CreateDirectory(directory);
                string temporaryPath = path + ".tmp";
                File.WriteAllLines(temporaryPath, Preferences
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={pair.Value}"));
                File.Copy(temporaryPath, path, overwrite: true);
                File.Delete(temporaryPath);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Could not save XYZ Test Summon preferences: {exception.Message}");
            }
        }
    }
}
