namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class AlphancallAppealClass : CardClass
    {
        public override int SaveOrder => 69;
        public override string Name => "AlphancallAppeal";
        public override string DisplayName => "Alphancall Appeal";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override string SkillName => "Alphancall Appeal";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Target a creature you control. Xyz Summon the selected Xyz creature using it and another friendly creature with the same original Health. This effect always counts as exactly 2 materials.";
        public override string SkillHandler => "SuperQuantAlphancallAppeal";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
        public override string HandActionType => "ApplySkillAction";
    }
}
