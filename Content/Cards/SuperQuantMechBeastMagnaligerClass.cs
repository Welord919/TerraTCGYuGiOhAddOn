namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantMechBeastMagnaligerClass : XyzCreatureBaseClass
    {
        public override int SaveOrder => 63;
        public override string Name => "SuperQuantMechBeastMagnaliger";
        public override string DisplayName => "S.Q. Mech Beast Magnaliger";
        public override string[] CustomSubtypes => new[] { "Super Quant", "Xyz", "Machine", "Fire" };
        public override int MaxHealth => 9;
        public override int MoveCost => 1;
        public override string AttackName => "Liger Blast";
        public override int AttackDamage => 4;
        public override int AttackCost => 2;
        public override string ModifierDescription =>
            "Summon: S.Q./Warriors gain\n+1 Attack damage. If Xyz'd\nwith 2+ mats, EVERY Offense\ncreatures gain Bleeding.";
    }
}
