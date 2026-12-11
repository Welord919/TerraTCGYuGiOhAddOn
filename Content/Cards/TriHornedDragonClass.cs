namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class TriHornedDragonClass : CardClass
    {
        public override int SaveOrder => 5;
        public override string Name => "TriHornedDragon";
        public override string DisplayName => "Tri-Horned D.";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Dragon" };
        public override int MaxHealth => 10;
        public override int MoveCost => 3;
        public override string AttackName => "Tri-Thunder";
        public override int AttackDamage => 3;
        public override int AttackCost => 3;
    }
}
