namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class CurseOfDragonClass : CardClass
    {
        public override int SaveOrder => 7;
        public override string Name => "CurseOfDragon";
        public override string DisplayName => "Curse of Dragon";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Dragon" };
        public override string ModifierDescription => "Summon: Ally Warriors\nand Dragons deal +1\ndamage this turn.";
        public override int MaxHealth => 8;
        public override int MoveCost => 2;
        public override string AttackName => "Cursed Flame";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
    }
}
