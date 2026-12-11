namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class FlameSwordsmanClass : CardClass
    {
        public override int SaveOrder => 15;
        public override string Name => "FlameSwordsman";
        public override string DisplayName => "Flame Swordsman";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Fire", "Warrior", "Fusion" };
        public override int MaxHealth => 9;
        public override int MoveCost => 2;
        public override string AttackName => "Flame Sword";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override string ModifierDescription => "Relentless\nDeal +1 dmg when\nattacking a defending\ncard.";
        public override string FusionMaterialA => "FlameManipulator";
        public override string FusionMaterialB => "MasakiTheLegendarySwordsman";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
