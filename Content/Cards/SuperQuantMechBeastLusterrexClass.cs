namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantMechBeastLusterrexClass : XyzCreatureBaseClass
    {
        public override int SaveOrder => 64;
        public override string Name => "SuperQuantMechBeastLusterrex";
        public override string DisplayName => "S.Q. Mech Beast Lusterrex";
        public override string[] CustomSubtypes => new[] { "Super Quant", "Xyz", "Machine", "Light" };
        public override int MaxHealth => 10;
        public override int MoveCost => 1;
        public override string AttackName => "Lusterrex Luminous Fang";
        public override int AttackDamage => 4;
        public override int AttackCost => 2;
        public override string ModifierDescription =>
            "Relentless";
        public override string SkillName => "Lightbind";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Read the Fusion Book";
        public override string SkillHandler => "SuperQuantMechBeastLusterrex";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
    }
}
