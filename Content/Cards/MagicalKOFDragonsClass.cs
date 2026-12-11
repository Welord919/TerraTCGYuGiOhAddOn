namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class MagicalKOFDragonsClass : CardClass
    {
        public override int SaveOrder => 39;
        public override string Name => "MagicalKOFDragons";
        public override string DisplayName => "Magical K. of Dragons";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Wind", "Dragon", "Fusion" };
        public override int MaxHealth => 10;
        public override int MoveCost => 2;
        public override string AttackName => "Dragon Magic";
        public override int AttackDamage => 3;
        public override int AttackCost => 3;
        public override string ModifierDescription =>
            "Gaia's Authority: [FB]\nGains +3 dmg after\ndestroying an enemy";
        public override string SkillName => "Dragon's Descent";
        public override int SkillCost => 1;
        public override string SkillDescription => "-3 dmg to deal 4 dmg.";
        public override string SkillHandler => "MagicalKOFDragons";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";

        // This Fusion requires one allied Gaia creature and one allied Dragon.
        // CardClass automatically marks recipe-backed Fusion results as non-collectible.
        public override bool FusionMaterialAAnyGaia => true;
        public override bool FusionMaterialBAnyDragon => true;
    }
}
