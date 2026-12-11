namespace TerraTCGNaturiumAddOn.Content.Cards
{
    /// <summary>
    /// Debug/test spell that summons every green-Y-marked Fusion Book entry
    /// that is not already on the player's field. It is granted with /givefusiontest
    /// and is excluded from custom card packs.
    /// </summary>
    internal sealed class FusionTestSummonClass : CardClass
    {
        public override int SaveOrder => 31;
        public override string Name => "FusionTestSummon";
        public override string DisplayName => "Fusion Test Summon";

        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "TOWNSFOLK" };
        public override string[] CustomSubtypes => new[] { "Test Spell" };

        public override string SkillName => "Fusion Showcase";
        public override int SkillCost => 0;
        public override string SkillDescription =>
            "Summon as many unplaced\nFusions marked with a Y\nin the Fusion Recipe Book.";
        public override string SkillHandler => "FusionTestSummon";
        public override string SkillType => "SKILL";
        public override string SkillRole => "OFFENSE";

        public override string HandActionType => "ApplySkillAction";
        public override bool IsCollectable => true;
        public override bool IncludeInPack => false;
    }
}
