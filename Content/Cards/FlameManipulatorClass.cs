namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class FlameManipulatorClass : CardClass
    {
        public override int SaveOrder => 19;
        public override string Name => "FlameManipulator";
        public override string DisplayName => "Flame Manip.";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Fire", "Spellcaster" };
        public override int MaxHealth => 5;
        public override int MoveCost => 1;
        public override string AttackName => "Flame Hand";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
        public override string SkillName => "Flame Exchange";
        public override int SkillCost => 2;
        public override string SkillDescription => "Swap this card's position\nwith another ally's.";
        public override string SkillHandler => "FlameManipulator";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
        public override bool IncludeInPack => false;
    }
}
