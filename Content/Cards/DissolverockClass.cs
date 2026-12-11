namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class DissolverockClass : CardClass
    {
        public override int SaveOrder => 23;
        public override string Name => "Dissolverock";
        public override string DisplayName => "Dissolverock";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Fire", "Rock" };
        public override int MaxHealth => 6;
        public override int MoveCost => 1;
        public override string AttackName => "Molten Pebble";
        public override int AttackDamage => 2;
        public override int AttackCost => 2;
        public override bool IncludeInPack => false;
    }
}
