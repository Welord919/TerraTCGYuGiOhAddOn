using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Common;

namespace TerraTCGNaturiumAddOn.Content.Items
{
    /// <summary>Shared item behavior for the themed TerraTCG booster packs.</summary>
    public abstract class BoosterPackItem : ModItem
    {
        private bool _shouldConsumeAfterOpening;

        protected abstract string PackId { get; }
        protected abstract string TextureAsset { get; }
        protected virtual int PackRarity => ItemRarityID.LightPurple;

        public override string Texture => $"TerraTCGNaturiumAddOn/Assets/Items/{TextureAsset}";

        public override void SetDefaults()
        {
            Item.width = 28;
            Item.height = 30;
            Item.maxStack = 999;
            Item.consumable = true;
            Item.rare = PackRarity;
            Item.value = Item.sellPrice(gold: 3);
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.useTime = 15;
            Item.useAnimation = 15;
            Item.UseSound = SoundID.Item156;
            Item.autoReuse = false;
        }

        public override bool CanUseItem(Player player) => TerraTCGBridge.CanUseCardPack(player);

        public override bool? UseItem(Player player)
        {
            _shouldConsumeAfterOpening = TerraTCGBridge.TryOpenBoosterPack(player, PackId);
            return _shouldConsumeAfterOpening;
        }

        public override bool CanRightClick() => true;

        public override void RightClick(Player player)
        {
            if (!TerraTCGBridge.CanUseCardPack(player) ||
                !TerraTCGBridge.TryOpenBoosterPack(player, PackId))
                return;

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

        public override void AddRecipes() => RecipeHelper.RegisterCardPackRecipe(Type);
    }
}
