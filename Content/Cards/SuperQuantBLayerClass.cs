namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class SuperQuantBLayerClass : CardClass
    {
        public override int SaveOrder => 49;
        public override string Name => "SuperQuantBLayer";
        public override string DisplayName => "S.Q. Blue Layer";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Super Quant","Water","Psychic", };
        public override int MaxHealth => 7;
        public override int MoveCost => 1;
        public override string AttackName => "Blue Zone";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;
        public override string AttackDescription =>
            "R-Search a S.Q. card.";
        public override string SkillName => "Psy-Layer";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Target creature gains\nFreezing for 2 turns.\nHeal 3 HP if less than 3.";
        public override string SkillHandler => "SuperQuantBLayer";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "DEFENSE";
    }
}
