namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class TheCursedDragonClass : CardClass
    {
        public override int SaveOrder => 46;
        public override string Name => "TheCursedDragon";
        public override string DisplayName => "The Cursed Dragon";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Dragon" };
        public override string ModifierDescription => "Summon: Create 1 Flash F.";
        public override int MaxHealth => 7;
        public override int MoveCost => 2;
        public override string AttackName => "Cursed Flame";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override string SkillName => "Dragon's Curse";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Target Gaia attack costs\n-1 MP, or -2 if a Fusion.";
        public override string SkillHandler => "TheCursedDragon";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
    }
}
