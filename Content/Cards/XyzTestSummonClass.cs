namespace TerraTCGNaturiumAddOn.Content.Cards
{
    /// <summary>
    /// Debug/test card that summons every green-Y-marked Xyz Book entry that is
    /// not already on the player's field. It is granted with /givexyztest and
    /// excluded from ordinary card packs.
    /// </summary>
    internal sealed class XyzTestSummonClass : CardClass
    {
        public override int SaveOrder => 70;
        public override string Name => "XyzTestSummon";
        public override string DisplayName => "XYZ Test Summon";

        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "TOWNSFOLK" };
        public override string[] CustomSubtypes => new[] { "Test Spell" };

        public override string SkillName => "Xyz Showcase";
        public override int SkillCost => 0;
        public override string SkillDescription =>
            "Summon every Xyz marked\nwith a green Y in the\nFusion Recipe Book";
        public override string SkillHandler => "XyzTestSummon";
        public override string SkillType => "SKILL";
        public override string SkillRole => "OFFENSE";

        public override string HandActionType => "ApplySkillAction";
        public override bool IsCollectable => true;
        public override bool IncludeInPack => false;
    }
}
