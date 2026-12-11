using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Common;

namespace TerraTCGNaturiumAddOn.Content.Items
{
    /// <summary>A Naturium exchange token that grants one TerraTCG card copy.</summary>
    public abstract class CardCollectionTokenItem : ModItem
    {
        protected abstract string NaturiumCardItemName { get; }
        protected abstract string TerraTCGCardName { get; }
        protected abstract int RequiredCopies { get; }
        protected virtual bool UnlocksBlueEyesUltimateDragon => false;
        protected virtual bool IsGlossy => false;
        private bool _consumeAfterUse;

        public override string Texture => "TerraTCGNaturiumAddOn/Assets/Items/CardToken";

        public override void SetDefaults()
        {
            Item.width = 34;
            Item.height = 30;
            Item.maxStack = 999;
            Item.consumable = true;
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(silver: 1);
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.useTime = 15;
            Item.useAnimation = 15;
            Item.UseSound = SoundID.Grab;
            Item.autoReuse = false;
        }

        public override bool CanUseItem(Player player) => player != null && player.whoAmI == Main.myPlayer;

        public override bool? UseItem(Player player)
        {
            _consumeAfterUse = TryUseToken(player);
            return _consumeAfterUse;
        }

        public override bool ConsumeItem(Player player)
        {
            bool consume = _consumeAfterUse;
            _consumeAfterUse = false;
            return consume;
        }

        public override bool CanRightClick() => true;

        public override void RightClick(Player player)
        {
            if (!TryUseToken(player))
                return;

            ConsumeOneToken();
            SoundEngine.PlaySound(SoundID.Grab, player.Center);
        }

        private bool TryUseToken(Player player)
        {
            if (player == null || player.whoAmI != Main.myPlayer)
                return false;

            return UnlocksBlueEyesUltimateDragon
                ? TerraTCGBridge.TryUnlockBlueEyesUltimateDragon(player)
                : TerraTCGBridge.TryGrantCollectibleCard(player, TerraTCGCardName, IsGlossy);
        }

        private void ConsumeOneToken()
        {
            if (Item.stack > 1)
                Item.stack--;
            else
                Item.TurnToAir();
        }

        public override void AddRecipes()
        {
            if (!ModLoader.HasMod("NaturiumMod") ||
                !ModContent.TryFind<ModItem>("NaturiumMod", NaturiumCardItemName, out ModItem naturiumCard))
                return;

            Recipe.Create(Type)
                .AddIngredient(naturiumCard.Type, RequiredCopies)
                .AddTile(TileID.Bookcases)
                .Register();
        }
    }

    /// <summary>Polishes an existing exchange token into a glossy-card token.</summary>
    public abstract class GlossyCardCollectionTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => string.Empty;
        protected override int RequiredCopies => 0;
        protected override bool IsGlossy => true;
        protected abstract int BaseTokenItemType { get; }

