using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace TerraTCGNaturiumAddOn.Content.Gores
{
    public sealed class NaturiumCardGore : ModGore
    {
        public override string Texture => "TerraTCGNaturiumAddOn/Assets/Gores/CardShard";

        public override void SetStaticDefaults()
        {
            ChildSafety.SafeGore[Type] = true;
        }
    }
}
