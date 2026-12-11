namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GiantSoldierOfStoneClass : CardClass
    {
        public override int SaveOrder => 17;
        public override string Name => "GiantSoldierOfStone";
        public override string DisplayName => "Giant S. of Stone";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Rock" };
        public override int MaxHealth => 9;
        public override int MoveCost => 2;
        public override string AttackName => "Stone Slash";
        public override int AttackDamage => 3;
        public override int AttackCost => 3;
        public override bool IncludeInPack => false;
    }
}
