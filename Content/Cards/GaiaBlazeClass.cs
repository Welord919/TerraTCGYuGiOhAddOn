namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaBlazeClass : CardClass
    {
        public override int SaveOrder => 44;
        public override string Name => "GaiaBlaze";
        public override string DisplayName => "Gaia Blaze";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "EXPERT", "NONE" };
        public override string[] CustomSubtypes => new[] { "Expert", "Fire", "Pyro", "Warrior" };
        public override int MaxHealth => 10;
        public override int MoveCost => 2;
        public override string AttackName => "Blazing Lance";
        public override int AttackDamage => 4;
        public override int AttackCost => 1;
        public override string ModifierDescription => "Ex: Experts/Fusions.";
        public override string SkillName => "Force of the Sun";
        public override int SkillCost => 1;
        public override string SkillDescription => "Create the last Fire\ncard destroyed in hand.";
        public override string SkillHandler => "GaiaBlaze";
        public override bool IsGaiaCreature => true;
        public override string SkillType => "SKILL";
    }
}
