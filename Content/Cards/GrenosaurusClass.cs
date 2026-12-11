namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GrenosaurusClass : XyzCreatureBaseClass
    {
        public override int SaveOrder => 65;
        public override string Name => "Grenosaurus";
        public override string DisplayName => "Grenosaurus";
        public override string[] CustomSubtypes => new[] { "Xyz", "Dinosaur", "Earth" };
        public override int MaxHealth => 7;
        public override int MoveCost => 1;
        public override string AttackName => "Dino Rush";
        public override int AttackDamage => 5;
        public override int AttackCost => 3;
        public override string ModifierDescription =>
            "After destroying a creature,\ndeal 3 damage to the strongest\ncreature your opponent controls.";
    }
}
