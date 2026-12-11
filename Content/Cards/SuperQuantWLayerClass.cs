namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantWLayerClass : CardClass
    {
        public override int SaveOrder => 58;
        public override string Name => "SuperQuantWLayer";
        public override string DisplayName => "S.Q. White Layer";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "EXPERT", "NONE" };
        public override string[] CustomSubtypes => new[] { "Expert", "Super Quant", "Light", "Fairy"};
        public override int MaxHealth => 10;
        public override int MoveCost => 1;
        public override string AttackName => "White Zone";
        public override int AttackDamage => 1;
        public override int AttackCost => 2;
        public override string AttackDescription =>
            "+1 dmg for each allied S.Q.";
        public override string ModifierDescription =>
            "Ex: Super Quants.\nSummon: S.Q.'s gain +1\ndmg, or +2 if allied Alphan";
    }
}
