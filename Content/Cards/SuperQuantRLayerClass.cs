namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantRLayerClass : CardClass
    {
        public override int SaveOrder => 48;
        public override string Name => "SuperQuantRLayer";
        public override string DisplayName => "S.Q. Red Layer";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Super Quant","Fire","Warrior" };
        public override int MaxHealth => 5;
        public override int MoveCost => 1;
        public override string AttackName => "Red Zone";
        public override int AttackDamage => 3;
        public override int AttackCost => 1;
        public override string AttackDescription => "Attack target gains Bleeding.";
        public override string ModifierDescription =>
            "Zealous.\nWhenever a S.Q. destroys\na creature, +2 HP.";
    }
}
