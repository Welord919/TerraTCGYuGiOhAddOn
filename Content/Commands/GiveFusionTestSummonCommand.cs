using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Common;

namespace TerraTCGNaturiumAddOn.Content.Commands
{
    public sealed class GiveFusionTestSummonCommand : ModCommand
    {
        public override string Command => "givefusiontest";

        public override CommandType Type => CommandType.Chat;

        public override string Description =>
            "Adds a Fusion Test Summon to your TerraTCG collection.";

        public override string Usage => "/givefusiontest";

        public override void Action(
            CommandCaller caller,
            string input,
            string[] args)
        {
            TerraTCGBridge.GrantFusionTestSummon(caller.Player);
        }
    }
}