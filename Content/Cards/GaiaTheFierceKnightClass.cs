namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaTheFierceKnightClass : CardClass
    {
        public override int SaveOrder => 6;
        public override string Name => "GaiaTheFierceKnight";
        public override string DisplayName => "Gaia the Fierce K.";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Warrior" };
        public override int MaxHealth => 8;
        public override int MoveCost => 2;
        public override string AttackName => "Spiral Spear";
        public override int AttackDamage => 4;
        public override int AttackCost => 3;
        public override bool IsGaiaCreature => true;
    }
}
