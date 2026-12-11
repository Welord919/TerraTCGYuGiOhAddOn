namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SpellbookOfKnowledgeClass : CardClass
    {
        public override int SaveOrder => 54;
        public override string Name => "SpellbookOfKnowledge";
        public override string DisplayName => "Spellbook of Knowledge";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell", "Spellbook" };
        public override string SkillName => "Spell Card";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Tribute 1 ally Spellcaster\nor Spellbook card to\ndraw 2 cards.";
        public override string SkillHandler => "SpellbookOfKnowledge";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
        public override string HandActionType => "ApplySkillAction";
    }
}
