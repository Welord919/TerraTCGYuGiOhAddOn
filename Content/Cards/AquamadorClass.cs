namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class AquamadoorClass : CardClass
    {
        public override int SaveOrder => 16;
        public override string Name => "Aquamadoor";
        public override string DisplayName => "Aqua Madoor";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Water", "Spellcaster" };
        public override int MaxHealth => 8;
        public override int MoveCost => 1;
        public override string AttackName => "Water Shot";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
        public override string SkillName => "Backwash";
        public override int SkillCost => 2;
        public override string SkillDescription => "The weakest creature with\na creature behind it takes 2\ndamage, then the defending\ncreature takes 1.";
        public override string SkillHandler => "AquaMadoor";
        public override string SkillType => "SKILL";
        public override bool IncludeInPack => false;
    }
}
