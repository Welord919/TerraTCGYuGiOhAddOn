namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class PotOfGreedClass : CardClass
    {
        public override int SaveOrder => 3;
        public override string Name => "PotOfGreed";
        public override string DisplayName => "Pot of Greed";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };

        // Displayed on the card. DrawCardAction spends 1 Townsfolk Mana.
        public override string SkillName => "Spell Card";
        public override int SkillCost => 0;
        public override string SkillDescription => "Draw 3 cards.";

        // TerraTCG's native action handles drawing and multiplayer sync.
        public override string HandActionType => "DrawCardAction";
        public override int HandActionAmount => 3;
    }
}
