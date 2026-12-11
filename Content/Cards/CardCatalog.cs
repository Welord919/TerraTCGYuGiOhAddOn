using System;
using System.Linq;

namespace TerraTCGNaturiumAddOn.Content.Cards
{
    internal static class CardCatalog
    {
        public static CardDefinition[] BuildDefinitions()
        {
            var cardClasses = typeof(CardCatalog).Assembly
                .GetTypes()
                .Where(type => !type.IsAbstract && !type.IsInterface &&
                    typeof(CardClass).IsAssignableFrom(type))
                .Select(type => Activator.CreateInstance(type, nonPublic: true) as CardClass)
                .Where(cardClass => cardClass != null)
                .OrderBy(cardClass => cardClass.SaveOrder)
                .ToArray();

            if (cardClasses.Length == 0)
                throw new InvalidOperationException("No card classes were found.");

            var duplicateOrders = cardClasses.GroupBy(cardClass => cardClass.SaveOrder)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();
            if (duplicateOrders.Length > 0)
                throw new InvalidOperationException(
                    $"Duplicate custom card SaveOrder values: {string.Join(", ", duplicateOrders)}.");

            var duplicateNames = cardClasses.GroupBy(cardClass => cardClass.Name, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();
            if (duplicateNames.Length > 0)
                throw new InvalidOperationException(
                    $"Duplicate custom card names: {string.Join(", ", duplicateNames)}.");

            var cardNames = cardClasses.Select(cardClass => cardClass.Name)
                .ToHashSet(StringComparer.Ordinal);

            foreach (CardClass cardClass in cardClasses)
            {
                if (string.IsNullOrWhiteSpace(cardClass.Name) ||
                    string.IsNullOrWhiteSpace(cardClass.DisplayName))
                    throw new InvalidOperationException(
                        $"A custom card at save index {cardClass.SaveOrder} is missing its name.");

                if (cardClass.CardType != "CREATURE" &&
                    cardClass.CardType != "TOWNSFOLK" &&
                    cardClass.CardType != "ITEM")
                    throw new InvalidOperationException(
                        $"Card '{cardClass.Name}' has unsupported CardType '{cardClass.CardType}'.");

                if (cardClass.Subtypes == null || cardClass.Subtypes.Length == 0)
                    throw new InvalidOperationException(
                        $"Card '{cardClass.Name}' needs at least one TerraTCG subtype.");

                if (!string.IsNullOrWhiteSpace(cardClass.SkillName) ||
                    !string.IsNullOrWhiteSpace(cardClass.SkillDescription))
                {
                    if (cardClass.SkillType != "SKILL" && cardClass.SkillType != "TARGET_ALLY")
                        throw new InvalidOperationException(
                            $"Card '{cardClass.Name}' has unsupported SkillType '{cardClass.SkillType}'.");

                    if (cardClass.SkillRole != "OFFENSE" && cardClass.SkillRole != "DEFENSE")
                        throw new InvalidOperationException(
                            $"Card '{cardClass.Name}' has unsupported SkillRole '{cardClass.SkillRole}'.");

                    if (cardClass.SkillCost < 0)
                        throw new InvalidOperationException(
                            $"Card '{cardClass.Name}' has a negative skill cost.");
                }

                foreach (CardSkillDefinition additionalSkill in cardClass.AdditionalSkills ?? Array.Empty<CardSkillDefinition>())
                {
                    if (additionalSkill == null || string.IsNullOrWhiteSpace(additionalSkill.Name) ||
                        string.IsNullOrWhiteSpace(additionalSkill.Handler))
                        throw new InvalidOperationException(
                            $"Card '{cardClass.Name}' has an additional skill without a name or handler.");
                    if (additionalSkill.SkillType != "SKILL" && additionalSkill.SkillType != "TARGET_ALLY")
                        throw new InvalidOperationException(
                            $"Card '{cardClass.Name}' has unsupported additional SkillType '{additionalSkill.SkillType}'.");
                    if (additionalSkill.SkillRole != "OFFENSE" && additionalSkill.SkillRole != "DEFENSE")
                        throw new InvalidOperationException(
                            $"Card '{cardClass.Name}' has unsupported additional SkillRole '{additionalSkill.SkillRole}'.");
                    if (additionalSkill.Cost < 0)
                        throw new InvalidOperationException(
                            $"Card '{cardClass.Name}' has a negative additional skill cost.");
                }

                string[] customSubtypes = cardClass.CustomSubtypes ?? Array.Empty<string>();
                if (customSubtypes.Any(string.IsNullOrWhiteSpace))
                    throw new InvalidOperationException(
                        $"Card '{cardClass.Name}' contains an empty custom subtype.");
                var duplicateCustomSubtypes = customSubtypes
                    .Select(subtype => subtype.Trim())
                    .GroupBy(subtype => subtype, StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Count() > 1)
                    .Select(group => group.Key)
                    .ToArray();
                if (duplicateCustomSubtypes.Length > 0)
                    throw new InvalidOperationException(
                        $"Card '{cardClass.Name}' has duplicate custom subtypes: {string.Join(", ", duplicateCustomSubtypes)}.");

                bool hasFusionA = !string.IsNullOrWhiteSpace(cardClass.FusionMaterialA) ||
                    cardClass.FusionMaterialAAnyGaia;
                string[] materialBOptions = cardClass.FusionMaterialBOptions ?? Array.Empty<string>();
                bool hasFusionB = materialBOptions.Any(name => !string.IsNullOrWhiteSpace(name)) ||
                    cardClass.FusionMaterialBAnyGaia || cardClass.FusionMaterialBAnyDragon ||
                    cardClass.FusionMaterialBAnyExpert || cardClass.FusionMaterialBAnyCreature;
                if (hasFusionA != hasFusionB)
                    throw new InvalidOperationException(
                        $"Fusion card '{cardClass.Name}' must define FusionMaterialA and at least one second material.");
                if (hasFusionA)
                {
                    if (cardClass.CardType != "CREATURE")
                        throw new InvalidOperationException($"Fusion result '{cardClass.Name}' must be a CREATURE.");
                    if (!cardClass.FusionMaterialAAnyGaia && !cardNames.Contains(cardClass.FusionMaterialA))
                        throw new InvalidOperationException(
                            $"Fusion result '{cardClass.Name}' references an unregistered first material.");
                    if (cardClass.FusionMaterialAAnyGaia && !cardClasses.Any(candidate => candidate.IsGaiaCreature &&
                        candidate.Name != cardClass.Name))
                        throw new InvalidOperationException(
                            $"Fusion result '{cardClass.Name}' requires at least one registered Gaia material.");
                    foreach (string materialB in materialBOptions.Where(name => !string.IsNullOrWhiteSpace(name)))
                    {
                        if (!cardNames.Contains(materialB))
                            throw new InvalidOperationException(
                                $"Fusion result '{cardClass.Name}' references unregistered material '{materialB}'.");
                        if (string.Equals(cardClass.FusionMaterialA, materialB, StringComparison.Ordinal) &&
                            !cardClass.FusionMaterialBMayMatchA)
                            throw new InvalidOperationException(
                                $"Fusion result '{cardClass.Name}' cannot use the same material twice unless FusionMaterialBMayMatchA is enabled.");
                    }
                    if (cardClass.FusionMaterialBAnyGaia &&
                        !cardClasses.Any(candidate => candidate.IsGaiaCreature &&
                            candidate.Name != cardClass.FusionMaterialA && candidate.Name != cardClass.Name))
                        throw new InvalidOperationException(
                            $"Fusion result '{cardClass.Name}' requires at least one registered Gaia creature for its flexible material.");
                    if (cardClass.FusionMaterialBAnyDragon &&
                        !cardClasses.Any(candidate => candidate.CustomSubtypes.Contains("Dragon", StringComparer.OrdinalIgnoreCase) && candidate.Name != cardClass.Name))
                        throw new InvalidOperationException($"Fusion result '{cardClass.Name}' requires a registered Dragon material.");
                    if (cardClass.FusionMaterialBAnyExpert &&
                        !cardClasses.Any(candidate => candidate.Subtypes.Contains("EXPERT", StringComparer.OrdinalIgnoreCase) && candidate.Name != cardClass.Name))
                        throw new InvalidOperationException($"Fusion result '{cardClass.Name}' requires a registered Expert material.");
                    if (cardClass.FusionMaterialBAnyCreature &&
                        !cardClasses.Any(candidate => candidate.CardType == "CREATURE" && candidate.Name != cardClass.Name))
                        throw new InvalidOperationException($"Fusion result '{cardClass.Name}' requires at least one other registered creature material.");
                    if (cardClass.FusionMaterialCAnyDragon &&
                        !cardClasses.Any(candidate => candidate.CardType == "CREATURE" &&
                            candidate.CustomSubtypes.Contains("Dragon", StringComparer.OrdinalIgnoreCase) &&
                            candidate.Name != cardClass.Name))
                        throw new InvalidOperationException($"Fusion result '{cardClass.Name}' requires a registered third Dragon material.");
                }
                else if (!string.IsNullOrWhiteSpace(cardClass.FusionCategory))
                {
                    throw new InvalidOperationException(
                        $"Non-Fusion card '{cardClass.Name}' cannot define a FusionCategory.");
                }

                if (cardClass.IsGaiaCreature && cardClass.CardType != "CREATURE")
                    throw new InvalidOperationException(
                        $"Only CREATURE cards can be marked as Gaia creatures ('{cardClass.Name}').");

                if (cardClass.CardType == "CREATURE")
                {
                    if (cardClass.MaxHealth <= 0)
                        throw new InvalidOperationException(
                            $"Creature '{cardClass.Name}' must have MaxHealth greater than zero.");
                    if (string.IsNullOrWhiteSpace(cardClass.AttackName))
                        throw new InvalidOperationException(
                            $"Creature '{cardClass.Name}' needs an AttackName.");
                    if (cardClass.AttackDamage < 0 || cardClass.AttackCost < 0 || cardClass.MoveCost < 0)
                        throw new InvalidOperationException(
                            $"Creature '{cardClass.Name}' has a negative cost or stat.");
                }
            }

            return cardClasses.Select(cardClass => cardClass.ToDefinition()).ToArray();
        }
    }
}
