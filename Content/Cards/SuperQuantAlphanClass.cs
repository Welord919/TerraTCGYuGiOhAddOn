namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantAlphanClass : CardClass
    {
        public override int SaveOrder => 59;
        public override string Name => "SuperQuantAlphan";
        public override string DisplayName => "S.Q. Alphan";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Super Quant", "Light", "Fairy" };
        public override int MaxHealth => 4;
        public override int MoveCost => 1;
        public override string AttackName => "Alpha Strike";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
        public override string SkillName => "Alpha Call";
        public override int SkillCost => 2;
        public override string SkillDescription =>
            "R-Search a S.Q. card,\nthen R-Summon a S.Q\nfrom the deck.";
        public override string SkillHandler => "SuperQuantAlphan";
        public override string SkillType => "SKILL";
        public override string SkillRole => "OFFENSE";
    }
}
