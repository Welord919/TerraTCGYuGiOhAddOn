namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaKnightOfEarthClass : CardClass
    {
        public override int SaveOrder => 42;
        public override string Name => "GaiaKnightOfEarth";
        public override string DisplayName => "Gaia, Knight of Earth";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "EXPERT", "NONE" };
        public override string[] CustomSubtypes => new[] { "Expert", "Earth", "Warrior" };
        public override int MaxHealth => 9;
        public override int MoveCost => 2;
        public override string AttackName => "Force of Earth";
        public override int AttackDamage => 5;
        public override int AttackCost => 2;
        public override bool IsGaiaCreature => true;
    }
}
