namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GreatKingMagnusClass : CardClass
    {
        public override int SaveOrder => 67;
        public override string Name => "GreatKingMagnus";
        public override string DisplayName => "Super Quantal Mech King Great Magnus";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Super Quant", "Fusion", "Machine", "Light" };
        public override int MaxHealth => 15;
        public override int MoveCost => 4;
        public override string AttackName => "Great Strike";
        public override int AttackDamage => 10;
        public override int AttackCost => 4;
        public override string ModifierDescription =>
            "S.Q. Unstoppable, Hand\nLockdown, S.Q. Refuel: [FB]";
        public override string SkillName => "Mech Master";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Deal 5 dmg to lowest enemy.";
        public override string SkillHandler => "GreatKingMagnusMechMaster";
        public override string SkillType => "SKILL";
        public override string SkillRole => "OFFENSE";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
