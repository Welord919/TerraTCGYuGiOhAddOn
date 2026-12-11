namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SkyGallopingGaiaClass : CardClass
    {
        public override int SaveOrder => 40;
        public override string Name => "SkyGallopingGaia";
        public override string DisplayName => "Sky Galloping Gaia";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Wind", "Dragon", "Fusion" };
        public override int MaxHealth => 10;
        public override int MoveCost => 1;
        public override string AttackName => "Sky Spiral";
        public override int AttackDamage => 4;
        public override int AttackCost => 3;
        public override bool IsGaiaCreature => true;
        public override string FusionCategory => "GAIA";
        public override string ModifierDescription => "Evasive. Summon: Create\na Spiral Spear Strike.";
        public override bool FusionMaterialAAnyGaia => true;
        public override bool FusionMaterialBAnyDragon => true;
    }
}
