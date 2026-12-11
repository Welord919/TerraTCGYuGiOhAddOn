namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class FlashFusionClass : CardClass
    {
        public override int SaveOrder => 47;
        public override string Name => "FlashFusion";
        public override string DisplayName => "Flash Fusion";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override bool IsCollectable => true;
        public override string SkillName => "Fusion Summon";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Fusion Summon a Gaia\nor Gaia-related Fusion.\nThe Fusioned creature\ntakes 1 damage.";
        public override string SkillHandler => "FlashFusion";
        public override string HandActionType => "ApplySkillAction";
    }
}
