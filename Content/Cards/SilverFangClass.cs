namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SilverFangClass : CardClass
    {
        public override int SaveOrder => 35;
        public override string Name => "SilverFang";
        public override string DisplayName => "Silver Fang";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Beast" };
        public override int MaxHealth => 7;
        public override int MoveCost => 1;
        public override string AttackName => "Savage Bite";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override string ModifierDescription =>
            "Raigeki Power: When\nRaigeki is activated, this\ncard gains +1 damage,\nZealous, Relentless, & Evasive.\nAlso becomes unpaused.";
    }
}
