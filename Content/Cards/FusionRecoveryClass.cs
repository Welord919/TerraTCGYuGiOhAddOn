namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class FusionRecoveryClass : CardClass
    {
        public override int SaveOrder => 27;
        public override string Name => "FusionRecovery";
        public override string DisplayName => "Fusion Recovery";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override string SkillName => "Fusion Recovery";
        public override int SkillCost => 2;
        public override string SkillDescription => "Create the two materials\nof your last defeated\nFusion monster.";
        public override string SkillHandler => "FusionRecovery";
        public override string HandActionType => "ApplySkillAction";
        public override bool IncludeInPack => false;
    }
}
