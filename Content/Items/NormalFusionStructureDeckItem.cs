using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Common;

namespace TerraTCGNaturiumAddOn.Content.Items
{
    /// <summary>
    /// Adds the fixed 20-card Normal Fusion list to the first empty custom TerraTCG deck slot.
    /// </summary>
    public sealed class NormalFusionStructureDeckItem : ModItem
    {
        private bool _consumeAfterUse;

        public override string Texture => "Terraria/Images/Item_" + ItemID.Book;

        public override void SetDefaults()
        {
            Item.width = 24;
            Item.height = 30;
            Item.maxStack = 1;
            Item.consumable = true;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(silver: 50);
            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = 20;
            Item.useAnimation = 20;
            Item.noUseGraphic = true;
            Item.autoReuse = false;
        }

        public override bool CanUseItem(Player player)
        {
            return player != null && player.whoAmI == Main.myPlayer;
        }

        public override bool? UseItem(Player player)
        {
            _consumeAfterUse = TerraTCGBridge.TryClaimNormalFusionStructureDeck(player);
            return _consumeAfterUse;
        }

        public override bool ConsumeItem(Player player)
        {
            bool consume = _consumeAfterUse;
            _consumeAfterUse = false;
            return consume;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.Book)
                .AddIngredient(ItemID.Wood, 20)
                .AddTile(TileID.Bookcases)
                .Register();
        }
    }
}
