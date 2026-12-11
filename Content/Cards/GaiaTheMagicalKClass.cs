namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaTheMagicalKClass : CardClass
    {
        public override int SaveOrder => 32;
        public override string Name => "GaiaTheMagicalK";
        public override string DisplayName => "Gaia the Magical K.";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Warrior" };
        public override int MaxHealth => 7;
        public override int MoveCost => 2;
        public override string AttackName => "Magical Spiral";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override bool IsGaiaCreature => true;
        public override string ModifierDescription =>
            "Summon: The next Dragon\ncard you play from hand\nbecomes ready.";
    }
}
