namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class MasakiTheLegendarySwordsmanClass : CardClass
    {
        public override int SaveOrder => 20;
        public override string Name => "MasakiTheLegendarySwordsman";
        public override string DisplayName => "Masaki the L. Swordsman";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Warrior" };
        public override int MaxHealth => 7;
        public override int MoveCost => 2;
        public override string AttackName => "Sword Slash";
        public override int AttackDamage => 3;
        public override int AttackCost => 2;
        public override string SkillName => "Quick Strike";
        public override int SkillCost => 5;
        public override string SkillDescription => "Deal 5 damage to the\ncreature directly across\nfrom this card.";
        public override string SkillHandler => "MasakiFinisher";
        public override string SkillType => "SKILL";
        public override bool IncludeInPack => false;
    }
}
