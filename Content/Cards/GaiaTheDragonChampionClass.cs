namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal sealed class GaiaTheDragonChampionClass : CardClass
    {
        public override int SaveOrder => 11;
        public override string Name => "GaiaTheDragonChampion";
        public override string DisplayName => "Gaia the Dragon C.";
        public override string CardType => "CREATURE";
        public override string[] Subtypes => new[] { "NONE" };
        public override string[] CustomSubtypes => new[] { "Wind", "Dragon", "Fusion" };
        public override int MaxHealth => 10;
        public override int MoveCost => 2;
        public override string AttackName => "Sky Dragon Slash";
        public override int AttackDamage => 5;
        public override int AttackCost => 4;
        public override string SkillName => "Dragon's Pressure";
        public override int SkillCost => 1;
        public override string SkillDescription =>
            "Target a creature. Permanently reduce the MP cost of its attack by 1.";
        public override string SkillHandler => "GaiaTheDragonChampion";
        public override string SkillType => "TARGET_ALLY";
        public override string SkillRole => "OFFENSE";
        public override bool IsGaiaCreature => true;
        public override string FusionCategory => "GAIA";
        public override string ModifierDescription => "Deals +1 dmg while you\ncontrol another creature.";
        public override string FusionMaterialA => "GaiaTheFierceKnight";
        public override string FusionMaterialB => "CurseOfDragon";
        public override bool IsCollectable => false;
        public override bool IncludeInPack => false;
    }
}
