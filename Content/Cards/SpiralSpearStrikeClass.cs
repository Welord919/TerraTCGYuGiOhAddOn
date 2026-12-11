namespace TerraTCGNaturiumAddOn.Content.Cards
{
    /// <summary>
    /// Gaia-only equipment. TerraTCG's built-in ApplyModifierAction places the
    /// modifier on the selected creature and consumes this item from the hand.
    /// </summary>
    internal sealed class SpiralSpearStrikeClass : CardClass
    {
        public override int SaveOrder => 29;
        public override string Name => "SpiralSpearStrike";
        public override string DisplayName => "Spiral Spear Strike";
        public override string CardType => "ITEM";
        public override string[] Subtypes => new[] { "EQUIPMENT" };
        public override string[] CustomSubtypes => new[] { "Equipment" };
        public override string SkillName => "Spiral Spear Equip";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Equip to a Gaia creature.\nWhen it destroys an enemy\ncreature by attacking,\ndraw 1 card.";
        public override string HandActionType => "ApplyModifierAction";
    }
}
