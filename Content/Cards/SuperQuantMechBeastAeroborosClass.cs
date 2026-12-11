namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantMechBeastAeroborosClass : XyzCreatureBaseClass
    {
        public override int SaveOrder => 62;
        public override string Name => "SuperQuantMechBeastAeroboros";
        public override string DisplayName => "Mech Beast Aeroboros";
        public override string[] CustomSubtypes => new[] { "Super Quant", "Xyz", "Wind", "Machine" };
        public override int MaxHealth => 8;
        public override int MoveCost => 1;
        public override string AttackName => "Aeroboros Talon";
        public override int AttackDamage => 3;
        public override int AttackCost => 1;
        public override string ModifierDescription =>
            "Evasive, Poison Zone: [FB]";
        public override string SkillName => "Aero Evasion";
        public override int SkillCost => 0;
        public override string SkillDescription =>
            "Target gains Evasive and\nPoison Touch for 2 turns.";
        public override string SkillHandler => "SuperQuantAeroborosEvasive";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
    }
}
