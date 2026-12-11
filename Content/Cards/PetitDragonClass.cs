namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class PetitDragonClass : CardClass
    {
        public override int SaveOrder => 22;
        public override string Name => "PetitDragon";
        public override string DisplayName => "Petit Dragon";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Wind", "Dragon" };
        public override int MaxHealth => 5;
        public override int MoveCost => 2;
        public override string AttackName => "Tiny Flame";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
        public override string SkillName => "Rally";
        public override int SkillCost => 1;
        public override string SkillDescription => "Ally Wind and Dragon\ncreatures deal +1\ndamage this turn.";
        public override string SkillHandler => "PetitDragon";
        public override string SkillType => "SKILL";
        public override bool IncludeInPack => false;
    }
}
