namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class LordGaiaClass : CardClass
    {
        public override int SaveOrder => 38;
        public override string Name => "LordGaia";
        public override string DisplayName => "Lord Gaia";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "EXPERT", "NONE" };
        public override string[] CustomSubtypes => new[] { "Expert", "Earth", "Warrior" };
        public override int MaxHealth => 9;
        public override int MoveCost => 2;
        public override string AttackName => "Lord's Strike";
        public override int AttackDamage => 3;
        public override int AttackCost => 1;
        public override bool IsGaiaCreature => true;
        public override string ModifierDescription =>
            "Gaia's Authority\nWhile your opponent controls a creature with more Attack than this card, this card gains +2 Attack.";
    }
}
