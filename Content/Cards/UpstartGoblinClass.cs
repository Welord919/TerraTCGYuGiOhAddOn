namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class UpstartGoblinClass : CardClass
    {
        public override int SaveOrder => 50;
        public override string Name => "UpstartGoblin";
        public override string DisplayName => "Upstart Goblin";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override string SkillName => "Spell Card";
        public override string SkillDescription =>
            "Draw 1 card. Heal the\nopponent's weakest\ncreature by 2 HP.";
        public override string HandActionType => "DrawCardAction";
        public override int HandActionAmount => 1;
    }
}
