namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class MysticalElfClass : CardClass
    {
        public override int SaveOrder => 9;
        public override string Name => "MysticalElf";
        public override string DisplayName => "Mystical Elf";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Light", "Spellcaster" };
        public override int MaxHealth => 9;
        public override int MoveCost => 2;
        public override string AttackName => "Light Pulse";
        public override int AttackDamage => 1;
        public override int AttackCost => 1;
        public override string SkillName => "Gentle Light";
        public override int SkillCost => 1;
        public override string SkillDescription => "Target ally heals 1 HP";
        public override string SkillHandler => "MysticalElf";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "DEFENSE";
    }
}
