using System;
using System.Collections.Generic;
using System.Linq;

namespace TerraTCGNaturiumAddOn.Content.Cards
{
    /// <summary>Case-insensitive lookup for the add-on's display and gameplay subtypes.</summary>
    internal static class CustomSubtypeRegistry
    {
        private static readonly object Sync = new();
        private static readonly Dictionary<string, string[]> SubtypesByCard =
            new(StringComparer.Ordinal);

        public static void Register(IEnumerable<CardDefinition> definitions)
        {
            lock (Sync)
            {
                SubtypesByCard.Clear();
                foreach (CardDefinition definition in definitions)
                {
                    string[] values = (definition.CustomSubtypes ?? Array.Empty<string>())
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Select(value => value.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    SubtypesByCard[definition.Name] = values;
                }
            }
        }

        public static void Clear()
        {
            lock (Sync)
                SubtypesByCard.Clear();
        }

        public static string[] GetSubtypes(string cardName)
        {
            if (string.IsNullOrWhiteSpace(cardName))
                return Array.Empty<string>();
            lock (Sync)
                return SubtypesByCard.TryGetValue(cardName, out string[] values)
                    ? values.ToArray()
                    : Array.Empty<string>();
        }

        public static bool HasSubtype(string cardName, string subtype)
        {
            if (string.IsNullOrWhiteSpace(cardName) || string.IsNullOrWhiteSpace(subtype))
                return false;
            lock (Sync)
                return SubtypesByCard.TryGetValue(cardName, out string[] values) &&
                    values.Contains(subtype.Trim(), StringComparer.OrdinalIgnoreCase);
        }

        public static string[] GetCardsWithSubtype(string subtype)
        {
            if (string.IsNullOrWhiteSpace(subtype))
                return Array.Empty<string>();
            lock (Sync)
                return SubtypesByCard
                    .Where(entry => entry.Value.Contains(subtype.Trim(), StringComparer.OrdinalIgnoreCase))
                    .Select(entry => entry.Key)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray();
        }
    }
}
