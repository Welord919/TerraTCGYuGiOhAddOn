namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class BlueEyesUltimateDragonClass : CardClass
    {
        public override int SaveOrder => 68;
        public override string Name => "BlueEyesUltimateDragon";
        public override string DisplayName => "Blue-Eyes Ultimate Dragon";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Light", "Dragon", "Fusion" };
        public override int MaxHealth => 16;
        public override int MoveCost => 3;
        public override string AttackName => "Ultimate Burst";
        public override int AttackDamage => 7;
        public override int AttackCost => 3;
        public override string AttackDescription => "Can attack up to three times during each turn.";
        public override string ModifierDescription => "Pressure\nTriple Strike";
        public override string FusionMaterialA => "BlueEyesWhiteDragon";
        public override string FusionMaterialB => "BlueEyesWhiteDragon";
        public override bool FusionMaterialBMayMatchA => true;
        public override bool FusionMaterialCAnyDragon => true;
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
