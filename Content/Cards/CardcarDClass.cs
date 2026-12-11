namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class CardcarDClass : CardClass
    {
        public override int SaveOrder => 51;
        public override string Name => "CardcarD";
        public override string DisplayName => "CardcarD";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Earth", "Machine" };
        public override int MaxHealth => 5;
        public override int MoveCost => 1;
        public override string AttackName => "Turbo Draw";
        public override int AttackDamage => 1;
        public override int AttackCost => 1;
        public override string AttackDescription => "Draw 1 card.";
        public override string ModifierDescription => "Zealous";
        public override string SkillName => "Overdrive Draw";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Take 2 dmg. Draw 2 cards.";
        public override string SkillHandler => "CardcarD";
        public override string SkillType => "SKILL";
        public override string SkillRole => "OFFENSE";
    }
}
