namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class DarkMagicianClass : CardClass
    {
        public override int SaveOrder => 1;
        public override string Name => "DarkMagician";
        public override string DisplayName => "Dark Magician";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Dark", "Spellcaster" };
        public override int MaxHealth => 9;
        public override int MoveCost => 3;
        public override string AttackName => "Dark Magic";
        public override int AttackDamage => 5;
        public override int AttackCost => 4;
    }
}
