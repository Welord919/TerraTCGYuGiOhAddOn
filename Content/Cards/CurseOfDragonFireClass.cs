namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class CurseOfDragonFireClass : CardClass
    {
        public override int SaveOrder => 33;
        public override string Name => "CurseOfDragonFire";
        public override string DisplayName => "Curse of Dragon Fire";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "EXPERT", "NONE" };
        public override string[] CustomSubtypes => new[] { "Expert", "Dark", "Fire", "Dragon" };
        public override int MaxHealth => 8;
        public override int MoveCost => 2;
        public override string AttackName => "Infernal Curse";
        public override int AttackDamage => 4;
        public override int AttackCost => 2;
        public override string ModifierDescription =>
            "Summon: Deal 3 dmg to\n the weakest defender.";
        public override string SkillName => "Spiral Creation";
        public override int SkillCost => 1;
        public override string SkillDescription => "Create 1 Spiral Fusion.";
        public override string SkillHandler => "CurseOfDragonFireCreateSpiral";
        public override string SkillType => "SKILL";
        public override string SkillRole => "OFFENSE";
    }
}
