namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class RedEyesBlackDragonClass : CardClass
    {
        public override int SaveOrder => 2;
        public override string Name => "RedEyesBlackDragon";
        public override string DisplayName => "Red-Eyes B. D.";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Dragon" };
        public override int MaxHealth => 8;
        public override int MoveCost => 3;
        public override string AttackName => "Inferno Blast";
        public override int AttackDamage => 5;
        public override int AttackCost => 4;
    }
}
