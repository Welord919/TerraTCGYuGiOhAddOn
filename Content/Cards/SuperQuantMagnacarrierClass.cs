namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantMagnacarrierClass : CardClass
    {
        public override int SaveOrder => 60;
        public override string Name => "SuperQuantMagnacarrier";
        public override string DisplayName => "S.Q. Magnacarrier";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Super Quant", "Field Spell" };
        public override int MaxHealth => 4;
        public override int MoveCost => 1;
        public override string AttackName => "Carrier Fire";
        public override int AttackDamage => 1;
        public override int AttackCost => 0;
        public override string AttackDescription => "Create 1 Alphancall Appeal.";
        public override string ModifierDescription =>
            "Elusive: [FB] while\ncontroling a S.Q. card";
        public override string SkillName => "Mech Deployment";
        public override int SkillCost => 0;
        public override string SkillHandler => "SuperQuantMagnacarrierLayerXyz";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
    }
}
