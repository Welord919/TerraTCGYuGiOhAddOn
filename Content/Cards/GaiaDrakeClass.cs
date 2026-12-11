namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaDrakeClass : CardClass
    {
        public override int SaveOrder => 36;
        public override string Name => "GaiaDrake";
        public override string DisplayName => "Gaia Drake";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Beast-Warrior", "Fusion" };
        public override int MaxHealth => 12;
        public override int MoveCost => 2;
        public override string AttackName => "Earth Dragon Claw";
        public override int AttackDamage => 6;
        public override int AttackCost => 4;
        public override string ModifierDescription =>
            "Hexproof\nCannot be targeted by opposing abilities.\nLifesteal 2.\nFusion Summon: two matching allied materials are consumed.";
        public override string FusionMaterialA => "GaiaKnightOfEarth";
        public override bool FusionMaterialBAnyExpert => true;
        public override bool IsGaiaCreature => true;
    }
}
