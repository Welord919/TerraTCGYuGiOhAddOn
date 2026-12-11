namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class FlameGhostClass : CardClass
    {
        public override int SaveOrder => 25;
        public override string Name => "FlameGhost";
        public override string DisplayName => "Flame Ghost";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Fire", "Zombie", "Fusion" };

        public override int MaxHealth => 8;
        public override int MoveCost => 1;
        public override string AttackName => "Ghost Fire";
        public override int AttackDamage => 2;
        public override int AttackCost => 1;

        public override string ModifierDescription =>
            "Sturdy.\nAny creature this card\nbattles becomes Poisoned";

        public override string SkillName => "Spectral Wound";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Target card gains Bleeding";
        public override string SkillHandler => "FlameGhostBleed";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";

        public override string FusionMaterialA => "SkullServant";
        public override string FusionMaterialB => "Dissolverock";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}