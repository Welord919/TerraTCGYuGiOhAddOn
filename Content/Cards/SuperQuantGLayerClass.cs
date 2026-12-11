namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantGLayerClass : CardClass
    {
        public override int SaveOrder => 57;
        public override string Name => "SuperQuantGLayer";
        public override string DisplayName => "S.Q. Green Layer";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Super Quant", "Wind", "Spellcaster"};
        public override int MaxHealth => 8;
        public override int MoveCost => 1;
        public override string AttackName => "Poison Zone";
        public override int AttackDamage => 2;
        public override int AttackCost => 2;
        public override string ModifierDescription => "Poison Zone: [FB].";
        public override string SkillName => "Casting Chime";
        public override int SkillCost => 0;
        public override string SkillDescription => "Target S.Q. creature\ncures poison, if so heal 1.";
        public override string SkillHandler => "SuperQuantGLayer";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "DEFENSE";
    }
}
