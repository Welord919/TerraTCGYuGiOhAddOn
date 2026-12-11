using System.Collections.Generic;

namespace TerraTCGNaturiumAddOn.Common
{
    internal static class NormalFusionDeckList
    {
        public const string DisplayName = "Normal Fusion Structure Deck";

        public static readonly IReadOnlyList<(string CardName, int Count)> Cards =
            new (string CardName, int Count)[]
            {
                ("PotOfGreed", 2),
                ("Polymerization", 2),
                ("FusionSage", 1),
                ("FusionRecovery", 1),

                ("GaiaTheFierceKnight", 2),
                ("CurseOfDragon", 1),
                ("FlameManipulator", 2),
                ("MasakiTheLegendarySwordsman", 2),
                ("DarkMagician", 1),
                ("Firegrass", 2),
                ("PetitDragon", 2),
                ("SkullServant", 1),
                ("Dissolverock", 1),
            };
    }
}
