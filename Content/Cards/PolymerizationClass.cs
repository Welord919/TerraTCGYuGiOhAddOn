namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class PolymerizationClass : CardClass
    {
        public override int SaveOrder => 10;
        public override string Name => "Polymerization";
        public override string DisplayName => "Polymerization";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };

        public override string SkillName => "Fusion Summon";
        public override int SkillCost => 2;
        public override string SkillDescription =>
            "Target 1 ally to Fusion\nSummon with. Check the\nFusion Book to see\navailable fusions.";
        public override string HandActionType => "ApplySkillAction";
        public override string SkillHandler => "Polymerization";
    }
}
