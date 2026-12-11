namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class RaigekiClass : CardClass
    {
        public override int SaveOrder => 4;
        public override string Name => "Raigeki";
        public override string DisplayName => "Raigeki";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };

        public override string SkillName => "Spell Card";
        public override int SkillCost => 3;
        public override string SkillDescription =>
            "Deal 5 damage to all\nopposing offense cards.";

        // Uses TerraTCG's built-in ApplySkillAction. Select an occupied friendly
        // zone to activate; the effect hits all occupied opposing Offense Zones.
        public override string HandActionType => "ApplySkillAction";
        public override string SkillHandler => "Raigeki";
    }
}
