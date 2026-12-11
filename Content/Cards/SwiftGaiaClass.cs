namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SwiftGaiaClass : CardClass
    {
        public override int SaveOrder => 41;
        public override string Name => "SwiftGaia";
        public override string DisplayName => "Swift Gaia";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Warrior" };
        public override int MaxHealth => 7;
        public override int MoveCost => 2;
        public override string AttackName => "Swift Slash";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override bool IsGaiaCreature => true;
        public override string ModifierDescription => "Relentless: May attack\nan aditional time each\nturn.";
    }
}
