namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class KoumoriDragonClass : CardClass
    {
        public override int SaveOrder => 37;
        public override string Name => "KoumoriDragon";
        public override string DisplayName => "Koumori Dragon";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Dragon" };
        public override int MaxHealth => 6;
        public override int MoveCost => 1;
        public override string AttackName => "Wing Slash";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
        public override string SkillName => "Dragon's Descent";
        public override int SkillCost => 0;
        public override string SkillDescription => "Target Dragon creature's\nattack costs -1 MP\nthis turn";
        public override string SkillHandler => "KoumoriDragon";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
    }
}
