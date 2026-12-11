namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class DarkFireDragonClass : CardClass
    {
        public override int SaveOrder => 24;
        public override string Name => "DarkFireDragon";
        public override string DisplayName => "Darkfire Dragon";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Fire", "Dragon", "Fusion" };
        public override int MaxHealth => 9;
        public override int MoveCost => 1;
        public override string AttackName => "Dark Flame";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override string ModifierDescription => "Deals +2 dmg to an\nalready damaged card.";
        public override string FusionMaterialA => "Firegrass";
        public override string FusionMaterialB => "PetitDragon";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
