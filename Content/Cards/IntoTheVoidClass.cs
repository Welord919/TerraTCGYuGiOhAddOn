namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class IntoTheVoidClass : CardClass
    {
        public override int SaveOrder => 52;
        public override string Name => "IntoTheVoid";
        public override string DisplayName => "Into the Void";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override string SkillName => "Spell Card";
        public override string SkillDescription =>
            "Draw 1 card & gain 1 MP.\nDeal 3 dmg randomly\nto cards you control.";
        public override string HandActionType => "DrawCardAction";
        public override int HandActionAmount => 1;
    }
}
