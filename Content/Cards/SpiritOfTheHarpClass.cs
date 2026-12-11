namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SpiritOfTheHarpClass : CardClass
    {
        public override int SaveOrder => 18;
        public override string Name => "SpiritOfTheHarp";
        public override string DisplayName => "Spirit of the Harp";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Light", "Fairy" };
        public override int MaxHealth => 5;
        public override int MoveCost => 1;
        public override string AttackName => "Harp Note";
        public override int AttackDamage => 1;
        public override int AttackCost => 1;
        public override string SkillName => "Harmonic Rest";
        public override int SkillCost => 2;
        public override string SkillDescription => "Target defending all\nheals 3 HP";
        public override string SkillHandler => "SpiritOfTheHarp";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "DEFENSE";
        public override bool IncludeInPack => false;
    }
}
