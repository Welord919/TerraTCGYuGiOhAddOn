using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Content.Items;

namespace TerraTCGNaturiumAddOn.Common
{
    internal static class RecipeHelper
    {
        public static void RegisterCardPackRecipe(int resultType)
        {
            if (resultType == ModContent.ItemType<LegendOfBlueEyesWhiteDragonPack>())
            {
                // Convert two early TerraTCG base packs into the themed LOB pack.
                // Forest and Cavern are both available without NaturiumMod.
                if (ModContent.TryFind<ModItem>("TerraTCG", "ForestPack", out ModItem forestPack) &&
                    ModContent.TryFind<ModItem>("TerraTCG", "CavernPack", out ModItem cavernPack))
                {
                    Recipe.Create(resultType)
                        .AddIngredient(forestPack.Type)
                        .AddIngredient(cavernPack.Type)
                        .AddTile(TileID.Bookcases)
                        .Register();
                }

                return;
            }

            if (resultType == ModContent.ItemType<RiseOfGaiaPack>())
            {
                int lobPackType = ModContent.ItemType<LegendOfBlueEyesWhiteDragonPack>();

                // Either world evil can be used to craft a Rise of Gaia pack.
                Recipe.Create(resultType)
                    .AddIngredient(lobPackType)
                    .AddIngredient(ItemID.CrimtaneBar)
                    .AddTile(TileID.Anvils)
                    .Register();

                Recipe.Create(resultType)
                    .AddIngredient(lobPackType)
                    .AddIngredient(ItemID.DemoniteBar)
                    .AddTile(TileID.Anvils)
                    .Register();

                return;
            }

            if (resultType == ModContent.ItemType<NaturiumCardPackItem>())
            {
                // This remains the optional endgame collection pack. It only uses
                // TerraTCG add-on packs and vanilla Lunar materials, not NaturiumMod.
                Recipe.Create(resultType)
                    .AddIngredient(ModContent.ItemType<LegendOfBlueEyesWhiteDragonPack>())
                    .AddIngredient(ModContent.ItemType<RiseOfGaiaPack>())
                    .AddIngredient(ItemID.LunarBar, 20)
                    .AddIngredient(ItemID.FragmentSolar, 10)
                    .AddIngredient(ItemID.FragmentVortex, 10)
                    .AddIngredient(ItemID.FragmentNebula, 10)
                    .AddIngredient(ItemID.FragmentStardust, 10)
                    .AddTile(TileID.LunarCraftingStation)
                    .Register();
            }
        }
    }
}
