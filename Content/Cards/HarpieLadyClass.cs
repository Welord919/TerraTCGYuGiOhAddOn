namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class HarpieLadyClass : CardClass
    {
        public override int SaveOrder => 13;
        public override string Name => "HarpieLady";
        public override string DisplayName => "Harpie Lady";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Wind", "Winged Beast" };
        public override int MaxHealth => 7;
        public override int MoveCost => 2;
        public override string AttackName => "Harpie Claw";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
    }
}
