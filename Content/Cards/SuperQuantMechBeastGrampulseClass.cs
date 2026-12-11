namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantMechBeastGrampulseClass : XyzCreatureBaseClass
    {
        public override int SaveOrder => 61;
        public override string Name => "SuperQuantMechBeastGrampulse";
        public override string DisplayName => "S.Q. Mech Beast Grampulse";
        public override string[] CustomSubtypes => new[] { "Super Quant", "Xyz", "Machine", "Water" };
        public override int MaxHealth => 7;
        public override int MoveCost => 1;
        public override string AttackName => "Pulse Cannon";
        public override int AttackDamage => 4;
        public override int AttackCost => 2;
        public override string ModifierDescription =>
            "Summon: S.Q. + Psychics\ngain Frozen. If Xyz'd with\n2+ mats, deal 5 dmg to the\nstrongest Defender.";
    }
}
