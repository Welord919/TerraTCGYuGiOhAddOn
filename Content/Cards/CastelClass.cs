namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class CastelClass : XyzCreatureBaseClass
    {
        public override int SaveOrder => 66;
        public override string Name => "Castel";
        public override string DisplayName => "Castel, the Skyblaster Musketeer";
        public override string[] CustomSubtypes => new[] { "Xyz", "Warrior", "Wind" };
        public override int MaxHealth => 8;
        public override int MoveCost => 1;
        public override string AttackName => "Sky Shot";
        public override int AttackDamage => 3;
        public override int AttackCost => 1;
        public override string SkillName => "Sky Barrage";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Detach 1 stored Xyz\nMaterial to deal 4 damage\nto a targeted defender.";
        public override string SkillHandler => "Castel";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "DEFENSE";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
