namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class CardTraderClass : CardClass
    {
        public override int SaveOrder => 56;
        public override string Name => "CardTrader";
        public override string DisplayName => "Card Trader";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Fiend" };
        public override int MaxHealth => 4;
        public override int MoveCost => 1;
        public override string AttackName => "Dagger Stab";
        public override int AttackDamage => 1;
        public override int AttackCost => 0;
        public override string ModifierDescription =>
            "Elusive: [FB] while\ncontroling another card.";
        public override string SkillName => "Trade In";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Cycle: [FB] 1.";
        public override string SkillHandler => "CardTrader";
        public override string SkillType => "SKILL";
        public override string SkillRole => "DEFENSE";
    }
}
