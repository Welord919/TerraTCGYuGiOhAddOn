namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class DMTheKOfDragonMClass : CardClass
    {
        public override int SaveOrder => 30;
        public override string Name => "DMTheKOfDragonM";
        public override string DisplayName => "Knight of Dragon Magic";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Spellcaster", "Dragon", "Fusion" };
        public override int MaxHealth => 12;
        public override int MoveCost => 2;
        public override string AttackName => "Dark Magia Slash";
        public override int AttackDamage => 5;
        public override int AttackCost => 3;
        public override string FusionMaterialA => "DarkMagician";
        public override bool FusionMaterialBAnyGaia => true;
        public override string FusionCategory => "GAIA";
        public override bool IsGaiaCreature => true;
        public override string ModifierDescription =>
            "Dragon Buster\nDeals +2 attack damage to Dragons and creatures with the Boss type.\nEvasive\nIf this card destroys another card by attacking, inflict 1 damage to all opposing cards.";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
