using System;
using System.IO;
using Terraria;

namespace TerraTCGNaturiumAddOn.Common
{
    /// <summary>
    /// Remembers the Xyz monster selected for Alphancall Appeal.
    /// Stored separately from FusionPreferenceStore because this is one chosen
    /// Xyz result, rather than a per-Fusion priority toggle.
    /// </summary>
    internal static class XyzPreferenceStore
    {
        private const string FileName = "TerraTCGNaturiumAddOn_XyzPreference.txt";
        private static bool _loaded;
        private static string _selectedXyzCreature;

        public static string GetSelectedXyzCreature()
        {
            EnsureLoaded();
            return _selectedXyzCreature;
        }

        public static void SetSelectedXyzCreature(string cardName)
        {
            EnsureLoaded();
            _selectedXyzCreature = string.IsNullOrWhiteSpace(cardName)
                ? null : cardName.Trim();
            Save();
        }

        private static void EnsureLoaded()
        {
            if (_loaded)
                return;

            _loaded = true;
            try
            {
                string path = GetPath();
                if (File.Exists(path))
                {
                    string value = File.ReadAllText(path).Trim();
                    _selectedXyzCreature = string.IsNullOrWhiteSpace(value) ? null : value;
                }
            }
            catch
            {
                // A failed config read should not interrupt content loading.
                _selectedXyzCreature = null;
            }
        }

        private static void Save()
        {
            try
            {
                string path = GetPath();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, _selectedXyzCreature ?? string.Empty);
            }
            catch
            {
                // Keep the in-memory selection even if the config path is unavailable.
            }
        }

        private static string GetPath() => Path.Combine(
            Main.SavePath,
            "ModConfigs",
            FileName);
    }
}
