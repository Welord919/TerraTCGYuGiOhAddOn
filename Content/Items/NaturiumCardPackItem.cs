using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Common;

namespace TerraTCGNaturiumAddOn.Content.Items
{
    /// <summary>
    /// Opens into one copy of each eligible card in the full collection pool.
    /// </summary>
    public sealed class NaturiumCardPackItem : ModItem
    {
        private bool _shouldConsumeAfterOpening;

        public override string Texture => "TerraTCGNaturiumAddOn/Assets/Items/CardPack";

        public override void SetDefaults()
        {
            Item.width = 28;
            Item.height = 30;
            Item.maxStack = 999;
            Item.consumable = true;
            Item.rare = ItemRarityID.Red;
            Item.value = Item.sellPrice(gold: 3);
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.useTime = 15;
            Item.useAnimation = 15;
            Item.UseSound = SoundID.Item156;
            Item.autoReuse = false;
        }

        public override bool CanUseItem(Player player)
        {
            return TerraTCGBridge.CanUseCardPack(player);
        }

        public override bool? UseItem(Player player)
        {
            // Left-click use follows TerraTCG's normal booster-pack behavior.
            // ConsumeItem decides whether the pack is actually removed.
            _shouldConsumeAfterOpening = TerraTCGBridge.TryOpenCardPack(player);
            return _shouldConsumeAfterOpening;
        }

        // Keep inventory right-click support as well as left-click use.
        public override bool CanRightClick() => true;

        public override void RightClick(Player player)
        {
            if (!TerraTCGBridge.CanUseCardPack(player))
                return;

            if (!TerraTCGBridge.TryOpenCardPack(player))
                return;

            // RightClick is a manual inventory action, so consume exactly one stack item here.
            if (Item.stack > 1)
                Item.stack--;
            else
                Item.TurnToAir();

            SoundEngine.PlaySound(SoundID.Item156, player.Center);
        }

        public override bool ConsumeItem(Player player)
        {
            bool shouldConsume = _shouldConsumeAfterOpening;
            _shouldConsumeAfterOpening = false;
            return shouldConsume;
        }

        public override void AddRecipes()
        {
            RecipeHelper.RegisterCardPackRecipe(Type);
        }
    }
}