        public override void AddRecipes()
        {
            if (BaseTokenItemType <= 0 || !ModLoader.TryGetMod("NaturiumMod", out Mod naturium))
                return;

            ModItem[] naturiumItems = naturium.GetContent<ModItem>().ToArray();
            ModItem psaPolish = naturiumItems.FirstOrDefault(item =>
                    string.Equals(item.Name, "PSAPolish", StringComparison.OrdinalIgnoreCase))
                ?? naturiumItems.FirstOrDefault(item =>
                    item.Name.Contains("PSA", StringComparison.OrdinalIgnoreCase) &&
                    item.Name.Contains("Polish", StringComparison.OrdinalIgnoreCase));
            if (psaPolish == null)
                return;

            Recipe.Create(Type)
                .AddIngredient(psaPolish.Type, 1)
                .AddIngredient(BaseTokenItemType, 1)
                .AddTile(TileID.Bookcases)
                .Register();
        }
    }

    // Naturium Ultra Rare / Super Short Print / Super Rare / Rare / Short Print / Common tokens.
    public sealed class BlueEyesWhiteDragonTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "BEWD";
        protected override string TerraTCGCardName => "BlueEyesWhiteDragon";
        protected override int RequiredCopies => 5;
    }
    public sealed class DarkMagicianTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "DarkMagician";
        protected override string TerraTCGCardName => "DarkMagician";
        protected override int RequiredCopies => 5;
    }
    public sealed class RedEyesBlackDragonTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "REBD";
        protected override string TerraTCGCardName => "RedEyesBlackDragon";
        protected override int RequiredCopies => 5;
    }
    public sealed class PotOfGreedTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "PotofGreed";
        protected override string TerraTCGCardName => "PotOfGreed";
        protected override int RequiredCopies => 8;
    }
    public sealed class MonsterRebornTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "MonsterReborn";
        protected override string TerraTCGCardName => "MonsterReborn";
        protected override int RequiredCopies => 8;
    }
    public sealed class TriHornedDragonTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "TriHornedDragon";
        protected override string TerraTCGCardName => "TriHornedDragon";
        protected override int RequiredCopies => 10;
    }
    public sealed class GaiaTheFierceKnightTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "Gaia";
        protected override string TerraTCGCardName => "GaiaTheFierceKnight";
        protected override int RequiredCopies => 10;
    }
    public sealed class CurseOfDragonTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "CurseofDragon";
        protected override string TerraTCGCardName => "CurseOfDragon";
        protected override int RequiredCopies => 25;
    }
    public sealed class MasakiTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "Masaki";
        protected override string TerraTCGCardName => "MasakiTheLegendarySwordsman";
        protected override int RequiredCopies => 25;
    }
    public sealed class SkullServantTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "SkullServant";
        protected override string TerraTCGCardName => "SkullServant";
        protected override int RequiredCopies => 25;
    }
    public sealed class PetitDragonTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "PetiteDragon";
        protected override string TerraTCGCardName => "PetitDragon";
        protected override int RequiredCopies => 20;
    }
    public sealed class PolymerizationTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "Polymerization";
        protected override string TerraTCGCardName => "Polymerization";
        protected override int RequiredCopies => 20;
    }
    public sealed class CelticGuardianTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "CelticGuardian";
        protected override string TerraTCGCardName => "CelticGuardian";
        protected override int RequiredCopies => 40;
    }
    public sealed class AquaMadorTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "AquaMador";
        protected override string TerraTCGCardName => "Aquamadoor";
        protected override int RequiredCopies => 40;
    }
    public sealed class FiregrassTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "Firegrass";
        protected override string TerraTCGCardName => "Firegrass";
        protected override int RequiredCopies => 40;
    }
    public sealed class FlameManipulatorTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "FlameManipulator";
        protected override string TerraTCGCardName => "FlameManipulator";
        protected override int RequiredCopies => 40;
    }
    public sealed class DissolverockTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "Dissolverock";
        protected override string TerraTCGCardName => "Dissolverock";
        protected override int RequiredCopies => 40;
    }
    public sealed class SilverFangTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "SilverFang";
        protected override string TerraTCGCardName => "SilverFang";
        protected override int RequiredCopies => 40;
    }
    public sealed class GiantSoldierTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "GiantSoldier";
        protected override string TerraTCGCardName => "GiantSoldierOfStone";
        protected override int RequiredCopies => 40;
    }
    public sealed class BlueEyesWhiteDragonGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "BlueEyesWhiteDragon";
        protected override int BaseTokenItemType => ModContent.ItemType<BlueEyesWhiteDragonTokenItem>();
    }
    public sealed class DarkMagicianGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "DarkMagician";
        protected override int BaseTokenItemType => ModContent.ItemType<DarkMagicianTokenItem>();
    }
    public sealed class RedEyesBlackDragonGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "RedEyesBlackDragon";
        protected override int BaseTokenItemType => ModContent.ItemType<RedEyesBlackDragonTokenItem>();
    }
    public sealed class PotOfGreedGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "PotOfGreed";
        protected override int BaseTokenItemType => ModContent.ItemType<PotOfGreedTokenItem>();
    }
    public sealed class MonsterRebornGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "MonsterReborn";
        protected override int BaseTokenItemType => ModContent.ItemType<MonsterRebornTokenItem>();
    }
    public sealed class TriHornedDragonGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "TriHornedDragon";
        protected override int BaseTokenItemType => ModContent.ItemType<TriHornedDragonTokenItem>();
    }
    public sealed class GaiaTheFierceKnightGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "GaiaTheFierceKnight";
        protected override int BaseTokenItemType => ModContent.ItemType<GaiaTheFierceKnightTokenItem>();
    }
    public sealed class CurseOfDragonGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "CurseOfDragon";
        protected override int BaseTokenItemType => ModContent.ItemType<CurseOfDragonTokenItem>();
    }
    public sealed class MasakiGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "MasakiTheLegendarySwordsman";
        protected override int BaseTokenItemType => ModContent.ItemType<MasakiTokenItem>();
    }
    public sealed class SkullServantGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "SkullServant";
        protected override int BaseTokenItemType => ModContent.ItemType<SkullServantTokenItem>();
    }
    public sealed class PetitDragonGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "PetitDragon";
        protected override int BaseTokenItemType => ModContent.ItemType<PetitDragonTokenItem>();
    }
    public sealed class PolymerizationGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "Polymerization";
        protected override int BaseTokenItemType => ModContent.ItemType<PolymerizationTokenItem>();
    }
    public sealed class CelticGuardianGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "CelticGuardian";
        protected override int BaseTokenItemType => ModContent.ItemType<CelticGuardianTokenItem>();
    }
    public sealed class AquaMadorGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "Aquamadoor";
        protected override int BaseTokenItemType => ModContent.ItemType<AquaMadorTokenItem>();
    }
    public sealed class FiregrassGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "Firegrass";
        protected override int BaseTokenItemType => ModContent.ItemType<FiregrassTokenItem>();
    }
    public sealed class FlameManipulatorGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "FlameManipulator";
        protected override int BaseTokenItemType => ModContent.ItemType<FlameManipulatorTokenItem>();
    }
    public sealed class DissolverockGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "Dissolverock";
        protected override int BaseTokenItemType => ModContent.ItemType<DissolverockTokenItem>();
    }
    public sealed class SilverFangGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "SilverFang";
        protected override int BaseTokenItemType => ModContent.ItemType<SilverFangTokenItem>();
    }
    public sealed class GiantSoldierGlossyTokenItem : GlossyCardCollectionTokenItem
    {
        protected override string TerraTCGCardName => "GiantSoldierOfStone";
        protected override int BaseTokenItemType => ModContent.ItemType<GiantSoldierTokenItem>();
    }
    // Special exception: five Naturium Ultra Rare BE Ultimate Dragons unlock the Fusion result.
    public sealed class BlueEyesUltimateDragonUnlockTokenItem : CardCollectionTokenItem
    {
        protected override string NaturiumCardItemName => "BEUltimateDragon";
        protected override string TerraTCGCardName => string.Empty;
        protected override int RequiredCopies => 5;
        protected override bool UnlocksBlueEyesUltimateDragon => true;
    }
}
