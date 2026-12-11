namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SpiralFusionClass : CardClass
    {
        public override int SaveOrder => 28;
        public override string Name => "SpiralFusion";
        public override string DisplayName => "Spiral Fusion";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override string SkillName => "Spiral Fusion";
        public override int SkillCost => 2;
        public override string SkillDescription =>
            "Fusion Summon a Gaia\nFusion using two allied\nmaterials. It gains +1 dmg.";
        public override string SkillHandler => "SpiralFusion";
        public override string HandActionType => "ApplySkillAction";
    }
}
