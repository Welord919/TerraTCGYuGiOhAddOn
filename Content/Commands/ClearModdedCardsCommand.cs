using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Common;

namespace TerraTCGNaturiumAddOn.Content.Commands
{
    public sealed class ClearModdedCardsCommand : ModCommand
    {
        public override string Command => "clearmoddedcards";

        public override CommandType Type => CommandType.Chat;

        public override string Description =>
            "Removes all cards from this add-on from your TerraTCG collection.";

        public override string Usage => "/clearmoddedcards";

        public override void Action(
            CommandCaller caller,
            string input,
            string[] args)
        {
            TerraTCGBridge.RemoveAllModdedCardsFromCollection(caller.Player);
        }
    }
}
