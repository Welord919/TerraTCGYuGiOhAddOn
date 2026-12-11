namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SkullServantClass : CardClass
    {
        public override int SaveOrder => 14;
        public override string Name => "SkullServant";
        public override string DisplayName => "Skull Servant";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Zombie" };
        public override int MaxHealth => 5;
        public override int MoveCost => 1;
        public override string AttackName => "Haunt";
        public override int AttackDamage => 1;
        public override int AttackCost => 1;
    }
}
