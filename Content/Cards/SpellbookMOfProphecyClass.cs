namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SpellbookMOfProphecyClass : CardClass
    {
        public override int SaveOrder => 55;
        public override string Name => "SpellbookMOfProphecy";
        public override string DisplayName => "Spellbook M. of Prophecy";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Water", "Spellcaster", "Spellbook" };
        public override int MaxHealth => 5;
        public override int MoveCost => 1;
        public override string AttackName => "Prophecy Strike";
        public override int AttackDamage => 1;
        public override int AttackCost => 1;
        public override string ModifierDescription =>
            "Summon: R-Search a\nSpellbook card.";
    }
}
