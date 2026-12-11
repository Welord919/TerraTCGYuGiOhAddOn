namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class MonsterRebornClass : CardClass
    {
        public override int SaveOrder => 34;
        public override string Name => "MonsterReborn";
        public override string DisplayName => "Monster Reborn";
        public override string CardType => "TOWNSFOLK";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Spell" };
        public override string SkillName => "Monster Reborn";
        public override int SkillCost => 2;
        public override string SkillDescription =>
            "Summon the last card\ndestroyed on either side\nto your field.";
        public override string SkillHandler => "MonsterReborn";
        public override string HandActionType => "ApplySkillAction";
    }
}
