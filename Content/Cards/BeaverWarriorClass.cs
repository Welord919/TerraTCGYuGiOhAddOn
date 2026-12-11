namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class BeaverWarriorClass : CardClass
    {
        public override int SaveOrder => 12;
        public override string Name => "BeaverWarrior";
        public override string DisplayName => "Beaver Warrior";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Beast-Warrior" };
        public override int MaxHealth => 7;
        public override int MoveCost => 1;
        public override string AttackName => "Beaver Bash";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
    }
}
