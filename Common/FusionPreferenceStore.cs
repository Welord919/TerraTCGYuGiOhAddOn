using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Terraria;

namespace TerraTCGNaturiumAddOn.Common
{
    /// <summary>
    /// Stores the Fusion Recipe Book's three-state preference locally.
    ///  1 = green Y (preferred / included by Fusion Test Summon)
    ///  0 = blank (normal)
    /// -1 = red X (deprioritized, but still summonable normally)
    /// </summary>
    internal static class FusionPreferenceStore
    {
        private static readonly object Sync = new();
        private static readonly Dictionary<string, int> Preferences =
            new(StringComparer.Ordinal);
        private static bool _loaded;

        private static string SavePath => Path.Combine(
            Main.SavePath,
            "ModLoader",
            "ModConfigs",
            "TerraTCGNaturiumAddOn_FusionPreferences.txt");

        public static int GetPreference(string cardInternalName)
        {
            if (string.IsNullOrWhiteSpace(cardInternalName))
                return 0;

            lock (Sync)
            {
                EnsureLoaded();
                return Preferences.TryGetValue(cardInternalName, out int value)
                    ? value
                    : 0;
            }
        }

        public static void CyclePreference(string cardInternalName)
        {
            if (string.IsNullOrWhiteSpace(cardInternalName))
                return;

            lock (Sync)
            {
                EnsureLoaded();
                int current = Preferences.TryGetValue(cardInternalName, out int value)
                    ? value
                    : 0;
                int next = current switch
                {
                    0 => 1,
                    1 => -1,
                    _ => 0
                };

                if (next == 0)
                    Preferences.Remove(cardInternalName);
                else
                    Preferences[cardInternalName] = next;

                SaveUnsafe();
            }
        }

        public static string[] GetYMarkedFusionNames()
        {
            lock (Sync)
            {
                EnsureLoaded();
                return Preferences
                    .Where(pair => pair.Value > 0)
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
                string path = SavePath;
                if (!File.Exists(path))
                    return;

                foreach (string rawLine in File.ReadAllLines(path))
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                        continue;

                    int separator = rawLine.LastIndexOf('=');
                    if (separator <= 0 || separator >= rawLine.Length - 1)
                        continue;

                    string name = rawLine[..separator].Trim();
                    string valueText = rawLine[(separator + 1)..].Trim();
                    if (name.Length == 0 || !int.TryParse(valueText, out int preference))
                        continue;

                    if (preference is 1 or -1)
                        Preferences[name] = preference;
                }
            }
            catch (Exception exception)
            {
                // Preference persistence must never interrupt the duel or book UI.
                System.Diagnostics.Debug.WriteLine(
                    $"Could not load Fusion Recipe Book preferences: {exception.Message}");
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
                string[] lines = Preferences
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={pair.Value}")
                    .ToArray();

                File.WriteAllLines(temporaryPath, lines);
                File.Copy(temporaryPath, path, overwrite: true);
                File.Delete(temporaryPath);
            }
            catch (Exception exception)
            {
                // Keep the in-memory preference usable even if the local disk is
                // temporarily unavailable. The next click will attempt another save.
                System.Diagnostics.Debug.WriteLine(
                    $"Could not save Fusion Recipe Book preferences: {exception.Message}");
            }
        }
    }
}
