namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class FiregrassClass : CardClass
    {
        public override int SaveOrder => 21;
        public override string Name => "Firegrass";
        public override string DisplayName => "Firegrass";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Fire", "Plant" };
        public override int MaxHealth => 4;
        public override int MoveCost => 1;
        public override string AttackName => "Burning Vine";
        public override int AttackDamage => 1;
        public override int AttackCost => 1;
        public override string SkillName => "Kindle";
        public override int SkillCost => 1;
        public override string SkillDescription => "Ally Fire cards gain\n+1 damage this turn.";
        public override string SkillHandler => "Firegrass";
        public override string SkillType => "SKILL";
        public override bool IncludeInPack => false;
    }
}
