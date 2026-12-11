using System;

namespace TerraTCGNaturiumAddOn.Content.Cards
{
    /// <summary>
    /// One source of truth for each custom card. Create one subclass file per card
    /// and edit its properties instead of modifying TerraTCGBridge.
    /// </summary>
    internal abstract class CardClass
    {
        /// <summary>Stable save index. Never change existing SaveOrder values.</summary>
        public abstract int SaveOrder { get; }
        public abstract string Name { get; }
        public abstract string DisplayName { get; }
        public abstract string CardType { get; }

        /// <summary>
        /// Native TerraTCG subtype placeholder. Use NONE for ordinary custom types.
        /// Keep EQUIPMENT on Spiral Spear Strike so TerraTCG carries it across Fusion promotion.
        /// </summary>
        public abstract string[] Subtypes { get; }

        /// <summary>Human-readable custom subtypes shown by TypeLineHook.</summary>
        public virtual string[] CustomSubtypes => Array.Empty<string>();

        public virtual int MaxHealth => 0;
        public virtual int MoveCost => 0;
        public virtual string AttackName => string.Empty;
        public virtual int AttackDamage => 0;
        public virtual int AttackCost => 0;
        public virtual string AttackDescription => string.Empty;

        public virtual string SkillName => string.Empty;
        public virtual int SkillCost => 0;
        public virtual string SkillDescription => string.Empty;
        public virtual string SkillHandler => string.Empty;

        /// <summary>
        /// SKILL activates immediately from the on-field skill button.
        /// TARGET_ALLY lets the player select one friendly occupied zone.
        /// </summary>
        public virtual string SkillType => "SKILL";

        /// <summary>Preferred target role for TerraTCG's bot skill selection.</summary>
        public virtual string SkillRole => "OFFENSE";
        public virtual CardSkillDefinition[] AdditionalSkills => Array.Empty<CardSkillDefinition>();

        public virtual string FusionMaterialA => string.Empty;
        public virtual string FusionMaterialB => string.Empty;
        public virtual string[] FusionMaterialBOptions =>
            string.IsNullOrWhiteSpace(FusionMaterialB) ? Array.Empty<string>() : new[] { FusionMaterialB };
        public virtual bool FusionMaterialAAnyGaia => false;
        public virtual bool FusionMaterialBAnyGaia => false;
        public virtual bool FusionMaterialBAnyDragon => false;
        public virtual bool FusionMaterialBAnyExpert => false;
        public virtual bool FusionMaterialBAnyCreature => false;
        /// <summary>Allows the same card name as Material A, but still requires a second field copy.</summary>
        public virtual bool FusionMaterialBMayMatchA => false;
        /// <summary>Requires a third, separate Dragon creature as Fusion material.</summary>
        public virtual bool FusionMaterialCAnyDragon => false;
        public virtual string FusionCategory => string.Empty;
        public virtual bool IsGaiaCreature => false;

        public virtual string ModifierDescription => string.Empty;
        public virtual int Points => 1;
        public virtual int Priority => 0;
        public virtual string PreferredZone => "OFFENSE";
        // Fusion results with registered material recipes are created by Fusion Summon,
        // not opened as ordinary collectible cards. Override to true only if a future
        // Fusion result is intentionally meant to be collected from packs.
        public virtual bool IsCollectable =>
            string.IsNullOrWhiteSpace(FusionMaterialA) && !FusionMaterialAAnyGaia;
        public virtual bool IncludeInPack => true;

        public virtual string HandActionType =>
            string.Equals(CardType, "TOWNSFOLK", StringComparison.Ordinal)
                ? "DrawCardAction"
                : null;
        public virtual int HandActionAmount => 0;

        public CardDefinition ToDefinition() => new(
            SaveOrder, Name, DisplayName, CardType, Subtypes,
            MaxHealth, MoveCost, AttackName, AttackDamage, AttackCost, AttackDescription,
            SkillName, SkillCost, SkillDescription, SkillHandler, SkillType, SkillRole,
            ModifierDescription,
            Points, Priority, PreferredZone, HandActionType, HandActionAmount,
            IsCollectable, IncludeInPack, FusionMaterialA, FusionMaterialB,
            FusionMaterialBOptions, FusionMaterialAAnyGaia, FusionMaterialBAnyGaia,
            FusionMaterialBAnyDragon, FusionMaterialBAnyExpert, FusionMaterialBAnyCreature,
            FusionMaterialBMayMatchA, FusionMaterialCAnyDragon, FusionCategory,
            IsGaiaCreature, CustomSubtypes ?? Array.Empty<string>(), AdditionalSkills ?? Array.Empty<CardSkillDefinition>());
    }

    internal sealed record CardSkillDefinition(
        string Name,
        int Cost,
        string Description,
        string Handler,
        string SkillType = "SKILL",
        string SkillRole = "OFFENSE");

    internal sealed record CardDefinition(
        int SaveOrder,
        string Name,
        string DisplayName,
        string CardType,
        string[] Subtypes,
        int MaxHealth,
        int MoveCost,
        string AttackName,
        int AttackDamage,
        int AttackCost,
        string AttackDescription,
        string SkillName,
        int SkillCost,
        string SkillDescription,
        string SkillHandler,
        string SkillType,
        string SkillRole,
        string ModifierDescription,
        int Points,
        int Priority,
        string PreferredZone,
        string HandActionType,
        int HandActionAmount,
        bool IsCollectable,
        bool IncludeInPack,
        string FusionMaterialA,
        string FusionMaterialB,
        string[] FusionMaterialBOptions,
        bool FusionMaterialAAnyGaia,
        bool FusionMaterialBAnyGaia,
        bool FusionMaterialBAnyDragon,
        bool FusionMaterialBAnyExpert,
        bool FusionMaterialBAnyCreature,
        bool FusionMaterialBMayMatchA,
        bool FusionMaterialCAnyDragon,
        string FusionCategory,
        bool IsGaiaCreature,
        string[] CustomSubtypes,
        CardSkillDefinition[] AdditionalSkills);
}
