namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class BlueEyesWhiteDragonClass : CardClass
    {
        public override int SaveOrder => 0;
        public override string Name => "BlueEyesWhiteDragon";
        public override string DisplayName => "Blue-Eyes W. D.";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Light", "Dragon" };
        public override int MaxHealth => 10;
        public override int MoveCost => 4;
        public override string AttackName => "W. Lightning";
        public override int AttackDamage => 6;
        public override int AttackCost => 4;
    }
}
