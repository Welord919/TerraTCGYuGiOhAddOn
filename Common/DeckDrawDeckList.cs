using System.Collections.Generic;

namespace TerraTCGNaturiumAddOn.Common
{
    internal static class DeckDrawDeckList
    {
        public const string DisplayName = "Deck Draw Structure Deck";

        public static readonly IReadOnlyList<(string CardName, int Count)> Cards =
            new (string CardName, int Count)[]
            {
                ("CardTrader", 2),
                ("CardcarD", 2),
                ("UpstartGoblin", 2),
                ("IntoTheVoid", 2),
                ("SpellbookOfSecrets", 2),
                ("SpellbookOfKnowledge", 2),
                ("SpellbookMOfProphecy", 2),
                ("PotOfGreed", 2),
                ("Raigeki", 2),
                ("MonsterReborn", 2),
            };
    }
}
