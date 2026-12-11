namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal abstract class XyzCreatureBaseClass : CardClass
    {
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Xyz", "Machine" };
        public override string ModifierDescription =>
            "Xyz Materials: Gains +2 maximum Health for each material used to Xyz Summon this creature.";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
