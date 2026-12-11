namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaProminenceClass : CardClass
    {
        public override int SaveOrder => 45;
        public override string Name => "GaiaProminence";
        public override string DisplayName => "Gaia Prominence";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Fire", "Warrior" };
        public override int MaxHealth => 11;
        public override int MoveCost => 3;
        public override string AttackName => "Prominence Burn";
        public override int AttackDamage => 7;
        public override int AttackCost => 4;
        public override bool IsGaiaCreature => true;
        public override string FusionMaterialA => "GaiaBlaze";
        public override bool FusionMaterialBAnyCreature => true;
        public override string FusionCategory => "GAIA";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
        public override string ModifierDescription =>
            "Relentless. Summon:\nAll opponents gain bleeding.\nDeals +2 damage to Bleeding cards.\nProminence Rekindle:\n[Read Fusion Book]";
    }
}
