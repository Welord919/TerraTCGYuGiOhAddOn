namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class FusionSageClass : CardClass
    {
        public override int SaveOrder => 26;
        public override string Name => "FusionSage";
        public override string DisplayName => "Fusion Sage";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override string SkillName => "Fusion Search";
        public override int SkillCost => 0;
        public override string SkillDescription => "Create 1 Polymerization\nin your hand.";
        public override string SkillHandler => "FusionSage";
        public override string HandActionType => "ApplySkillAction";
        public override bool IncludeInPack => false;
    }
}
