namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaOriginClass : CardClass
    {
        public override int SaveOrder => 43;
        public override string Name => "GaiaOrigin";
        public override string DisplayName => "Gaia Origin";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Warrior" };
        public override int MaxHealth => 4;
        public override int MoveCost => 1;
        public override string AttackName => "Origin Strike";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
        public override bool IsGaiaCreature => true;
        public override string ModifierDescription => "Zealous\nAlly Gaia creatures gain\nZealous. Summon: Gains +1\nMax Health for each\nGaia card on your field.";
    }
}
