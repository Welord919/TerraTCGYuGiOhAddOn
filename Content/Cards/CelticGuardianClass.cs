namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class CelticGuardianClass : CardClass
    {
        public override int SaveOrder => 8;
        public override string Name => "CelticGuardian";
        public override string DisplayName => "Celtic Guardian";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Warrior" };
        public override int MaxHealth => 7;
        public override int MoveCost => 2;
        public override string AttackName => "Elf Blade";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override string SkillName => "Sturdy Guard";
        public override int SkillCost => 1;
        public override string SkillDescription => "Give a friendly creature\nSturdy 1 for 2 turns.";
        public override string SkillHandler => "CelticGuardian";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
    }
}
