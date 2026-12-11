using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Common;

namespace TerraTCGNaturiumAddOn.Content.Commands
{
    public sealed class GiveXyzTestSummonCommand : ModCommand
    {
        public override string Command => "givexyztest";
        public override CommandType Type => CommandType.Chat;
        public override string Description =>
            "Adds an XYZ Test Summon to your TerraTCG collection.";
        public override string Usage => "/givexyztest";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            TerraTCGBridge.GrantXyzTestSummon(caller.Player);
        }
    }
}
