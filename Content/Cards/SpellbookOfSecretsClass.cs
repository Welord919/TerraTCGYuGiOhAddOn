namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SpellbookOfSecretsClass : CardClass
    {
        public override int SaveOrder => 53;
        public override string Name => "SpellbookOfSecrets";
        public override string DisplayName => "Spellbook of Secrets";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell", "Spellbook" };
        public override string SkillName => "Spell Card";
        public override string SkillDescription =>
            "R-Search a Spellbook\ncard.";
        public override string HandActionType => "DrawCardAction";
        public override int HandActionAmount => 0;
    }
}
