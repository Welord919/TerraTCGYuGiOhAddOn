using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using ReLogic.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using CecilOpCodes = Mono.Cecil.Cil.OpCodes;
using TerraTCGNaturiumAddOn.Content.Gores;
using TerraTCGNaturiumAddOn.Content.Cards;

namespace TerraTCGNaturiumAddOn.Common
{
    /// <summary>
    /// TerraTCG currently keeps its card model and BaseCardTemplate internal and
    /// does not expose a Mod.Call API. This bridge therefore uses reflection to
    /// register Card instances in TerraTCG's own network registry without a
    /// source edit or a compile-time reference to TerraTCG's internal classes.
    /// </summary>
    internal static class TerraTCGBridge
    {
        private const string TerraTCGName = "TerraTCG";
        private const string NetworkRegistryTypeName = "TerraTCG.Common.Netcode.Packets.CardNetworkSync";
        private const string CardTypeName = "TerraTCG.Common.GameSystem.GameState.Card";
        private const string TCGPlayerTypeName = "TerraTCG.Common.GameSystem.TCGPlayer";
        private const string GamePlayerTypeName = "TerraTCG.Common.GameSystem.GameState.GamePlayer";
        private const string ActionNamespace = "TerraTCG.Common.GameSystem.GameState.GameActions.";
        private const string DamageAnimationTypeName = "TerraTCG.Common.GameSystem.Drawing.Animations.TakeDamageAnimation";

        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // Existing SaveOrder values are stable; later content is appended after index 56.
        // Every card is defined in its own Content/Cards/*Class.cs file.
        private static readonly CardDefinition[] Definitions = CardCatalog.BuildDefinitions();

        private static readonly Dictionary<string, object> RegisteredCards = new(StringComparer.Ordinal);
        private static Mod _addon;
        private static Mod _terraTCG;
        private static Type _cardType;
        private static Type _tcgPlayerType;
        private static Type _gamePlayerType;
        // Keep TerraTCG's own card registry so custom skills can reuse the exact
        // native DoSkill delegate from Dolphin's Ocean Wish instead of recreating
        // its attack-cost modifier behavior.
        private static IList _terraAllCards;
        private static Delegate _oceanWishSkillHandler;
        private static bool _initialized;
        private static bool _deckbuilderInjected;
        private static bool _deckbuilderWarningLogged;
        private static Type _oneDamageImmunityModifierType;
        private static Type _triHornedDragonModifierType;
        private static bool _hasShownMaxPackWarning;
        private const int UnavailableFusionSkillCost = 99; // TerraTCG's max mana is 8.
        private static Type _fusionDeathTrackerModifierType;
        private static Type _fusionPassiveModifierType;
        private static Type _spiralSpearEquipmentModifierType;
        private static Type _attributeSupportModifierType;
        private static readonly Dictionary<object, (object SourceZone, object TargetZone)> PendingSpearAttacksByModifier = new();
        private static readonly object PendingSpearAttacksLock = new();
        // The D.M. Knight's attack-kill effect stores only the current attack target.
        // AFTER_ATTACK consumes this entry immediately; END_TURN clears any stale preview entry.
        private static readonly Dictionary<object, object> PendingKnightDragonMagicTargetsByZone = new();
        private static readonly object PendingKnightDragonMagicTargetsLock = new();
        private static ILHook _flameGhostCanAcceptZoneHook;
        private static ILHook _flameGhostAcceptZoneHook;
        private static bool _flameGhostTargetHookErrorLogged;
        private static ILHook _koumoriDragonCanAcceptZoneHook;
        private static bool _koumoriDragonTargetHookErrorLogged;
        private static ILHook _gaiaReadyDragonDeployCompleteHook;
        private static ILHook _fieldClearModifiersHook;
        private static ILHook _zonePlaceCardExitHook;
        private static ILHook _drawCardActionCompleteHook;
        private static ILHook _townsfolkActionCompleteHook;
        private static ILHook _drawCardActionCanAcceptButtonHook;
        private static ILHook _spellbookKnowledgeCanAcceptZoneHook;
        private static ILHook _applyModifierCanAcceptZoneHook;
        private static ILHook _nullSafeZoneColorHook;
        private static Hook _deckbuilderPackSourceHook;
        private static readonly Dictionary<object, int> BlueEyesUltimateDragonAttackCountsByZone = new();
        private static readonly List<ILHook> CustomKeywordDrawHooks = new();
        private static MethodInfo _dynamicFontSimpleDrawString;
        private static MethodInfo _dynamicFontFullDrawString;
        private static MethodInfo _dynamicFontMeasureString;
        [ThreadStatic]
        private static bool _drawingCustomKeywordBlock;
        [ThreadStatic]
        private static string _activeCardEffectSourceName;
        private static readonly HashSet<string> CustomBlueKeywords = new(StringComparer.Ordinal)
        {
            // Custom card keywords.
            "Hexproof",
            "Elusive",
            "Dragon Buster",
            "Gaia's Authority",

            // Preserve the same styling for native keywords when a card's whole
            // modifier description is split into individual lines for coloring.
            "Evasive",
            "Lifesteal",
            "Relentless",
            "Sturdy",
            "Zealous"
        };
        private static readonly string[] CustomBlueKeywordPrefixes = CustomBlueKeywords
            .OrderByDescending(keyword => keyword.Length)
            .ToArray();
        private static object PendingCardTraderSelectionPlayer;
        private static List<object> PendingCardTraderSelectionCards;
        private static readonly HashSet<object> PendingSilverFangBuffZones = new();
        // CardcarD's Zealous must be applied after Zone.PlaceCard and the enclosing
        // summon action finish updating its exerted state.
        private static readonly HashSet<object> PendingCardcarDZealousZones = new();
        private static readonly HashSet<object> PendingGaiaProminenceSummonZones = new();
        private static readonly HashSet<object> PlayersWithReadyDragonPending = new();
        private static readonly HashSet<object> PlayersWithRaigekiThisTurn = new();
        private static readonly Dictionary<object, List<object>> SilverFangTurnKeywordModifiersByZone = new();
        private sealed record DestroyedMonsterRecord(object Template, string Name);
        private static readonly Dictionary<object, DestroyedMonsterRecord> LastDestroyedMonsterByPlayer = new();
        private static readonly Dictionary<object, DestroyedMonsterRecord> LastDestroyedAllyFireByPlayer = new();
        private static readonly Dictionary<object, DestroyedMonsterRecord> GaiaBlazeUsedFireRecordByPlayer = new();
        private static readonly HashSet<object> PendingGaiaProminenceZones = new();
        private static readonly HashSet<object> PendingGaiaOriginEntryZones = new();
        private static readonly Dictionary<object, object> GaiaOriginAuraModifiersByZone = new();
        private static bool _gaiaOriginAuraRefreshPending;
        private static readonly Dictionary<object, string> LastDefeatedFusionByPlayer = new();
        private static readonly Dictionary<object, (string MaterialA, string MaterialB, string MaterialC)> LastDefeatedFusionMaterialsByPlayer = new();
        private static readonly Dictionary<object, (string MaterialA, string MaterialB, string MaterialC)> FusionMaterialsByPlacedCard = new();
        private static readonly Dictionary<object, (string MaterialA, string MaterialB, string MaterialC)> FusionMaterialsByZone = new();
        // Xyz monsters retain a live count of all cards underneath their stack.
        // This is intentionally per placed copy, not per shared Card template.
        private static readonly Dictionary<object, int> XyzMaterialsByPlacedCard = new();
        private static readonly Dictionary<object, int> XyzMaterialsByZone = new();
        private static readonly Dictionary<object, int> PendingSuperQuantWLayerBuffs = new();
        // Aeroboros can grant another creature temporary Evasive plus poison-on-battle.
        private static readonly Dictionary<object, int> AeroborosBattlePoisonTurnsByZone = new();
        private static readonly HashSet<object> AeroborosBattleTrackerZones = new();
        private static readonly HashSet<object> AeroborosGrantedEvasiveZones = new();
        private static readonly HashSet<object> PendingAeroborosEvasiveRemovals = new();
        // Lusterrex silences one placed copy by swapping only that copy to a cloned
        // template with an empty Skills list. The original template is restored later.
        private static readonly Dictionary<object, int> LusterrexSilenceTurnsByZone = new();
        private static readonly Dictionary<object, object> LusterrexOriginalTemplatesByZone = new();
        private static readonly HashSet<object> PendingLusterrexSkillRestores = new();
        // ApplySkillAction recalculates its cost after DoSkill returns. Fusion changes
        // the selected target into a Fusion creature, so preserve the original spell
        // cost for that one post-effect recalculation.
        private static readonly Dictionary<object, int> PostResolutionSkillCostsByCard = new();
        // Cached ApplyModifiers delegates used to apply native Poison/Bleed status
        // effects after an attack. Build each delegate once, not during every preview.
        private static readonly Dictionary<string, Delegate> NativeStatusModifierDelegates = new(StringComparer.Ordinal);
        private sealed record PackRevealBatch(List<object> Cards, HashSet<string> FoilCardNames);
        private static readonly Queue<PackRevealBatch> PendingPackAnimationBatches = new();
        private static readonly Dictionary<object, object> TrackedGreatKingMagnusZones = new();

        public static IReadOnlyList<string> CardNames => Definitions.Select(d => d.Name).ToArray();
        public static int CardCount => Definitions.Length;

        public static string[] GetCustomSubtypes(string cardName) =>
            CustomSubtypeRegistry.GetSubtypes(cardName);

        public static bool HasCustomSubtype(string cardName, string subtype) =>
            CustomSubtypeRegistry.HasSubtype(cardName, subtype);

        public static string[] GetCardsWithCustomSubtype(string subtype) =>
            CustomSubtypeRegistry.GetCardsWithSubtype(subtype);

        public static void RegisterCards(Mod addon)
        {
            _addon = addon;
            _initialized = false;
            _deckbuilderInjected = false;
            _deckbuilderWarningLogged = false;
            _oneDamageImmunityModifierType = null;
            _triHornedDragonModifierType = null;
            _fusionDeathTrackerModifierType = null;
            _fusionPassiveModifierType = null;
            _spiralSpearEquipmentModifierType = null;
            _attributeSupportModifierType = null;
            LastDefeatedFusionByPlayer.Clear();
            LastDefeatedFusionMaterialsByPlayer.Clear();
            FusionMaterialsByPlacedCard.Clear();
            FusionMaterialsByZone.Clear();
            XyzMaterialsByPlacedCard.Clear();
            XyzMaterialsByZone.Clear();
            BlueEyesUltimateDragonAttackCountsByZone.Clear();
            PendingSuperQuantWLayerBuffs.Clear();
            AeroborosBattlePoisonTurnsByZone.Clear();
            AeroborosBattleTrackerZones.Clear();
            AeroborosGrantedEvasiveZones.Clear();
            PendingAeroborosEvasiveRemovals.Clear();
            LusterrexSilenceTurnsByZone.Clear();
            LusterrexOriginalTemplatesByZone.Clear();
            PendingLusterrexSkillRestores.Clear();
            lock (PendingSpearAttacksLock)
                PendingSpearAttacksByModifier.Clear();
            lock (PendingKnightDragonMagicTargetsLock)
                PendingKnightDragonMagicTargetsByZone.Clear();
            PostResolutionSkillCostsByCard.Clear();
            NativeStatusModifierDelegates.Clear();
            PendingPackAnimationBatches.Clear();
            TrackedGreatKingMagnusZones.Clear();
            ClearPendingCardTraderSelection();
            PlayersWithReadyDragonPending.Clear();
            PlayersWithRaigekiThisTurn.Clear();
            PendingSilverFangBuffZones.Clear();
            PendingGaiaProminenceSummonZones.Clear();
            SilverFangTurnKeywordModifiersByZone.Clear();
            LastDestroyedMonsterByPlayer.Clear();
            LastDestroyedAllyFireByPlayer.Clear();
            GaiaBlazeUsedFireRecordByPlayer.Clear();
            PendingGaiaProminenceZones.Clear();
            PendingGaiaOriginEntryZones.Clear();
            GaiaOriginAuraModifiersByZone.Clear();
            _gaiaOriginAuraRefreshPending = false;
            RegisteredCards.Clear();
            CustomSubtypeRegistry.Register(Definitions);

            if (!ModLoader.TryGetMod(TerraTCGName, out _terraTCG))
                throw new InvalidOperationException("TerraTCG is required but was not found.");

            Assembly terraAssembly = _terraTCG.Code;
            _cardType = terraAssembly.GetType(CardTypeName, throwOnError: true);
            _tcgPlayerType = terraAssembly.GetType(TCGPlayerTypeName, throwOnError: true);
            _gamePlayerType = terraAssembly.GetType(GamePlayerTypeName, throwOnError: true);

            ModSystem registrySystem = _terraTCG.GetContent<ModSystem>()
                .FirstOrDefault(system => system.GetType().FullName == NetworkRegistryTypeName);

            if (registrySystem == null)
                throw new InvalidOperationException("TerraTCG's CardNetworkSync system could not be found.");

            PropertyInfo allCardsProperty = GetProperty(registrySystem.GetType(), "AllCards");
            if (allCardsProperty.GetValue(registrySystem) is not IList allCards)
                throw new InvalidOperationException("TerraTCG's AllCards registry was not a mutable list.");

            _terraAllCards = allCards;
            _oceanWishSkillHandler = null;

            object sampleCard = allCards.Cast<object>()
                .FirstOrDefault(card => string.Equals(GetValue(card, "Name") as string, "BlueSlime", StringComparison.Ordinal));

            foreach (CardDefinition definition in Definitions)
            {
                RegisterLocalization(definition);

                object existing = allCards.Cast<object>().FirstOrDefault(card =>
                    string.Equals(GetValue(card, "Name") as string, definition.Name, StringComparison.Ordinal) &&
                    string.Equals(GetValue(card, "Mod") as string, addon.Name, StringComparison.Ordinal));

                object card = existing ?? Activator.CreateInstance(_cardType, nonPublic: true);
                ConfigureCard(card, definition, sampleCard);
                if (existing == null)
                    allCards.Add(card);

                RegisteredCards[definition.Name] = card;
            }

            // Lord Gaia is supplied by TerraTCG rather than this add-on's CardClass
            // catalog. Attach the same shared attack tracker and a localized summary
            // to the existing native template so it receives Gaia's Authority too.
            PatchExistingLordGaiaCard(allCards);

            _initialized = true;
            InstallFlameGhostAnyTargetHooks();
            InstallKoumoriDragonTargetFilterHook();
            InstallGaiaReadyDragonDeployCompleteHook();
            InstallFieldClearModifiersHook();
            InstallZonePlaceCardPostHook();
            InstallDrawCardActionSpecialEffectsHook();
            InstallFreeSpellTownsfolkHooks();
            InstallSpellbookKnowledgeTargetHook();
            InstallCardTraderApplyModifierTargetHook();
            InstallCustomKeywordDrawHooks();
            InstallNullSafeZoneColorHook();
            InstallDeckbuilderPackSourceHook();
            // Retain the compatibility hook used by the add-on system. Custom
            // Townsfolk cards use TerraTCG's built-in draw or skill actions.
            EnsureFusionActionRegistered();
            addon.Logger.Info($"Registered {Definitions.Length} custom cards with TerraTCG.");
            EnsureDeckbuilderCardsVisible();
        }

        public static void Clear()
        {
            // TerraTCG's pack renderer draws its ToRender list from OnPreDraw.
            // If the add-on is reloaded while a reveal is active, that list can
            // otherwise survive until after TerraTCG disposes its asset repository.
            // Empty the active render queue before releasing our TerraTCG reference.
            ClearActiveCardRenderQueue();
            PendingPackAnimationBatches.Clear();
            TrackedGreatKingMagnusZones.Clear();

            _zonePlaceCardExitHook?.Dispose();
            _zonePlaceCardExitHook = null;
            _drawCardActionCompleteHook?.Dispose();
            _drawCardActionCompleteHook = null;
            _townsfolkActionCompleteHook?.Dispose();
            _townsfolkActionCompleteHook = null;
            _drawCardActionCanAcceptButtonHook?.Dispose();
            _drawCardActionCanAcceptButtonHook = null;
            _spellbookKnowledgeCanAcceptZoneHook?.Dispose();
            _spellbookKnowledgeCanAcceptZoneHook = null;
            _applyModifierCanAcceptZoneHook?.Dispose();
            _applyModifierCanAcceptZoneHook = null;
            foreach (ILHook hook in CustomKeywordDrawHooks)
                hook?.Dispose();
            CustomKeywordDrawHooks.Clear();
            _dynamicFontSimpleDrawString = null;
            _dynamicFontFullDrawString = null;
            _dynamicFontMeasureString = null;
            _nullSafeZoneColorHook?.Dispose();
            _nullSafeZoneColorHook = null;
            _deckbuilderPackSourceHook?.Dispose();
            _deckbuilderPackSourceHook = null;
            BlueEyesUltimateDragonAttackCountsByZone.Clear();
            ClearPendingCardTraderSelection();
            PendingSilverFangBuffZones.Clear();
            PendingCardcarDZealousZones.Clear();
            _fieldClearModifiersHook?.Dispose();
            _fieldClearModifiersHook = null;
            _flameGhostCanAcceptZoneHook?.Dispose();
            _flameGhostCanAcceptZoneHook = null;
            _flameGhostAcceptZoneHook?.Dispose();
            _flameGhostAcceptZoneHook = null;
            _flameGhostTargetHookErrorLogged = false;
            _koumoriDragonCanAcceptZoneHook?.Dispose();
            _koumoriDragonCanAcceptZoneHook = null;
            _koumoriDragonTargetHookErrorLogged = false;
            _oceanWishSkillHandler = null;
            _terraAllCards = null;
            _gaiaReadyDragonDeployCompleteHook?.Dispose();
            _gaiaReadyDragonDeployCompleteHook = null;
            PendingGaiaProminenceSummonZones.Clear();
            PlayersWithReadyDragonPending.Clear();
            PlayersWithRaigekiThisTurn.Clear();
            SilverFangTurnKeywordModifiersByZone.Clear();
            LastDestroyedMonsterByPlayer.Clear();
            LastDestroyedAllyFireByPlayer.Clear();
            GaiaBlazeUsedFireRecordByPlayer.Clear();
            PendingGaiaProminenceZones.Clear();
            PendingGaiaOriginEntryZones.Clear();
            GaiaOriginAuraModifiersByZone.Clear();
            _gaiaOriginAuraRefreshPending = false;
            RegisteredCards.Clear();
            _addon = null;
            _terraTCG = null;
            _cardType = null;
            _tcgPlayerType = null;
            _gamePlayerType = null;
            _terraAllCards = null;
            _oceanWishSkillHandler = null;
            _initialized = false;
            _deckbuilderInjected = false;
            _deckbuilderWarningLogged = false;
            _oneDamageImmunityModifierType = null;
            _triHornedDragonModifierType = null;
            _hasShownMaxPackWarning = false;
            _fusionDeathTrackerModifierType = null;
            _fusionPassiveModifierType = null;
            _spiralSpearEquipmentModifierType = null;
            _attributeSupportModifierType = null;
            CustomSubtypeRegistry.Clear();
            LastDefeatedFusionByPlayer.Clear();
            LastDefeatedFusionMaterialsByPlayer.Clear();
            FusionMaterialsByPlacedCard.Clear();
            FusionMaterialsByZone.Clear();
            XyzMaterialsByPlacedCard.Clear();
            XyzMaterialsByZone.Clear();
            PendingSuperQuantWLayerBuffs.Clear();
            AeroborosBattlePoisonTurnsByZone.Clear();
            AeroborosBattleTrackerZones.Clear();
            AeroborosGrantedEvasiveZones.Clear();
            PendingAeroborosEvasiveRemovals.Clear();
            LusterrexSilenceTurnsByZone.Clear();
            LusterrexOriginalTemplatesByZone.Clear();
            PendingLusterrexSkillRestores.Clear();
            lock (PendingSpearAttacksLock)
                PendingSpearAttacksByModifier.Clear();
            lock (PendingKnightDragonMagicTargetsLock)
                PendingKnightDragonMagicTargetsByZone.Clear();
            PostResolutionSkillCostsByCard.Clear();
            NativeStatusModifierDelegates.Clear();
            PendingPackAnimationBatches.Clear();
        }




        private static void ClearActiveCardRenderQueue()
        {
            if (Main.dedServ || _terraTCG == null)
                return;

            try
            {
                const string rendererTypeName =
                    "TerraTCG.Common.GameSystem.Drawing.CardWithTextRenderer";

                ModSystem renderer = _terraTCG.GetContent<ModSystem>()
                    .FirstOrDefault(system =>
                        system.GetType().FullName == rendererTypeName);

                if (renderer == null)
                    return;

                // ToRender is the list consumed by CardWithTextRenderer.OnPreDraw.
                if (GetProperty(renderer.GetType(), "ToRender").GetValue(renderer)
                    is IList renderList)
                {
                    renderList.Clear();
                }

                // Keep the parallel foil flags in sync with the now-empty card list.
                FieldInfo foilField = renderer.GetType().GetField(
                    "AllowRenderFoil",
                    InstanceFlags);

                if (foilField?.GetValue(renderer) is IList foilFlags)
                    foilFlags.Clear();
            }
            catch (Exception exception)
            {
                // Unload must remain safe even if TerraTCG has already begun unloading.
                _addon?.Logger.Warn(
                    "Could not clear TerraTCG's active card render queue during add-on unload: " +
                    exception.GetBaseException().Message);
            }
        }

        private static void InstallDeckbuilderPackSourceHook()
        {
            if (_deckbuilderPackSourceHook != null || _terraTCG == null)
                return;

            try
            {
                Type elementType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.UI.DeckbuildUI.DeckbuildCardElement", throwOnError: true);
                MethodInfo method = elementType.GetMethod(
                    "GetContainingPackName", InstanceFlags, binder: null, types: Type.EmptyTypes, modifiers: null)
                    ?? throw new MissingMethodException(elementType.FullName, "GetContainingPackName()");

                Type originalDelegateType = Expression.GetDelegateType(elementType, typeof(string));
                Type detourDelegateType = Expression.GetDelegateType(
                    originalDelegateType, elementType, typeof(string));
                ParameterExpression original = Expression.Parameter(originalDelegateType, "original");
                ParameterExpression self = Expression.Parameter(elementType, "self");
                MethodInfo handler = typeof(TerraTCGBridge).GetMethod(
                    nameof(GetDeckbuilderPackSource), StaticFlags)
                    ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(GetDeckbuilderPackSource));
                Expression body = Expression.Call(
                    handler,
                    Expression.Convert(original, typeof(Delegate)),
                    Expression.Convert(self, typeof(object)));
                Delegate detour = Expression.Lambda(detourDelegateType, body, original, self).Compile();
                _deckbuilderPackSourceHook = new Hook(method, detour);
                _addon?.Logger.Info("Installed custom card-pack source labels in TerraTCG's Deck Builder.");
            }
            catch (Exception exception)
            {
                _deckbuilderPackSourceHook = null;
                _addon?.Logger.Warn(
                    "Could not hook TerraTCG's Deck Builder pack-source label: " +
                    exception.GetBaseException().Message);
            }
        }

        private static string GetDeckbuilderPackSource(Delegate original, object element)
        {
            try
            {
                object card = GetValue(element, "Card");
                string cardMod = GetValue(card, "Mod") as string;
                string cardName = GetValue(card, "Name") as string;
                if (string.Equals(cardMod, _addon?.Name, StringComparison.Ordinal) &&
                    !string.IsNullOrWhiteSpace(cardName))
                {
                    if (LegendOfBlueEyesCardNames.Contains(cardName))
                        return "Legend of Blue Eyes White Dragon Pack";
                    if (GetThemedPackPool("GAIA").Any(definition => definition.Name == cardName))
                        return "Rise of Gaia Pack";
                    return "Naturium Card Pack";
                }

                return original?.DynamicInvoke(element) as string;
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    "Could not determine a card's pack source: " + exception.GetBaseException().Message);
                try { return original?.DynamicInvoke(element) as string; }
                catch { return ""; }
            }
        }

        /// <summary>
        /// TerraTCG builds its deck-builder list from BaseCardTemplate instances,
        /// so adding cards to CardNetworkSync alone is not enough. Insert matching
        /// DeckbuildCardElement objects into its already-created UI lists.
        /// This is retried by TerraTCGAddOnSystem until the UI fields are ready.
        /// </summary>
        public static void EnsureDeckbuilderCardsVisible()
        {
            if (!_initialized || _deckbuilderInjected || Main.dedServ || _terraTCG == null)
                return;

            try
            {
                ModSystem userInterfaces = _terraTCG.GetContent<ModSystem>()
                    .FirstOrDefault(system => system.GetType().FullName == "TerraTCG.Common.UI.UserInterfaces");
                if (userInterfaces == null)
                    return;

                object deckbuildState = GetValue(userInterfaces, "DeckbuildState");
                if (deckbuildState == null)
                    return;

                object deckbuildCardList = GetFieldValue(deckbuildState, "deckbuildCardList");
                object cardListFilter = GetFieldValue(deckbuildState, "cardListFilter");
                if (deckbuildCardList == null || cardListFilter == null)
                    return;

                IList deckElements = GetFieldValue(deckbuildCardList, "cards") as IList;
                IList filterCards = GetFieldValue(cardListFilter, "allCards") as IList;
                if (deckElements == null || filterCards == null)
                    return;

                Type deckElementType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.UI.DeckbuildUI.DeckbuildCardElement",
                    throwOnError: true);

                MethodInfo appendMethod = typeof(UIElement).GetMethod(
                    "Append",
                    InstanceFlags,
                    binder: null,
                    types: [typeof(UIElement)],
                    modifiers: null);
                if (appendMethod == null)
                    throw new MissingMethodException(typeof(UIElement).FullName, "Append(UIElement)");

                foreach (CardDefinition definition in Definitions.Where(definition => definition.IsCollectable))
                {
                    object card = RegisteredCards[definition.Name];

                    if (!filterCards.Contains(card))
                        filterCards.Add(card);

                    bool alreadyListed = deckElements.Cast<object>().Any(element =>
                        ReferenceEquals(GetValue(element, "Card"), card));
                    if (alreadyListed)
                        continue;

                    object element = Activator.CreateInstance(
                        deckElementType,
                        InstanceFlags,
                        binder: null,
                        args: [card],
                        culture: null);

                    appendMethod.Invoke(deckbuildCardList, [element]);
                    deckElements.Add(element);

                    // Append attaches the element; Activate ensures its click handler
                    // is initialized even when the UIState was activated earlier.
                    MethodInfo activateMethod = element.GetType().GetMethod("Activate", InstanceFlags);
                    activateMethod?.Invoke(element, null);
                }

                _deckbuilderInjected = true;
                _addon?.Logger.Info("Added custom cards to TerraTCG's deck-builder UI.");
            }
            catch (Exception exception)
            {
                if (!_deckbuilderWarningLogged)
                {
                    _addon?.Logger.Warn($"Could not add custom cards to TerraTCG's deck-builder UI: {exception.GetBaseException().Message}");
                    _deckbuilderWarningLogged = true;
                }
            }
        }

        // Raigeki and Polymerization now use TerraTCG's built-in ApplySkillAction.
        // No custom runtime IGameAction registration is required.
        public static void EnsureFusionActionRegistered()
        {
            // Kept as a compatibility no-op because older TerraTCGAddOnSystem
            // versions call this method during PostUpdateEverything.
        }

        public static bool CanUseCardPack(Player player)
        {
            return player != null &&
                player.whoAmI == Main.myPlayer &&
                PendingPackAnimationBatches.Count == 0 &&
                !IsTerraTCGPackOpening();
        }

        private static bool IsTerraTCGPackOpening()
        {
            if (_terraTCG == null || Main.dedServ)
                return false;

            try
            {
                ModSystem userInterfaces = _terraTCG.GetContent<ModSystem>()
                    .FirstOrDefault(system => system.GetType().FullName == "TerraTCG.Common.UI.UserInterfaces");
                if (userInterfaces == null)
                    return false;

                MethodInfo isOpeningMethod = userInterfaces.GetType().GetMethod("IsPackOpening", InstanceFlags);
                return isOpeningMethod?.Invoke(userInterfaces, null) is bool isOpening && isOpening;
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Could not check TerraTCG's pack-opening state: {exception.GetBaseException().Message}");
                return false;
            }
        }

        public static bool TryOpenCardPack(Player player)
        {
            if (!CanUseCardPack(player) || !_initialized)
            {
                if (!_initialized && player != null && player.whoAmI == Main.myPlayer)
                    Main.NewText("TerraTCG is not ready yet. Make sure TerraTCG and this add-on are enabled.", Color.OrangeRed);
                return false;
            }

            if (!TryGetTCGPlayer(player, out object tcgPlayer))
            {
                Main.NewText("Could not access your TerraTCG player data.", Color.OrangeRed);
                return false;
            }

            object collection = GetValue(tcgPlayer, "Collection");
            IList ownedCards = GetValue(collection, "Cards") as IList;
            if (ownedCards == null)
            {
                Main.NewText("Could not access your TerraTCG collection.", Color.OrangeRed);
                return false;
            }

            object seenCollection = GetValue(tcgPlayer, "SeenCollection");
            IList seenCards = GetValue(seenCollection, "Cards") as IList;
            var openedCards = new List<object>();
            var foilNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (CardDefinition definition in Definitions.Where(definition =>
                definition.IsCollectable &&
                definition.Name is not ("FusionTestSummon" or "XyzTestSummon")))
            {
                int ownedCount = CountCard(ownedCards, definition.Name);
                object card = RegisteredCards[definition.Name];

                if (ownedCount >= 2)
                {
                    // Match TerraTCG's standard pack rule: a maxed-out card has a
                    // 1-in-15 chance to be added to the Foil Collection and revealed glossy.
                    if (Main.rand.NextBool(15))
                    {
                        AddCardToFoilCollection(tcgPlayer, card, definition.Name);
                        openedCards.Add(card);
                        foilNames.Add(definition.Name);
                    }
                    continue;
                }

                ownedCards.Add(card);
                openedCards.Add(card);
                if (seenCards != null && CountCard(seenCards, definition.Name) == 0)
                    seenCards.Add(card);
            }

            if (openedCards.Count == 0)
            {
                ShowMaxPackWarning(player, Definitions.Count(definition =>
                    definition.IsCollectable &&
                    definition.Name is not ("FusionTestSummon" or "XyzTestSummon")));
                return false;
            }

            _hasShownMaxPackWarning = false;
            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();
            StartPackOpeningAnimation(openedCards, foilNames);
            return true;
        }

        private static void AddCardToFoilCollection(object tcgPlayer, object card, string cardName)
        {
            if (tcgPlayer == null || card == null)
                return;

            object foilCollection = GetValue(tcgPlayer, "FoilCollection");
            if (GetValue(foilCollection, "Cards") is not IList foilCards ||
                CountCard(foilCards, cardName) > 0)
                return;

            // TerraTCG stores foil state separately from the immutable card template.
            foilCards.Add(card);
        }

        private static readonly HashSet<string> LegendOfBlueEyesCardNames = new(StringComparer.Ordinal)
        {
            "BlueEyesWhiteDragon", "DarkMagician", "RedEyesBlackDragon", "PotOfGreed", "Raigeki",
            "TriHornedDragon", "GaiaTheFierceKnight", "CurseOfDragon", "CelticGuardian",
            "MysticalElf", "Polymerization", "BeaverWarrior", "HarpieLady", "SkullServant",
            "FlameSwordsman", "Aquamadoor", "GiantSoldierOfStone", "SpiritOfTheHarp",
            "FlameManipulator", "MasakiTheLegendarySwordsman", "Firegrass", "PetitDragon", "Dissolverock",
            "MonsterReborn", "SilverFang"
        };

        private static readonly HashSet<string> RiseOfGaiaAdditionalCardNames = new(StringComparer.Ordinal)
        {
            "DarkMagician", "SpiralFusion", "SpiralSpearStrike", "GaiaTheMagicalK",
            "GaiaDrake", "KoumoriDragon", "LordGaia", "MagicalKOFDragons",
            "SkyGallopingGaia", "SwiftGaia", "GaiaKnightOfEarth", "GaiaOrigin",
            "GaiaBlaze", "GaiaProminence", "TheCursedDragon", "FlashFusion",
            "SuperQuantBLayer", "SuperQuantRLayer", "SuperQuantGLayer",
            "SuperQuantWLayer", "SuperQuantAlphan", "SuperQuantMagnacarrier", "AlphancallAppeal"
        };

        private static CardDefinition[] GetThemedPackPool(string packId)
        {
            if (string.Equals(packId, "LOB", StringComparison.OrdinalIgnoreCase))
            {
                return Definitions.Where(definition => definition.IsCollectable && definition.IncludeInPack &&
                    LegendOfBlueEyesCardNames.Contains(definition.Name)).ToArray();
            }

            if (string.Equals(packId, "GAIA", StringComparison.OrdinalIgnoreCase))
            {
                return Definitions.Where(definition => definition.IsCollectable && definition.IncludeInPack &&
                    ((string.Equals(definition.CardType, "CREATURE", StringComparison.Ordinal) &&
                      (definition.CustomSubtypes ?? Array.Empty<string>()).Any(subtype =>
                          string.Equals(subtype, "Dragon", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(subtype, "Warrior", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(subtype, "Beast-Warrior", StringComparison.OrdinalIgnoreCase))) ||
                     RiseOfGaiaAdditionalCardNames.Contains(definition.Name))).ToArray();
            }

            _addon?.Logger.Warn($"Unknown themed booster pack id '{packId}'.");
            return Array.Empty<CardDefinition>();
        }

        public static bool TryOpenBoosterPack(Player player, string packId)
        {
            if (!CanUseCardPack(player) || !_initialized)
            {
                if (!_initialized && player != null && player.whoAmI == Main.myPlayer)
                    Main.NewText("TerraTCG is not ready yet. Make sure TerraTCG and this add-on are enabled.", Color.OrangeRed);
                return false;
            }

            if (!TryGetTCGPlayer(player, out object tcgPlayer))
            {
                Main.NewText("Could not access your TerraTCG player data.", Color.OrangeRed);
                return false;
            }

            object collection = GetValue(tcgPlayer, "Collection");
            IList ownedCards = GetValue(collection, "Cards") as IList;
            if (ownedCards == null)
            {
                Main.NewText("Could not access your TerraTCG collection.", Color.OrangeRed);
                return false;
            }

            object seenCollection = GetValue(tcgPlayer, "SeenCollection");
            IList seenCards = GetValue(seenCollection, "Cards") as IList;
            CardDefinition[] pool = GetThemedPackPool(packId);
            if (pool.Length < 3)
            {
                Main.NewText($"The {packId} pack needs at least 3 eligible cards.", Color.Orange);
                return false;
            }

            var openedCards = new List<object>();
            var openedNames = new HashSet<string>(StringComparer.Ordinal);
            var foilNames = new HashSet<string>(StringComparer.Ordinal);

            // The themed packs reveal three distinct cards. Cards already owned
            // twice remain eligible so they can receive TerraTCG's 1-in-15 foil roll.
            for (int index = 0; index < 3; index++)
            {
                CardDefinition[] available = pool
                    .Where(definition => !openedNames.Contains(definition.Name))
                    .ToArray();
                if (available.Length == 0)
                    break;

                CardDefinition selected = available[Main.rand.Next(available.Length)];
                object card = RegisteredCards[selected.Name];
                int ownedCount = CountCard(ownedCards, selected.Name);
                if (ownedCount >= 2 && Main.rand.NextBool(15))
                {
                    AddCardToFoilCollection(tcgPlayer, card, selected.Name);
                    foilNames.Add(selected.Name);
                }
                else
                {
                    // Use the same collection behavior as TerraTCG's normal packs;
                    // the Deck Box still limits a playable deck to two copies.
                    ownedCards.Add(card);
                    if (seenCards != null && CountCard(seenCards, selected.Name) == 0)
                        seenCards.Add(card);
                }

                openedCards.Add(card);
                openedNames.Add(selected.Name);
            }

            if (openedCards.Count == 0)
            {
                ShowMaxPackWarning(player, pool.Length);
                return false;
            }

            _hasShownMaxPackWarning = false;
            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();
            StartPackOpeningAnimation(openedCards, foilNames);
            return true;
        }

        /// <summary>
        /// Populate TerraTCG's card-text render target and start the same UI
        /// animation used by its regular booster packs. This is reflection-only
        /// so the add-on does not need TerraTCG's source or a project reference.
        /// </summary>
        private static void StartPackOpeningAnimation(IList cards, IEnumerable<string> foilCardNames = null)
        {
            if (Main.dedServ || cards == null || cards.Count == 0 || _terraTCG == null)
                return;

            PendingPackAnimationBatches.Clear();
            const int terraTcgMaxRevealCards = 10;
            List<object> allCards = cards.Cast<object>().ToList();
            var foilSet = new HashSet<string>(foilCardNames ?? Array.Empty<string>(), StringComparer.Ordinal);
            for (int start = 0; start < allCards.Count; start += terraTcgMaxRevealCards)
            {
                List<object> batch = allCards.Skip(start).Take(terraTcgMaxRevealCards).ToList();
                var batchFoils = batch.Select(GetCardName)
                    .Where(name => !string.IsNullOrWhiteSpace(name) && foilSet.Contains(name))
                    .ToHashSet(StringComparer.Ordinal);
                PendingPackAnimationBatches.Enqueue(new PackRevealBatch(batch, batchFoils));
            }

            StartNextPackOpeningBatch();
        }

        /// <summary>
        /// TerraTCG's render target is hard-limited to ten cards. Continue any
        /// overflow batch as soon as the previous built-in pack reveal closes.
        /// </summary>
        public static void UpdateMagnusRefuelTrackers()
        {
            if (Main.dedServ || !_initialized || _tcgPlayerType == null)
                return;

            try
            {
                object localGamePlayer = GetProperty(_tcgPlayerType, "LocalGamePlayer")?.GetValue(null);
                if (localGamePlayer == null)
                {
                    TrackedGreatKingMagnusZones.Clear();
                    return;
                }

                object opponent = GetValue(localGamePlayer, "Opponent");
                var activeZones = new HashSet<object>();
                foreach (object gamePlayer in new[] { localGamePlayer, opponent }.Where(player => player != null))
                {
                    if (GetValue(GetValue(gamePlayer, "Field"), "Zones") is not IEnumerable zones)
                        continue;
                    foreach (object zone in zones)
                    {
                        if (!string.Equals(GetPlacedCardName(zone), "GreatKingMagnus", StringComparison.Ordinal))
                            continue;
                        activeZones.Add(zone);
                        if (!TrackedGreatKingMagnusZones.ContainsKey(zone))
                            TrackedGreatKingMagnusZones[zone] = GetValue(zone, "Owner") ?? gamePlayer;
                    }
                }

                foreach (object leftZone in TrackedGreatKingMagnusZones.Keys
                    .Where(zone => !activeZones.Contains(zone)).ToArray())
                {
                    object owner = TrackedGreatKingMagnusZones[leftZone];
                    TrackedGreatKingMagnusZones.Remove(leftZone);
                    try { RefuelGreatKingMagnus(owner); }
                    catch (Exception exception)
                    {
                        _addon?.Logger.Warn($"Great Magnus' S.Q. Refuel failed: {exception.GetBaseException().Message}");
                    }
                }
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Could not update Great Magnus' Refuel tracker: {exception.GetBaseException().Message}");
            }
        }

        private static void RefuelGreatKingMagnus(object owner)
        {
            if (owner == null || GetValue(GetValue(owner, "Field"), "Zones") is not IList zones)
                return;

            string[] candidates = GetColoredMechBeastNames()
                .OrderByDescending(XyzTestPreferenceStore.GetPreference)
                .ThenBy(name => Array.IndexOf(GetColoredMechBeastNames(), name))
                .ToArray();
            object[] emptyZones = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") == null)
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index") ?? int.MaxValue))
                .Take(2)
                .ToArray();
            if (emptyZones.Length == 0)
                return;

            Type zoneType = _terraTCG.Code.GetType("TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
            Type fieldType = _terraTCG.Code.GetType("TerraTCG.Common.GameSystem.GameState.Field", throwOnError: true);
            Type gameEventType = _terraTCG.Code.GetType("TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
            MethodInfo placeCard = zoneType.GetMethod("PlaceCard", InstanceFlags, null, [_cardType, typeof(int)], null)
                ?? throw new MissingMethodException(zoneType.FullName, "PlaceCard(Card, int)");
            MethodInfo clearModifiers = fieldType.GetMethod("ClearModifiers", InstanceFlags, null,
                [_gamePlayerType, zoneType, gameEventType], null)
                ?? throw new MissingMethodException(fieldType.FullName, "ClearModifiers(GamePlayer, Zone, GameEvent)");
            object field = GetValue(owner, "Field");
            object creatureEnteredEvent = Enum.Parse(gameEventType, "CREATURE_ENTERED");
            int summoned = 0;

            for (int index = 0; index < emptyZones.Length && index < candidates.Length; index++)
            {
                if (!RegisteredCards.TryGetValue(candidates[index], out object card))
                    continue;
                object destination = emptyZones[index];
                ClearZoneAnimationQueue(destination);
                placeCard.Invoke(destination, [card, 0]);
                object placed = GetValue(destination, "PlacedCard");
                if (placed == null)
                    continue;

                // These are summoned, not Xyz Summoned: neither the new cards nor
                // their zones receive material counters.
                XyzMaterialsByPlacedCard.Remove(placed);
                XyzMaterialsByZone.Remove(destination);
                FusionMaterialsByPlacedCard.Remove(placed);
                FusionMaterialsByZone.Remove(destination);
                QueuePlaceCardAnimation(destination, placed);
                clearModifiers.Invoke(field, [owner, destination, creatureEnteredEvent]);
                summoned++;
            }

            Main.NewText(summoned > 0
                ? $"S.Q. Refuel summoned {summoned} Colored Mech Beast(s) with 0 materials."
                : "S.Q. Refuel could not summon a Colored Mech Beast.",
                summoned > 0 ? Color.LightGreen : Color.Orange);
        }

        public static void UpdatePendingPackOpeningAnimation()
        {
            if (Main.dedServ || PendingPackAnimationBatches.Count == 0 || IsTerraTCGPackOpening())
                return;

            StartNextPackOpeningBatch();
        }

        private static void StartNextPackOpeningBatch()
        {
            if (PendingPackAnimationBatches.Count == 0)
                return;

            PackRevealBatch nextBatch = PendingPackAnimationBatches.Dequeue();
            StartPackOpeningAnimationBatch(nextBatch.Cards, nextBatch.FoilCardNames);
        }

        private static void StartPackOpeningAnimationBatch(IList cards, HashSet<string> foilCardNames)
        {
            if (Main.dedServ || cards == null || cards.Count == 0 || _terraTCG == null)
                return;

            try
            {
                const string rendererTypeName = "TerraTCG.Common.GameSystem.Drawing.CardWithTextRenderer";
                const string userInterfacesTypeName = "TerraTCG.Common.UI.UserInterfaces";

                ModSystem renderer = _terraTCG.GetContent<ModSystem>()
                    .FirstOrDefault(system => system.GetType().FullName == rendererTypeName);
                if (renderer == null)
                    throw new InvalidOperationException("TerraTCG's CardWithTextRenderer was not found.");

                Type renderListType = typeof(List<>).MakeGenericType(_cardType);
                IList renderList = (IList)Activator.CreateInstance(renderListType);
                foreach (object card in cards)
                    renderList.Add(card);

                GetProperty(renderer.GetType(), "ToRender").SetValue(renderer, renderList);

                FieldInfo foilField = renderer.GetType().GetField("AllowRenderFoil", InstanceFlags);
                if (foilField == null)
                    throw new MissingFieldException(renderer.GetType().FullName, "AllowRenderFoil");

                IList foilFlags = (IList)Activator.CreateInstance(typeof(List<bool>));
                foreach (object card in cards)
                    foilFlags.Add(foilCardNames != null && foilCardNames.Contains(GetCardName(card)));
                foilField.SetValue(renderer, foilFlags);

                ModSystem userInterfaces = _terraTCG.GetContent<ModSystem>()
                    .FirstOrDefault(system => system.GetType().FullName == userInterfacesTypeName);
                if (userInterfaces == null)
                    throw new InvalidOperationException("TerraTCG's UserInterfaces system was not found.");

                MethodInfo startMethod = userInterfaces.GetType().GetMethod("StartPackOpening", InstanceFlags);
                if (startMethod == null)
                    throw new MissingMethodException(userInterfaces.GetType().FullName, "StartPackOpening");

                startMethod.Invoke(userInterfaces, null);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"The card pack opened, but TerraTCG's pack animation could not start: {exception.GetBaseException().Message}");
            }
        }

        public static bool TryGetTCGPlayer(Player player, out object tcgPlayer)
        {
            tcgPlayer = null;
            if (player == null || _tcgPlayerType == null)
                return false;

            try
            {
                MethodInfo getModPlayer = typeof(Player).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .First(method => method.Name == "GetModPlayer" && method.IsGenericMethodDefinition && method.GetParameters().Length == 0);

                tcgPlayer = getModPlayer.MakeGenericMethod(_tcgPlayerType).Invoke(player, null);
                return tcgPlayer != null;
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Could not get TerraTCG's TCGPlayer: {exception.GetBaseException().Message}");
                return false;
            }
        }

        public static bool TryUnlockBlueEyesUltimateDragon(Player player)
        {
            if (player == null || player.whoAmI != Main.myPlayer || !_initialized ||
                !TryGetTCGPlayer(player, out object tcgPlayer))
                return false;

            if (GetValue(tcgPlayer, "GamePlayer") != null)
            {
                Main.NewText("Leave the current TerraTCG match before using this unlock token.", Color.Orange);
                return false;
            }

            bool unlocked = player.GetModPlayer<TCGPlayer>().UnlockBlueEyesUltimateDragon();
            Main.NewText(unlocked
                ? "Blue-Eyes Ultimate Dragon is now unlocked in the Fusion Book!"
                : "Blue-Eyes Ultimate Dragon is already unlocked.", unlocked ? Color.LightGreen : Color.Orange);
            return unlocked;
        }

        public static bool TryGrantCollectibleCard(Player player, string cardName, bool markGlossy = false)
        {
            if (player == null || player.whoAmI != Main.myPlayer || !_initialized ||
                !TryGetTCGPlayer(player, out object tcgPlayer))
                return false;

            if (GetValue(tcgPlayer, "GamePlayer") != null)
            {
                Main.NewText("Leave the current TerraTCG match before using a card token.", Color.Orange);
                return false;
            }

            CardDefinition definition = Definitions.FirstOrDefault(entry =>
                string.Equals(entry.Name, cardName, StringComparison.Ordinal));
            if (definition == null || !definition.IsCollectable ||
                !RegisteredCards.TryGetValue(cardName ?? string.Empty, out object card))
            {
                Main.NewText("That card cannot be added to the collection with a token.", Color.OrangeRed);
                return false;
            }

            // Restore the add-on's persistent counts before evaluating the cap.
            // This prevents a token used immediately after opening another pack from
            // reading stale counts and making a second copy appear to replace the first.
            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();
            object collection = GetValue(tcgPlayer, "Collection");
            object seenCollection = GetValue(tcgPlayer, "SeenCollection");
            if (GetValue(collection, "Cards") is not IList cards ||
                GetValue(seenCollection, "Cards") is not IList seenCards)
                return false;

            int currentCopies = CountCard(cards, cardName);
            object foilCollection = GetValue(tcgPlayer, "FoilCollection");
            IList foilCards = GetValue(foilCollection, "Cards") as IList;
            bool alreadyGlossy = foilCards != null && CountCard(foilCards, cardName) > 0;
            if (currentCopies >= 2 && (!markGlossy || alreadyGlossy))
            {
                Main.NewText(alreadyGlossy && markGlossy
                    ? $"{definition.DisplayName} is already glossy.":
                    $"You already own the maximum of 2 copies of {definition.DisplayName}.", Color.Orange);
                return false;
            }

            if (currentCopies < 2)
                cards.Add(card);
            if (CountCard(seenCards, cardName) == 0)
                seenCards.Add(card);
            if (markGlossy)
                AddCardToFoilCollection(tcgPlayer, card, cardName);

            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();
            EnsureDeckbuilderCardsVisible();
            Main.NewText(markGlossy
                ? $"Added a glossy {definition.DisplayName} to your TerraTCG collection!"
                : $"Added 1 {definition.DisplayName} to your TerraTCG collection!", Color.LightGreen);
            return true;
        }

        /// <summary>
        /// Adds one Fusion Test Summon to the player's TerraTCG collection.
        /// This is intentionally a chat-command helper, not a pack reward.
        /// </summary>
        public static bool GrantFusionTestSummon(Player player)
        {
            if (player == null || player.whoAmI != Main.myPlayer)
                return false;

            if (!_initialized || !TryGetTCGPlayer(player, out object tcgPlayer))
            {
                Main.NewText("TerraTCG is not ready or your player data could not be accessed.", Color.OrangeRed);
                return false;
            }

            if (GetValue(tcgPlayer, "GamePlayer") != null)
            {
                Main.NewText("Leave the current TerraTCG match before granting the test card.", Color.Orange);
                return false;
            }

            if (!RegisteredCards.TryGetValue("FusionTestSummon", out object testCard))
            {
                Main.NewText("Fusion Test Summon is not registered. Make sure its card class is installed.", Color.OrangeRed);
                return false;
            }

            object collection = GetValue(tcgPlayer, "Collection");
            object seenCollection = GetValue(tcgPlayer, "SeenCollection");
            if (GetValue(collection, "Cards") is not IList cards ||
                GetValue(seenCollection, "Cards") is not IList seenCards)
            {
                Main.NewText("Could not access your TerraTCG card collection.", Color.OrangeRed);
                return false;
            }

            if (CountCard(cards, "FusionTestSummon") > 0)
            {
                Main.NewText("You already have Fusion Test Summon in your collection.", Color.LightBlue);
                return false;
            }

            cards.Add(testCard);
            if (CountCard(seenCards, "FusionTestSummon") == 0)
                seenCards.Add(testCard);

            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();
            Main.NewText("Fusion Test Summon added to your TerraTCG collection.", Color.LightGreen);
            return true;
        }

        /// <summary>
        /// Removes this add-on's cards from the player's owned TerraTCG collection.
        /// Seen-card history, foil history, saved decks, and cards from other mods
        /// are intentionally left untouched.
        /// </summary>
        public static bool RemoveAllModdedCardsFromCollection(Player player)
        {
            if (player == null || player.whoAmI != Main.myPlayer)
                return false;

            if (!_initialized || _addon == null || !TryGetTCGPlayer(player, out object tcgPlayer))
            {
                Main.NewText("TerraTCG is not ready or your player data could not be accessed.", Color.OrangeRed);
                return false;
            }

            if (GetValue(tcgPlayer, "GamePlayer") != null)
            {
                Main.NewText("Leave the current TerraTCG match before clearing your modded cards.", Color.Orange);
                return false;
            }

            object collection = GetValue(tcgPlayer, "Collection");
            if (GetValue(collection, "Cards") is not IList cards)
            {
                Main.NewText("Could not access your TerraTCG card collection.", Color.OrangeRed);
                return false;
            }

            var registeredCardNames = Definitions
                .Select(definition => definition.Name)
                .ToHashSet(StringComparer.Ordinal);

            int removedCount = 0;
            for (int i = cards.Count - 1; i >= 0; i--)
            {
                object card = cards[i];
                if (card == null)
                    continue;

                string cardName = GetValue(card, "Name") as string;
                string cardMod = GetValue(card, "Mod") as string;
                if (!registeredCardNames.Contains(cardName) ||
                    !string.Equals(cardMod, _addon.Name, StringComparison.Ordinal))
                    continue;

                cards.RemoveAt(i);
                removedCount++;
            }

            // Update the add-on's persistent snapshot immediately so removed copies
            // are not restored the next time the world is loaded.
            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();

            if (removedCount == 0)
                Main.NewText("You don't have any cards from this add-on in your TerraTCG collection.", Color.LightBlue);
            else
                Main.NewText($"Removed {removedCount} modded card(s) from your TerraTCG collection.", Color.LightGreen);

            return true;
        }

        public static int[] CaptureCounts(object collection)
        {
            IList cards = GetValue(collection, "Cards") as IList;
            return Definitions
                .Select(definition => cards == null ? 0 : CountCard(cards, definition.Name))
                .ToArray();
        }

        public static bool RestorePlayerCollections(Player player, IList<int> collectionCounts, IList<int> seenCounts, IList<int> foilCounts, IList<int> deckCounts)
        {
            if (!_initialized || !TryGetTCGPlayer(player, out object tcgPlayer))
                return false;

            object collection = GetValue(tcgPlayer, "Collection");
            object seenCollection = GetValue(tcgPlayer, "SeenCollection");
            object foilCollection = GetValue(tcgPlayer, "FoilCollection");
            if (collection == null || GetValue(collection, "Cards") is not IList ||
                seenCollection == null || GetValue(seenCollection, "Cards") is not IList ||
                foilCollection == null || GetValue(foilCollection, "Cards") is not IList ||
                GetValue(tcgPlayer, "SavedDecks") is not IList savedDecks)
                return false;

            RestoreCollection(collection, collectionCounts);
            RestoreCollection(seenCollection, seenCounts);
            RestoreCollection(foilCollection, foilCounts);

            for (int deckIndex = 0; deckIndex < savedDecks.Count; deckIndex++)
            {
                // TerraTCG uses null entries for unused saved-deck slots. They are
                // valid empty slots, not a reason to abort restoring the collection.
                if (savedDecks[deckIndex] == null)
                    continue;
                if (GetValue(savedDecks[deckIndex], "Cards") is not IList)
                    return false;

                int offset = deckIndex * Definitions.Length;
                int[] counts = new int[Definitions.Length];
                for (int cardIndex = 0; cardIndex < counts.Length; cardIndex++)
                {
                    int flatIndex = offset + cardIndex;
                    counts[cardIndex] = deckCounts != null && flatIndex < deckCounts.Count
                        ? Math.Max(0, deckCounts[flatIndex])
                        : 0;
                }

                RestoreCollection(savedDecks[deckIndex], counts);
            }

            return true;
        }

        public static List<int> CaptureDeckCounts(Player player)
        {
            var result = new List<int>();
            if (!TryGetTCGPlayer(player, out object tcgPlayer) || GetValue(tcgPlayer, "SavedDecks") is not IList savedDecks)
                return result;

            foreach (object deck in savedDecks)
                result.AddRange(CaptureCounts(deck));

            return result;
        }


        /// <summary>
        /// Grants the Normal Fusion 20-card starter list and installs it into the
        /// first empty TerraTCG saved-deck slot. TerraTCG's current UI labels saved
        /// decks by slot number, so the item title supplies the structure-deck name.
        /// </summary>
        public static bool TryClaimNormalFusionStructureDeck(Player player) =>
            TryClaimStructureDeck(player, NormalFusionDeckList.DisplayName, NormalFusionDeckList.Cards);

        public static bool TryClaimDeckDrawStructureDeck(Player player) =>
            TryClaimStructureDeck(player, DeckDrawDeckList.DisplayName, DeckDrawDeckList.Cards);

        private static bool TryClaimStructureDeck(
            Player player, string displayName, IReadOnlyList<(string CardName, int Count)> deckList)
        {
            if (player == null || player.whoAmI != Main.myPlayer)
                return false;

            if (!_initialized || _terraTCG == null)
            {
                Main.NewText("TerraTCG is not ready. Enable TerraTCG and this add-on first.", Color.OrangeRed);
                return false;
            }

            if (!TryGetTCGPlayer(player, out object tcgPlayer))
            {
                Main.NewText("Could not access your TerraTCG player data.", Color.OrangeRed);
                return false;
            }

            if (GetValue(tcgPlayer, "GamePlayer") != null)
            {
                Main.NewText("Leave the current TerraTCG match before opening a structure deck.", Color.Orange);
                return false;
            }

            if (GetValue(tcgPlayer, "SavedDecks") is not IList savedDecks)
            {
                Main.NewText("Could not access your saved TerraTCG decks.", Color.OrangeRed);
                return false;
            }

            int emptySlot = -1;
            for (int slot = 1; slot < savedDecks.Count; slot++)
            {
                object existingDeck = savedDecks[slot];
                if (existingDeck == null ||
                    (GetValue(existingDeck, "Cards") is IList existingCards && existingCards.Count == 0))
                {
                    emptySlot = slot;
                    break;
                }
            }

            if (emptySlot < 0)
            {
                Main.NewText("All seven custom TerraTCG deck slots are occupied. Empty a deck slot before using this structure deck.", Color.Orange);
                return false;
            }

            object collection = GetValue(tcgPlayer, "Collection");
            object seenCollection = GetValue(tcgPlayer, "SeenCollection");
            if (collection == null || GetValue(collection, "Cards") is not IList collectionCards ||
                seenCollection == null || GetValue(seenCollection, "Cards") is not IList seenCards)
            {
                Main.NewText("Could not access your TerraTCG card collection.", Color.OrangeRed);
                return false;
            }

            Type collectionType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.CardCollection", throwOnError: true);
            object newDeck = Activator.CreateInstance(collectionType, nonPublic: true);
            if (newDeck == null || GetValue(newDeck, "Cards") is not IList newDeckCards)
            {
                Main.NewText($"Could not create the {displayName}.", Color.OrangeRed);
                return false;
            }

            foreach ((string cardName, int count) in deckList)
            {
                if (!RegisteredCards.TryGetValue(cardName, out object card))
                {
                    Main.NewText($"The {displayName} is missing card registration: {cardName}.", Color.OrangeRed);
                    return false;
                }

                CardDefinition definition = Definitions.FirstOrDefault(entry => entry.Name == cardName);
                if (definition == null || !definition.IsCollectable)
                {
                    Main.NewText($"The {displayName} references a non-collectible card: {cardName}.", Color.OrangeRed);
                    return false;
                }

                for (int i = 0; i < count; i++)
                    newDeckCards.Add(card);
            }

            MethodInfo validateDeck = collectionType.GetMethod("ValidateDeck", InstanceFlags)
                ?? throw new MissingMethodException(collectionType.FullName, "ValidateDeck");
            if (validateDeck.Invoke(newDeck, null) is not bool valid || !valid)
            {
                Main.NewText($"The {displayName} failed TerraTCG's 20-card deck validation.", Color.OrangeRed);
                return false;
            }

            foreach ((string cardName, int count) in deckList)
            {
                object card = RegisteredCards[cardName];
                int currentOwned = CountCard(collectionCards, cardName);
                while (currentOwned < count)
                {
                    collectionCards.Add(card);
                    currentOwned++;
                }

                if (CountCard(seenCards, cardName) == 0)
                    seenCards.Add(card);
            }

            savedDecks[emptySlot] = newDeck;
            SetValue(tcgPlayer, "ActiveDeck", emptySlot);
            try { SetValue(tcgPlayer, "DebugDeckbuildMode", false); } catch { }

            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();
            OpenTerraTCGDeckbuilder();
            Main.NewText($"{displayName} added to Deck {emptySlot + 1}.", Color.LightGreen);
            return true;
        }

        private static void OpenTerraTCGDeckbuilder()
        {
            if (_terraTCG == null || Main.dedServ)
                return;

            ModSystem userInterfaces = _terraTCG.GetContent<ModSystem>()
                .FirstOrDefault(system => system.GetType().FullName == "TerraTCG.Common.UI.UserInterfaces");
            MethodInfo startDeckbuild = userInterfaces?.GetType().GetMethod(
                "StartDeckbuild", InstanceFlags, null, Type.EmptyTypes, null);
            startDeckbuild?.Invoke(userInterfaces, null);
        }

        private static void ConfigureCard(object card, CardDefinition definition, object sampleCard)
        {
            SetValue(card, "Name", definition.Name);
            SetValue(card, "Mod", _addon.Name);

            bool isCreature = string.Equals(definition.CardType, "CREATURE", StringComparison.Ordinal);
            // TerraTCG's health/attack overlay needs a non-zero NPCID. Keep the
            // numeric overlay but suppress the actual Terraria NPC sprite.
            SetValue(card, "NPCID", isCreature ? NPCID.BlueSlime : 0);
            if (isCreature)
                SetValue(card, "DrawZoneNPC", CreateNoOpDrawZoneNpcDelegate());

            SetValue(card, "MaxHealth", definition.MaxHealth);
            SetValue(card, "MoveCost", definition.MoveCost);
            SetValue(card, "CardType", Enum.Parse(GetProperty(_cardType, "CardType").PropertyType, definition.CardType));
            SetValue(card, "IsCollectable", definition.IsCollectable);
            SetValue(card, "Points", definition.Points);
            SetValue(card, "Priority", definition.Priority);
            SetValue(card, "Role", Enum.Parse(GetProperty(_cardType, "Role").PropertyType, definition.PreferredZone));
            SetValue(card, "GoreType", ModContent.GoreType<CardGore>());

            // Build optional skill data from the individual card class.
            // Creature cards without SkillName/SkillDescription remain skill-less.
            SetValue(card, "Skills", CreateSkills(card, definition));

            // Fusion cards get their working passive + Fusion Recovery tracker.
            // Curse of Dragon applies its Warrior / Dragon support on summon.
            // Firegrass now has an activated skill. Spiral Spear Strike remains
            // native ITEM equipment.
            bool isSpiralSpearStrike = string.Equals(
                definition.Name, "SpiralSpearStrike", StringComparison.Ordinal);
            Delegate modifierFactory = null;
            if (isCreature && HasFusionCombatPassive(definition.Name))
            {
                // The source-card modifier supplies the hover summary; the tracker
                // supplies battle events and incoming-skill checks.
                Delegate summaryFactory = string.IsNullOrWhiteSpace(definition.ModifierDescription)
                    ? null : CreateAttributeSupportModifierFactory(card, definition.Name);
                modifierFactory = CreateFusionDeathTrackerModifierFactory(definition.Name, summaryFactory);
            }
            else if (isCreature && (definition.Name == "CurseOfDragon" ||
                definition.Name == "CurseOfDragonFire" || definition.Name == "TheCursedDragon" ||
                definition.Name == "GaiaTheMagicalK" || definition.Name == "SilverFang" ||
                definition.Name == "SkyGallopingGaia" || definition.Name == "GaiaOrigin" ||
                definition.Name == "SpellbookMOfProphecy"))
            {
                modifierFactory = CreateAttributeSupportModifierFactory(card, definition.Name);
            }
            else if (isCreature && !string.IsNullOrWhiteSpace(definition.ModifierDescription))
            {
                // Ensure passive descriptions appear in TerraTCG's standard side-hover panel.
                modifierFactory = CreateAttributeSupportModifierFactory(card, definition.Name);
            }
            else if (isSpiralSpearStrike)
            {
                modifierFactory = CreateSpiralSpearStrikeEquipmentModifierFactory(card);
            }

            SetValue(card, "Modifiers", modifierFactory);
            // Pressure is a field-wide incoming-attack modifier: while Blue-Eyes
            // Ultimate Dragon remains alive, every opposing creature attack against
            // this player's field loses 2 damage. FieldModifiers are rebuilt by
            // TerraTCG at the start of each turn. Leave other cards' native field
            // modifier factories untouched.
            if (string.Equals(definition.Name, "BlueEyesUltimateDragon", StringComparison.Ordinal))
                SetValue(card, "FieldModifiers",
                    CreateFusionPassiveModifierFactory("BlueEyesUltimateDragonPressure"));

            // Restore TerraTCG's normal delegates when refreshing an existing
            // template, then apply the Gaia-only item restrictions below.
            if (sampleCard != null)
            {
                SetValue(card, "SelectInHandAction", GetValue(sampleCard, "SelectInHandAction"));
                SetValue(card, "CanTargetZone", GetValue(sampleCard, "CanTargetZone"));
                SetValue(card, "ShouldTarget", GetValue(sampleCard, "ShouldTarget"));
            }

            if (isSpiralSpearStrike)
            {
                PropertyInfo canTargetProperty = GetProperty(_cardType, "CanTargetZone");
                PropertyInfo shouldTargetProperty = GetProperty(_cardType, "ShouldTarget");
                SetValue(card, "CanTargetZone", CreateSpearTargetPredicate(canTargetProperty.PropertyType, shouldTarget: false));
                SetValue(card, "ShouldTarget", CreateSpearTargetPredicate(shouldTargetProperty.PropertyType, shouldTarget: true));
            }

            if (string.Equals(definition.Name, "CurseOfDragonFire", StringComparison.Ordinal))
            {
                PropertyInfo canPromoteProperty = GetProperty(_cardType, "CanPromote");
                SetValue(card, "CanPromote",
                    CreateCurseOfDragonFirePromotionPredicate(canPromoteProperty.PropertyType));
            }
            else if (definition.Name is "GaiaKnightOfEarth" or "LordGaia" or "GaiaBlaze")
            {
                PropertyInfo canPromoteProperty = GetProperty(_cardType, "CanPromote");
                SetValue(card, "CanPromote",
                    CreateGaiaExpertPromotionPredicate(canPromoteProperty.PropertyType, definition.Name));
            }
            else if (definition.Name == "SuperQuantWLayer")
            {
                PropertyInfo canPromoteProperty = GetProperty(_cardType, "CanPromote");
                SetValue(card, "CanPromote",
                    CreateSuperQuantWLayerPromotionPredicate(canPromoteProperty.PropertyType));
            }

            PropertyInfo subtypesProperty = GetProperty(_cardType, "SubTypes");
            IList subtypes = (IList)Activator.CreateInstance(subtypesProperty.PropertyType);
            Type subtypeType = subtypesProperty.PropertyType.GetGenericArguments()[0];
            foreach (string subtype in definition.Subtypes)
                subtypes.Add(Enum.Parse(subtypeType, subtype));
            subtypesProperty.SetValue(card, subtypes);

            PropertyInfo attacksProperty = GetProperty(_cardType, "Attacks");
            Type attackListType = attacksProperty.PropertyType;
            IList attacks = (IList)Activator.CreateInstance(attackListType);
            if (!string.IsNullOrWhiteSpace(definition.AttackName))
            {
                Type attackType = attackListType.GetGenericArguments()[0];
                attacks.Add(CreateBasicAttack(attackType, sampleCard, definition));
            }
            attacksProperty.SetValue(card, attacks);

            if (!string.IsNullOrWhiteSpace(definition.HandActionType))
                SetValue(card, "SelectInHandAction", CreateHandActionDelegate(definition));
        }

        // --------------------------------------------------------------------
        // On-entry attribute support effects
        // --------------------------------------------------------------------

        private static Delegate CreateAttributeSupportModifierFactory(object sourceCard, string supportCardName)
        {
            Type factoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            MethodInfo invoke = factoryType.GetMethod("Invoke")
                ?? throw new MissingMethodException(factoryType.FullName, "Invoke");
            MethodInfo factory = typeof(TerraTCGBridge).GetMethod(
                nameof(CreateAttributeSupportModifierList), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(CreateAttributeSupportModifierList));

            Expression call = Expression.Call(
                factory,
                Expression.Constant(sourceCard, typeof(object)),
                Expression.Constant(supportCardName));
            return Expression.Lambda(factoryType, Expression.Convert(call, invoke.ReturnType)).Compile();
        }

        private static object CreateAttributeSupportModifierList(object sourceCard, string supportCardName)
        {
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type listType = typeof(List<>).MakeGenericType(modifierInterface);
            IList modifiers = (IList)Activator.CreateInstance(listType);
            object modifier = Activator.CreateInstance(
                GetAttributeSupportModifierType(), [sourceCard, supportCardName]);
            modifiers.Add(modifier);

            if (supportCardName is "SwiftGaia" or "GaiaBlaze")
                modifiers.Add(CreateNativeKeywordModifier("RelentlessModifier", supportCardName));
            else if (supportCardName == "SkyGallopingGaia")
                modifiers.Add(CreateNativeKeywordModifier("EvasiveModifier", supportCardName));
            else if (supportCardName == "GaiaOrigin")
            {
                // Gaia Origin itself has Zealous intrinsically. Put the native
                // modifier in its card modifier list before PlaceCard enumerates
                // entrance modifiers, so TerraTCG readies it as it enters play.
                modifiers.Add(CreateNativeZealousModifier("GaiaOrigin"));
            }
            else if (supportCardName == "SuperQuantRLayer")
            {
                modifiers.Add(CreateNativeZealousModifier("SuperQuantRLayer"));
            }
            else if (supportCardName == "CardTrader")
            {
                modifiers.Add(CreateNativeZealousModifier("CardTrader"));
            }

            return modifiers;
        }

        private static Type GetAttributeSupportModifierType()
        {
            if (_attributeSupportModifierType != null)
                return _attributeSupportModifierType;

            AssemblyName assemblyName = new($"{_addon.Name}.AttributeSupportRuntime.{Guid.NewGuid():N}");
            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
                assemblyName, AssemblyBuilderAccess.Run);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule(assemblyName.Name);

            Type ignoreAccessChecksAttribute = DefineIgnoreAccessChecksToAttribute(moduleBuilder);
            ConstructorInfo ignoreConstructor = ignoreAccessChecksAttribute.GetConstructor([typeof(string)]);
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_terraTCG.Code.GetName().Name]));
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_addon.Code.GetName().Name]));

            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type skillType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Skill", throwOnError: true);
            Type cardType = _terraTCG.Code.GetType(CardTypeName, throwOnError: true);
            Type zoneType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
            Type eventInfoType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEventInfo", throwOnError: true);

            TypeBuilder typeBuilder = moduleBuilder.DefineType(
                $"TerraTCGAddon.Runtime.AttributeSupportModifier_{Guid.NewGuid():N}",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            typeBuilder.AddInterfaceImplementation(modifierInterface);

            FieldBuilder sourceCardField = typeBuilder.DefineField(
                "_sourceCard", cardType, FieldAttributes.Private);
            FieldBuilder supportCardNameField = typeBuilder.DefineField(
                "_supportCardName", typeof(string), FieldAttributes.Private | FieldAttributes.InitOnly);

            ConstructorBuilder constructor = typeBuilder.DefineConstructor(
                MethodAttributes.Public, CallingConventions.Standard, [cardType, typeof(string)]);
            ILGenerator constructorIl = constructor.GetILGenerator();
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Ldarg_1);
            constructorIl.Emit(OpCodes.Stfld, sourceCardField);
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Ldarg_2);
            constructorIl.Emit(OpCodes.Stfld, supportCardNameField);
            constructorIl.Emit(OpCodes.Ret);

            // Implement SourceCard explicitly. CardPreviewElement expects an actual
            // source for modifiers that are represented in tooltips.
            PropertyInfo sourceCardInterface = modifierInterface.GetProperty("SourceCard", InstanceFlags)
                ?? throw new MissingMemberException(modifierInterface.FullName, "SourceCard");
            MethodBuilder getSourceCard = typeBuilder.DefineMethod(
                "get_SourceCard",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.NewSlot,
                cardType, Type.EmptyTypes);
            ILGenerator getSourceCardIl = getSourceCard.GetILGenerator();
            getSourceCardIl.Emit(OpCodes.Ldarg_0);
            getSourceCardIl.Emit(OpCodes.Ldfld, sourceCardField);
            getSourceCardIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(getSourceCard, sourceCardInterface.GetMethod);

            MethodBuilder setSourceCard = typeBuilder.DefineMethod(
                "set_SourceCard",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.NewSlot,
                typeof(void), [cardType]);
            ILGenerator setSourceCardIl = setSourceCard.GetILGenerator();
            setSourceCardIl.Emit(OpCodes.Ldarg_0);
            setSourceCardIl.Emit(OpCodes.Ldarg_1);
            setSourceCardIl.Emit(OpCodes.Stfld, sourceCardField);
            setSourceCardIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(setSourceCard, sourceCardInterface.SetMethod);

            PropertyBuilder sourceCardProperty = typeBuilder.DefineProperty(
                "SourceCard", PropertyAttributes.None, cardType, Type.EmptyTypes);
            sourceCardProperty.SetGetMethod(getSourceCard);
            sourceCardProperty.SetSetMethod(setSourceCard);

            // When Curse of Dragon enters play, apply the native
            // FlatDamageModifier to friendly Warriors and Dragons for this turn.
            MethodInfo entranceInterface = modifierInterface.GetMethod("ModifyCardEntrance", InstanceFlags)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ModifyCardEntrance");
            MethodBuilder entrance = typeBuilder.DefineMethod(
                "ModifyCardEntrance",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(void), [zoneType]);
            ILGenerator entranceIl = entrance.GetILGenerator();
            MethodInfo entranceHandler = typeof(TerraTCGBridge).GetMethod(
                nameof(ApplyAttributeSupportOnCreatureEntered), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(ApplyAttributeSupportOnCreatureEntered));
            entranceIl.Emit(OpCodes.Ldarg_1);
            entranceIl.Emit(OpCodes.Ldarg_0);
            entranceIl.Emit(OpCodes.Ldfld, supportCardNameField);
            entranceIl.Emit(OpCodes.Ldarg_0);
            entranceIl.Emit(OpCodes.Ldfld, sourceCardField);
            entranceIl.Emit(OpCodes.Call, entranceHandler);
            entranceIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(entrance, entranceInterface);

            // ApplyModifierAction invokes this during target/cost validation.
            // Explicit no-op prevents reliance on a default interface implementation.
            DefineNoOpIncomingSkillMethod(typeBuilder, modifierInterface, skillType, cardType);

            // This source modifier persists with the support creature. The actual
            // +1 attack bonuses use TerraTCG's native END_TURN FlatDamageModifier.
            MethodInfo shouldRemoveInterface = modifierInterface.GetMethod(
                "ShouldRemove", InstanceFlags, null, [eventInfoType], null)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ShouldRemove(GameEventInfo)");
            MethodBuilder shouldRemove = typeBuilder.DefineMethod(
                "ShouldRemove",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(bool), [eventInfoType]);
            ILGenerator shouldRemoveIl = shouldRemove.GetILGenerator();
            shouldRemoveIl.Emit(OpCodes.Ldc_I4_0);
            shouldRemoveIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(shouldRemove, shouldRemoveInterface);

            _attributeSupportModifierType = typeBuilder.CreateType()
                ?? throw new TypeLoadException("Could not create the attribute support modifier.");
            return _attributeSupportModifierType;
        }

        private static void ApplyAttributeSupportOnCreatureEntered(
            object sourceZone, string supportCardName, object sourceCard)
        {
            try
            {
                object owner = GetValue(sourceZone, "Owner");

                if (string.Equals(supportCardName, "TheCursedDragon", StringComparison.Ordinal))
                {
                    AddCardToHand(owner, "FlashFusion");
                    return;
                }

                if (string.Equals(supportCardName, "SkyGallopingGaia", StringComparison.Ordinal))
                {
                    // Like The Cursed Dragon's Flash Fusion grant, adding a card to
                    // the hand is safe during ModifyCardEntrance. This avoids relying
                    // on the post-placement hook for a simple Summon reward.
                    AddCardToHand(owner, "SpiralSpearStrike");
                    return;
                }

                if (string.Equals(supportCardName, "GaiaProminence", StringComparison.Ordinal))
                {
                    // The post-placement queue applies Bleeding after PlaceCard has
                    // finished enumerating this creature's modifier list.
                    PendingGaiaProminenceSummonZones.Add(sourceZone);
                    return;
                }

                if (string.Equals(supportCardName, "SpellbookMOfProphecy", StringComparison.Ordinal))
                {
                    // Its Summon effect searches while the creature remains on the
                    // field. Spellbook of Knowledge can later tribute it as a cost.
                    AddRandomCardWithSubtypeFromDeck(owner, "Spellbook");
                    return;
                }

                if (string.Equals(supportCardName, "SuperQuantWLayer", StringComparison.Ordinal))
                {
                    // Queue the field-wide buff until PlaceCard has finished walking
                    // this new creature's modifier list. The post-placement hook then
                    // safely adds the temporary modifiers to every allied Super Quant,
                    // including White Layer itself.
                    bool hasAlphan = HasCardOnFriendlyField(sourceZone, "SuperQuantAlphan");
                    PendingSuperQuantWLayerBuffs[sourceZone] = hasAlphan ? 2 : 1;
                    return;
                }

                if (string.Equals(supportCardName, "GaiaOrigin", StringComparison.Ordinal))
                {
                    object fieldZones = GetValue(GetValue(owner, "Field"), "Zones");
                    int gaiaCount = fieldZones is IList gaiaZones
                        ? gaiaZones.Cast<object>().Count(zone => IsGaiaCreatureName(GetPlacedCardName(zone)))
                        : 1;
                    object placed = GetValue(sourceZone, "PlacedCard");
                    object template = GetValue(placed, "Template");
                    if (template == null)
                        throw new InvalidOperationException("Gaia Origin could not read its placed card template.");

                    // TerraTCG stores MaxHealth on Card (PlacedCard.Template), not
                    // on PlacedCard itself. Clone the template first so this summon
                    // bonus cannot increase the stats of other copies in the registry.
                    MethodInfo cloneMethod = typeof(object).GetMethod(
                        "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new MissingMethodException(typeof(object).FullName, "MemberwiseClone");
                    object privateTemplate = cloneMethod.Invoke(template, null)
                        ?? throw new InvalidOperationException("Gaia Origin could not clone its card template.");
                    int maxHealth = Convert.ToInt32(GetValue(privateTemplate, "MaxHealth") ?? 4);
                    int currentHealth = Convert.ToInt32(GetValue(placed, "CurrentHealth") ?? maxHealth);
                    SetValue(privateTemplate, "MaxHealth", maxHealth + gaiaCount);
                    SetValue(placed, "Template", privateTemplate);
                    SetValue(placed, "CurrentHealth", currentHealth + gaiaCount);

                    _gaiaOriginAuraRefreshPending = true;
                    return;
                }

                if (string.Equals(supportCardName, "GaiaTheMagicalK", StringComparison.Ordinal))
                {
                    if (owner != null)
                        PlayersWithReadyDragonPending.Add(owner);
                    return;
                }

                if (string.Equals(supportCardName, "SilverFang", StringComparison.Ordinal))
                {
                    // Zone.PlaceCard is currently enumerating the new PlacedCard's
                    // CardModifiers.Concat(Field.CardModifiers) sequence. Adding
                    // modifiers here invalidates that enumerator and crashes the
                    // deployment. Queue the bonus and apply it immediately after
                    // PlaceCard returns, once TerraTCG has finished the enumeration.
                    if (owner != null && PlayersWithRaigekiThisTurn.Contains(owner))
                        PendingSilverFangBuffZones.Add(sourceZone);
                    return;
                }

                if (string.Equals(supportCardName, "CurseOfDragonFire", StringComparison.Ordinal))
                {
                    object opponent = GetValue(owner, "Opponent");
                    object opponentField = GetValue(opponent, "Field");
                    if (GetValue(opponentField, "Zones") is IList opponentZones)
                    {
                        // A summon with no chosen target hits the weakest occupied
                        // opposing Defense creature, avoiding an arbitrary target prompt.
                        object defender = opponentZones.Cast<object>()
                            .Where(zone => string.Equals(GetValue(zone, "Role")?.ToString(), "DEFENSE", StringComparison.Ordinal)
                                && GetValue(zone, "PlacedCard") != null)
                            .OrderBy(zone => Convert.ToInt32(GetValue(GetValue(zone, "PlacedCard"), "CurrentHealth") ?? int.MaxValue))
                            .FirstOrDefault();
                        if (defender != null)
                            DamageZone(defender, 3, supportCardName);
                    }
                    return;
                }

                object field = GetValue(owner, "Field");
                if (GetValue(field, "Zones") is not IList zones)
                    return;

                foreach (object friendlyZone in zones)
                {
                    // Do not mutate the just-entered creature's modifier list while
                    // Zone.PlaceCard is still enumerating that same list.
                    if (ReferenceEquals(friendlyZone, sourceZone))
                        continue;

                    object placedCard = GetValue(friendlyZone, "PlacedCard");
                    if (placedCard == null)
                        continue;

                    string targetName = GetPlacedCardName(friendlyZone);
                    bool receivesBuff = supportCardName switch
                    {
                        "CurseOfDragon" => HasCustomSubtype(targetName, "Warrior") ||
                                            HasCustomSubtype(targetName, "Dragon"),
                        _ => false
                    };

                    if (receivesBuff)
                        AddTemporaryFlatDamageModifier(placedCard, sourceCard, 1);
                }
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"{supportCardName} summon effect was skipped: {exception.GetBaseException().Message}");
            }
        }

        private static void AddTemporaryFlatDamageModifier(object placedCard, object sourceCard, int amount)
        {
            Type flatDamageType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.FlatDamageModifier", throwOnError: true);
            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
            Type eventListType = typeof(List<>).MakeGenericType(gameEventType);
            IList removeOn = (IList)Activator.CreateInstance(eventListType);
            removeOn.Add(Enum.Parse(gameEventType, "END_TURN"));

            ConstructorInfo constructor = flatDamageType.GetConstructors(InstanceFlags)
                .First(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 2 &&
                        parameters[0].ParameterType == typeof(int) &&
                        parameters[1].ParameterType == eventListType;
                });

            object modifier = constructor.Invoke([amount, removeOn]);
            SetValue(modifier, "SourceCard", sourceCard);
            object texture = GetValue(sourceCard, "Texture");
            if (texture != null)
                SetValue(modifier, "Texture", texture);

            if (GetValue(placedCard, "CardModifiers") is not IList modifiers)
                throw new InvalidOperationException("Could not access a friendly creature's modifier list.");
            modifiers.Add(modifier);
        }

        private static IList CreateSkills(object card, CardDefinition definition)
        {
            bool hasPrimarySkill = !string.IsNullOrWhiteSpace(definition.SkillName) ||
                !string.IsNullOrWhiteSpace(definition.SkillDescription);
            CardSkillDefinition[] additionalSkills = definition.AdditionalSkills ?? Array.Empty<CardSkillDefinition>();
            if (!hasPrimarySkill && additionalSkills.Length == 0)
                return null;

            PropertyInfo skillsProperty = GetProperty(_cardType, "Skills");
            Type skillListType = skillsProperty.PropertyType;
            Type skillType = skillListType.GetGenericArguments()[0];
            IList skills = (IList)Activator.CreateInstance(skillListType);
            PropertyInfo doSkillProperty = GetProperty(skillType, "DoSkill");

            void AddSkill(string name, int cost, string description, string handler, string skillTypeName, string role)
            {
                object skill = Activator.CreateInstance(skillType, nonPublic: true);
                SetValue(skill, "Name", name ?? string.Empty);
                SetValue(skill, "Cost", Math.Max(0, cost));
                SetValue(skill, "Description", description ?? string.Empty);
                SetValue(skill, "SkillType", Enum.Parse(
                    GetProperty(skillType, "SkillType").PropertyType,
                    string.IsNullOrWhiteSpace(skillTypeName) ? "SKILL" : skillTypeName));
                SetValue(skill, "Role", Enum.Parse(
                    GetProperty(skillType, "Role").PropertyType,
                    string.IsNullOrWhiteSpace(role) ? "OFFENSE" : role));
                SetValue(skill, "Texture", GetValue(card, "Texture"));
                if (!string.IsNullOrWhiteSpace(handler))
                    SetValue(skill, "DoSkill", CreateSkillHandlerDelegate(handler, doSkillProperty.PropertyType));
                skills.Add(skill);
            }

            if (hasPrimarySkill)
                AddSkill(definition.SkillName, definition.SkillCost, definition.SkillDescription,
                    definition.SkillHandler, definition.SkillType, definition.SkillRole);

            foreach (CardSkillDefinition additionalSkill in additionalSkills)
                AddSkill(additionalSkill.Name, additionalSkill.Cost, additionalSkill.Description,
                    additionalSkill.Handler, additionalSkill.SkillType, additionalSkill.SkillRole);

            return skills;
        }

        private static Delegate CreateSkillHandlerDelegate(string handlerName, Type delegateType)
        {
            MethodInfo invoke = delegateType.GetMethod("Invoke")
                ?? throw new MissingMethodException(delegateType.FullName, "Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();

            MethodInfo dispatcher = typeof(TerraTCGBridge).GetMethod(
                nameof(InvokeSkillHandler), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(InvokeSkillHandler));

            MethodCallExpression call = Expression.Call(
                dispatcher,
                Expression.Constant(handlerName),
                Expression.Convert(parameters[0], typeof(object)),
                Expression.Convert(parameters[1], typeof(object)),
                Expression.Convert(parameters[2], typeof(object)));

            return Expression.Lambda(delegateType, call, parameters).Compile();
        }

        private static void InvokeSkillHandler(
            string handlerName, object gamePlayer, object cardZone, object targetZone)
        {
            string previousSourceName = _activeCardEffectSourceName;
            _activeCardEffectSourceName = GetPlacedCardName(cardZone);
            if (string.IsNullOrWhiteSpace(_activeCardEffectSourceName))
                _activeCardEffectSourceName = handlerName;
            try
            {
            switch (handlerName)
            {
                case "Raigeki":
                    ApplyRaigekiSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "MonsterReborn":
                    ApplyMonsterRebornSkill(gamePlayer);
                    break;
                case "Polymerization":
                    ApplyPolymerizationSkill(gamePlayer, targetZone);
                    break;
                case "SpiralFusion":
                    ApplySpiralFusionSkill(gamePlayer, targetZone);
                    break;
                case "FlashFusion":
                    ApplyFlashFusionSkill(gamePlayer, targetZone);
                    break;
                case "TheCursedDragon":
                    ApplyTheCursedDragonSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "CurseOfDragonFireCreateSpiral":
                    ApplyCurseOfDragonFireCreateSpiralSkill(gamePlayer);
                    break;
                case "SpiralSpearStrike":
                    ApplySpiralSpearStrikeSkill(gamePlayer, targetZone);
                    break;
                case "FusionSage":
                    ApplyFusionSageSkill(gamePlayer);
                    break;
                case "FusionRecovery":
                    ApplyFusionRecoverySkill(gamePlayer);
                    break;
                case "FusionTestSummon":
                    ApplyFusionTestSummonSkill(gamePlayer);
                    break;
                case "XyzTestSummon":
                    ApplyXyzTestSummonSkill(gamePlayer);
                    break;
                case "SpiritOfTheHarp":
                    ApplySpiritOfTheHarpSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "AquaMadoor":
                    ApplyAquaMadoorSkill(gamePlayer, cardZone);
                    break;
                case "FlameManipulator":
                    ApplyFlameManipulatorSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "MasakiFinisher":
                    ApplyMasakiFinisherSkill(gamePlayer, cardZone);
                    break;
                case "Firegrass":
                    ApplyFiregrassSkill(gamePlayer, cardZone);
                    break;
                case "PetitDragon":
                    ApplyPetitDragonSkill(gamePlayer, cardZone);
                    break;
                case "CelticGuardian":
                    ApplyCelticGuardianSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "MysticalElf":
                    ApplyMysticalElfSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "FlameGhostBleed":
                    ApplyFlameGhostBleedSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "KoumoriDragon":
                    ApplyKoumoriDragonSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "MagicalKOFDragons":
                    ApplyMagicalKOFDragonsSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "SuperQuantBLayer":
                    ApplySuperQuantBLayerSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "SuperQuantGLayer":
                    ApplySuperQuantGLayerSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "SuperQuantAlphan":
                    ApplySuperQuantAlphanSkill(gamePlayer);
                    break;
                case "SuperQuantMagnacarrierLayerXyz":
                    ApplySuperQuantMagnacarrierLayerXyz(gamePlayer, cardZone, targetZone);
                    break;
                case "SuperQuantMagnacarrierSelectXyz":
                    ApplySuperQuantMagnacarrierSelectXyz(gamePlayer, cardZone, targetZone);
                    break;
                case "SuperQuantMagnacarrierGreatKing":
                    ApplySuperQuantMagnacarrierGreatKing(gamePlayer, cardZone);
                    break;
                case "GreatKingMagnusMechMaster":
                    ApplyGreatKingMagnusMechMaster(gamePlayer);
                    break;
                case "SuperQuantAeroborosEvasive":
                    ApplySuperQuantAeroborosEvasive(gamePlayer, cardZone, targetZone);
                    break;
                case "SuperQuantMechBeastLusterrex":
                    ApplySuperQuantLusterrexSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "SuperQuantAlphancallAppeal":
                    ApplySuperQuantAlphancallAppeal(gamePlayer, cardZone, targetZone);
                    break;
                case "Castel":
                    ApplyCastelSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "GaiaBlaze":
                    ApplyGaiaBlazeSkill(gamePlayer);
                    break;
                case "GaiaTheDragonChampion":
                    ApplyGaiaTheDragonChampionSkill(gamePlayer, cardZone, targetZone);
                    break;
                case "SpellbookOfKnowledge":
                    ApplySpellbookOfKnowledgeSkill(gamePlayer, targetZone);
                    break;
                case "CardTrader":
                    ApplyCardTraderTradeInSkill(gamePlayer);
                    break;
                case "CardcarD":
                    ApplyCardcarDDrawSkill(gamePlayer, cardZone);
                    break;
                default:
                    throw new NotSupportedException($"Unknown card skill handler '{handlerName}'.");
            }
            }
            finally
            {
                _activeCardEffectSourceName = previousSourceName;
            }
        }

        private static object CreateBasicAttack(Type attackType, object sampleCard, CardDefinition definition)
        {
            object attack = null;
            if (sampleCard != null && GetValue(sampleCard, "Attacks") is IList sampleAttacks && sampleAttacks.Count > 0)
            {
                MethodInfo copyMethod = attackType.GetMethod("Copy", InstanceFlags);
                attack = copyMethod?.Invoke(sampleAttacks[0], null);
            }

            attack ??= Activator.CreateInstance(attackType, nonPublic: true);
            SetValue(attack, "Name", definition.AttackName);
            SetValue(attack, "Description", definition.AttackDescription ?? string.Empty);
            SetValue(attack, "Damage", definition.AttackDamage);
            SetValue(attack, "Cost", definition.AttackCost);
            SetValue(attack, "SelfDamage", 0);
            SetValue(attack, "SourceModifiers", null);
            SetValue(attack, "TargetModifiers", null);

            PropertyInfo doAttackProperty = GetProperty(attackType, "DoAttack");
            if (doAttackProperty.GetValue(attack) == null)
            {
                MethodInfo defaultAttack = attackType.GetMethod("DefaultAttack", StaticFlags);
                Delegate defaultDelegate = Delegate.CreateDelegate(doAttackProperty.PropertyType, defaultAttack);
                doAttackProperty.SetValue(attack, defaultDelegate);
            }


            return attack;
        }

        private static Delegate CreateHandActionDelegate(CardDefinition definition)
        {
            PropertyInfo actionProperty = GetProperty(_cardType, "SelectInHandAction");
            Type delegateType = actionProperty.PropertyType;
            MethodInfo invoke = delegateType.GetMethod("Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            MethodInfo factory = typeof(TerraTCGBridge).GetMethod(nameof(CreateHandAction), StaticFlags);

            Expression call = Expression.Call(
                factory,
                Expression.Constant(definition.HandActionType),
                Expression.Convert(parameters[0], typeof(object)),
                Expression.Convert(parameters[1], typeof(object)),
                Expression.Constant(definition.HandActionAmount),
                Expression.Constant(definition.SkillCost));
            Expression body = Expression.Convert(call, invoke.ReturnType);
            return Expression.Lambda(delegateType, body, parameters).Compile();
        }

        private static object CreateHandAction(
            string actionTypeName, object card, object gamePlayer, int amount, int skillCost)
        {
            // All hand-activated Fusion effects share the same availability rule.
            // 99 is above TerraTCG's eight-Mana maximum, so unavailable fusions
            // cannot be activated. Selecting the card again recalculates the cost.
            string cardName = GetValue(card, "Name") as string;
            if (IsFusionSkillCard(cardName))
            {
                bool canFuse = CanUseFusionSkill(gamePlayer, cardName, targetCreatureName: null);
                SetCardSkillCost(card, canFuse ? skillCost : UnavailableFusionSkillCost);
            }
            else if (string.Equals(cardName, "SpiralSpearStrike", StringComparison.Ordinal))
            {
                bool canEquip = HasAvailableGaiaTarget(gamePlayer);
                SetCardSkillCost(card, canEquip ? skillCost : UnavailableFusionSkillCost);
            }
            else if (string.Equals(cardName, "FusionRecovery", StringComparison.Ordinal))
            {
                bool canRecover = gamePlayer != null && LastDefeatedFusionByPlayer.ContainsKey(gamePlayer) &&
                    LastDefeatedFusionMaterialsByPlayer.ContainsKey(gamePlayer);
                SetCardSkillCost(card, canRecover ? skillCost : UnavailableFusionSkillCost);
            }
            else if (string.Equals(cardName, "MonsterReborn", StringComparison.Ordinal))
            {
                SetCardSkillCost(card, CanMonsterReborn(gamePlayer) ? skillCost : UnavailableFusionSkillCost);
            }

            Type actionType = _terraTCG.Code.GetType(ActionNamespace + actionTypeName, throwOnError: true);
            Type[] parameterTypes = actionTypeName switch
            {
                "DrawCardAction" => [_cardType, _gamePlayerType, typeof(int)],
                "ApplySkillAction" => [_cardType, _gamePlayerType],
                "ApplyModifierAction" => [_cardType, _gamePlayerType],
                _ => throw new NotSupportedException($"Unsupported TerraTCG hand action: {actionTypeName}")
            };

            ConstructorInfo constructor = actionType.GetConstructor(InstanceFlags, null, parameterTypes, null)
                ?? throw new MissingMethodException(actionType.FullName, ".ctor");

            object[] arguments = actionTypeName == "DrawCardAction"
                ? [card, gamePlayer, amount]
                : [card, gamePlayer];
            return constructor.Invoke(arguments);
        }

        private static Delegate CreateBleedModifierDelegate(Type attackType)
        {
            Type delegateType = GetProperty(attackType, "TargetModifiers").PropertyType;
            MethodInfo invoke = delegateType.GetMethod("Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            MethodInfo factory = typeof(TerraTCGBridge).GetMethod(nameof(CreateBleedModifierList), StaticFlags);
            Expression call = Expression.Call(factory, Expression.Convert(parameters[0], typeof(object)));
            Expression body = Expression.Convert(call, invoke.ReturnType);
            return Expression.Lambda(delegateType, body, parameters).Compile();
        }

        private static object CreateBleedModifierList(object targetZone)
        {
            Type cardModifiersFactoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            Type modifierListType = cardModifiersFactoryType.GetGenericArguments()[0];
            IList modifiers = (IList)Activator.CreateInstance(modifierListType);
            Type bleedType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.BleedModifier",
                throwOnError: true);
            ConstructorInfo constructor = bleedType.GetConstructors(InstanceFlags)
                .First(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 2 && parameters[0].ParameterType == typeof(int);
                });
            modifiers.Add(constructor.Invoke([1, null]));
            return modifiers;
        }

        private static void AddNativeStatusModifierToAttack(
            object boxedAttack,
            string attackModifierPropertyName,
            string modifierName)
        {
            if (boxedAttack == null)
                return;

            try
            {
                PropertyInfo modifierProperty = GetProperty(
                    boxedAttack.GetType(), attackModifierPropertyName);
                Delegate existing = modifierProperty.GetValue(boxedAttack) as Delegate;
                Delegate statusDelegate = GetNativeStatusModifierDelegate(
                    modifierProperty.PropertyType, modifierName);

                Delegate combined = existing == null
                    ? statusDelegate
                    : CreateCombinedStatusModifierDelegate(
                        modifierProperty.PropertyType, existing, statusDelegate);

                modifierProperty.SetValue(boxedAttack, combined);
            }
            catch (Exception exception)
            {
                // A failed status attachment should never interrupt a normal attack.
                _addon?.Logger.Warn(
                    $"Could not attach {modifierName} to attack {attackModifierPropertyName}: {exception.GetBaseException().Message}");
            }
        }

        private static Delegate GetNativeStatusModifierDelegate(
            Type delegateType, string modifierName)
        {
            string cacheKey = $"{delegateType.AssemblyQualifiedName}|{modifierName}";
            if (NativeStatusModifierDelegates.TryGetValue(cacheKey, out Delegate cached))
                return cached;

            MethodInfo invoke = delegateType.GetMethod("Invoke")
                ?? throw new MissingMethodException(delegateType.FullName, "Invoke");
            ParameterInfo[] invokeParameters = invoke.GetParameters();
            if (invokeParameters.Length != 1)
                throw new InvalidOperationException(
                    $"Unexpected attack modifier delegate signature: {delegateType.FullName}");

            ParameterExpression zoneParameter = Expression.Parameter(
                invokeParameters[0].ParameterType, "zone");
            MethodInfo createList = typeof(TerraTCGBridge).GetMethod(
                nameof(CreateNativeStatusModifierList), StaticFlags)
                ?? throw new MissingMethodException(
                    typeof(TerraTCGBridge).FullName, nameof(CreateNativeStatusModifierList));

            Expression call = Expression.Call(
                createList,
                Expression.Convert(zoneParameter, typeof(object)),
                Expression.Constant(modifierName));
            Expression body = Expression.Convert(call, invoke.ReturnType);
            Delegate result = Expression.Lambda(
                delegateType, body, zoneParameter).Compile();

            NativeStatusModifierDelegates[cacheKey] = result;
            return result;
        }

        private static Delegate CreateCombinedStatusModifierDelegate(
            Type delegateType, Delegate original, Delegate added)
        {
            MethodInfo invoke = delegateType.GetMethod("Invoke")
                ?? throw new MissingMethodException(delegateType.FullName, "Invoke");
            ParameterInfo[] invokeParameters = invoke.GetParameters();
            if (invokeParameters.Length != 1)
                throw new InvalidOperationException(
                    $"Unexpected attack modifier delegate signature: {delegateType.FullName}");

            ParameterExpression zoneParameter = Expression.Parameter(
                invokeParameters[0].ParameterType, "zone");
            MethodInfo combine = typeof(TerraTCGBridge).GetMethod(
                nameof(CombineNativeStatusModifierLists), StaticFlags)
                ?? throw new MissingMethodException(
                    typeof(TerraTCGBridge).FullName, nameof(CombineNativeStatusModifierLists));

            Expression call = Expression.Call(
                combine,
                Expression.Convert(zoneParameter, typeof(object)),
                Expression.Constant(original, typeof(Delegate)),
                Expression.Constant(added, typeof(Delegate)));
            Expression body = Expression.Convert(call, invoke.ReturnType);
            return Expression.Lambda(delegateType, body, zoneParameter).Compile();
        }

        private static object CreateNativeStatusModifierList(object zone, string modifierName)
        {
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier",
                throwOnError: true);

            Type listType = typeof(List<>).MakeGenericType(modifierInterface);
            IList modifiers = (IList)Activator.CreateInstance(listType);

            Type modifierType = _terraTCG.Code.GetType(
                $"TerraTCG.Common.GameSystem.GameState.Modifiers.{modifierName}",
                throwOnError: true);

            // Poison and Bleeding are statuses, not stacking damage buffs.
            // Avoid applying duplicate copies of either status to the same target.
            if (modifierName is "PoisonModifier" or "BleedModifier")
            {
                object placedCard = GetValue(zone, "PlacedCard");

                if (GetValue(placedCard, "CardModifiers") is IEnumerable existingModifiers &&
                    existingModifiers.Cast<object>().Any(existingModifier =>
                        existingModifier != null &&
                        modifierType.IsInstanceOfType(existingModifier)))
                {
                    return modifiers;
                }
            }

            if (string.Equals(modifierName, "BleedModifier", StringComparison.Ordinal))
            {
                // BleedModifier requires an amount and an optional removal-event list.
                // A null removal list makes the native Bleeding status persist until cleansed.
                return CreateBleedModifierList(zone);
            }

            object modifier = Activator.CreateInstance(modifierType, nonPublic: true)
                ?? throw new InvalidOperationException(
                    $"Could not create TerraTCG status modifier '{modifierName}'.");

            modifiers.Add(modifier);
            return modifiers;
        }

        private static object CombineNativeStatusModifierLists(
            object zone, Delegate original, Delegate added)
        {
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier",
                throwOnError: true);
            Type listType = typeof(List<>).MakeGenericType(modifierInterface);
            IList combined = original?.DynamicInvoke(zone) as IList
                ?? (IList)Activator.CreateInstance(listType);

            if (added?.DynamicInvoke(zone) is IEnumerable addedModifiers)
            {
                foreach (object modifier in addedModifiers)
                    if (modifier != null)
                        combined.Add(modifier);
            }

            return combined;
        }

        private static Delegate CreateOneDamageImmunityFactory()
        {
            Type modifierType = GetOneDamageImmunityModifierType();
            Type factoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            MethodInfo factoryMethod = modifierType.GetMethod("CreateModifierList", StaticFlags)
                ?? throw new MissingMethodException(modifierType.FullName, "CreateModifierList");
            return Delegate.CreateDelegate(factoryType, factoryMethod);
        }

        /// <summary>
        /// TerraTCG's ICardModifier interface is internal. Build a tiny runtime
        /// implementation that can legally implement that interface and zero an
        /// incoming Attack only when its computed damage is exactly one.
        /// </summary>
        private static Type GetOneDamageImmunityModifierType()
        {
            if (_oneDamageImmunityModifierType != null)
                return _oneDamageImmunityModifierType;

            Assembly terraAssembly = _terraTCG.Code;
            AssemblyName dynamicAssemblyName = new($"{_addon.Name}.RuntimeModifiers");
            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
                dynamicAssemblyName,
                AssemblyBuilderAccess.Run);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule(dynamicAssemblyName.Name);

            Type ignoreAccessChecksAttribute = DefineIgnoreAccessChecksToAttribute(moduleBuilder);
            ConstructorInfo ignoreAccessChecksConstructor = ignoreAccessChecksAttribute.GetConstructor([typeof(string)]);
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreAccessChecksConstructor,
                [terraAssembly.GetName().Name]));

            Type modifierInterface = terraAssembly.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier",
                throwOnError: true);
            Type attackType = terraAssembly.GetType(
                "TerraTCG.Common.GameSystem.GameState.Attack",
                throwOnError: true);
            Type zoneType = terraAssembly.GetType(
                "TerraTCG.Common.GameSystem.GameState.Zone",
                throwOnError: true);

            TypeBuilder typeBuilder = moduleBuilder.DefineType(
                "TerraTCGAddon.Runtime.OneDamageImmunityModifier",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            typeBuilder.AddInterfaceImplementation(modifierInterface);
            ConstructorBuilder modifierConstructor = typeBuilder.DefineDefaultConstructor(MethodAttributes.Public);

            Type modifierListType = typeof(List<>).MakeGenericType(modifierInterface);
            ConstructorInfo listConstructor = modifierListType.GetConstructor(Type.EmptyTypes);
            MethodInfo addMethod = modifierListType.GetMethod("Add", [modifierInterface]);
            MethodBuilder createModifierList = typeBuilder.DefineMethod(
                "CreateModifierList",
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
                modifierListType,
                Type.EmptyTypes);
            ILGenerator factoryIl = createModifierList.GetILGenerator();
            factoryIl.Emit(OpCodes.Newobj, listConstructor);
            factoryIl.Emit(OpCodes.Dup);
            factoryIl.Emit(OpCodes.Newobj, modifierConstructor);
            factoryIl.Emit(OpCodes.Callvirt, addMethod);
            factoryIl.Emit(OpCodes.Ret);

            MethodBuilder modifyIncomingAttack = typeBuilder.DefineMethod(
                "ModifyIncomingAttack",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(void),
                [attackType.MakeByRefType(), zoneType, zoneType]);

            PropertyInfo damageProperty = attackType.GetProperty("Damage", InstanceFlags)
                ?? throw new MissingMemberException(attackType.FullName, "Damage");
            MethodInfo getDamage = damageProperty.GetMethod
                ?? throw new MissingMethodException(attackType.FullName, "get_Damage");
            MethodInfo setDamage = damageProperty.SetMethod
                ?? throw new MissingMethodException(attackType.FullName, "set_Damage");

            ILGenerator il = modifyIncomingAttack.GetILGenerator();
            Label done = il.DefineLabel();
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, getDamage);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Bne_Un_S, done);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Call, setDamage);
            il.MarkLabel(done);
            il.Emit(OpCodes.Ret);

            MethodInfo interfaceMethod = modifierInterface.GetMethod("ModifyIncomingAttack", InstanceFlags)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ModifyIncomingAttack");
            typeBuilder.DefineMethodOverride(modifyIncomingAttack, interfaceMethod);

            _oneDamageImmunityModifierType = typeBuilder.CreateType()
                ?? throw new TypeLoadException("Could not create Blue-Eyes' damage-immunity modifier.");
            return _oneDamageImmunityModifierType;
        }

        private static Type DefineIgnoreAccessChecksToAttribute(ModuleBuilder moduleBuilder)
        {
            TypeBuilder attributeBuilder = moduleBuilder.DefineType(
                "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed,
                typeof(Attribute));

            PropertyInfo allowMultipleProperty = typeof(AttributeUsageAttribute).GetProperty("AllowMultiple");
            ConstructorInfo attributeUsageConstructor = typeof(AttributeUsageAttribute).GetConstructor([typeof(AttributeTargets)]);
            attributeBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                attributeUsageConstructor,
                [AttributeTargets.Assembly],
                [allowMultipleProperty],
                [true]));

            FieldBuilder assemblyNameField = attributeBuilder.DefineField(
                "_assemblyName",
                typeof(string),
                FieldAttributes.Private | FieldAttributes.InitOnly);
            PropertyBuilder assemblyNameProperty = attributeBuilder.DefineProperty(
                "AssemblyName",
                PropertyAttributes.None,
                typeof(string),
                Type.EmptyTypes);
            MethodBuilder getAssemblyName = attributeBuilder.DefineMethod(
                "get_AssemblyName",
                MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
                typeof(string),
                Type.EmptyTypes);
            ILGenerator getterIl = getAssemblyName.GetILGenerator();
            getterIl.Emit(OpCodes.Ldarg_0);
            getterIl.Emit(OpCodes.Ldfld, assemblyNameField);
            getterIl.Emit(OpCodes.Ret);
            assemblyNameProperty.SetGetMethod(getAssemblyName);

            ConstructorInfo attributeConstructor = typeof(Attribute).GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                Type.EmptyTypes,
                modifiers: null);

            ConstructorBuilder constructor = attributeBuilder.DefineConstructor(
                MethodAttributes.Public,
                CallingConventions.Standard,
                [typeof(string)]);
            ILGenerator il = constructor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, attributeConstructor);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, assemblyNameField);
            il.Emit(OpCodes.Ret);

            return attributeBuilder.CreateType()
                ?? throw new TypeLoadException("Could not create the runtime access-check attribute.");
        }

        private sealed record FusionMaterialMatch(
            CardDefinition FusionDefinition,
            object MaterialAZone,
            object MaterialBZone,
            string MaterialBName,
            object MaterialCZone,
            string MaterialCName);

        private static bool IsBlueEyesUltimateDragonUnlocked()
        {
            if (Main.dedServ || Main.LocalPlayer == null || !Main.LocalPlayer.active)
                return false;
            return Main.LocalPlayer.GetModPlayer<TCGPlayer>().BlueEyesUltimateDragonUnlocked;
        }

        private static bool TryFindFusionMaterials(
            object player,
            object selectedZone,
            string selectedCardName,
            string fusionCategory,
            out CardDefinition fusionDefinition,
            out object materialAZone,
            out object materialBZone,
            out string materialBName,
            out object materialCZone,
            out string materialCName,
            object requiredSourceZone = null)
        {
            fusionDefinition = null;
            materialAZone = null;
            materialBZone = null;
            materialBName = null;
            materialCZone = null;
            materialCName = null;

            if (player == null)
                return false;

            object field = GetValue(player, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return false;

            var matches = new List<FusionMaterialMatch>();
            foreach (CardDefinition fusion in Definitions.Where(definition =>
                (!string.IsNullOrWhiteSpace(definition.FusionMaterialA) || definition.FusionMaterialAAnyGaia) &&
                GetFusionMaterialBNames(definition).Length > 0 &&
                MatchesFusionCategory(definition, fusionCategory) &&
                (definition.Name != "BlueEyesUltimateDragon" || IsBlueEyesUltimateDragonUnlocked())))
            {
                string[] materialBOptions = GetFusionMaterialBNames(fusion);
                foreach (object firstZone in zones)
                {
                    string firstCardName = GetPlacedCardName(firstZone);
                    bool firstMatches = fusion.FusionMaterialAAnyGaia
                        ? IsGaiaCreatureName(firstCardName)
                        : IsFusionMaterialName(firstCardName, fusion.FusionMaterialA);
                    if (!firstMatches)
                        continue;

                    foreach (object secondZone in zones)
                    {
                        if (ReferenceEquals(firstZone, secondZone))
                            continue;

                        string secondCardName = GetPlacedCardName(secondZone);
                        string matchedB = materialBOptions.FirstOrDefault(option =>
                            IsFusionMaterialName(secondCardName, option));
                        if (matchedB == null)
                            continue;

                        IEnumerable<object> thirdCandidates = fusion.FusionMaterialCAnyDragon
                            ? zones.Cast<object>().Where(zone =>
                                !ReferenceEquals(zone, firstZone) && !ReferenceEquals(zone, secondZone) &&
                                IsDragonCreature(zone))
                            : new object[] { null };

                        foreach (object thirdZone in thirdCandidates)
                        {
                            string thirdName = thirdZone == null ? null : GetPlacedCardName(thirdZone);
                            if (fusion.FusionMaterialCAnyDragon && string.IsNullOrWhiteSpace(thirdName))
                                continue;

                            // A source-bound Fusion skill may only consume a pair that
                            // includes the skill's caster. No existing source-bound skill
                            // uses a third material, but this check safely supports it.
                            if (requiredSourceZone != null &&
                                !ReferenceEquals(requiredSourceZone, firstZone) &&
                                !ReferenceEquals(requiredSourceZone, secondZone) &&
                                !ReferenceEquals(requiredSourceZone, thirdZone))
                                continue;

                            bool selectedMaterialMatches =
                                selectedZone == null && string.IsNullOrWhiteSpace(selectedCardName) ||
                                selectedZone != null && (ReferenceEquals(selectedZone, firstZone) ||
                                    ReferenceEquals(selectedZone, secondZone) || ReferenceEquals(selectedZone, thirdZone)) ||
                                selectedZone == null && !string.IsNullOrWhiteSpace(selectedCardName) &&
                                    (IsFusionMaterialName(selectedCardName, firstCardName) ||
                                     IsFusionMaterialName(selectedCardName, secondCardName) ||
                                     IsFusionMaterialName(selectedCardName, thirdName));
                            if (!selectedMaterialMatches)
                                continue;

                            matches.Add(new FusionMaterialMatch(
                                fusion, firstZone, secondZone, matchedB, thirdZone, thirdName));
                        }
                    }
                }
            }

            if (matches.Count == 0)
                return false;

            // A Fusion may have several valid material combinations. Treat every
            // result as one candidate and pick one of its legal combinations randomly.
            List<FusionMaterialMatch> oneMatchPerFusion = matches
                .GroupBy(match => match.FusionDefinition.Name, StringComparer.Ordinal)
                .Select(group =>
                {
                    List<FusionMaterialMatch> choices = group.ToList();
                    return choices[Main.rand.Next(choices.Count)];
                })
                .ToList();

            int bestPreference = oneMatchPerFusion.Max(match =>
                FusionPreferenceStore.GetPreference(match.FusionDefinition.Name));
            List<FusionMaterialMatch> preferredMatches = oneMatchPerFusion
                .Where(match => FusionPreferenceStore.GetPreference(match.FusionDefinition.Name) == bestPreference)
                .ToList();
            FusionMaterialMatch selected = preferredMatches[Main.rand.Next(preferredMatches.Count)];

            fusionDefinition = selected.FusionDefinition;
            materialAZone = selected.MaterialAZone;
            materialBZone = selected.MaterialBZone;
            materialBName = selected.MaterialBName;
            materialCZone = selected.MaterialCZone;
            materialCName = selected.MaterialCName;
            return true;
        }

        private static bool MatchesFusionCategory(CardDefinition fusion, string fusionCategory)
        {
            if (string.IsNullOrWhiteSpace(fusionCategory))
                return true;

            if (string.Equals(fusionCategory, "GAIA", StringComparison.Ordinal))
                return string.Equals(fusion.FusionCategory, "GAIA", StringComparison.Ordinal) &&
                    fusion.IsGaiaCreature;

            if (string.Equals(fusionCategory, "GAIA_OR_RELATED", StringComparison.Ordinal))
                return (string.Equals(fusion.FusionCategory, "GAIA", StringComparison.Ordinal) &&
                        fusion.IsGaiaCreature) ||
                    string.Equals(fusion.FusionCategory, "GAIA_RELATED", StringComparison.Ordinal);

            return string.Equals(fusion.FusionCategory, fusionCategory, StringComparison.Ordinal);
        }

        private static string[] GetFusionMaterialBNames(CardDefinition fusion)
        {
            if (fusion == null)
                return Array.Empty<string>();

            if (fusion.FusionMaterialBAnyGaia || fusion.FusionMaterialBAnyDragon ||
                fusion.FusionMaterialBAnyExpert || fusion.FusionMaterialBAnyCreature)
            {
                return Definitions.Where(definition =>
                        (fusion.FusionMaterialBMayMatchA ||
                            !string.Equals(definition.Name, fusion.FusionMaterialA, StringComparison.Ordinal)) &&
                        !string.Equals(definition.Name, fusion.Name, StringComparison.Ordinal) &&
                        (fusion.FusionMaterialBAnyCreature &&
                            string.Equals(definition.CardType, "CREATURE", StringComparison.Ordinal) ||
                         fusion.FusionMaterialBAnyGaia && definition.IsGaiaCreature ||
                         fusion.FusionMaterialBAnyDragon &&
                            (definition.CustomSubtypes ?? Array.Empty<string>()).Contains("Dragon", StringComparer.OrdinalIgnoreCase) ||
                         fusion.FusionMaterialBAnyExpert &&
                            (definition.Subtypes ?? Array.Empty<string>()).Contains("EXPERT", StringComparer.OrdinalIgnoreCase)))
                    .Select(definition => definition.Name)
                    .ToArray();
            }

            return fusion.FusionMaterialBOptions ?? Array.Empty<string>();
        }

        private static bool HasAvailableFusion(
            object player, string fusionCategory = null, object requiredSourceZone = null)
        {
            return TryFindFusionMaterials(player, null, null, fusionCategory,
                out _, out _, out _, out _, out _, out _, requiredSourceZone);
        }

        private static bool CanFuseUsingTargetName(
            object player, string targetCreatureName, string fusionCategory, object requiredSourceZone = null)
        {
            return !string.IsNullOrWhiteSpace(targetCreatureName) &&
                TryFindFusionMaterials(player, null, targetCreatureName, fusionCategory,
                    out _, out _, out _, out _, out _, out _, requiredSourceZone);
        }

        private static bool HasAvailableGaiaTarget(object gamePlayer)
        {
            if (gamePlayer == null || GetValue(GetValue(gamePlayer, "Field"), "Zones") is not IList zones)
                return false;
            return zones.Cast<object>().Any(zone => IsGaiaCreatureName(GetPlacedCardName(zone)));
        }

        private static bool IsFusionMaterialName(string actualName, string expectedName)
        {
            if (string.IsNullOrWhiteSpace(actualName))
                return false;

            if (string.Equals(actualName, expectedName, StringComparison.OrdinalIgnoreCase))
                return true;

            string normalizedActual = new(actualName.Where(char.IsLetterOrDigit).ToArray());
            string normalizedExpected = new(expectedName.Where(char.IsLetterOrDigit).ToArray());
            return string.Equals(normalizedActual, normalizedExpected, StringComparison.OrdinalIgnoreCase);
        }

        private static void ShowMaxPackWarning(Player player, int packCardCount)
        {
            // Terraria can call item-use hooks repeatedly while a key is held.
            // Show this message once while the collection remains capped, then
            // allow it again only after the player successfully opens another pack.
            if (_hasShownMaxPackWarning)
                return;

            _hasShownMaxPackWarning = true;
            Main.NewText($"You already own the maximum of 2 copies of all {packCardCount} cards in this pack. The pack was not consumed.", Color.Orange);
        }

        private static Delegate CreateNoOpDrawZoneNpcDelegate()
        {
            Type delegateType = GetProperty(_cardType, "DrawZoneNPC").PropertyType;
            MethodInfo invoke = delegateType.GetMethod("Invoke")
                ?? throw new MissingMethodException(delegateType.FullName, "Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            return Expression.Lambda(delegateType, Expression.Empty(), parameters).Compile();
        }

        private static void ApplyDarkMagicianSkill(object gamePlayer, object sourceZone, object unusedTargetZone)
        {
            if (gamePlayer == null)
                return;

            object opponent = GetValue(gamePlayer, "Opponent");
            object field = GetValue(opponent, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return;

            // TerraTCG's native target actions only expose friendly-zone targeting.
            // To let Dark Magician reach either enemy row without another custom
            // runtime action, Dark Burst automatically strikes the occupied enemy
            // zone with the lowest remaining health across all six zones.
            object targetZone = null;
            int lowestHealth = int.MaxValue;
            foreach (object zone in zones)
            {
                object placedCard = GetValue(zone, "PlacedCard");
                if (placedCard == null)
                    continue;

                int health = Convert.ToInt32(GetValue(placedCard, "CurrentHealth"));
                if (health <= 0 || health >= lowestHealth)
                    continue;

                lowestHealth = health;
                targetZone = zone;
            }

            if (targetZone != null)
                DamageZone(targetZone, 3);
        }

        private static void ApplyGaiaDragonRider(object gamePlayer, object sourceZone, object unusedTargetZone)
        {
            if (sourceZone == null || GetValue(sourceZone, "PlacedCard") is not object placedCard)
                return;

            int amount = HasCardOnFriendlyField(sourceZone, "CurseOfDragon") ? 2 : 1;
            AddTimedCardModifier(placedCard, "FlatDamageModifier", amount, "AFTER_ATTACK");
        }

        private static void ApplySuperQuantBLayerSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            const int skillCost = 1;

            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                !ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")))
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            object targetPlacedCard = GetValue(targetZone, "PlacedCard");
            if (targetPlacedCard == null || GetValue(targetPlacedCard, "CardModifiers") is not IList modifiers)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            try
            {
                object sourcePlacedCard = GetValue(sourceZone, "PlacedCard");
                object sourceCard = GetValue(sourcePlacedCard, "Template");
                Type freezingType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Modifiers.FreezingModifier",
                    throwOnError: true);

                // Reapplying Psy-Layer refreshes the duration instead of stacking
                // multiple Freezing effects on the same friendly card.
                for (int index = modifiers.Count - 1; index >= 0; index--)
                {
                    object existing = modifiers[index];
                    if (existing != null && freezingType.IsInstanceOfType(existing))
                        modifiers.RemoveAt(index);
                }

                Type gameEventType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent",
                    throwOnError: true);
                Type eventListType = typeof(List<>).MakeGenericType(gameEventType);
                IList removeOn = (IList)Activator.CreateInstance(eventListType);
                removeOn.Add(Enum.Parse(gameEventType, "END_TURN"));

                ConstructorInfo constructor = freezingType.GetConstructors(InstanceFlags)
                    .First(candidate =>
                    {
                        ParameterInfo[] parameters = candidate.GetParameters();
                        return parameters.Length == 3 &&
                            parameters[0].ParameterType == typeof(int) &&
                            parameters[1].ParameterType == eventListType &&
                            parameters[2].ParameterType == typeof(bool);
                    });

                // Native FreezingModifier with removeOnMyTurn=false remains through
                // the card controller's current turn and the opponent's next turn,
                // then expires at that opponent turn's END_TURN (two turn periods).
                object freezing = constructor.Invoke([1, removeOn, false]);
                if (sourceCard != null)
                {
                    SetValue(freezing, "SourceCard", sourceCard);
                    object texture = GetValue(sourceCard, "Texture");
                    if (texture != null)
                        SetValue(freezing, "Texture", texture);
                }
                modifiers.Add(freezing);

                int currentHealth = Convert.ToInt32(GetValue(targetPlacedCard, "CurrentHealth") ?? 0);
                if (currentHealth <= 3)
                {
                    MethodInfo heal = targetPlacedCard.GetType().GetMethod(
                        "Heal", InstanceFlags, null, [typeof(int)], null)
                        ?? throw new MissingMethodException(targetPlacedCard.GetType().FullName, "Heal(int)");
                    heal.Invoke(targetPlacedCard, [3]);
                }
            }
            catch (Exception exception)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                _addon?.Logger.Warn(
                    $"Super Quant B. Layer's Psy-Layer failed: {exception.GetBaseException().Message}");
            }
        }

        private static void ApplySuperQuantGLayerSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            const int skillCost = 1;
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                !ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")))
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            object placedCard = GetValue(targetZone, "PlacedCard");
            object template = GetValue(placedCard, "Template");
            if (placedCard == null || template == null ||
                !string.Equals(GetValue(template, "CardType")?.ToString(), "CREATURE", StringComparison.Ordinal) ||
                GetValue(placedCard, "CardModifiers") is not IList modifiers)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            try
            {
                Type poisonType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Modifiers.PoisonModifier", throwOnError: true);
                int removed = 0;
                for (int index = modifiers.Count - 1; index >= 0; index--)
                {
                    object modifier = modifiers[index];
                    if (modifier != null && poisonType.IsInstanceOfType(modifier))
                    {
                        modifiers.RemoveAt(index);
                        removed++;
                    }
                }

                if (removed > 0)
                {
                    MethodInfo heal = placedCard.GetType().GetMethod(
                        "Heal", InstanceFlags, binder: null, types: new[] { typeof(int) }, modifiers: null)
                        ?? throw new MissingMethodException(placedCard.GetType().FullName, "Heal(int)");
                    heal.Invoke(placedCard, new object[] { 1 });
                    Main.NewText($"Removed Poison from {GetPlacedCardName(targetZone)} and restored 1 Health.", Color.LightGreen);
                }
                else
                {
                    Main.NewText($"{GetPlacedCardName(targetZone)} is not Poisoned.", Color.LightBlue);
                }
            }
            catch (Exception exception)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                _addon?.Logger.Warn($"Green Layer's Antidote Layer failed: {exception.GetBaseException().Message}");
            }
        }

        private static void ApplySuperQuantAlphanSkill(object gamePlayer)
        {
            const int skillCost = 2;
            if (gamePlayer == null)
                return;

            try
            {
                object deck = GetValue(gamePlayer, "Deck");
                object hand = GetValue(gamePlayer, "Hand");
                object collection = FindDeckCardCollection(deck);
                object zonesObject = GetValue(GetValue(gamePlayer, "Field"), "Zones");
                if (collection == null || hand == null || zonesObject is not IList zones)
                {
                    RefundSkillManaOnly(gamePlayer, skillCost);
                    return;
                }

                List<object> deckCards = EnumerateCards(collection);
                var handCandidates = deckCards
                    .Select((card, index) => (Card: card, Index: index, Name: GetCardName(card)))
                    .Where(entry => !string.IsNullOrWhiteSpace(entry.Name) &&
                        HasCustomSubtype(entry.Name, "Super Quant"))
                    .ToList();

                object[] emptyZones = zones.Cast<object>()
                    .Where(zone => GetValue(zone, "PlacedCard") == null)
                    .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index") ?? int.MaxValue))
                    .ToArray();

                var creatureCandidates = deckCards
                    .Select((card, index) => (Card: card, Index: index, Name: GetCardName(card)))
                    .Where(entry => !string.IsNullOrWhiteSpace(entry.Name) &&
                        HasCustomSubtype(entry.Name, "Super Quant") &&
                        !HasCustomSubtype(entry.Name, "Xyz") &&
                        !HasCustomSubtype(entry.Name, "Fusion") &&
                        Definitions.Any(definition => definition.Name == entry.Name && definition.CardType == "CREATURE"))
                    .ToList();

                // One distinct Super Quant card must remain in the deck after the
                // random hand search, and that remaining card must be a creature.
                var validHandCandidates = handCandidates
                    .Where(handEntry => creatureCandidates.Any(creatureEntry =>
                        creatureEntry.Index != handEntry.Index))
                    .ToList();
                if (validHandCandidates.Count == 0 || emptyZones.Length == 0)
                {
                    RefundSkillManaOnly(gamePlayer, skillCost);
                    Main.NewText("Alphan needs one Super Quant card to add to your hand, another Super Quant creature to summon, and an empty creature space.", Color.Orange);
                    return;
                }

                var selectedHand = validHandCandidates[Main.rand.Next(validHandCandidates.Count)];
                if (!TryRemoveCardFromCollection(collection, selectedHand.Card, selectedHand.Index))
                {
                    RefundSkillManaOnly(gamePlayer, skillCost);
                    return;
                }
                if (!TryAddCardToHand(hand, selectedHand.Card, gamePlayer, "SuperQuantAlphan"))
                {
                    TryInsertCardIntoCollection(collection, selectedHand.Card, selectedHand.Index);
                    RefundSkillManaOnly(gamePlayer, skillCost);
                    return;
                }

                // Re-read the deck after the first random card was moved to hand.
                deckCards = EnumerateCards(collection);
                creatureCandidates = deckCards
                    .Select((card, index) => (Card: card, Index: index, Name: GetCardName(card)))
                    .Where(entry => !string.IsNullOrWhiteSpace(entry.Name) &&
                        HasCustomSubtype(entry.Name, "Super Quant") &&
                        !HasCustomSubtype(entry.Name, "Xyz") &&
                        !HasCustomSubtype(entry.Name, "Fusion") &&
                        Definitions.Any(definition => definition.Name == entry.Name && definition.CardType == "CREATURE"))
                    .ToList();

                if (emptyZones.Length == 0 || creatureCandidates.Count == 0)
                {
                    Main.NewText("Alphan added a Super Quant card to your hand, but had no creature space or creature left to summon.", Color.LightBlue);
                    return;
                }

                var selectedCreature = creatureCandidates[Main.rand.Next(creatureCandidates.Count)];
                if (!TryRemoveCardFromCollection(collection, selectedCreature.Card, selectedCreature.Index))
                    return;

                try
                {
                    Type zoneType = _terraTCG.Code.GetType(
                        "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                    MethodInfo placeCard = zoneType.GetMethod(
                        "PlaceCard", InstanceFlags, null, [_cardType, typeof(int)], null)
                        ?? throw new MissingMethodException(zoneType.FullName, "PlaceCard(Card, int)");
                    Type fieldType = _terraTCG.Code.GetType(
                        "TerraTCG.Common.GameSystem.GameState.Field", throwOnError: true);
                    Type gameEventType = _terraTCG.Code.GetType(
                        "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
                    MethodInfo clearModifiers = fieldType.GetMethod(
                        "ClearModifiers", InstanceFlags, null,
                        [_gamePlayerType, zoneType, gameEventType], null)
                        ?? throw new MissingMethodException(fieldType.FullName, "ClearModifiers(GamePlayer, Zone, GameEvent)");

                    object destination = emptyZones[Main.rand.Next(emptyZones.Length)];
                    placeCard.Invoke(destination, [selectedCreature.Card, 0]);
                    object summoned = GetValue(destination, "PlacedCard");
                    if (summoned == null)
                    {
                        TryInsertCardIntoCollection(collection, selectedCreature.Card, selectedCreature.Index);
                        return;
                    }

                    QueuePlaceCardAnimation(destination, summoned);
                    clearModifiers.Invoke(GetValue(gamePlayer, "Field"),
                        [gamePlayer, destination, Enum.Parse(gameEventType, "CREATURE_ENTERED")]);
                }
                catch
                {
                    TryInsertCardIntoCollection(collection, selectedCreature.Card, selectedCreature.Index);
                    throw;
                }
            }
            catch (Exception exception)
            {
                // Alphan's skill is non-transactional if the hand-search already
                // succeeded; log the placement failure without breaking the duel.
                _addon?.Logger.Warn($"Alphan's Alpha Call failed: {exception.GetBaseException().Message}");
            }
        }

        private static void ApplySuperQuantMagnacarrierLayerXyz(object gamePlayer, object sourceZone, object targetZone)
        {
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                GetValue(sourceZone, "PlacedCard") == null ||
                !ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")))
                return;

            string targetName = GetPlacedCardName(targetZone);
            object targetPlaced = GetValue(targetZone, "PlacedCard");
            if (targetPlaced == null ||
                Convert.ToInt32(GetValue(targetPlaced, "CurrentHealth") ?? 0) <= 0)
            {
                Main.NewText("Choose a living Super Quant creature.", Color.Orange);
                return;
            }

            if (IsColoredMechBeast(targetName))
            {
                if (GetValue(GetValue(GetValue(targetZone, "Owner"), "Field"), "Zones") is not IList ownerZones)
                {
                    Main.NewText("Could not inspect the field for the four Mech Beasts.", Color.Orange);
                    return;
                }
                string[] requiredNames = GetColoredMechBeastNames();
                var materials = requiredNames.Select(name =>
                    ownerZones.Cast<object>().FirstOrDefault(zone =>
                        string.Equals(GetPlacedCardName(zone), name, StringComparison.Ordinal)))
                    .ToArray();
                if (materials.Any(material => material == null))
                {
                    Main.NewText("Great Magnus requires all four Colored Mech Beasts: Grampulse, Lusterrex, Magnaliger, and Aeroboros.", Color.Orange);
                    return;
                }

                if (!CompleteXyzSummon(targetZone, materials, "GreatKingMagnus"))
                    Main.NewText("Magnacarrier could not Fusion Summon Great Magnus.", Color.Orange);
                return;
            }

            if (!HasCustomSubtype(targetName, "Super Quant") ||
                HasCustomSubtype(targetName, "Xyz") || HasCustomSubtype(targetName, "Fusion") ||
                Convert.ToBoolean(GetValue(targetPlaced, "IsExerted") ?? true))
            {
                Main.NewText("Choose a ready, non-Xyz, non-Fusion Super Quant creature, or a Colored Mech Beast when all four are on the field.", Color.Orange);
                return;
            }

            string xyzName = GetSuperQuantXyzForColor(targetName);
            if (string.IsNullOrWhiteSpace(xyzName) || !RegisteredCards.ContainsKey(xyzName))
            {
                Main.NewText("That Super Quant creature has no matching color Xyz form.", Color.Orange);
                return;
            }

            if (!CompleteXyzSummon(targetZone, new[] { targetZone }, xyzName))
                _addon?.Logger.Warn($"Magnacarrier could not Xyz Summon {xyzName} from {targetName}.");
        }

        private static string[] GetColoredMechBeastNames() => new[]
        {
            "SuperQuantMechBeastGrampulse",
            "SuperQuantMechBeastLusterrex",
            "SuperQuantMechBeastMagnaliger",
            "SuperQuantMechBeastAeroboros"
        };

        private static bool IsColoredMechBeast(string cardName) =>
            GetColoredMechBeastNames().Contains(cardName, StringComparer.Ordinal);

        private static void ApplyGreatKingMagnusMechMaster(object gamePlayer)
        {
            const int skillCost = 1;
            object opponent = GetValue(gamePlayer, "Opponent");
            if (opponent == null || GetValue(GetValue(opponent, "Field"), "Zones") is not IList enemyZones)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            object weakestEnemy = enemyZones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") is object placed &&
                    Convert.ToInt32(GetValue(placed, "CurrentHealth") ?? 0) > 0)
                .OrderBy(zone => Convert.ToInt32(GetValue(GetValue(zone, "PlacedCard"), "CurrentHealth") ?? int.MaxValue))
                .ThenBy(zone => Convert.ToInt32(GetValue(zone, "Index") ?? int.MaxValue))
                .FirstOrDefault();
            if (weakestEnemy == null)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                Main.NewText("Mech Master needs an opposing creature to damage.", Color.Orange);
                return;
            }

            DamageZone(weakestEnemy, 5);
            Main.NewText("Mech Master dealt 5 damage.", Color.LightGreen);
        }

        private static string GetSuperQuantXyzForColor(string cardName)
        {
            if (HasCustomSubtype(cardName, "Water"))
                return "SuperQuantMechBeastGrampulse";
            if (HasCustomSubtype(cardName, "Light"))
                return "SuperQuantMechBeastLusterrex";
            if (HasCustomSubtype(cardName, "Fire"))
                return "SuperQuantMechBeastMagnaliger";
            if (HasCustomSubtype(cardName, "Wind"))
                return "SuperQuantMechBeastAeroboros";
            return null;
        }

        private static void ApplySuperQuantMagnacarrierSelectXyz(object gamePlayer, object sourceZone, object targetZone)
        {
            const int skillCost = 2;
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                !ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")) ||
                GetValue(targetZone, "PlacedCard") is not object targetPlacedCard ||
                Convert.ToInt32(GetValue(targetPlacedCard, "CurrentHealth") ?? 0) <= 0)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            string xyzName = GetRandomYMarkedXyzCreature();
            if (string.IsNullOrWhiteSpace(xyzName) || !IsRegisteredXyzCreature(xyzName))
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                Main.NewText("Mark at least one Xyz creature with Y in the Fusion Book's Xyz Creatures tab first.", Color.Orange);
                return;
            }

            int requiredHealth = GetOriginalCardHealth(targetZone);
            object owner = GetValue(targetZone, "Owner");
            object field = GetValue(owner, "Field");
            if (GetValue(field, "Zones") is not IList zones)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            object secondMaterial = zones.Cast<object>()
                .Where(zone => !ReferenceEquals(zone, targetZone) && !ReferenceEquals(zone, sourceZone) &&
                    GetValue(zone, "PlacedCard") is object candidatePlaced &&
                    Convert.ToInt32(GetValue(candidatePlaced, "CurrentHealth") ?? 0) > 0 &&
                    GetOriginalCardHealth(zone) == requiredHealth)
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index") ?? int.MaxValue))
                .FirstOrDefault();

            if (secondMaterial == null)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                Main.NewText($"Material Conversion needs another creature with {requiredHealth} original Health.", Color.Orange);
                return;
            }

            if (!CompleteXyzSummon(targetZone, new[] { targetZone, secondMaterial }, xyzName))
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                Main.NewText("Magnacarrier could not complete that Xyz Summon.", Color.Orange);
            }
        }

        private static void ApplySuperQuantMagnacarrierGreatKing(object gamePlayer, object sourceZone)
        {
            const int skillCost = 3;
            if (gamePlayer == null || sourceZone == null)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            object owner = GetValue(sourceZone, "Owner");
            object field = GetValue(owner, "Field");
            if (GetValue(field, "Zones") is not IList zones)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            string[] requiredNames =
            {
                "SuperQuantMechBeastGrampulse",
                "SuperQuantMechBeastLusterrex",
                "SuperQuantMechBeastMagnaliger",
                "SuperQuantMechBeastAeroboros"
            };
            var materials = new List<object>();
            foreach (string requiredName in requiredNames)
            {
                object match = zones.Cast<object>().FirstOrDefault(zone =>
                    GetValue(zone, "PlacedCard") != null &&
                    string.Equals(GetPlacedCardName(zone), requiredName, StringComparison.Ordinal));
                if (match == null)
                {
                    RefundSkillManaOnly(gamePlayer, skillCost);
                    Main.NewText("Great Magnas Fusion requires Grampulse, Lusterrex, Magnaliger, and Aeroboros.", Color.Orange);
                    return;
                }
                materials.Add(match);
            }

            if (!CompleteXyzSummon(materials[0], materials, "GreatKingMagnus"))
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                Main.NewText("Magnacarrier could not Fusion Summon Great Magnus.", Color.Orange);
            }
        }

        private static void ApplySuperQuantAeroborosEvasive(object gamePlayer, object sourceZone, object targetZone)
        {
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                !string.Equals(GetPlacedCardName(sourceZone), "SuperQuantMechBeastAeroboros", StringComparison.Ordinal) ||
                GetValue(targetZone, "PlacedCard") is not object targetPlaced ||
                GetValue(targetPlaced, "CardModifiers") is not IList targetModifiers)
                return;

            try
            {
                if (!HasNativeModifier(targetZone, "EvasiveModifier"))
                {
                    targetModifiers.Add(CreateNativeKeywordModifier(
                        "EvasiveModifier", "SuperQuantMechBeastAeroboros"));
                    AeroborosGrantedEvasiveZones.Add(targetZone);
                }

                // Aeroboros already has permanent Evasive and poison-on-battle
                // from its native tracker. Other targets receive a two-turn tracker.
                if (!string.Equals(GetPlacedCardName(targetZone), "SuperQuantMechBeastAeroboros", StringComparison.Ordinal))
                {
                    // Refresh an existing grant instead of stacking another Evasive
                    // modifier/tracker on the same placed copy.
                    AeroborosBattlePoisonTurnsByZone[targetZone] = 2;
                    if (AeroborosBattleTrackerZones.Add(targetZone))
                    {
                        targetModifiers.Add(Activator.CreateInstance(
                            GetFusionDeathTrackerModifierType(), ["SuperQuantAeroborosTemporary"]));
                    }
                }

                Main.NewText(
                    $"{GetPlacedCardName(targetZone)} gains Evasive and poisons creatures it battles for 2 turns.",
                    Color.LightGreen);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Aeroboros' temporary Evasive effect failed: {exception.GetBaseException().Message}");
            }
        }

        private static void ApplySuperQuantLusterrexSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            const int skillCost = 1;
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                !string.Equals(GetPlacedCardName(sourceZone), "SuperQuantMechBeastLusterrex", StringComparison.Ordinal) ||
                GetValue(targetZone, "PlacedCard") is not object targetPlaced ||
                ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")))
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            int currentHealth = Convert.ToInt32(GetValue(targetPlaced, "CurrentHealth") ?? 0);
            if (currentHealth <= 1)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                Main.NewText("Lusterrex cannot target a creature with 1 Health or less.", Color.Orange);
                return;
            }

            object originalTemplateForRollback = null;
            object temporaryTracker = null;
            IList targetModifiers = null;
            bool changedTemplate = false;
            bool hadPreviousDuration = LusterrexSilenceTurnsByZone.TryGetValue(targetZone, out int previousDuration);
            try
            {
                if (!LusterrexOriginalTemplatesByZone.ContainsKey(targetZone))
                {
                    originalTemplateForRollback = GetValue(targetPlaced, "Template");
                    if (originalTemplateForRollback == null)
                        throw new InvalidOperationException("The target has no card template.");

                    PropertyInfo skillsProperty = originalTemplateForRollback.GetType().GetProperty(
                        "Skills", InstanceFlags | StaticFlags)
                        ?? throw new MissingMemberException(originalTemplateForRollback.GetType().FullName, "Skills");
                    object emptySkills = Activator.CreateInstance(skillsProperty.PropertyType)
                        ?? throw new InvalidOperationException("Could not create an empty Skills list.");
                    if (emptySkills is not IList)
                        throw new InvalidOperationException("The target's Skills collection is not a mutable list.");

                    MethodInfo cloneMethod = typeof(object).GetMethod(
                        "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new MissingMethodException(typeof(object).FullName, "MemberwiseClone");
                    object privateTemplate = cloneMethod.Invoke(originalTemplateForRollback, null)
                        ?? throw new InvalidOperationException("Could not clone the target card template.");
                    skillsProperty.SetValue(privateTemplate, emptySkills);
                    SetValue(targetPlaced, "Template", privateTemplate);
                    changedTemplate = true;

                    targetModifiers = GetValue(targetPlaced, "CardModifiers") as IList
                        ?? throw new InvalidOperationException("Could not access the target's modifier list.");
                    temporaryTracker = Activator.CreateInstance(
                        GetFusionDeathTrackerModifierType(), ["SuperQuantLusterrexSilence"]);
                    targetModifiers.Add(temporaryTracker);
                    LusterrexOriginalTemplatesByZone[targetZone] = originalTemplateForRollback;
                }
                else
                {
                    targetModifiers = GetValue(targetPlaced, "CardModifiers") as IList;
                }

                int duration = GetXyzMaterialCount(sourceZone) >= 2 ? 3 : 2;
                LusterrexSilenceTurnsByZone[targetZone] = duration;
                DamageZone(targetZone, 1);
                Main.NewText(
                    $"Lusterrex reduced the target's Health by 1 and disabled its abilities for {duration} turns.",
                    Color.LightGreen);
            }
            catch (Exception exception)
            {
                if (changedTemplate)
                {
                    LusterrexOriginalTemplatesByZone.Remove(targetZone);
                    LusterrexSilenceTurnsByZone.Remove(targetZone);
                    if (temporaryTracker != null && targetModifiers != null)
                        targetModifiers.Remove(temporaryTracker);
                    if (GetValue(targetZone, "PlacedCard") == targetPlaced && originalTemplateForRollback != null)
                        SetValue(targetPlaced, "Template", originalTemplateForRollback);
                }
                else if (hadPreviousDuration)
                {
                    LusterrexSilenceTurnsByZone[targetZone] = previousDuration;
                }
                RefundSkillManaOnly(gamePlayer, skillCost);
                _addon?.Logger.Warn(
                    $"Lusterrex' Lightbind skill failed: {exception.GetBaseException().Message}");
            }
        }

        private static void ApplySuperQuantAlphancallAppeal(object gamePlayer, object sourceZone, object targetZone)
        {
            const int skillCost = 1;
            void ReturnSpellAndRefund(string message)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                AddCardToHand(gamePlayer, "AlphancallAppeal");
                if (!string.IsNullOrWhiteSpace(message))
                    Main.NewText(message, Color.Orange);
            }

            if (gamePlayer == null || targetZone == null ||
                GetValue(targetZone, "PlacedCard") is not object targetPlaced ||
                !ReferenceEquals(GetValue(targetZone, "Owner"), gamePlayer))
            {
                ReturnSpellAndRefund("Alphancall Appeal needs a creature you control.");
                return;
            }

            string xyzName = GetRandomYMarkedXyzCreature();
            if (string.IsNullOrWhiteSpace(xyzName) || !IsRegisteredXyzCreature(xyzName))
            {
                ReturnSpellAndRefund("Mark at least one Xyz creature with Y in the Fusion Book's Xyz Creatures tab first.");
                return;
            }

            int requiredHealth = GetOriginalCardHealth(targetZone);
            object field = GetValue(GetValue(targetZone, "Owner"), "Field");
            if (GetValue(field, "Zones") is not IList zones)
            {
                ReturnSpellAndRefund("Alphancall Appeal could not read your field.");
                return;
            }

            object secondMaterial = zones.Cast<object>()
                .Where(zone => !ReferenceEquals(zone, targetZone) &&
                    (sourceZone == null || !ReferenceEquals(zone, sourceZone)) &&
                    GetValue(zone, "PlacedCard") is object candidatePlaced &&
                    Convert.ToInt32(GetValue(candidatePlaced, "CurrentHealth") ?? 0) > 0 &&
                    GetOriginalCardHealth(zone) == requiredHealth)
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index") ?? int.MaxValue))
                .FirstOrDefault();

            if (secondMaterial == null)
            {
                ReturnSpellAndRefund(
                    $"Alphancall Appeal needs another creature you control with {requiredHealth} original Health.");
                return;
            }

            // This spell always counts exactly two Xyz materials, even when one of
            // the chosen placed cards already carries an older Xyz material stack.
            if (!CompleteXyzSummon(targetZone, new[] { targetZone, secondMaterial }, xyzName,
                    materialCountOverride: 2))
            {
                ReturnSpellAndRefund("Alphancall Appeal could not complete that Xyz Summon.");
            }
        }

        private static void ApplySuperQuantGrampulseSummonEffect(object sourceZone, int materialCount)
        {
            if (sourceZone == null)
                return;

            object owner = GetValue(sourceZone, "Owner");
            if (GetValue(GetValue(owner, "Field"), "Zones") is IEnumerable friendlyZones)
            {
                object sourceCard = GetValue(GetValue(sourceZone, "PlacedCard"), "Template");
                foreach (object zone in friendlyZones)
                {
                    string name = GetPlacedCardName(zone);
                    if (GetValue(zone, "PlacedCard") == null ||
                        (!HasCustomSubtype(name, "Super Quant") && !HasCustomSubtype(name, "Psychic")))
                        continue;
                    ApplyFreezingToZone(zone, sourceCard);
                }
            }

            if (materialCount >= 2)
            {
                object opponent = GetValue(owner, "Opponent");
                if (GetValue(GetValue(opponent, "Field"), "Zones") is IEnumerable enemyZones)
                {
                    object strongestDefender = enemyZones.Cast<object>()
                        .Where(zone => GetValue(zone, "PlacedCard") != null &&
                            string.Equals(GetValue(zone, "Role")?.ToString(), "DEFENSE", StringComparison.Ordinal) &&
                            Convert.ToInt32(GetValue(GetValue(zone, "PlacedCard"), "CurrentHealth") ?? 0) > 0)
                        .OrderByDescending(GetPrintedAttackDamage)
                        .FirstOrDefault();
                    if (strongestDefender != null)
                        DamageZone(strongestDefender, 5);
                }
            }
        }

        private static void ApplyFreezingToZone(object targetZone, object sourceCard)
        {
            object placedCard = GetValue(targetZone, "PlacedCard");
            if (placedCard == null || GetValue(placedCard, "CardModifiers") is not IList modifiers)
                return;

            Type freezingType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.FreezingModifier", throwOnError: true);
            for (int index = modifiers.Count - 1; index >= 0; index--)
            {
                object existing = modifiers[index];
                if (existing != null && freezingType.IsInstanceOfType(existing))
                    modifiers.RemoveAt(index);
            }

            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
            Type eventListType = typeof(List<>).MakeGenericType(gameEventType);
            IList removeOn = (IList)Activator.CreateInstance(eventListType);
            removeOn.Add(Enum.Parse(gameEventType, "END_TURN"));

            ConstructorInfo constructor = freezingType.GetConstructors(InstanceFlags)
                .First(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 3 && parameters[0].ParameterType == typeof(int) &&
                        parameters[1].ParameterType == eventListType && parameters[2].ParameterType == typeof(bool);
                });
            object freezing = constructor.Invoke([1, removeOn, false]);
            if (sourceCard != null)
            {
                SetValue(freezing, "SourceCard", sourceCard);
                object texture = GetValue(sourceCard, "Texture");
                if (texture != null)
                    SetValue(freezing, "Texture", texture);
            }
            modifiers.Add(freezing);
        }

        private static void ApplySuperQuantMagnaligerSummonEffect(object sourceZone, int materialCount)
        {
            if (sourceZone == null)
                return;

            object owner = GetValue(sourceZone, "Owner");
            if (GetValue(GetValue(owner, "Field"), "Zones") is IEnumerable friendlyZones)
            {
                foreach (object zone in friendlyZones)
                {
                    string name = GetPlacedCardName(zone);
                    object placed = GetValue(zone, "PlacedCard");
                    if (placed == null ||
                        (!HasCustomSubtype(name, "Super Quant") && !HasCustomSubtype(name, "Warrior")))
                        continue;
                    AddPermanentFlatDamageModifier(placed, 1);
                }
            }

            if (materialCount >= 2)
            {
                object opponent = GetValue(owner, "Opponent");
                object[][] fields =
                {
                    GetValue(GetValue(owner, "Field"), "Zones") is IEnumerable ownZones
                        ? ownZones.Cast<object>().ToArray() : Array.Empty<object>(),
                    GetValue(GetValue(opponent, "Field"), "Zones") is IEnumerable enemyZones
                        ? enemyZones.Cast<object>().ToArray() : Array.Empty<object>()
                };

                foreach (object[] fieldZones in fields)
                foreach (object zone in fieldZones)
                {
                    if (GetValue(zone, "PlacedCard") == null ||
                        !string.Equals(GetValue(zone, "Role")?.ToString(), "OFFENSE", StringComparison.Ordinal))
                        continue;

                    if (CreateNativeStatusModifierList(zone, "BleedModifier") is IEnumerable statusModifiers &&
                        GetValue(GetValue(zone, "PlacedCard"), "CardModifiers") is IList cardModifiers)
                    {
                        foreach (object modifier in statusModifiers)
                            if (modifier != null)
                                cardModifiers.Add(modifier);
                    }
                }
            }
        }

        private static void ProcessDeferredSuperQuantTimedEffects()
        {
            foreach (object zone in PendingAeroborosEvasiveRemovals.ToArray())
            {
                PendingAeroborosEvasiveRemovals.Remove(zone);
                if (AeroborosGrantedEvasiveZones.Remove(zone) &&
                    !string.Equals(GetPlacedCardName(zone), "SuperQuantMechBeastAeroboros", StringComparison.Ordinal))
                {
                    RemoveNativeModifierFromZone(zone, "EvasiveModifier");
                }
                AeroborosBattleTrackerZones.Remove(zone);
            }

            foreach (object zone in PendingLusterrexSkillRestores.ToArray())
            {
                PendingLusterrexSkillRestores.Remove(zone);
                if (!LusterrexOriginalTemplatesByZone.Remove(zone, out object originalTemplate))
                    continue;
                object placedCard = GetValue(zone, "PlacedCard");
                if (placedCard != null)
                    SetValue(placedCard, "Template", originalTemplate);
            }
        }

        private static void RemoveNativeModifierFromZone(object zone, string modifierName)
        {
            object placed = GetValue(zone, "PlacedCard");
            if (placed == null || GetValue(placed, "CardModifiers") is not IList modifiers)
                return;
            for (int index = modifiers.Count - 1; index >= 0; index--)
            {
                object modifier = modifiers[index];
                if (modifier != null && string.Equals(modifier.GetType().Name, modifierName, StringComparison.Ordinal))
                    modifiers.RemoveAt(index);
            }
        }

        private static void ClearSuperQuantTemporaryStateForZone(object zone)
        {
            if (zone == null)
                return;
            AeroborosBattlePoisonTurnsByZone.Remove(zone);
            AeroborosBattleTrackerZones.Remove(zone);
            AeroborosGrantedEvasiveZones.Remove(zone);
            PendingAeroborosEvasiveRemovals.Remove(zone);
            LusterrexSilenceTurnsByZone.Remove(zone);
            LusterrexOriginalTemplatesByZone.Remove(zone);
            PendingLusterrexSkillRestores.Remove(zone);
        }

        private static void ApplyCastelSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            const int skillCost = 1;
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                !string.Equals(GetPlacedCardName(sourceZone), "Castel", StringComparison.Ordinal) ||
                GetValue(sourceZone, "PlacedCard") == null || GetValue(targetZone, "PlacedCard") == null ||
                ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")) ||
                !string.Equals(GetValue(targetZone, "Role")?.ToString(), "DEFENSE", StringComparison.Ordinal))
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                return;
            }

            int remainingMaterials = GetXyzMaterialCount(sourceZone);
            if (remainingMaterials <= 0)
            {
                RefundSkillManaOnly(gamePlayer, skillCost);
                Main.NewText("Castel has no Xyz Materials remaining.", Color.Orange);
                return;
            }

            DamageZone(targetZone, 4);
            SetXyzMaterialCount(sourceZone, remainingMaterials - 1);
        }

        private static int GetXyzMaterialCount(object zone)
        {
            if (zone == null)
                return 0;
            if (XyzMaterialsByZone.TryGetValue(zone, out int zoneCount))
                return Math.Max(0, zoneCount);
            object placed = GetValue(zone, "PlacedCard");
            return placed != null && XyzMaterialsByPlacedCard.TryGetValue(placed, out int cardCount)
                ? Math.Max(0, cardCount) : 0;
        }

        private static void SetXyzMaterialCount(object zone, int count)
        {
            if (zone == null)
                return;
            count = Math.Max(0, count);
            object placed = GetValue(zone, "PlacedCard");
            if (placed == null)
                return;
            if (count == 0)
            {
                XyzMaterialsByZone.Remove(zone);
                XyzMaterialsByPlacedCard.Remove(placed);
            }
            else
            {
                XyzMaterialsByZone[zone] = count;
                XyzMaterialsByPlacedCard[placed] = count;
            }
        }

        private static int GetOriginalCardHealth(object zone)
        {
            string name = GetPlacedCardName(zone);
            CardDefinition definition = Definitions.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name, StringComparison.Ordinal));
            if (definition != null)
                return definition.MaxHealth;

            object placed = GetValue(zone, "PlacedCard");
            object template = GetValue(placed, "Template");
            return Convert.ToInt32(GetValue(template, "MaxHealth") ?? 0);
        }

        private static bool IsRegisteredXyzCreature(string cardName) =>
            Definitions.Any(definition =>
                string.Equals(definition.Name, cardName, StringComparison.Ordinal) &&
                (definition.CustomSubtypes ?? Array.Empty<string>()).Contains("Xyz", StringComparer.OrdinalIgnoreCase));

        private static bool CompleteXyzSummon(
            object destinationZone, IEnumerable materialZones, string resultCardName, int? materialCountOverride = null)
        {
            if (destinationZone == null || materialZones == null ||
                !RegisteredCards.TryGetValue(resultCardName ?? string.Empty, out object resultCard))
                return false;

            object[] materials = materialZones.Cast<object>()
                .Where(zone => zone != null)
                .Distinct()
                .ToArray();
            if (materials.Length == 0 || !materials.Any(zone => ReferenceEquals(zone, destinationZone)) ||
                materials.Any(zone => GetValue(zone, "PlacedCard") == null))
                return false;

            object owner = GetValue(destinationZone, "Owner");
            if (materials.Any(zone => !ReferenceEquals(GetValue(zone, "Owner"), owner)))
                return false;

            object destinationCard = GetValue(destinationZone, "PlacedCard");
            if (destinationCard == null)
                return false;

            int totalMaterials = materialCountOverride ?? (materials.Length + materials.Sum(GetXyzMaterialCount));
            totalMaterials = Math.Max(0, totalMaterials);
            MethodInfo promote = destinationZone.GetType().GetMethod("PromoteCard", InstanceFlags)
                ?? throw new MissingMethodException(destinationZone.GetType().FullName, "PromoteCard");
            Type removeAnimationType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.Drawing.Animations.RemoveCardAnimation", throwOnError: true);
            ConstructorInfo removeCtor = removeAnimationType.GetConstructors(InstanceFlags)
                .FirstOrDefault(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 1 && parameters[0].ParameterType.IsInstanceOfType(destinationCard);
                }) ?? throw new MissingMethodException(removeAnimationType.FullName, ".ctor(PlacedCard)");

            // Resolve all animation requirements before consuming anything. This
            // avoids silently deleting materials if the game version has changed.
            var consumed = materials.Where(zone => !ReferenceEquals(zone, destinationZone))
                .Select(zone => (Zone: zone, Card: GetValue(zone, "PlacedCard")))
                .ToArray();
            if (consumed.Any(entry => entry.Card == null))
                return false;
            if (consumed.Any(entry => entry.Zone.GetType().GetMethod("QueueAnimation", InstanceFlags) == null))
                return false;

            foreach (object zone in materials)
                ClearZoneAnimationQueue(zone);

            foreach ((object consumedZone, object consumedCard) in consumed)
            {
                ClearSuperQuantTemporaryStateForZone(consumedZone);
                ConstructorInfo constructor = removeAnimationType.GetConstructors(InstanceFlags)
                    .First(candidate =>
                    {
                        ParameterInfo[] parameters = candidate.GetParameters();
                        return parameters.Length == 1 && parameters[0].ParameterType.IsInstanceOfType(consumedCard);
                    });
                object removeAnimation = constructor.Invoke([consumedCard]);
                consumedZone.GetType().GetMethod("QueueAnimation", InstanceFlags)
                    .Invoke(consumedZone, [removeAnimation]);
                SetValue(consumedZone, "PlacedCard", null);
                FusionMaterialsByPlacedCard.Remove(consumedCard);
                FusionMaterialsByZone.Remove(consumedZone);
                XyzMaterialsByPlacedCard.Remove(consumedCard);
                XyzMaterialsByZone.Remove(consumedZone);
            }

            ClearSuperQuantTemporaryStateForZone(destinationZone);
            promote.Invoke(destinationZone, [resultCard]);
            object resultPlaced = GetValue(destinationZone, "PlacedCard");
            if (resultPlaced == null)
                return false;
            if (string.Equals(resultCardName, "GreatKingMagnus", StringComparison.Ordinal))
                TrackedGreatKingMagnusZones[destinationZone] = owner;

            object resultTemplate = GetValue(resultPlaced, "Template");
            int baseMaxHealth = Convert.ToInt32(GetValue(resultTemplate, "MaxHealth") ?? 0);
            int materialHealthBonus = IsRegisteredXyzCreature(resultCardName) ? totalMaterials * 2 : 0;
            if (materialHealthBonus > 0)
            {
                MethodInfo cloneTemplate = typeof(object).GetMethod(
                    "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(typeof(object).FullName, "MemberwiseClone");
                object privateTemplate = cloneTemplate.Invoke(resultTemplate, null)
                    ?? throw new InvalidOperationException("Could not clone the Xyz card template for its material Health bonus.");
                SetValue(privateTemplate, "MaxHealth", baseMaxHealth + materialHealthBonus);
                SetValue(resultPlaced, "Template", privateTemplate);
                resultTemplate = privateTemplate;
            }
            int maxHealth = Convert.ToInt32(GetValue(resultTemplate, "MaxHealth") ?? (baseMaxHealth + materialHealthBonus));
            SetValue(resultPlaced, "CurrentHealth", maxHealth);

            FusionMaterialsByPlacedCard.Remove(destinationCard);
            FusionMaterialsByZone.Remove(destinationZone);
            XyzMaterialsByPlacedCard.Remove(destinationCard);
            XyzMaterialsByZone.Remove(destinationZone);
            if (IsRegisteredXyzCreature(resultCardName))
            {
                // Only true Xyz results retain a detach counter. GreatKingMagnus
                // uses this same multi-material promotion helper, but is a Fusion,
                // so its four Xyz materials are consumed rather than stacked.
                XyzMaterialsByPlacedCard[resultPlaced] = totalMaterials;
                XyzMaterialsByZone[destinationZone] = totalMaterials;

                if (string.Equals(resultCardName, "SuperQuantMechBeastGrampulse", StringComparison.Ordinal))
                    ApplySuperQuantGrampulseSummonEffect(destinationZone, totalMaterials);
                else if (string.Equals(resultCardName, "SuperQuantMechBeastMagnaliger", StringComparison.Ordinal))
                    ApplySuperQuantMagnaligerSummonEffect(destinationZone, totalMaterials);
            }
            return true;
        }

        private static void ApplySuperQuantWLayerBuff(object sourceZone, int amount)
        {
            if (sourceZone == null || amount <= 0)
                return;
            object owner = GetValue(sourceZone, "Owner");
            if (GetValue(GetValue(owner, "Field"), "Zones") is not IEnumerable zones)
                return;

            object sourceCard = GetValue(GetValue(sourceZone, "PlacedCard"), "Template");
            foreach (object targetZone in zones)
            {
                object targetPlaced = GetValue(targetZone, "PlacedCard");
                if (targetPlaced == null || !HasCustomSubtype(GetPlacedCardName(targetZone), "Super Quant"))
                    continue;
                AddTemporaryFlatDamageModifier(targetPlaced, sourceCard, amount);
            }
        }

        private static void ApplyGrenosaurusOnKill(object sourceZone)
        {
            object owner = GetValue(sourceZone, "Owner");
            object opponent = GetValue(owner, "Opponent");
            if (GetValue(GetValue(opponent, "Field"), "Zones") is not IEnumerable zones)
                return;

            object strongestZone = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") != null &&
                    Convert.ToInt32(GetValue(GetValue(zone, "PlacedCard"), "CurrentHealth") ?? 0) > 0)
                .OrderByDescending(GetPrintedAttackDamage)
                .FirstOrDefault();
            if (strongestZone != null)
                DamageZone(strongestZone, 3);
        }

        private static void AddRandomSuperQuantCardFromDeck(object gamePlayer)
        {
            if (gamePlayer == null)
                return;

            try
            {
                object deck = GetValue(gamePlayer, "Deck");
                object hand = GetValue(gamePlayer, "Hand");
                if (deck == null || hand == null)
                    return;

                object collection = FindDeckCardCollection(deck);
                if (collection == null)
                    return;

                List<object> deckCards = EnumerateCards(collection);
                var eligible = deckCards
                    .Select((card, index) => (Card: card, Index: index, Name: GetCardName(card)))
                    .Where(entry => !string.IsNullOrWhiteSpace(entry.Name) &&
                        !string.Equals(entry.Name, "SuperQuantBLayer", StringComparison.Ordinal) &&
                        HasCustomSubtype(entry.Name, "Super Quant"))
                    .ToList();

                if (eligible.Count == 0)
                    return;

                var selected = eligible[Main.rand.Next(eligible.Count)];
                if (!TryRemoveCardFromCollection(collection, selected.Card, selected.Index))
                {
                    _addon?.Logger.Warn("Blue Zone found a Super Quant card but could not remove it from the deck.");
                    return;
                }

                if (!TryAddCardToHand(hand, selected.Card, gamePlayer, "SuperQuantBLayer"))
                {
                    // Restore the card to the deck if the hand collection cannot accept it.
                    TryInsertCardIntoCollection(collection, selected.Card, selected.Index);
                    _addon?.Logger.Warn("Blue Zone removed a Super Quant card but could not add it to the hand; the card was restored to the deck.");
                }
            }
            catch (Exception exception)
            {
                // A search effect must never interrupt TerraTCG's attack resolution.
                _addon?.Logger.Warn(
                    $"Super Quant B. Layer's Blue Zone failed: {exception.GetBaseException().Message}");
            }
        }

        // --------------------------------------------------------------------
        // New spell, search, and Trade In effects.
        // --------------------------------------------------------------------

        private static void InstallDrawCardActionSpecialEffectsHook()
        {
            if (_drawCardActionCompleteHook != null || _terraTCG == null)
                return;

            try
            {
                Type actionType = _terraTCG.Code.GetType(
                    ActionNamespace + "DrawCardAction", throwOnError: true);
                MethodInfo complete = actionType.GetMethod(
                    "Complete", InstanceFlags, null, Type.EmptyTypes, null)
                    ?? throw new MissingMethodException(actionType.FullName, "Complete()");

                _drawCardActionCompleteHook = new ILHook(
                    complete, EditDrawCardActionSpecialEffects);
                _addon?.Logger.Info(
                    "Installed custom DrawCardAction effects for Upstart Goblin, Into the Void, and Spellbook of Secrets.");
            }
            catch (Exception exception)
            {
                _drawCardActionCompleteHook?.Dispose();
                _drawCardActionCompleteHook = null;
                _addon?.Logger.Error(
                    $"Could not install custom draw-card effects: {exception}");
            }
        }

        private static void InstallFreeSpellTownsfolkHooks()
        {
            if (_terraTCG == null)
                return;

            try
            {
                Type townsfolkActionType = _terraTCG.Code.GetType(
                    ActionNamespace + "TownsfolkAction", throwOnError: true);
                MethodInfo townsfolkComplete = townsfolkActionType.GetMethod(
                    "Complete", InstanceFlags, null, Type.EmptyTypes, null)
                    ?? throw new MissingMethodException(townsfolkActionType.FullName, "Complete()");

                _townsfolkActionCompleteHook ??= new ILHook(
                    townsfolkComplete, EditFreeSpellTownsfolkCost);

                Type drawActionType = _terraTCG.Code.GetType(
                    ActionNamespace + "DrawCardAction", throwOnError: true);
                MethodInfo canAcceptButton = drawActionType.GetMethod(
                    "CanAcceptActionButton", InstanceFlags, null, Type.EmptyTypes, null)
                    ?? throw new MissingMethodException(drawActionType.FullName, "CanAcceptActionButton()");

                _drawCardActionCanAcceptButtonHook ??= new ILHook(
                    canAcceptButton, EditFreeSpellDrawActionButton);

                _addon?.Logger.Info(
                    "Registered Spell-subtype Townsfolk cards as free plays that do not consume the Townsfolk Emblem.");
            }
            catch (Exception exception)
            {
                _townsfolkActionCompleteHook?.Dispose();
                _townsfolkActionCompleteHook = null;
                _drawCardActionCanAcceptButtonHook?.Dispose();
                _drawCardActionCanAcceptButtonHook = null;
                _addon?.Logger.Error(
                    $"Could not install free Spell-card Townsfolk hooks: {exception}");
            }
        }

        private static void EditFreeSpellTownsfolkCost(ILContext il)
        {
            ILCursor cursor = new(il);
            if (!cursor.TryGotoNext(MoveType.Before,
                instruction => instruction.OpCode == CecilOpCodes.Ldc_I4_1))
            {
                throw new InvalidOperationException(
                    "Could not find the Townsfolk emblem cost in TownsfolkAction.Complete().");
            }

            // The stack already contains Player.Resources. Replace the native 1
            // emblem payment with a card-aware amount: custom Spell cards pay 0;
            // all other Townsfolk retain TerraTCG's normal cost.
            cursor.Remove();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.EmitDelegate<Func<object, int>>(GetTownsfolkCostForAction);
        }

        private static int GetTownsfolkCostForAction(object action) =>
            IsFreeSpellTownsfolkAction(action) ? 0 : 1;

        private static bool IsFreeSpellTownsfolkAction(object action)
        {
            try
            {
                object card = GetPropertyOrFieldValue(action, "Card", "card", "_card");
                string name = GetCardName(card);

                // Pot of Greed is intentionally the exception: it remains a
                // Spell-subtype Townsfolk card and must pay the native Emblem cost.
                if (string.Equals(name, "PotOfGreed", StringComparison.Ordinal))
                    return false;

                return !string.IsNullOrWhiteSpace(name) && HasCustomSubtype(name, "Spell");
            }
            catch
            {
                return false;
            }
        }

        private static void EditFreeSpellDrawActionButton(ILContext il)
        {
            ILCursor cursor = new(il) { Index = 0 };
            ILLabel continueOriginal = il.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.EmitDelegate<Func<object, bool>>(IsFreeSpellTownsfolkAction);
            cursor.Emit(CecilOpCodes.Brfalse, continueOriginal);
            cursor.Emit(CecilOpCodes.Ldc_I4_1);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueOriginal);
        }

        private static void EditDrawCardActionSpecialEffects(ILContext il)
        {
            ILCursor cursor = new(il) { Index = 0 };
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.EmitDelegate<Action<object>>(ApplyHandLockdownToDrawCardAction);
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.EmitDelegate<Action<object>>(ApplyCustomDrawCardActionEffect);
        }

        private static void ApplyHandLockdownToDrawCardAction(object action)
        {
            try
            {
                object sourceCard = GetPropertyOrFieldValue(action, "Card", "card", "_card");
                object gamePlayer = GetPropertyOrFieldValue(action, "Player", "player", "gamePlayer", "_player");
                string sourceName = GetCardName(sourceCard);
                if (CanResolveHandAddingEffect(gamePlayer, sourceName))
                    return;

                // Let the native Complete method run so its base cleanup still
                // executes, but make its draw loop perform zero draws.
                bool suppressed = false;
                for (Type current = action?.GetType(); current != null && !suppressed; current = current.BaseType)
                {
                    FieldInfo drawCount = current.GetField("drawCount", InstanceFlags | BindingFlags.DeclaredOnly);
                    if (drawCount != null && drawCount.FieldType == typeof(int))
                    {
                        drawCount.SetValue(action, 0);
                        suppressed = true;
                    }
                }
                if (!suppressed)
                    throw new MissingFieldException(action?.GetType().FullName, "drawCount");
                Main.NewText("Hand Lockdown prevents that card effect from drawing or adding a card to the hand.", Color.OrangeRed);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Could not check Hand Lockdown for a draw action: {exception.GetBaseException().Message}");
            }
        }

        private static bool CanResolveHandAddingEffect(object gamePlayer, string sourceCardName)
        {
            // Hand Lockdown applies to every opponent card effect, including other
            // Super Quant cards. The normal turn draw does not use these effect hooks.
            return !IsHandLockedByMagnus(gamePlayer);
        }

        private static bool IsHandLockedByMagnus(object gamePlayer)
        {
            object opponent = GetValue(gamePlayer, "Opponent");
            if (opponent == null || GetValue(GetValue(opponent, "Field"), "Zones") is not IEnumerable zones)
                return false;

            return zones.Cast<object>().Any(zone =>
                string.Equals(GetPlacedCardName(zone), "GreatKingMagnus", StringComparison.Ordinal) &&
                GetValue(zone, "PlacedCard") is object placed &&
                Convert.ToInt32(GetValue(placed, "CurrentHealth") ?? 0) > 0);
        }

        private static object GetPropertyOrFieldValue(
            object instance, string propertyName, params string[] fieldNames)
        {
            if (instance == null)
                return null;

            for (Type current = instance.GetType(); current != null; current = current.BaseType)
            {
                PropertyInfo property = current.GetProperty(
                    propertyName, InstanceFlags | BindingFlags.DeclaredOnly);
                if (property?.GetMethod != null)
                {
                    try { return property.GetValue(instance); }
                    catch { }
                }

                foreach (string fieldName in fieldNames)
                {
                    FieldInfo field = current.GetField(
                        fieldName, InstanceFlags | BindingFlags.DeclaredOnly);
                    if (field == null)
                        continue;

                    try { return field.GetValue(instance); }
                    catch { }
                }
            }

            return null;
        }

        private static void ApplyCustomDrawCardActionEffect(object action)
        {
            try
            {
                // TerraTCG versions have exposed these constructor values as
                // properties or as inherited fields. Read either representation
                // so custom draw-card spells keep working across supported builds.
                object card = GetPropertyOrFieldValue(action, "Card", "card", "_card");
                object gamePlayer = GetPropertyOrFieldValue(
                    action, "Player", "player", "gamePlayer", "_player");
                if (card == null || gamePlayer == null)
                    return;

                string cardName = GetCardName(card);
                if (!CanResolveHandAddingEffect(gamePlayer, cardName))
                    return;

                switch (cardName)
                {
                    case "UpstartGoblin":
                        HealWeakestOpponentCreature(gamePlayer, 2);
                        break;
                    case "IntoTheVoid":
                        GainMana(gamePlayer, 1);
                        DealRandomDistributedDamageToFriendlyCards(gamePlayer, 3, cardName);
                        break;
                    case "SpellbookOfSecrets":
                        AddRandomCardWithSubtypeFromDeck(gamePlayer, "Spellbook");
                        break;
                }
            }
            catch (Exception exception)
            {
                // Native DrawCardAction still performs its normal consume/draw behavior.
                _addon?.Logger.Warn(
                    $"Custom Townsfolk spell effect failed: {exception.GetBaseException().Message}");
            }
        }

        private static void DealRandomDistributedDamageToFriendlyCards(object gamePlayer, int totalDamage, string sourceCardName)
        {
            if (gamePlayer == null || totalDamage <= 0)
                return;

            object zonesObject = GetValue(GetValue(gamePlayer, "Field"), "Zones");
            if (zonesObject is not IList zones)
                return;

            var targets = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") != null)
                .Select(zone => new
                {
                    Zone = zone,
                    Health = Convert.ToInt32(GetValue(GetValue(zone, "PlacedCard"), "CurrentHealth") ?? 0)
                })
                .Where(entry => entry.Health > 0)
                .ToList();

            if (targets.Count == 0)
                return;

            int[] remainingHealth = targets.Select(entry => entry.Health).ToArray();
            int[] damageByTarget = new int[targets.Count];

            // Assign the three individual damage points one at a time. Once a card
            // has been allocated lethal damage, it is no longer eligible for later
            // points, so the total is spread across living cards at random.
            for (int point = 0; point < totalDamage; point++)
            {
                List<int> eligible = Enumerable.Range(0, targets.Count)
                    .Where(index => remainingHealth[index] > 0)
                    .ToList();
                if (eligible.Count == 0)
                    break;

                int chosen = eligible[Main.rand.Next(eligible.Count)];
                damageByTarget[chosen]++;
                remainingHealth[chosen]--;
            }

            int totalApplied = 0;
            for (int index = 0; index < targets.Count; index++)
            {
                if (damageByTarget[index] <= 0)
                    continue;

                DamageZone(targets[index].Zone, damageByTarget[index], sourceCardName);
                totalApplied += damageByTarget[index];
            }

            _addon?.Logger.Info(
                $"Into the Void dealt {totalApplied} damage randomly among {damageByTarget.Count(amount => amount > 0)} friendly card(s).");
        }

        private static void HealWeakestOpponentCreature(object gamePlayer, int amount)
        {
            object opponent = GetValue(gamePlayer, "Opponent");
            object zonesObject = GetValue(GetValue(opponent, "Field"), "Zones");
            if (zonesObject is not IList zones)
                return;

            var creatures = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") != null)
                .Where(zone =>
                {
                    object template = GetValue(GetValue(zone, "PlacedCard"), "Template");
                    return string.Equals(GetValue(template, "CardType")?.ToString(), "CREATURE", StringComparison.Ordinal);
                })
                .Select(zone => new
                {
                    Zone = zone,
                    Health = Convert.ToInt32(GetValue(GetValue(zone, "PlacedCard"), "CurrentHealth") ?? 0)
                })
                .Where(entry => entry.Health > 0)
                .ToList();

            if (creatures.Count == 0)
                return;

            int lowestHealth = creatures.Min(entry => entry.Health);
            var weakest = creatures.Where(entry => entry.Health == lowestHealth).ToList();
            object targetZone = weakest[Main.rand.Next(weakest.Count)].Zone;
            object placedCard = GetValue(targetZone, "PlacedCard");
            MethodInfo heal = placedCard.GetType().GetMethod(
                "Heal", InstanceFlags, null, [typeof(int)], null);
            heal?.Invoke(placedCard, [amount]);
        }

        private static void GainMana(object gamePlayer, int amount)
        {
            if (gamePlayer == null || amount <= 0)
                return;

            object resources = GetValue(gamePlayer, "Resources");
            MethodInfo useResource = resources?.GetType().GetMethod(
                "UseResource", InstanceFlags, null,
                [typeof(int), typeof(int), typeof(int)], null);
            if (useResource == null)
                throw new MissingMethodException(resources?.GetType().FullName, "UseResource(int, int, int)");

            object updated = useResource.Invoke(resources, [0, -amount, 0]);
            SetValue(gamePlayer, "Resources", updated);
        }

        private static void AddRandomCardWithSubtypeFromDeck(object gamePlayer, string subtype)
        {
            if (gamePlayer == null || string.IsNullOrWhiteSpace(subtype) ||
                !CanResolveHandAddingEffect(gamePlayer, "SpellbookOfSecrets"))
                return;

            object deck = GetValue(gamePlayer, "Deck");
            object hand = GetValue(gamePlayer, "Hand");
            object collection = FindDeckCardCollection(deck);
            if (collection == null || hand == null)
                return;

            List<object> deckCards = EnumerateCards(collection);
            var eligible = deckCards
                .Select((card, index) => (Card: card, Index: index, Name: GetCardName(card)))
                .Where(entry => !string.IsNullOrWhiteSpace(entry.Name) &&
                    HasCustomSubtype(entry.Name, subtype))
                .ToList();
            if (eligible.Count == 0)
                return;

            var selected = eligible[Main.rand.Next(eligible.Count)];
            if (!TryRemoveCardFromCollection(collection, selected.Card, selected.Index))
                return;

            if (!TryAddCardToHand(hand, selected.Card, gamePlayer, "SpellbookOfSecrets"))
            {
                TryInsertCardIntoCollection(collection, selected.Card, selected.Index);
                _addon?.Logger.Warn(
                    $"A {subtype} search found a card but could not add it to the hand; it was restored to the deck.");
            }
        }

        private static int DrawCardsFromDeck(object gamePlayer, int amount, string sourceCardName = null)
        {
            if (gamePlayer == null || amount <= 0 ||
                !CanResolveHandAddingEffect(gamePlayer, sourceCardName))
                return 0;

            object deck = GetValue(gamePlayer, "Deck");
            object hand = GetValue(gamePlayer, "Hand");
            object collection = FindDeckCardCollection(deck);
            if (deck == null || hand == null || collection == null)
                return 0;

            MethodInfo draw = deck.GetType().GetMethod(
                "Draw", InstanceFlags, null, Type.EmptyTypes, null);
            int drawnCount = 0;
            for (int i = 0; i < amount; i++)
            {
                // Deck.Draw() internally uses First() and throws when its draw pile
                // is empty. Re-check the live collection before every draw so an
                // effect that asks for two cards can safely draw only the one
                // remaining card rather than throwing on the second iteration.
                int availableCount = EnumerateCards(collection).Count;
                if (availableCount <= 0)
                    break;

                object card = null;
                int oldCount = GetValue(collection, "Count") is int count
                    ? count : availableCount;
                try
                {
                    if (draw != null)
                        card = draw.Invoke(deck, null);
                    else if (collection is IList cards && cards.Count > 0)
                    {
                        card = cards[cards.Count - 1];
                        cards.RemoveAt(cards.Count - 1);
                    }
                }
                catch (Exception exception)
                {
                    string message = exception.GetBaseException().Message;
                    if (string.Equals(message, "Sequence contains no elements", StringComparison.Ordinal))
                    {
                        // A deck may become empty inside TerraTCG's own Draw call.
                        // Treat that as a normal exhausted-deck result, not an error.
                        break;
                    }

                    _addon?.Logger.Warn($"Could not draw a card: {message}");
                    break;
                }

                if (card == null)
                    break;

                if (!TryAddCardToHand(hand, card, gamePlayer, sourceCardName))
                {
                    if (oldCount >= 0)
                        TryInsertCardIntoCollection(collection, card, Math.Max(0, oldCount - 1));
                    _addon?.Logger.Warn("A draw effect could not add the drawn card to the hand; it was restored to the deck.");
                    break;
                }

                drawnCount++;
            }

            return drawnCount;
        }

        private static void ApplySpellbookOfKnowledgeSkill(object gamePlayer, object targetZone)
        {
            if (!CanResolveHandAddingEffect(gamePlayer, "SpellbookOfKnowledge"))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                Main.NewText("Hand Lockdown prevents Spellbook of Knowledge from drawing cards.", Color.OrangeRed);
                return;
            }

            object placedCard = GetValue(targetZone, "PlacedCard");
            if (gamePlayer == null || placedCard == null)
                return;

            string targetName = GetPlacedCardName(targetZone);
            bool validTarget = HasCustomSubtype(targetName, "Spellcaster") ||
                (!string.IsNullOrWhiteSpace(targetName) &&
                 targetName.Contains("Spellbook", StringComparison.OrdinalIgnoreCase));
            if (!validTarget)
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            if (!RemovePlacedCardAsTribute(targetZone))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            DrawCardsFromDeck(gamePlayer, 2, "SpellbookOfKnowledge");
        }

        private static void ApplyCardcarDDrawSkill(object gamePlayer, object cardZone)
        {
            if (!CanResolveHandAddingEffect(gamePlayer, "CardcarD"))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                Main.NewText("Hand Lockdown prevents CardcarD from drawing cards.", Color.OrangeRed);
                return;
            }

            if (gamePlayer == null || cardZone == null ||
                !string.Equals(GetPlacedCardName(cardZone), "CardcarD", StringComparison.Ordinal))
                return;

            // Pay the printed 2-health cost before drawing. If the damage defeats
            // CardcarD, the ability still resolves and draws its two cards.
            DamageZone(cardZone, 2);
            int drawn = DrawCardsFromDeck(gamePlayer, 2, "CardcarD");
            _addon?.Logger.Info($"CardcarD paid 2 self-damage and drew {drawn}/2 cards.");
        }

        private static void ApplyCardTraderTradeInSkill(object gamePlayer)
        {
            if (gamePlayer == null)
                return;
            if (!CanResolveHandAddingEffect(gamePlayer, "CardTrader"))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                Main.NewText("Hand Lockdown prevents Card Trader from drawing a replacement card.", Color.OrangeRed);
                return;
            }

            object hand = GetValue(gamePlayer, "Hand");
            object deckCards = FindDeckCardCollection(GetValue(gamePlayer, "Deck"));
            if (GetValue(hand, "Cards") is not IList handCards || handCards.Count == 0 ||
                deckCards == null || Convert.ToInt32(GetValue(deckCards, "Count") ?? 0) == 0)
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            if (IsLocalGamePlayer(gamePlayer))
            {
                PendingCardTraderSelectionPlayer = gamePlayer;
                PendingCardTraderSelectionCards = handCards.Cast<object>().Where(card => card != null).ToList();
                if (PendingCardTraderSelectionCards.Count == 0)
                {
                    ClearPendingCardTraderSelection();
                    RefundSkillManaOnly(gamePlayer, 1);
                }
                return;
            }

            // AI / remote-owned Card Traders cannot open the local player's hand UI.
            // Keep their behavior deterministic with the previous random fallback.
            int randomIndex = Main.rand.Next(handCards.Count);
            if (!TradeInHandCard(gamePlayer, handCards[randomIndex], randomIndex))
                RefundSkillManaOnly(gamePlayer, 1);
        }

        private static bool IsLocalGamePlayer(object gamePlayer)
        {
            try
            {
                PropertyInfo localPlayer = _tcgPlayerType?.GetProperty("LocalGamePlayer", StaticFlags);
                return localPlayer != null && ReferenceEquals(localPlayer.GetValue(null), gamePlayer);
            }
            catch
            {
                return false;
            }
        }

        public static bool HasPendingCardTraderSelection =>
            PendingCardTraderSelectionPlayer != null && PendingCardTraderSelectionCards != null;

        public static string[] GetPendingCardTraderChoices()
        {
            if (!HasPendingCardTraderSelection)
                return Array.Empty<string>();

            return PendingCardTraderSelectionCards.Select(card =>
            {
                string name = GetCardName(card);
                CardDefinition definition = Definitions.FirstOrDefault(entry =>
                    string.Equals(entry.Name, name, StringComparison.Ordinal));
                if (definition != null)
                    return definition.DisplayName;

                return GetValue(card, "CardName") as string ?? name ?? "Unknown Card";
            }).ToArray();
        }

        public static void SelectPendingCardTraderChoice(int choiceIndex)
        {
            if (!HasPendingCardTraderSelection ||
                choiceIndex < 0 || choiceIndex >= PendingCardTraderSelectionCards.Count)
                return;

            object player = PendingCardTraderSelectionPlayer;
            object selectedCard = PendingCardTraderSelectionCards[choiceIndex];
            object hand = GetValue(player, "Hand");
            object handCardsObject = GetValue(hand, "Cards");
            if (handCardsObject is not IList handCards)
            {
                ClearPendingCardTraderSelection();
                RefundSkillManaOnly(player, 1);
                return;
            }

            int currentIndex = -1;
            for (int i = 0; i < handCards.Count; i++)
            {
                if (!ReferenceEquals(handCards[i], selectedCard))
                    continue;
                currentIndex = i;
                break;
            }

            if (currentIndex < 0 || !TradeInHandCard(player, selectedCard, currentIndex))
                RefundSkillManaOnly(player, 1);

            ClearPendingCardTraderSelection();
        }

        public static void CancelPendingCardTraderSelection()
        {
            if (PendingCardTraderSelectionPlayer != null)
                RefundSkillManaOnly(PendingCardTraderSelectionPlayer, 1);
            ClearPendingCardTraderSelection();
        }

        private static bool TradeInHandCard(object gamePlayer, object selectedCard, int handIndex)
        {
            object hand = GetValue(gamePlayer, "Hand");
            object handCardsObject = GetValue(hand, "Cards");
            object deckCardsObject = FindDeckCardCollection(GetValue(gamePlayer, "Deck"));
            if (selectedCard == null || handCardsObject is not IList handCards || deckCardsObject == null ||
                !TryRemoveCardFromCollection(handCards, selectedCard, handIndex))
                return false;

            // DrawCardsFromDeck removes from the end of the deck collection, so
            // index zero is the bottom. The chosen card cannot be drawn immediately.
            if (!TryInsertCardIntoCollection(deckCardsObject, selectedCard, 0))
            {
                TryInsertCardIntoCollection(handCards, selectedCard, handIndex);
                return false;
            }

            DrawCardsFromDeck(gamePlayer, 1, "CardTrader");
            return true;
        }

        private static void ClearPendingCardTraderSelection()
        {
            PendingCardTraderSelectionPlayer = null;
            PendingCardTraderSelectionCards = null;
        }

        private static bool RemovePlacedCardAsTribute(object zone)
        {
            object placedCard = GetValue(zone, "PlacedCard");
            if (zone == null || placedCard == null)
                return false;

            try
            {
                // A tribute is not a destruction event and must not consume a Heart.
                // Do not queue RemoveCardAnimation here: that animation asks the
                // zone renderer for a color after PlacedCard is cleared, which can
                // crash TerraTCG when no replacement creature is being summoned.
                // Fusion promotion has its own paired-material animation path.
                try
                {
                    ClearZoneAnimationQueue(zone);
                }
                catch (Exception animationException)
                {
                    // Never empty a zone while TerraTCG still has an animation
                    // queued against its current PlacedCard. Keep the card in place
                    // and let the caller fail/refund rather than risking a renderer
                    // null reference on the next frame.
                    _addon?.Logger.Warn(
                        $"Tribute cancelled because its animation queue could not be cleared: {animationException.GetBaseException().Message}");
                    return false;
                }

                SetValue(zone, "PlacedCard", null);
                FusionMaterialsByPlacedCard.Remove(placedCard);
                FusionMaterialsByZone.Remove(zone);
                XyzMaterialsByPlacedCard.Remove(placedCard);
                XyzMaterialsByZone.Remove(zone);
                return true;
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"A tribute could not be completed safely: {exception.GetBaseException().Message}");
                return false;
            }
        }

        private static bool HasActiveElusive(object zone)
        {
            if (zone == null || GetValue(zone, "PlacedCard") == null)
                return false;

            string cardName = GetPlacedCardName(zone);
            if (string.Equals(cardName, "CardTrader", StringComparison.Ordinal))
                return HasAnotherFriendlyCreature(zone);

            if (string.Equals(cardName, "SuperQuantMagnacarrier", StringComparison.Ordinal))
                return HasAnotherFriendlySuperQuant(zone);

            return false;
        }

        private static bool HasAnotherFriendlySuperQuant(object sourceZone)
        {
            object owner = GetValue(sourceZone, "Owner");
            if (owner == null || GetValue(GetValue(owner, "Field"), "Zones") is not IEnumerable zones)
                return false;

            return zones.Cast<object>().Any(candidate => !ReferenceEquals(candidate, sourceZone) &&
                GetValue(candidate, "PlacedCard") != null &&
                HasCustomSubtype(GetPlacedCardName(candidate), "Super Quant"));
        }

        private static int CountFriendlySuperQuants(object sourceZone)
        {
            object owner = GetValue(sourceZone, "Owner");
            if (owner == null || GetValue(GetValue(owner, "Field"), "Zones") is not IEnumerable zones)
                return 0;

            return zones.Cast<object>().Count(candidate =>
                GetValue(candidate, "PlacedCard") != null &&
                HasCustomSubtype(GetPlacedCardName(candidate), "Super Quant"));
        }

        private static bool IsProtectedCardTraderTarget(object action, object zone)
        {
            try
            {
                if (action == null || zone == null || GetValue(zone, "PlacedCard") == null ||
                    !HasActiveElusive(zone))
                    return false;

                string actionType = GetFieldValue(action, "actionType")?.ToString()?.ToUpperInvariant();

                // Attacks get a last-resort exception. TerraTCG's target list excludes
                // defense-row cards while the aligned offense row is occupied. If
                // Card Trader is the elusive front-row card, that can leave no attack
                // targets at all even though another creature is sitting behind it.
                // Keep Elusive active while ANY other creature can be attacked, but
                // let the attacker hit Card Trader itself when it is the only remaining
                // targetable creature. This naturally opens the lane for the card
                // behind it on a later attack.
                if (actionType is "DEFAULT" or "ATTACK")
                    return HasOtherValidAttackTarget(action, zone);

                // Targeted abilities remain unable to select Card Trader, regardless
                // of the availability of other creatures. ApplyModifierAction has no
                // actionType field, so null is treated as an ability target as well.
                if (!string.IsNullOrWhiteSpace(actionType) &&
                    actionType is not ("SKILL" or "TARGET_ALLY" or "ABILITY"))
                    return false;

                return true;
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Card Trader target protection check failed safely: {exception.GetBaseException().Message}");
                return false;
            }
        }

        private static bool HasOtherValidAttackTarget(object attackAction, object elusiveTargetZone)
        {
            try
            {
                object startZone = GetFieldValue(attackAction, "startZone");
                object attackingCard = GetValue(startZone, "PlacedCard");
                if (startZone == null || attackingCard == null)
                    return true;

                // Ask TerraTCG for the exact target list it would use for this
                // attacker. It already accounts for occupied offense zones,
                // unblocked defense zones, and any attack/zone-selection modifiers.
                MethodInfo getValidAttackZones = attackingCard.GetType().GetMethod(
                    "GetValidAttackZones",
                    InstanceFlags,
                    binder: null,
                    types: new[] { startZone.GetType(), elusiveTargetZone.GetType() },
                    modifiers: null);
                if (getValidAttackZones == null)
                    return true;

                object validZonesObject = getValidAttackZones.Invoke(
                    attackingCard, new[] { startZone, elusiveTargetZone });
                if (validZonesObject is not IEnumerable validZones)
                    return true;

                foreach (object candidateZone in validZones)
                {
                    if (candidateZone == null || ReferenceEquals(candidateZone, elusiveTargetZone) ||
                        GetValue(candidateZone, "PlacedCard") == null)
                        continue;

                    // Another creature with an active Elusive effect is not a
                    // legal alternative. A lone Card Trader or Magnacarrier counts
                    // as an ordinary target because its conditional keyword is off.
                    if (HasActiveElusive(candidateZone))
                        continue;

                    return true;
                }

                return false;
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Card Trader last-resort attack check failed safely: {exception.GetBaseException().Message}");
                // Fail closed for Elusive: if TerraTCG's target list cannot be
                // inspected, preserve the normal protection instead of bypassing it.
                return true;
            }
        }

        private static bool IsElusiveCardTraderSkillTarget(object action, object zone)
        {
            try
            {
                // This helper is used only by ApplySkillAction.CanAcceptZone, so
                // it deliberately does not depend on the actionType enum name.
                // Card Trader itself is protected from either player's targeted
                // abilities while its owner controls any other occupied zone.
                return action != null && zone != null &&
                    GetValue(zone, "PlacedCard") != null && HasActiveElusive(zone);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Card Trader Elusive skill-target check failed safely: {exception.GetBaseException().Message}");
                return false;
            }
        }

        private static bool IsOpposingApplySkillTargetingHexproofCreature(object action, object zone)
        {
            try
            {
                if (action == null || zone == null || GetValue(zone, "PlacedCard") == null ||
                    !string.Equals(GetPlacedCardName(zone), "GaiaDrake", StringComparison.Ordinal))
                    return false;

                object player = GetFieldValue(action, "player") ?? TryGetValue(action, "Player");
                object opponent = GetValue(player, "Opponent");
                return opponent != null && ReferenceEquals(GetValue(zone, "Owner"), opponent);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Gaia Drake ApplySkillAction Hexproof check failed safely: {exception.GetBaseException().Message}");
                return false;
            }
        }

        private static bool IsOpposingModifierTargetingHexproofCreature(object action, object zone)
        {
            try
            {
                if (action == null || zone == null || GetValue(zone, "PlacedCard") == null ||
                    !string.Equals(GetPlacedCardName(zone), "GaiaDrake", StringComparison.Ordinal))
                    return false;

                object player = GetFieldValue(action, "player") ?? TryGetValue(action, "Player");
                object opponent = GetValue(player, "Opponent");
                return opponent != null && ReferenceEquals(GetValue(zone, "Owner"), opponent);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Gaia Drake modifier-target Hexproof check failed safely: {exception.GetBaseException().Message}");
                return false;
            }
        }

        private static void InstallSpellbookKnowledgeTargetHook()
        {
            if (_spellbookKnowledgeCanAcceptZoneHook != null || _terraTCG == null)
                return;

            try
            {
                Type actionType = _terraTCG.Code.GetType(
                    ActionNamespace + "ApplySkillAction", throwOnError: true);
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                MethodInfo canAcceptZone = actionType.GetMethod(
                    "CanAcceptZone", InstanceFlags, null, [zoneType], null)
                    ?? throw new MissingMethodException(actionType.FullName, "CanAcceptZone(Zone)");

                _spellbookKnowledgeCanAcceptZoneHook = new ILHook(
                    canAcceptZone, EditSpellbookKnowledgeCanAcceptZone);
                _addon?.Logger.Info(
                    "Installed Spellbook of Knowledge tribute target restrictions.");
            }
            catch (Exception exception)
            {
                _spellbookKnowledgeCanAcceptZoneHook?.Dispose();
                _spellbookKnowledgeCanAcceptZoneHook = null;
                _addon?.Logger.Error(
                    $"Could not install Spellbook of Knowledge target restrictions: {exception}");
            }
        }

        private static void EditSpellbookKnowledgeCanAcceptZone(ILContext il)
        {
            ILCursor cursor = new(il) { Index = 0 };
            ILLabel continueSpellbookRules = cursor.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(IsInvalidSpellbookKnowledgeTarget);
            cursor.Emit(CecilOpCodes.Brfalse, continueSpellbookRules);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueSpellbookRules);

            // Elusive prevents either player from selecting Card Trader itself
            // with a targeted ability while its owner controls another card.
            // This check is zone-specific: it does not reject attacks against a
            // different creature positioned behind Card Trader.
            ILLabel continueElusive = cursor.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(IsElusiveCardTraderSkillTarget);
            cursor.Emit(CecilOpCodes.Brfalse, continueElusive);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueElusive);

            // ApplySkillAction is used by some targeted card abilities in addition
            // to MoveCardOrAttackAction. Hexproof must cover both pathways.
            ILLabel continueHexproof = cursor.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(
                IsOpposingApplySkillTargetingHexproofCreature);
            cursor.Emit(CecilOpCodes.Brfalse, continueHexproof);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueHexproof);
        }

        private static void InstallCardTraderApplyModifierTargetHook()
        {
            if (_applyModifierCanAcceptZoneHook != null || _terraTCG == null)
                return;

            try
            {
                Type actionType = _terraTCG.Code.GetType(
                    ActionNamespace + "ApplyModifierAction", throwOnError: true);
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                MethodInfo canAcceptZone = actionType.GetMethod(
                    "CanAcceptZone", InstanceFlags, null, [zoneType], null)
                    ?? throw new MissingMethodException(actionType.FullName, "CanAcceptZone(Zone)");

                _applyModifierCanAcceptZoneHook = new ILHook(
                    canAcceptZone, EditCardTraderApplyModifierTarget);
                _addon?.Logger.Info(
                    "Installed Elusive and Hexproof protection for targeted modifier cards.");
            }
            catch (Exception exception)
            {
                _applyModifierCanAcceptZoneHook?.Dispose();
                _applyModifierCanAcceptZoneHook = null;
                _addon?.Logger.Error(
                    $"Could not install Elusive / Hexproof modifier-target protection: {exception}");
            }
        }

        private static void EditCardTraderApplyModifierTarget(ILContext il)
        {
            ILCursor cursor = new(il) { Index = 0 };
            ILLabel continueCardTrader = cursor.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(IsProtectedCardTraderTarget);
            cursor.Emit(CecilOpCodes.Brfalse, continueCardTrader);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueCardTrader);

            ILLabel continueHexproof = cursor.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(IsOpposingModifierTargetingHexproofCreature);
            cursor.Emit(CecilOpCodes.Brfalse, continueHexproof);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueHexproof);
        }

        private static bool IsInvalidSpellbookKnowledgeTarget(object action, object zone)
        {
            try
            {
                if (GetValue(zone, "PlacedCard") == null)
                    return false;

                string targetName = GetPlacedCardName(zone);
                if (string.Equals(targetName, "CardTrader", StringComparison.Ordinal) &&
                    HasAnotherFriendlyCreature(zone))
                    return true;

                object sourceCard = GetFieldValue(action, "card");
                if (!string.Equals(GetCardName(sourceCard), "SpellbookOfKnowledge", StringComparison.Ordinal))
                    return false;

                return !HasCustomSubtype(targetName, "Spellcaster") &&
                    (string.IsNullOrWhiteSpace(targetName) ||
                     !targetName.Contains("Spellbook", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Spellbook of Knowledge target filter skipped: {exception.GetBaseException().Message}");
                return false;
            }
        }

        private static object FindDeckCardCollection(object deck)
        {
            if (deck == null)
                return null;

            try
            {
                object cards = GetValue(deck, "Cards");
                if (cards is IEnumerable && cards is not string)
                    return cards;
            }
            catch { }

            foreach (PropertyInfo property in deck.GetType().GetProperties(InstanceFlags))
            {
                if (property.GetIndexParameters().Length != 0)
                    continue;
                object value;
                try { value = property.GetValue(deck); }
                catch { continue; }
                if (IsSuperQuantCardCollection(value))
                    return value;
            }

            foreach (FieldInfo field in deck.GetType().GetFields(InstanceFlags))
            {
                object value;
                try { value = field.GetValue(deck); }
                catch { continue; }
                if (IsSuperQuantCardCollection(value))
                    return value;
            }

            return null;
        }

        private static bool IsSuperQuantCardCollection(object value)
        {
            if (value is not IEnumerable items || value is string)
                return false;

            foreach (object item in items)
            {
                string name = GetCardName(item);
                if (!string.IsNullOrWhiteSpace(name) && RegisteredCards.ContainsKey(name))
                    return true;
            }
            return false;
        }

        private static List<object> EnumerateCards(object collection)
        {
            if (collection is not IEnumerable items || collection is string)
                return new List<object>();
            return items.Cast<object>().Where(item => item != null).ToList();
        }

        private static string GetCardName(object card)
        {
            if (card == null)
                return null;

            try
            {
                string name = GetValue(card, "Name") as string;
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
            catch { }

            try
            {
                object template = GetValue(card, "Template");
                string name = GetValue(template, "Name") as string;
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
            catch { }

            return null;
        }

        private static bool TryRemoveCardFromCollection(object collection, object card, int index)
        {
            if (collection == null || card == null)
                return false;

            if (collection is IList list)
            {
                if (index >= 0 && index < list.Count && ReferenceEquals(list[index], card))
                {
                    list.RemoveAt(index);
                    return true;
                }

                for (int current = 0; current < list.Count; current++)
                {
                    if (!ReferenceEquals(list[current], card))
                        continue;
                    list.RemoveAt(current);
                    return true;
                }
            }

            MethodInfo remove = collection.GetType().GetMethods(InstanceFlags)
                .FirstOrDefault(method => method.Name == "Remove" &&
                    method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType.IsInstanceOfType(card));
            if (remove != null)
            {
                object result = remove.Invoke(collection, [card]);
                return remove.ReturnType == typeof(void) || result is not bool removed || removed;
            }

            // Support Queue<T> decks without changing the order of the remaining cards.
            MethodInfo dequeue = collection.GetType().GetMethod("Dequeue", InstanceFlags, null, Type.EmptyTypes, null);
            MethodInfo enqueue = collection.GetType().GetMethods(InstanceFlags)
                .FirstOrDefault(method => method.Name == "Enqueue" && method.GetParameters().Length == 1);
            if (dequeue != null && enqueue != null && GetValue(collection, "Count") is int queueCount)
            {
                bool removed = false;
                var remaining = new List<object>();
                for (int current = 0; current < queueCount; current++)
                {
                    object item = dequeue.Invoke(collection, null);
                    if (!removed && ReferenceEquals(item, card))
                        removed = true;
                    else
                        remaining.Add(item);
                }
                foreach (object item in remaining)
                    enqueue.Invoke(collection, [item]);
                return removed;
            }

            // Support Stack<T> decks while preserving the order of their remaining cards.
            MethodInfo pop = collection.GetType().GetMethod("Pop", InstanceFlags, null, Type.EmptyTypes, null);
            MethodInfo push = collection.GetType().GetMethods(InstanceFlags)
                .FirstOrDefault(method => method.Name == "Push" && method.GetParameters().Length == 1);
            if (pop != null && push != null && GetValue(collection, "Count") is int stackCount)
            {
                bool removed = false;
                var remaining = new List<object>();
                for (int current = 0; current < stackCount; current++)
                {
                    object item = pop.Invoke(collection, null);
                    if (!removed && ReferenceEquals(item, card))
                        removed = true;
                    else
                        remaining.Add(item);
                }
                for (int current = remaining.Count - 1; current >= 0; current--)
                    push.Invoke(collection, [remaining[current]]);
                return removed;
            }

            return false;
        }

        private static bool TryInsertCardIntoCollection(object collection, object card, int index)
        {
            if (collection is IList list)
            {
                list.Insert(Math.Clamp(index, 0, list.Count), card);
                return true;
            }

            MethodInfo enqueue = collection?.GetType().GetMethods(InstanceFlags)
                .FirstOrDefault(method => method.Name == "Enqueue" && method.GetParameters().Length == 1);
            if (enqueue != null)
            {
                enqueue.Invoke(collection, [card]);
                return true;
            }

            MethodInfo push = collection?.GetType().GetMethods(InstanceFlags)
                .FirstOrDefault(method => method.Name == "Push" && method.GetParameters().Length == 1);
            if (push != null)
            {
                push.Invoke(collection, [card]);
                return true;
            }

            return false;
        }

        private static bool TryAddCardToHand(
            object hand, object card, object gamePlayer = null, string sourceCardName = null)
        {
            if (hand == null || card == null)
                return false;
            if (gamePlayer != null && !CanResolveHandAddingEffect(gamePlayer, sourceCardName))
                return false;

            try
            {
                if (GetValue(hand, "Cards") is IList cards)
                {
                    cards.Add(card);
                    return true;
                }
            }
            catch { }

            MethodInfo add = hand.GetType().GetMethods(InstanceFlags)
                .FirstOrDefault(method => method.Name == "Add" &&
                    method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType.IsInstanceOfType(card));
            if (add == null)
                return false;

            add.Invoke(hand, [card]);
            return true;
        }

        private static void GrantSuperQuantRLayersHealth(object gamePlayer, int amount)
        {
            if (gamePlayer == null || amount <= 0)
                return;

            object field = GetValue(gamePlayer, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return;

            foreach (object zone in zones)
            {
                if (!string.Equals(GetPlacedCardName(zone), "SuperQuantRLayer", StringComparison.Ordinal))
                    continue;

                object placedCard = GetValue(zone, "PlacedCard");
                object template = GetValue(placedCard, "Template");
                if (placedCard == null || template == null)
                    continue;

                MethodInfo cloneMethod = typeof(object).GetMethod(
                    "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(typeof(object).FullName, "MemberwiseClone");
                object privateTemplate = cloneMethod.Invoke(template, null)
                    ?? throw new InvalidOperationException("Could not clone Super Quant R. Layer's card template.");

                int maximumHealth = Convert.ToInt32(GetValue(privateTemplate, "MaxHealth") ?? 0);
                int currentHealth = Convert.ToInt32(GetValue(placedCard, "CurrentHealth") ?? maximumHealth);
                int newMaximumHealth = maximumHealth + amount;
                SetValue(privateTemplate, "MaxHealth", newMaximumHealth);
                SetValue(placedCard, "Template", privateTemplate);
                SetValue(placedCard, "CurrentHealth", Math.Min(newMaximumHealth, currentHealth + amount));
            }
        }

        private static void ApplySpiritOfTheHarpSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            if (targetZone == null || ReferenceEquals(sourceZone, targetZone) ||
                !string.Equals(GetValue(targetZone, "Role")?.ToString(), "DEFENSE", StringComparison.Ordinal))
            {
                RefundSkillManaOnly(gamePlayer, 2);
                return;
            }

            object targetPlacedCard = GetValue(targetZone, "PlacedCard");
            if (targetPlacedCard == null)
            {
                RefundSkillManaOnly(gamePlayer, 2);
                return;
            }

            MethodInfo heal = targetPlacedCard.GetType().GetMethod(
                "Heal", InstanceFlags, null, [typeof(int)], null)
                ?? throw new MissingMethodException(targetPlacedCard.GetType().FullName, "Heal(int)");
            heal.Invoke(targetPlacedCard, [3]);
        }

        private static void ApplyAquaMadoorSkill(object gamePlayer, object sourceZone)
        {
            if (!TryFindAquaMadoorTargets(gamePlayer, out object attackingZone, out object defendingZone))
            {
                // Keep Aqua Madoor exerted so bots cannot repeatedly retry a skill
                // when no complete opposing Offense / Defense pair exists.
                RefundSkillManaOnly(gamePlayer, 2);
                return;
            }

            DealSkillDamage(sourceZone, attackingZone, 2);
            DealSkillDamage(sourceZone, defendingZone, 1);
        }

        private static bool TryFindAquaMadoorTargets(
            object gamePlayer, out object attackingZone, out object defendingZone)
        {
            attackingZone = null;
            defendingZone = null;

            object opponent = GetValue(gamePlayer, "Opponent");
            object field = GetValue(opponent, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return false;

            var pairs = new List<(object Front, object Back, int Health, int Index)>();
            foreach (object frontZone in zones)
            {
                if (!string.Equals(GetValue(frontZone, "Role")?.ToString(), "OFFENSE", StringComparison.Ordinal))
                    continue;

                if (GetValue(frontZone, "PlacedCard") == null)
                    continue;

                int index = Convert.ToInt32(GetValue(frontZone, "Index"));
                object backZone = zones.Cast<object>().FirstOrDefault(zone =>
                    Convert.ToInt32(GetValue(zone, "Index")) == index + 3);
                if (backZone == null || GetValue(backZone, "PlacedCard") == null)
                    continue;

                object frontPlaced = GetValue(frontZone, "PlacedCard");
                int health = Convert.ToInt32(GetValue(frontPlaced, "CurrentHealth"));
                pairs.Add((frontZone, backZone, health, index));
            }

            if (pairs.Count == 0)
                return false;

            // Select the weakest valid attacking creature, with its own aligned
            // Defense creature receiving the 1-point splash damage.
            var selected = pairs.OrderBy(pair => pair.Health).ThenBy(pair => pair.Index).First();
            attackingZone = selected.Front;
            defendingZone = selected.Back;
            return true;
        }

        private static void ApplyFlameManipulatorSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            if (sourceZone == null || targetZone == null || ReferenceEquals(sourceZone, targetZone))
            {
                RefundSkillManaOnly(gamePlayer, 2);
                return;
            }

            object sourcePlacedCard = GetValue(sourceZone, "PlacedCard");
            object targetPlacedCard = GetValue(targetZone, "PlacedCard");
            if (sourcePlacedCard == null || targetPlacedCard == null)
            {
                RefundSkillManaOnly(gamePlayer, 2);
                return;
            }

            // Flame Manipulator is the Fire creature being repositioned. Swap it
            // with the selected friendly creature's occupied zone.
            SetValue(sourceZone, "PlacedCard", targetPlacedCard);
            SetValue(targetZone, "PlacedCard", sourcePlacedCard);

            QueuePlaceCardAnimation(sourceZone, targetPlacedCard);
            QueuePlaceCardAnimation(targetZone, sourcePlacedCard);
        }

        private static void ApplyMasakiFinisherSkill(object gamePlayer, object sourceZone)
        {
            object targetZone = FindMasakiFinisherTarget(sourceZone);
            if (targetZone == null)
            {
                // Refund the cost but leave Masaki exerted for this turn.
                RefundSkillManaOnly(gamePlayer, 4);
                return;
            }

            DealSkillDamage(sourceZone, targetZone, 5);
        }

        private static object FindMasakiFinisherTarget(object sourceZone)
        {
            if (sourceZone == null)
                return null;

            object owner = GetValue(sourceZone, "Owner");
            object opponent = GetValue(owner, "Opponent");
            object field = GetValue(opponent, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return null;

            int sourceIndex = Convert.ToInt32(GetValue(sourceZone, "Index"));
            int opposingColumn = 2 - (sourceIndex % 3);

            object opposingOffense = zones.Cast<object>().FirstOrDefault(zone =>
                string.Equals(GetValue(zone, "Role")?.ToString(), "OFFENSE", StringComparison.Ordinal) &&
                Convert.ToInt32(GetValue(zone, "Index")) % 3 == opposingColumn);

            if (opposingOffense != null && GetValue(opposingOffense, "PlacedCard") != null)
                return opposingOffense;

            // If the opposing Offense slot is empty, the creature in Defense
            // directly behind it is no longer blocked and can be hit instead.
            object opposingDefense = zones.Cast<object>().FirstOrDefault(zone =>
                string.Equals(GetValue(zone, "Role")?.ToString(), "DEFENSE", StringComparison.Ordinal) &&
                Convert.ToInt32(GetValue(zone, "Index")) % 3 == opposingColumn);

            if (opposingDefense == null || GetValue(opposingDefense, "PlacedCard") == null)
                return null;

            MethodInfo isBlocked = opposingDefense.GetType().GetMethod("IsBlocked", InstanceFlags);
            if (isBlocked?.Invoke(opposingDefense, null) is bool blocked && blocked)
                return null;

            return opposingDefense;
        }

        private static void ApplyFiregrassSkill(object gamePlayer, object sourceZone)
        {
            ApplyFriendlySubtypeDamageBuff(sourceZone, "Fire");
        }

        private static void ApplyPetitDragonSkill(object gamePlayer, object sourceZone)
        {
            // Wind and Dragon are alternative tags: a creature with either subtype
            // receives one +1 damage modifier (not two if it has both).
            ApplyFriendlySubtypeDamageBuff(sourceZone, "Wind", "Dragon");
        }

        private static void ApplyFriendlySubtypeDamageBuff(object sourceZone, params string[] subtypes)
        {
            if (sourceZone == null)
                return;

            object owner = GetValue(sourceZone, "Owner");
            object field = GetValue(owner, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return;

            object sourcePlacedCard = GetValue(sourceZone, "PlacedCard");
            object sourceCard = GetValue(sourcePlacedCard, "Template");
            if (sourceCard == null)
                return;

            foreach (object friendlyZone in zones)
            {
                object placedCard = GetValue(friendlyZone, "PlacedCard");
                if (placedCard == null)
                    continue;

                string cardName = GetPlacedCardName(friendlyZone);
                if (subtypes.Any(subtype => HasCustomSubtype(cardName, subtype)))
                    AddTemporaryFlatDamageModifier(placedCard, sourceCard, 1);
            }
        }

        // Restrict Koumori Dragon's TARGET_ALLY selection to allied Dragons only.
        // This mirrors TerraTCG's normal target-selection flow; the skill handler
        // still validates the selected zone as a defensive check.
        private static void InstallKoumoriDragonTargetFilterHook()
        {
            if (_koumoriDragonCanAcceptZoneHook != null || _terraTCG == null)
                return;

            try
            {
                Type actionType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.GameActions.MoveCardOrAttackAction",
                    throwOnError: true);
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone",
                    throwOnError: true);
                MethodInfo canAcceptZone = actionType.GetMethod(
                    "CanAcceptZone", InstanceFlags, null, new[] { zoneType }, null)
                    ?? throw new MissingMethodException(actionType.FullName, "CanAcceptZone(Zone)");

                _koumoriDragonCanAcceptZoneHook = new ILHook(
                    canAcceptZone, EditKoumoriDragonCanAcceptZone);
                _addon?.Logger.Info(
                    "Installed Koumori Dragon allied-Dragon target filter for Dragon's Descent.");
            }
            catch (Exception exception)
            {
                _koumoriDragonCanAcceptZoneHook?.Dispose();
                _koumoriDragonCanAcceptZoneHook = null;
                _addon?.Logger.Error(
                    $"Could not install Koumori Dragon target filter: {exception.GetBaseException().Message}");
            }
        }

        private static void EditKoumoriDragonCanAcceptZone(ILContext il)
        {
            ILCursor cursor = new(il);
            ILLabel continueOriginal = cursor.DefineLabel();

            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(IsInvalidKoumoriDragonTarget);
            cursor.Emit(CecilOpCodes.Brfalse, continueOriginal);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueOriginal);
        }

        private static bool IsInvalidKoumoriDragonTarget(object action, object zone)
        {
            try
            {
                if (action == null || zone == null)
                    return false;

                object actionType = GetFieldValue(action, "actionType");
                if (!string.Equals(actionType?.ToString(), "TARGET_ALLY", StringComparison.Ordinal))
                    return false;

                object sourceZone = GetValue(action, "StartZone");
                string sourceName = GetPlacedCardName(sourceZone);
                object sourceOwner = GetValue(sourceZone, "Owner");

                if (string.Equals(sourceName, "KoumoriDragon", StringComparison.Ordinal))
                {
                    return !ReferenceEquals(GetValue(zone, "Owner"), sourceOwner) ||
                        GetValue(zone, "PlacedCard") == null ||
                        !IsDragonCreature(zone);
                }

                if (string.Equals(sourceName, "TheCursedDragon", StringComparison.Ordinal))
                {
                    return !ReferenceEquals(GetValue(zone, "Owner"), sourceOwner) ||
                        GetValue(zone, "PlacedCard") == null ||
                        !IsGaiaCreatureName(GetPlacedCardName(zone));
                }

                return false;
            }
            catch (Exception exception)
            {
                if (!_koumoriDragonTargetHookErrorLogged)
                {
                    _koumoriDragonTargetHookErrorLogged = true;
                    _addon?.Logger.Warn(
                        $"Koumori Dragon target filter fell back to TerraTCG validation: {exception.GetBaseException().Message}");
                }
                return false;
            }
        }

        private static void ApplyKoumoriDragonSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            // Reuse TerraTCG's own Dolphin -> Ocean Wish implementation. That
            // native skill already knows how to lower a placed creature's attack
            // Mana costs for the turn; the add-on only narrows its legal target
            // to a friendly Dragon and keeps Koumori Dragon's skill at 0 Mana.
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                GetValue(targetZone, "PlacedCard") == null ||
                !ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")) ||
                !IsDragonCreature(targetZone))
            {
                // The skill costs 0 Mana, so invalid selections do not need a refund.
                return;
            }

            try
            {
                Delegate oceanWish = GetNativeOceanWishSkillHandler();
                if (oceanWish == null)
                {
                    _addon?.Logger.Error(
                        "Koumori Dragon could not find TerraTCG's native Dolphin 'Ocean Wish' skill handler.");
                    return;
                }

                ParameterInfo[] parameters = oceanWish.Method.GetParameters();
                if (parameters.Length != 3)
                {
                    _addon?.Logger.Error(
                        $"Koumori Dragon found Ocean Wish, but its DoSkill delegate has {parameters.Length} parameters instead of 3.");
                    return;
                }

                // The base skill receives (GamePlayer, source Zone, selected Zone).
                // Passing Koumori Dragon as the source lets the original Ocean Wish
                // effect run unchanged on the selected Dragon.
                oceanWish.DynamicInvoke(gamePlayer, sourceZone, targetZone);
                _addon?.Logger.Info(
                    $"Koumori Dragon used native Ocean Wish on allied Dragon '{GetPlacedCardName(targetZone)}'.");
            }
            catch (Exception exception)
            {
                Exception root = exception is TargetInvocationException invocation && invocation.InnerException != null
                    ? invocation.InnerException
                    : exception;
                _addon?.Logger.Error(
                    $"Koumori Dragon could not apply native Ocean Wish: {root.GetBaseException().Message}");
            }
        }

        private static Delegate GetNativeOceanWishSkillHandler()
        {
            if (_oceanWishSkillHandler != null)
                return _oceanWishSkillHandler;
            if (_terraAllCards == null)
                return null;

            // Match by the skill's actual name, not by Dolphin's card name, so this
            // remains compatible if the base card is renamed or localized.
            foreach (object card in _terraAllCards.Cast<object>())
            {
                if (card == null || string.Equals(
                    GetValue(card, "Mod")?.ToString(), _addon?.Name, StringComparison.Ordinal))
                    continue;

                if (GetValue(card, "Skills") is not IEnumerable skills)
                    continue;

                foreach (object skill in skills.Cast<object>())
                {
                    string skillName = GetValue(skill, "Name")?.ToString() ?? string.Empty;
                    string normalizedName = new string(skillName
                        .Where(char.IsLetterOrDigit).ToArray());
                    if (!normalizedName.Contains("Ocean", StringComparison.OrdinalIgnoreCase) ||
                        !normalizedName.Contains("Wish", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (GetValue(skill, "DoSkill") is Delegate handler)
                    {
                        _oceanWishSkillHandler = handler;
                        _addon?.Logger.Info(
                            $"Found TerraTCG native Ocean Wish handler on card '{GetValue(card, "Name")}'.");
                        return _oceanWishSkillHandler;
                    }
                }
            }

            return null;
        }

        private static void ApplyMagicalKOFDragonsSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                GetValue(sourceZone, "PlacedCard") is not object sourcePlaced ||
                GetValue(targetZone, "PlacedCard") == null ||
                ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            // Reduce the attack on this placed copy only. The helper clones its
            // shared Card template and attack list before changing the damage.
            if (!TryReduceFirstAttackDamage(sourcePlaced, 3))
            {
                _addon?.Logger.Warn(
                    "Magical K. of Dragons' skill could not find a writable attack to reduce; the skill was refunded.");
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            DealSkillDamage(sourceZone, targetZone, 4);
        }

        private static bool TryReduceFirstAttackDamage(object placedCard, int reduction)
        {
            if (placedCard == null || reduction <= 0)
                return false;

            object template = GetValue(placedCard, "Template");
            if (template == null)
                return false;

            PropertyInfo attacksProperty = template.GetType().GetProperty(
                "Attacks", InstanceFlags | StaticFlags);
            if (attacksProperty?.GetValue(template) is not IList originalAttacks ||
                originalAttacks.Count == 0 || originalAttacks[0] == null)
                return false;

            object originalAttack = originalAttacks[0];
            int oldDamage = Convert.ToInt32(GetValue(originalAttack, "Damage") ?? 0);
            int newDamage = Math.Max(0, oldDamage - reduction);

            // TerraTCG shares Card templates between copies. Clone the template
            // and its attack list before changing the attack, so only this exact
            // PlacedCard is reduced. This also avoids a FlatDamageModifier, which
            // would incorrectly reduce the separate 4-damage skill effect too.
            MethodInfo cloneMethod = typeof(object).GetMethod(
                "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(typeof(object).FullName, "MemberwiseClone");
            object privateTemplate = cloneMethod.Invoke(template, null)
                ?? throw new InvalidOperationException("Could not clone Magical K. of Dragons' card template.");

            object attackListObject = Activator.CreateInstance(attacksProperty.PropertyType)
                ?? throw new InvalidOperationException("Could not create a private attack list.");
            if (attackListObject is not IList privateAttacks)
                throw new InvalidOperationException("The private attack list is not an IList.");

            for (int index = 0; index < originalAttacks.Count; index++)
            {
                object attackCopy = originalAttacks[index];
                if (index == 0 && attackCopy != null)
                {
                    // Attack may be a reference type in some TerraTCG builds.
                    // Use its native Copy method when available before editing it.
                    if (!attackCopy.GetType().IsValueType)
                    {
                        MethodInfo copyMethod = attackCopy.GetType().GetMethod("Copy", InstanceFlags);
                        attackCopy = copyMethod?.Invoke(attackCopy, null)
                            ?? cloneMethod.Invoke(attackCopy, null)
                            ?? attackCopy;
                    }

                    SetValue(attackCopy, "Damage", newDamage);
                }

                privateAttacks.Add(attackCopy);
            }

            attacksProperty.SetValue(privateTemplate, privateAttacks);
            SetValue(placedCard, "Template", privateTemplate);
            return true;
        }

        private static void ApplyTheCursedDragonSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            if (gamePlayer == null || sourceZone == null || targetZone == null ||
                GetValue(targetZone, "PlacedCard") is not object targetPlacedCard ||
                !ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")) ||
                !IsGaiaCreatureName(GetPlacedCardName(targetZone)))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            string targetName = GetPlacedCardName(targetZone);
            int reduction = HasCustomSubtype(targetName, "Fusion") ? 2 : 1;
            object sourceCard = GetValue(GetValue(sourceZone, "PlacedCard"), "Template");

            try
            {
                // This modifier belongs only to this PlacedCard. It never edits the
                // shared Card template, and TerraTCG removes it on END_TURN.
                AddTemporaryAttackCostReductionModifier(targetPlacedCard, sourceCard, reduction);
                _addon?.Logger.Info(
                    $"The Cursed Dragon reduced '{targetName}' attack cost by {reduction} for this turn.");
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"The Cursed Dragon could not apply its temporary attack-cost reduction: {exception.GetBaseException().Message}");
                RefundSkillManaOnly(gamePlayer, 1);
            }
        }

        private static void AddTemporaryAttackCostReductionModifier(
            object placedCard, object sourceCard, int amount)
        {
            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent",
                throwOnError: true);
            Type eventListType = typeof(List<>).MakeGenericType(gameEventType);
            IList removeOn = (IList)Activator.CreateInstance(eventListType);
            removeOn.Add(Enum.Parse(gameEventType, "END_TURN"));
            AddAttackCostReductionModifier(placedCard, sourceCard, amount, removeOn);
        }

        private static void AddPermanentAttackCostReductionModifier(object placedCard, int amount)
        {
            // Use a per-PlacedCard attack modifier instead of TerraTCG's native
            // AttackCostReductionModifier, which clamps attack costs at 1 MP.
            // This reduces the selected creature's attack by exactly 1 MP,
            // including 1 MP to 0 MP, and lasts until that creature leaves play.
            if (placedCard == null || amount <= 0)
                throw new ArgumentException("A placed card and positive reduction amount are required.");

            if (GetValue(placedCard, "CardModifiers") is not IList modifiers)
                throw new InvalidOperationException(
                    "Could not access the selected creature's CardModifiers list.");

            object modifier = Activator.CreateInstance(
                GetFusionPassiveModifierType(),
                [$"GaiaTheDragonChampionPermanentAttackCostReduction:{amount}"])
                ?? throw new InvalidOperationException(
                    "Could not create Gaia the Dragon Champion's permanent attack-cost modifier.");
            modifiers.Add(modifier);
        }

        private static void AddAttackCostReductionModifier(
            object placedCard, object sourceCard, int amount, IList removeOn)
        {
            if (placedCard == null || amount <= 0)
                throw new ArgumentException("A placed card and positive reduction amount are required.");

            Type modifierType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.AttackCostReductionModifier",
                throwOnError: true);
            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent",
                throwOnError: true);
            Type eventListType = typeof(List<>).MakeGenericType(gameEventType);
            ConstructorInfo constructor = modifierType.GetConstructors(InstanceFlags)
                .First(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 2 &&
                        parameters[0].ParameterType == typeof(int) &&
                        parameters[1].ParameterType == eventListType;
                });

            object modifier = constructor.Invoke(new object[] { amount, removeOn });
            if (sourceCard != null)
            {
                SetValue(modifier, "SourceCard", sourceCard);
                object texture = GetValue(sourceCard, "Texture");
                if (texture != null)
                    SetValue(modifier, "Texture", texture);
            }

            if (GetValue(placedCard, "CardModifiers") is not IList modifiers)
                throw new InvalidOperationException(
                    "Could not access the selected creature's CardModifiers list.");

            modifiers.Add(modifier);
        }

        private static void ApplyGaiaTheDragonChampionSkill(
            object gamePlayer, object sourceZone, object targetZone)
        {
            object sourcePlacedCard = GetValue(sourceZone, "PlacedCard");
            object targetPlacedCard = GetValue(targetZone, "PlacedCard");
            if (gamePlayer == null || sourcePlacedCard == null || targetPlacedCard == null ||
                ReferenceEquals(sourceZone, targetZone))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            object targetTemplate = GetValue(targetPlacedCard, "Template");
            if (GetValue(targetTemplate, "Attacks") is not IList attacks || attacks.Count == 0)
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            try
            {
                AddPermanentAttackCostReductionModifier(targetPlacedCard, 1);
                _addon?.Logger.Info(
                    $"Gaia the Dragon C. permanently reduced {GetPlacedCardName(targetZone)}'s attack cost by 1 MP.");
            }
            catch (Exception exception)
            {
                RefundSkillManaOnly(gamePlayer, 1);
                _addon?.Logger.Warn(
                    $"Gaia the Dragon C. could not apply its permanent attack-cost reduction: {exception.GetBaseException().Message}");
            }
        }

        private static void ApplyGaiaBlazeSkill(object gamePlayer)
        {
            if (gamePlayer == null || !LastDestroyedAllyFireByPlayer.TryGetValue(gamePlayer, out DestroyedMonsterRecord record))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            if (GaiaBlazeUsedFireRecordByPlayer.TryGetValue(gamePlayer, out DestroyedMonsterRecord used) &&
                ReferenceEquals(used, record))
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            object hand = GetValue(gamePlayer, "Hand");
            if (GetValue(hand, "Cards") is not IList cards)
            {
                RefundSkillManaOnly(gamePlayer, 1);
                return;
            }

            cards.Add(record.Template);
            GaiaBlazeUsedFireRecordByPlayer[gamePlayer] = record;
        }

        private static void AddPermanentAttackDamage(object zone, int amount)
        {
            if (zone == null || amount <= 0)
                return;

            object placed = GetValue(zone, "PlacedCard");
            if (placed == null)
                return;

            // TerraTCG's PlacedCard does not expose an Attacks property.
            // The attack list belongs to its Card template. Attack is a value
            // type, so write the modified boxed value back into the IList.
            object template = GetValue(placed, "Template");
            if (template == null)
                return;

            PropertyInfo attacksProperty = template.GetType().GetProperty(
                "Attacks", InstanceFlags | StaticFlags);
            if (attacksProperty?.GetValue(template) is not IList attacks || attacks.Count == 0)
                return;

            object boxedAttack = attacks[0];
            if (boxedAttack == null)
                return;

            int damage = Convert.ToInt32(GetValue(boxedAttack, "Damage") ?? 0);
            SetValue(boxedAttack, "Damage", damage + amount);
            attacks[0] = boxedAttack;

            if (attacksProperty.CanWrite)
                attacksProperty.SetValue(template, attacks);
        }

        private static void ApplyGaiaProminenceRekindle(object attackerZone)
        {
            object owner = GetValue(attackerZone, "Owner");
            if (owner == null || !LastDestroyedAllyFireByPlayer.TryGetValue(owner, out DestroyedMonsterRecord fireRecord))
                return;

            object field = GetValue(owner, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return;

            object destination = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") == null &&
                    string.Equals(GetValue(zone, "Role")?.ToString(), "OFFENSE", StringComparison.Ordinal))
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index")))
                .FirstOrDefault();
            destination ??= zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") == null &&
                    string.Equals(GetValue(zone, "Role")?.ToString(), "DEFENSE", StringComparison.Ordinal))
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index")))
                .FirstOrDefault();

            if (destination == null)
            {
                AddCardToHand(owner, "SpiralFusion");
                return;
            }

            try
            {
                Type zoneType = _terraTCG.Code.GetType("TerraTCG.Common.GameSystem.GameState.Zone", true);
                MethodInfo placeCard = zoneType.GetMethod("PlaceCard", InstanceFlags, null, [_cardType, typeof(int)], null);
                placeCard.Invoke(destination, [fireRecord.Template, 0]);
                object revived = GetValue(destination, "PlacedCard");
                QueuePlaceCardAnimation(destination, revived);
                Type fieldType = _terraTCG.Code.GetType("TerraTCG.Common.GameSystem.GameState.Field", true);
                Type eventType = _terraTCG.Code.GetType("TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", true);
                MethodInfo clear = fieldType.GetMethod("ClearModifiers", InstanceFlags, null, [_gamePlayerType, zoneType, eventType], null);
                clear?.Invoke(field, [owner, destination, Enum.Parse(eventType, "CREATURE_ENTERED")]);
            }
            catch (Exception ex)
            {
                _addon?.Logger.Warn($"Gaia Prominence Rekindle could not summon the Fire card: {ex.GetBaseException().Message}");
            }
        }

        private static void ApplyCelticGuardianSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            if (targetZone == null || GetValue(targetZone, "PlacedCard") is not object placedCard)
                return;

            object sourceCard = GetValue(GetValue(sourceZone, "PlacedCard"), "Template");
            // Native ReduceDamageModifier is TerraTCG's Sturdy keyword modifier.
            // Its END_TURN rule keeps Sturdy through the opponent's next turn.
            AddTimedCardModifier(placedCard, "ReduceDamageModifier", 1, "END_TURN", sourceCard);
        }

        private static void ApplyMysticalElfSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            if (targetZone == null || GetValue(targetZone, "PlacedCard") is not object placedCard)
                return;

            MethodInfo heal = placedCard.GetType().GetMethod(
                "Heal", InstanceFlags, null, [typeof(int)], null)
                ?? throw new MissingMethodException(placedCard.GetType().FullName, "Heal(int)");
            heal.Invoke(placedCard, [1]);
        }

        private static void RefundSkillManaOnly(object gamePlayer, int amount)
        {
            if (gamePlayer == null || amount <= 0)
                return;

            object resources = GetValue(gamePlayer, "Resources");
            if (resources == null)
                return;

            MethodInfo useResource = resources.GetType().GetMethod(
                "UseResource", InstanceFlags, null,
                [typeof(int), typeof(int), typeof(int)], null);
            if (useResource == null)
                return;

            object refunded = useResource.Invoke(resources, [0, -amount, 0]);
            SetValue(gamePlayer, "Resources", refunded);
        }

        private static void DealSkillDamage(object sourceZone, object targetZone, int baseDamage)
        {
            if (sourceZone == null || targetZone == null || GetValue(targetZone, "PlacedCard") == null)
                return;

            int modifiedDamage = CalculateSkillAttackDamage(sourceZone, targetZone, baseDamage);
            DamageZone(targetZone, modifiedDamage, GetPlacedCardName(sourceZone));
        }

        private static int CalculateSkillAttackDamage(object sourceZone, object targetZone, int baseDamage)
        {
            Type attackType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Attack", throwOnError: true);
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);

            object attack = Activator.CreateInstance(attackType);
            SetValue(attack, "Damage", baseDamage);
            SetValue(attack, "Cost", 0);
            SetValue(attack, "SelfDamage", 0);

            MethodInfo modifyAttack = modifierInterface.GetMethod("ModifyAttack", InstanceFlags);
            MethodInfo modifyIncomingAttack = modifierInterface.GetMethod("ModifyIncomingAttack", InstanceFlags);

            object sourcePlaced = GetValue(sourceZone, "PlacedCard");
            object sourceOwner = GetValue(sourceZone, "Owner");
            object sourceField = GetValue(sourceOwner, "Field");
            attack = ApplyRefAttackModifiers(
                attack, sourceZone, targetZone, modifyAttack,
                GetValue(sourcePlaced, "CardModifiers"),
                GetValue(sourceField, "CardModifiers"));

            object targetPlaced = GetValue(targetZone, "PlacedCard");
            object targetOwner = GetValue(targetZone, "Owner");
            object targetField = GetValue(targetOwner, "Field");
            attack = ApplyRefAttackModifiers(
                attack, sourceZone, targetZone, modifyIncomingAttack,
                GetValue(targetPlaced, "CardModifiers"),
                GetValue(targetField, "CardModifiers"));

            return Math.Max(0, Convert.ToInt32(GetValue(attack, "Damage")));
        }

        private static object ApplyRefAttackModifiers(
            object attack, object sourceZone, object targetZone, MethodInfo method,
            object placedModifiers, object fieldModifiers)
        {
            if (method == null)
                return attack;

            foreach (object modifier in EnumerateObjects(placedModifiers).Concat(EnumerateObjects(fieldModifiers)))
            {
                object[] args = [attack, sourceZone, targetZone];
                method.Invoke(modifier, args);
                attack = args[0] ?? attack;
            }

            return attack;
        }

        private static IEnumerable<object> EnumerateObjects(object collection)
        {
            return collection is IEnumerable enumerable
                ? enumerable.Cast<object>()
                : Enumerable.Empty<object>();
        }

        private static void QueuePlaceCardAnimation(object zone, object placedCard)
        {
            if (zone == null || placedCard == null)
                return;

            Type animationType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.Drawing.Animations.PlaceCardAnimation", throwOnError: true);
            ConstructorInfo constructor = animationType.GetConstructors(InstanceFlags)
                .First(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 1 && parameters[0].ParameterType.IsInstanceOfType(placedCard);
                });

            object animation = constructor.Invoke([placedCard]);
            MethodInfo queueAnimation = zone.GetType().GetMethod("QueueAnimation", InstanceFlags)
                ?? throw new MissingMethodException(zone.GetType().FullName, "QueueAnimation");
            queueAnimation.Invoke(zone, [animation]);
        }

        // --------------------------------------------------------------------
        // Curse of Dragon Fire: native Expert promotion over Dark or Fire Dragons.
        // --------------------------------------------------------------------

        private static Delegate CreateCurseOfDragonFirePromotionPredicate(Type delegateType)
        {
            MethodInfo invoke = delegateType.GetMethod("Invoke")
                ?? throw new MissingMethodException(delegateType.FullName, "Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            if (parameters.Length != 2)
                throw new InvalidOperationException(
                    $"Unexpected CanPromote signature: {delegateType.FullName}.");

            MethodInfo predicate = typeof(TerraTCGBridge).GetMethod(
                nameof(CanCurseOfDragonFirePromote), StaticFlags)
                ?? throw new MissingMethodException(
                    typeof(TerraTCGBridge).FullName, nameof(CanCurseOfDragonFirePromote));
            Expression body = Expression.Call(
                predicate,
                Expression.Convert(parameters[0], typeof(object)),
                Expression.Convert(parameters[1], typeof(object)));
            return Expression.Lambda(delegateType, body, parameters).Compile();
        }

        private static bool CanCurseOfDragonFirePromote(object zone, object expertCard)
        {
            if (zone == null || expertCard == null)
                return false;

            object placedCard = GetValue(zone, "PlacedCard");
            object template = GetValue(placedCard, "Template");
            string targetName = GetValue(template, "Name") as string;
            if (string.IsNullOrWhiteSpace(targetName))
                return false;

            bool isDragon = HasCustomSubtype(targetName, "Dragon");
            bool isDark = HasCustomSubtype(targetName, "Dark");
            bool isFire = HasCustomSubtype(targetName, "Fire");
            return isDragon && (isDark || isFire);
        }

        private static Delegate CreateGaiaExpertPromotionPredicate(Type delegateType, string cardName)
        {
            MethodInfo invoke = delegateType.GetMethod("Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name)).ToArray();
            MethodInfo predicate = typeof(TerraTCGBridge).GetMethod(nameof(CanGaiaExpertPromote), StaticFlags);
            Expression body = Expression.Call(predicate,
                Expression.Convert(parameters[0], typeof(object)),
                Expression.Convert(parameters[1], typeof(object)),
                Expression.Constant(cardName));
            return Expression.Lambda(delegateType, body, parameters).Compile();
        }

        private static bool CanGaiaExpertPromote(object zone, object expertCard, string cardName)
        {
            string target = GetPlacedCardName(zone);
            if (string.IsNullOrWhiteSpace(target)) return false;
            if (cardName is "GaiaKnightOfEarth" or "LordGaia")
                return HasCustomSubtype(target, "Earth") && HasCustomSubtype(target, "Warrior");
            if (cardName == "GaiaBlaze")
                return (HasCustomSubtype(target, "Fire") && HasCustomSubtype(target, "Warrior")) ||
                    HasCustomSubtype(target, "Fusion") || HasCustomSubtype(target, "Expert");
            return false;
        }

        private static Delegate CreateSuperQuantWLayerPromotionPredicate(Type delegateType)
        {
            MethodInfo invoke = delegateType.GetMethod("Invoke")
                ?? throw new MissingMethodException(delegateType.FullName, "Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            MethodInfo predicate = typeof(TerraTCGBridge).GetMethod(
                nameof(CanSuperQuantWLayerPromote), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(CanSuperQuantWLayerPromote));
            Expression body = Expression.Call(
                predicate,
                Expression.Convert(parameters[0], typeof(object)),
                Expression.Convert(parameters[1], typeof(object)));
            return Expression.Lambda(delegateType, body, parameters).Compile();
        }

        private static bool CanSuperQuantWLayerPromote(object zone, object expertCard)
        {
            string targetName = GetPlacedCardName(zone);
            if (string.IsNullOrWhiteSpace(targetName))
                return false;

            return HasCustomSubtype(targetName, "Super Quant") || IsLightFairyCreature(zone);
        }

        private static bool IsLightFairyCreature(object zone)
        {
            string cardName = GetPlacedCardName(zone);
            if (HasCustomSubtype(cardName, "Light") && HasCustomSubtype(cardName, "Fairy"))
                return true;

            object placed = GetValue(zone, "PlacedCard");
            object template = GetValue(placed, "Template");
            object subtypes = TryGetValue(template, "SubTypes") ?? TryGetValue(template, "Subtypes");
            if (subtypes is not IEnumerable nativeSubtypes)
                return false;

            bool hasLight = false;
            bool hasFairy = false;
            foreach (object subtype in nativeSubtypes)
            {
                string name = subtype?.ToString();
                hasLight |= string.Equals(name, "LIGHT", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "Light", StringComparison.OrdinalIgnoreCase);
                hasFairy |= string.Equals(name, "FAIRY", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "Fairy", StringComparison.OrdinalIgnoreCase);
            }

            return hasLight && hasFairy;
        }

        // --------------------------------------------------------------------
        // Silver Fang's Raigeki buff must be applied after Zone.PlaceCard returns.
        // TerraTCG enumerates PlacedCard.CardModifiers.Concat(Field.CardModifiers)
        // during placement; mutating the placed card's modifier list from
        // ModifyCardEntrance invalidates that enumerator. This hook drains the
        // queued effects only after the native placement method has completed.
        // --------------------------------------------------------------------

        private static void InstallZonePlaceCardPostHook()
        {
            if (_zonePlaceCardExitHook != null || _terraTCG == null)
                return;

            try
            {
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                MethodInfo placeCard = zoneType.GetMethod(
                    "PlaceCard", InstanceFlags, binder: null,
                    types: [_cardType, typeof(int)], modifiers: null)
                    ?? throw new MissingMethodException(zoneType.FullName, "PlaceCard(Card, int)");

                _zonePlaceCardExitHook = new ILHook(placeCard, EditZonePlaceCardPostHook);
                _addon?.Logger.Info(
                    "Installed post-placement hook for deferred Silver Fang modifiers.");
            }
            catch (Exception exception)
            {
                _zonePlaceCardExitHook?.Dispose();
                _zonePlaceCardExitHook = null;
                _addon?.Logger.Error(
                    $"Could not install deferred Silver Fang placement hook: {exception}");
            }
        }

        private static void EditZonePlaceCardPostHook(ILContext il)
        {
            ILCursor cursor = new(il);
            bool injected = false;

            while (cursor.TryGotoNext(
                MoveType.Before, instruction => instruction.MatchRet()))
            {
                cursor.Emit(CecilOpCodes.Ldarg_0);
                cursor.EmitDelegate<Action<object>>(OnZonePlaceCardCompleted);
                cursor.Index++;
                injected = true;
            }

            if (!injected)
                throw new InvalidOperationException(
                    "Could not find a return point in Zone.PlaceCard(Card, int).");
        }

        private static void OnZonePlaceCardCompleted(object zone)
        {
            if (zone == null)
                return;

            if (PendingSilverFangBuffZones.Remove(zone))
            {
                try { ApplySilverFangRaigekiBuff(zone); }
                catch (Exception exception)
                {
                    _addon?.Logger.Warn($"Silver Fang's deferred Raigeki bonus failed: {exception.GetBaseException().Message}");
                }
            }

            if (PendingSuperQuantWLayerBuffs.Remove(zone, out int wLayerBuff))
            {
                try { ApplySuperQuantWLayerBuff(zone, wLayerBuff); }
                catch (Exception exception)
                {
                    _addon?.Logger.Warn($"White Layer's deferred Super Quant attack buff failed: {exception.GetBaseException().Message}");
                }
            }

            string placedName = GetPlacedCardName(zone);
            if (string.Equals(placedName, "CardcarD", StringComparison.Ordinal))
                PendingCardcarDZealousZones.Add(zone);

            if (string.Equals(placedName, "GaiaProminence", StringComparison.Ordinal))
                PendingGaiaProminenceSummonZones.Add(zone);

            if (IsGaiaCreatureName(placedName))
            {
                // Zone.PlaceCard returns before the enclosing summon action has
                // necessarily finished updating the creature's exerted state.
                // Defer Gaia Origin's readying until PostUpdateEverything so the
                // action cannot immediately pause the creature again afterward.
                PendingGaiaOriginEntryZones.Add(zone);
            }
        }

        // --------------------------------------------------------------------
        // Gaia the Magical K.: ready the next Dragon creature played from hand.
        // The card's entry modifier arms the pending effect when Gaia is summoned.
        // Hook DeployCreatureAction.Complete so the effect is consumed only after
        // TerraTCG successfully completes a Dragon play from hand (not Monster Reborn).
        // --------------------------------------------------------------------

        private static void InstallGaiaReadyDragonDeployCompleteHook()
        {
            if (_gaiaReadyDragonDeployCompleteHook != null || _terraTCG == null)
                return;

            try
            {
                Type deployActionType = _terraTCG.Code.GetType(
                    ActionNamespace + "DeployCreatureAction", throwOnError: true);
                MethodInfo complete = deployActionType.GetMethod(
                    "Complete", InstanceFlags, binder: null,
                    types: Type.EmptyTypes, modifiers: null)
                    ?? throw new MissingMethodException(deployActionType.FullName, "Complete()");

                _gaiaReadyDragonDeployCompleteHook = new ILHook(
                    complete, EditGaiaReadyDragonDeployComplete);
                _addon?.Logger.Info(
                    "Installed Gaia the Magical K. hand-play completion hook.");
            }
            catch (Exception exception)
            {
                _gaiaReadyDragonDeployCompleteHook?.Dispose();
                _gaiaReadyDragonDeployCompleteHook = null;
                _addon?.Logger.Error(
                    $"Could not install Gaia the Magical K. hand-play hook: {exception}");
            }
        }

        private static void EditGaiaReadyDragonDeployComplete(ILContext il)
        {
            ILCursor cursor = new(il);
            bool injected = false;
            while (cursor.TryGotoNext(
                MoveType.Before, instruction => instruction.MatchRet()))
            {
                cursor.Emit(CecilOpCodes.Ldarg_0);
                cursor.EmitDelegate<Action<object>>(OnDeployCreatureActionCompleted);
                cursor.Index++;
                injected = true;
            }

            if (!injected)
                throw new InvalidOperationException(
                    "Could not find the return point in DeployCreatureAction.Complete().");
        }

        private static void OnDeployCreatureActionCompleted(object action)
        {
            try
            {
                if (action == null)
                    return;

                object playedCard = GetFieldValue(action, "card");
                object player = GetFieldValue(action, "player");
                object zone = GetFieldValue(action, "zone");
                if (playedCard == null || player == null || zone == null)
                    return;

                string playedCardName = GetValue(playedCard, "Name") as string;

                object gaiaOwner = GetValue(zone, "Owner") ?? player;
                if (IsGaiaCreatureName(playedCardName) && HasGaiaOrigin(gaiaOwner))
                {
                    // DeployCreatureAction.Complete runs after TerraTCG applies its
                    // default exerted state. Reapply the aura and readiness here so
                    // Gaia Origin and newly played Gaia allies can attack this turn.
                    RefreshGaiaOriginAura(gaiaOwner, zone);
                    object gaiaPlacedCard = GetValue(zone, "PlacedCard");
                    if (gaiaPlacedCard != null)
                    {
                        SetValue(gaiaPlacedCard, "IsExerted", false);
                        _addon?.Logger.Info(
                            $"Gaia Origin readied {playedCardName} after DeployCreatureAction completed.");
                    }
                }

                if (string.Equals(
                    playedCardName, "GaiaTheMagicalK", StringComparison.Ordinal))
                {
                    // Backup trigger after the successful hand-play. The card's
                    // entry modifier normally arms this already, but this also
                    // covers alternate placement paths that skip that callback.
                    PlayersWithReadyDragonPending.Add(player);
                    _addon?.Logger.Info(
                        "Gaia the Magical K. triggered: the next Dragon played from hand will enter ready.");
                    return;
                }

                if (!PlayersWithReadyDragonPending.Contains(player) ||
                    !IsDragonCreature(zone))
                    return;

                object placedCard = GetValue(zone, "PlacedCard");
                object placedTemplate = GetValue(placedCard, "Template");
                string placedName = GetValue(placedTemplate, "Name") as string;
                if (placedCard == null ||
                    !string.Equals(playedCardName, placedName, StringComparison.Ordinal))
                    return;

                SetValue(placedCard, "IsExerted", false);
                PlayersWithReadyDragonPending.Remove(player);
                _addon?.Logger.Info(
                    $"Gaia the Magical K. readied {placedName} after it was played from hand.");
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Gaia the Magical K. could not process a hand-played Dragon: {exception.GetBaseException().Message}");
            }
        }

        // --------------------------------------------------------------------
        // Flame Ghost: allow its on-field skill to target either player's field.
        // TerraTCG's TARGET_ALLY action is hard-coded to player.Owns(zone), so
        // extend only Flame Ghost's target validation and serialize an accepted
        // enemy target as SKILL (which Receive() maps to the opponent's field).
        // --------------------------------------------------------------------

        private static void InstallFlameGhostAnyTargetHooks()
        {
            if (_flameGhostCanAcceptZoneHook != null || _terraTCG == null)
                return;

            try
            {
                Type actionType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.GameActions.MoveCardOrAttackAction",
                    throwOnError: true);
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone",
                    throwOnError: true);

                MethodInfo canAcceptZone = actionType.GetMethod(
                    "CanAcceptZone", InstanceFlags, null, new[] { zoneType }, null)
                    ?? throw new MissingMethodException(actionType.FullName, "CanAcceptZone(Zone)");
                MethodInfo acceptZone = actionType.GetMethod(
                    "AcceptZone", InstanceFlags, null, new[] { zoneType }, null)
                    ?? throw new MissingMethodException(actionType.FullName, "AcceptZone(Zone)");

                _flameGhostCanAcceptZoneHook = new ILHook(
                    canAcceptZone, EditFlameGhostCanAcceptZone);
                _flameGhostAcceptZoneHook = new ILHook(
                    acceptZone, EditFlameGhostAcceptZone);

                _addon?.Logger.Info(
                    "Installed Flame Ghost any-creature targeting and Card Trader protection hooks.");
            }
            catch (Exception exception)
            {
                _flameGhostCanAcceptZoneHook?.Dispose();
                _flameGhostCanAcceptZoneHook = null;
                _flameGhostAcceptZoneHook?.Dispose();
                _flameGhostAcceptZoneHook = null;
                _addon?.Logger.Error(
                    $"Could not install Flame Ghost any-target hooks: {exception}");
            }
        }

        private static void EditFlameGhostCanAcceptZone(ILContext il)
        {
            ILCursor cursor = new(il);

            // Elusive rejects Card Trader's own zone as an attack or skill target
            // while its owner has another card in play. Other occupied zones,
            // including cards positioned behind Card Trader, remain targetable.
            ILLabel continueCardTrader = cursor.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(IsProtectedCardTraderTarget);
            cursor.Emit(CecilOpCodes.Brfalse, continueCardTrader);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueCardTrader);

            // Hexproof blocks opposing SKILL target actions before TerraTCG
            // accepts the destination. Friendly skills remain valid.
            ILLabel continueHexproof = cursor.DefineLabel();
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(
                IsOpposingSkillTargetingHexproofCreature);
            cursor.Emit(CecilOpCodes.Brfalse, continueHexproof);
            cursor.Emit(CecilOpCodes.Ldc_I4_0);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueHexproof);

            ILLabel continueOriginal = cursor.DefineLabel();
            // Allow the add-on's any-creature target skills to select an enemy
            // creature. All other actions use TerraTCG's original validation.
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, object, bool>>(
                CanFlameGhostTargetOpponentZone);
            cursor.Emit(CecilOpCodes.Brfalse, continueOriginal);
            cursor.Emit(CecilOpCodes.Ldc_I4_1);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueOriginal);
        }

        private static bool IsOpposingSkillTargetingHexproofCreature(object action, object zone)
        {
            try
            {
                if (action == null || zone == null || GetValue(zone, "PlacedCard") == null ||
                    !string.Equals(GetPlacedCardName(zone), "GaiaDrake", StringComparison.Ordinal))
                    return false;

                string actionType = GetFieldValue(action, "actionType")?.ToString();
                if (actionType is not ("SKILL" or "TARGET_ALLY"))
                    return false;

                object player = GetFieldValue(action, "player");
                object opponent = GetValue(player, "Opponent");
                return opponent != null && ReferenceEquals(GetValue(zone, "Owner"), opponent);
            }
            catch (Exception ex)
            {
                _addon?.Logger.Warn($"Gaia Drake Hexproof target check failed safely: {ex.GetBaseException().Message}");
                return false;
            }
        }

        private static void EditFlameGhostAcceptZone(ILContext il)
        {
            ILCursor cursor = new(il);

            // Accepted enemy targets must be serialized as SKILL, not
            // TARGET_ALLY, because TerraTCG.Receive maps SKILL to opponent zones.
            cursor.Emit(CecilOpCodes.Ldarg_0);
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Action<object, object>>(
                PrepareFlameGhostOpponentTarget);
        }

        private static bool CanFlameGhostTargetOpponentZone(object action, object zone)
        {
            try
            {
                if (action == null || zone == null)
                    return false;

                object actionType = GetFieldValue(action, "actionType");
                if (!string.Equals(actionType?.ToString(), "TARGET_ALLY", StringComparison.Ordinal))
                    return false;

                object startZone = GetValue(action, "StartZone");
                object sourcePlacedCard = GetValue(startZone, "PlacedCard");
                string sourceName = GetPlacedCardName(startZone);
                if (sourceName is not ("FlameGhost" or "MagicalKOFDragons" or "GaiaTheDragonChampion" or
                    "Castel" or "SuperQuantMechBeastLusterrex" or "SuperQuantMechBeastAeroboros"))
                    return false;

                if (Convert.ToBoolean(GetValue(sourcePlacedCard, "IsExerted") ?? true))
                    return false;

                object player = GetFieldValue(action, "player");
                object opponent = GetValue(player, "Opponent");
                object targetPlaced = GetValue(zone, "PlacedCard");
                if (opponent == null || !ReferenceEquals(GetValue(zone, "Owner"), opponent) || targetPlaced == null)
                    return false;

                // Lusterrex reduces Health by 1, but its effect must never defeat a
                // creature, so one-Health targets are not accepted by the selector.
                if (sourceName == "SuperQuantMechBeastLusterrex" &&
                    Convert.ToInt32(GetValue(targetPlaced, "CurrentHealth") ?? 0) <= 1)
                    return false;

                return true;
            }
            catch (Exception exception)
            {
                LogFlameGhostTargetHookError(exception);
                return false;
            }
        }

        private static void PrepareFlameGhostOpponentTarget(object action, object zone)
        {
            try
            {
                if (!CanFlameGhostTargetOpponentZone(action, zone))
                    return;

                FieldInfo actionTypeField = action.GetType().GetField(
                    "actionType", InstanceFlags)
                    ?? throw new MissingFieldException(action.GetType().FullName, "actionType");

                object skillActionType = Enum.Parse(actionTypeField.FieldType, "SKILL");
                actionTypeField.SetValue(action, skillActionType);
            }
            catch (Exception exception)
            {
                LogFlameGhostTargetHookError(exception);
            }
        }

        private static void LogFlameGhostTargetHookError(Exception exception)
        {
            if (_flameGhostTargetHookErrorLogged)
                return;

            _flameGhostTargetHookErrorLogged = true;
            _addon?.Logger.Warn(
                $"Flame Ghost any-target skill fallback used: {exception.GetBaseException().Message}");
        }

        private static void ApplyFlameGhostBleedSkill(object gamePlayer, object sourceZone, object targetZone)
        {
            // The Flame Ghost target hook allows either player's occupied field zones.
            // Do not impose the normal TARGET_ALLY ownership restriction here.
            if (gamePlayer == null || targetZone == null)
                return;

            object targetPlacedCard = GetValue(targetZone, "PlacedCard");
            if (targetPlacedCard == null)
                return;

            if (GetValue(targetPlacedCard, "CardModifiers") is not IList modifiers)
                throw new InvalidOperationException(
                    "Could not access the selected creature's modifier list for Flame Ghost's Bleeding skill.");

            Type bleedType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.BleedModifier",
                throwOnError: true);

            ConstructorInfo bleedConstructor = bleedType.GetConstructors(InstanceFlags)
                .FirstOrDefault(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 2 && parameters[0].ParameterType == typeof(int);
                })
                ?? throw new MissingMethodException(bleedType.FullName, ".ctor(int, List<GameEvent>)");

            // A null removeOn list makes TerraTCG's native BleedModifier persist
            // until a card effect cleanses the Bleeding status.
            modifiers.Add(bleedConstructor.Invoke(new object[] { 1, null }));
        }

        // --------------------------------------------------------------------
        // Shared Fusion-skill pipeline.
        // Every Fusion Summon effect must come through ResolveFusionSkill so
        // availability (99-Mana lockout), wrong-target validation, failure refunds,
        // and successful post-resolution cost restoration stay consistent.
        // --------------------------------------------------------------------

        private static bool IsFusionSkillCard(string cardName)
        {
            if (string.IsNullOrWhiteSpace(cardName))
                return false;

            CardDefinition definition = Definitions.FirstOrDefault(entry =>
                string.Equals(entry.Name, cardName, StringComparison.Ordinal));
            if (definition == null || string.IsNullOrWhiteSpace(definition.SkillHandler))
                return false;

            // Only these handlers actually perform a Fusion Summon. A creature
            // skill that creates a Fusion spell in hand is not itself a Fusion skill.
            return definition.SkillHandler is "Polymerization" or "SpiralFusion" or "FlashFusion";
        }

        private static string GetFusionSkillCategory(string cardName)
        {
            // Spiral Fusion only summons true Gaia Fusions. Flash Fusion can also
            // summon Fusions that are Gaia-related but are not Gaia creatures.
            if (string.Equals(cardName, "SpiralFusion", StringComparison.Ordinal))
                return "GAIA";
            if (string.Equals(cardName, "FlashFusion", StringComparison.Ordinal))
                return "GAIA_OR_RELATED";
            return null;
        }

        private static int GetFusionSkillBaseCost(string cardName)
        {
            CardDefinition definition = Definitions.FirstOrDefault(entry =>
                string.Equals(entry.Name, cardName, StringComparison.Ordinal));
            return Math.Max(0, definition?.SkillCost ?? 0);
        }

        private static bool CanUseFusionSkill(
            object gamePlayer, string cardName, string targetCreatureName, object requiredSourceZone = null)
        {
            if (gamePlayer == null || !IsFusionSkillCard(cardName))
                return false;

            string category = GetFusionSkillCategory(cardName);
            return string.IsNullOrWhiteSpace(targetCreatureName)
                ? HasAvailableFusion(gamePlayer, category, requiredSourceZone)
                : CanFuseUsingTargetName(gamePlayer, targetCreatureName, category, requiredSourceZone);
        }

        private static bool ResolveFusionSkill(
            object gamePlayer,
            object targetZone,
            string sourceCardName,
            string fusionCategory,
            int bonusAttack,
            int damageToFusion = 0,
            object requiredSourceZone = null)
        {
            if (CompleteFusion(gamePlayer, targetZone, fusionCategory, bonusAttack, damageToFusion,
                requiredSourceZone))
            {
                CachePostResolutionSkillCost(sourceCardName);
                return true;
            }

            RefundFailedFusionSkillMana(gamePlayer, sourceCardName);
            return false;
        }

        private static void RefundFailedFusionSkillMana(object gamePlayer, string sourceCardName)
        {
            if (gamePlayer == null)
                return;

            CardDefinition definition = Definitions.FirstOrDefault(entry =>
                string.Equals(entry.Name, sourceCardName, StringComparison.Ordinal));
            if (definition == null)
                return;

            int manaCost = GetFusionSkillBaseCost(sourceCardName);
            if (manaCost > 0)
            {
                object resources = GetValue(gamePlayer, "Resources");
                if (resources == null)
                    throw new InvalidOperationException(
                        $"Could not read player resources for the {sourceCardName} Fusion refund.");

                MethodInfo useResource = resources.GetType().GetMethod(
                    "UseResource",
                    InstanceFlags,
                    binder: null,
                    types: [typeof(int), typeof(int), typeof(int)],
                    modifiers: null)
                    ?? throw new MissingMethodException(
                        resources.GetType().FullName, "UseResource(int, int, int)");

                // ApplySkillAction subtracts the printed cost after DoSkill returns.
                // Applying the same amount as a negative mana payment here makes a
                // failed/wrong-target Fusion a net-zero cost.
                object refundedResources = useResource.Invoke(resources, [0, -manaCost, 0]);
                SetValue(gamePlayer, "Resources", refundedResources);
            }

            bool isSpell = (definition.CustomSubtypes ?? Array.Empty<string>()).Any(subtype =>
                string.Equals(subtype, "Spell", StringComparison.OrdinalIgnoreCase));
            if (isSpell)
            {
                // ApplySkillAction removes the played spell after DoSkill returns.
                // Put a replacement copy in hand now, so the failed spell is returned.
                AddCardToHand(gamePlayer, sourceCardName);
            }
            else
            {
                // Creature/card effects are not consumed. Queue their printed skill
                // cost for restoration on the next skill preview so the ability is
                // refreshed without creating another copy of its source creature.
                CachePostResolutionSkillCost(sourceCardName);
            }
        }

        private static void ApplyPolymerizationSkill(object gamePlayer, object targetZone)
        {
            ResolveFusionSkill(gamePlayer, targetZone, "Polymerization", null, 0);
        }

        private static void ApplySpiralFusionSkill(object gamePlayer, object targetZone)
        {
            ResolveFusionSkill(gamePlayer, targetZone, "SpiralFusion", "GAIA", 1);
        }

        private static void ApplyFlashFusionSkill(object gamePlayer, object targetZone)
        {
            ResolveFusionSkill(gamePlayer, targetZone, "FlashFusion", "GAIA_OR_RELATED", 0, damageToFusion: 1);
        }

        private static void ApplyCurseOfDragonFireCreateSpiralSkill(object gamePlayer)
        {
            // Curse of Dragon Fire no longer performs a Fusion directly. Its
            // 1-Mana skill simply creates Spiral Fusion in its controller's hand.
            AddCardToHand(gamePlayer, "SpiralFusion");
        }

        private static void InstallNullSafeZoneColorHook()
        {
            if (_nullSafeZoneColorHook != null || _terraTCG == null)
                return;

            try
            {
                Type idleAnimationType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.Drawing.Animations.IdleAnimation",
                    throwOnError: true);
                MethodInfo zoneColor = idleAnimationType.GetMethods(InstanceFlags | StaticFlags)
                    .FirstOrDefault(method => method.Name == "ZoneColor" &&
                        method.GetParameters().Length == 2 &&
                        method.GetParameters()[0].ParameterType.Name == "PlacedCard" &&
                        method.ReturnType == typeof(Color));

                if (zoneColor == null)
                    throw new MissingMethodException(idleAnimationType.FullName, "ZoneColor(PlacedCard, Nullable<Boolean>)");

                _nullSafeZoneColorHook = new ILHook(
                    zoneColor, il => EditNullSafeZoneColor(il, zoneColor.IsStatic));
                _addon?.Logger.Info(
                    "Installed a null-safe TerraTCG zone-color guard for tribute and empty-zone animations.");
            }
            catch (Exception exception)
            {
                _nullSafeZoneColorHook?.Dispose();
                _nullSafeZoneColorHook = null;
                _addon?.Logger.Error(
                    $"Could not install TerraTCG's null-safe zone-color guard: {exception}");
            }
        }

        private static void EditNullSafeZoneColor(ILContext il, bool isStatic)
        {
            ILCursor cursor = new(il) { Index = 0 };
            ILLabel continueOriginal = il.DefineLabel();

            // ZoneColor is usually static, but account for either method shape.
            cursor.Emit(isStatic ? CecilOpCodes.Ldarg_0 : CecilOpCodes.Ldarg_1);
            cursor.EmitDelegate<Func<object, bool>>(placedCard => placedCard == null);
            cursor.Emit(CecilOpCodes.Brfalse, continueOriginal);
            cursor.EmitDelegate<Func<Color>>(() => Color.White);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueOriginal);
        }

        private static void ClearZoneAnimationQueue(object zone)
        {
            if (zone == null)
                throw new ArgumentNullException(nameof(zone));

            FieldInfo animationQueueField = null;
            for (Type currentType = zone.GetType(); currentType != null; currentType = currentType.BaseType)
            {
                animationQueueField = currentType.GetField(
                    "animationQueue",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly);
                if (animationQueueField != null)
                    break;
            }

            if (animationQueueField == null)
                throw new MissingFieldException(zone.GetType().FullName, "animationQueue");

            if (animationQueueField.GetValue(zone) is not IList animationQueue)
                throw new InvalidOperationException(
                    $"{zone.GetType().FullName}.animationQueue was not an IList.");

            animationQueue.Clear();
        }

        private static bool CompleteFusion(
            object gamePlayer, object targetZone, string fusionCategory, int bonusAttack,
            int damageToFusion, object requiredSourceZone = null)
        {
            if (gamePlayer == null || targetZone == null ||
                !TryFindFusionMaterials(gamePlayer, targetZone, GetPlacedCardName(targetZone), fusionCategory,
                    out CardDefinition fusionDefinition, out object materialAZone, out object materialBZone,
                    out string materialBName, out object materialCZone, out string materialCName, requiredSourceZone))
                return false;

            object materialACard = GetValue(materialAZone, "PlacedCard");
            object materialBCard = GetValue(materialBZone, "PlacedCard");
            object materialCCard = materialCZone == null ? null : GetValue(materialCZone, "PlacedCard");
            if (materialACard == null || materialBCard == null ||
                ReferenceEquals(materialAZone, materialBZone) ||
                (materialCZone != null && (materialCCard == null ||
                    ReferenceEquals(materialCZone, materialAZone) || ReferenceEquals(materialCZone, materialBZone))) ||
                !RegisteredCards.TryGetValue(fusionDefinition.Name, out object fusionCard))
                return false;

            // Ordinary Fusion spells put the result into the creature selected by
            // the player. Curse of Dragon Fire is different: its on-field skill
            // uses Curse itself plus the selected creature, so the Fusion result
            // must occupy Curse's original zone. ApplySkillAction animates the
            // skill's source zone; leaving that zone empty makes ActionAnimation
            // call IdleAnimation.ZoneColor with a null PlacedCard and crash.
            object fusionDestinationZone = targetZone;
            if (requiredSourceZone != null)
            {
                bool sourceIsMaterialA = ReferenceEquals(requiredSourceZone, materialAZone);
                bool sourceIsMaterialB = ReferenceEquals(requiredSourceZone, materialBZone);
                bool sourceIsMaterialC = ReferenceEquals(requiredSourceZone, materialCZone);
                if (!sourceIsMaterialA && !sourceIsMaterialB && !sourceIsMaterialC)
                    return false;

                if (ReferenceEquals(requiredSourceZone, targetZone))
                    return false;

                fusionDestinationZone = requiredSourceZone;
            }

            if (materialCZone != null)
            {
                bool completed = CompleteXyzSummon(
                    fusionDestinationZone,
                    new[] { materialAZone, materialBZone, materialCZone },
                    fusionDefinition.Name);
                if (!completed)
                    return false;

                object tripleResult = GetValue(fusionDestinationZone, "PlacedCard");
                if (tripleResult != null)
                {
                    var exactTriple = (fusionDefinition.FusionMaterialA, materialBName, materialCName);
                    FusionMaterialsByPlacedCard[tripleResult] = exactTriple;
                    FusionMaterialsByZone[fusionDestinationZone] = exactTriple;
                    if (bonusAttack > 0)
                        AddPermanentFlatDamageModifier(tripleResult, bonusAttack);
                    if (damageToFusion > 0)
                        DamageZone(fusionDestinationZone, damageToFusion);
                }
                return true;
            }

            object consumedZone = ReferenceEquals(fusionDestinationZone, materialAZone)
                ? materialBZone
                : materialAZone;
            object consumedCard = GetValue(consumedZone, "PlacedCard");
            if (consumedCard == null || ReferenceEquals(consumedZone, fusionDestinationZone))
                return false;

            // The selected skill and target can both have queued ActionAnimations.
            // Zone has no ClearAnimationQueue method: its queue is the private
            // animationQueue List<IAnimation>. Clear both material queues before
            // either zone changes, so no stale ActionAnimation can be drawn after
            // a material is removed or replaced.
            ClearZoneAnimationQueue(materialAZone);
            ClearZoneAnimationQueue(materialBZone);

            Type removeAnimationType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.Drawing.Animations.RemoveCardAnimation",
                throwOnError: true);
            ConstructorInfo removeCtor = removeAnimationType.GetConstructors(InstanceFlags)
                .First(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 1 && parameters[0].ParameterType.IsInstanceOfType(consumedCard);
                });
            object removeAnimation = removeCtor.Invoke([consumedCard]);
            MethodInfo queueAnimation = consumedZone.GetType().GetMethod("QueueAnimation", InstanceFlags)
                ?? throw new MissingMethodException(consumedZone.GetType().FullName, "QueueAnimation");
            queueAnimation.Invoke(consumedZone, [removeAnimation]);
            SetValue(consumedZone, "PlacedCard", null);

            MethodInfo promote = fusionDestinationZone.GetType().GetMethod("PromoteCard", InstanceFlags)
                ?? throw new MissingMethodException(fusionDestinationZone.GetType().FullName, "PromoteCard");
            promote.Invoke(fusionDestinationZone, [fusionCard]);

            object fusedPlacedCard = GetValue(fusionDestinationZone, "PlacedCard");
            if (fusedPlacedCard == null)
                return false;

            // TerraTCG's PromoteCard carries the old creature's damage into the
            // replacement. Custom Fusions instead enter at their own full health.
            object fusedTemplate = GetValue(fusedPlacedCard, "Template");
            int fusionMaxHealth = Convert.ToInt32(GetValue(fusedTemplate, "MaxHealth") ?? 0);
            SetValue(fusedPlacedCard, "CurrentHealth", fusionMaxHealth);

            FusionMaterialsByPlacedCard.Remove(materialACard);
            FusionMaterialsByPlacedCard.Remove(materialBCard);
            FusionMaterialsByZone.Remove(materialAZone);
            FusionMaterialsByZone.Remove(materialBZone);
            // An Xyz monster used as a Fusion material no longer carries its
            // detached-material counter into an ordinary Fusion result.
            XyzMaterialsByPlacedCard.Remove(materialACard);
            XyzMaterialsByPlacedCard.Remove(materialBCard);
            XyzMaterialsByZone.Remove(materialAZone);
            XyzMaterialsByZone.Remove(materialBZone);

            var exactMaterials = (fusionDefinition.FusionMaterialA, materialBName, (string)null);
            FusionMaterialsByPlacedCard[fusedPlacedCard] = exactMaterials;
            FusionMaterialsByZone[fusionDestinationZone] = exactMaterials;
            if (bonusAttack > 0)
                AddPermanentFlatDamageModifier(fusedPlacedCard, bonusAttack);
            if (damageToFusion > 0)
                DamageZone(fusionDestinationZone, damageToFusion);

            return true;
        }

        private static void CachePostResolutionSkillCost(string cardName)
        {
            if (!RegisteredCards.TryGetValue(cardName, out object card))
                return;

            // Read the printed cost from the card definition, not the live Skill
            // struct, because the latter may currently carry the 99-Mana lockout.
            PostResolutionSkillCostsByCard[card] = GetFusionSkillBaseCost(cardName);
        }

        private static void ApplySpiralSpearStrikeSkill(object gamePlayer, object targetZone)
        {
            // Temporarily disabled as part of the action-lifecycle diagnostic.
            // Spiral Spear Strike previously attached a runtime-generated
            // ICardModifier with a custom ShouldRemove callback. That callback is
            // also evaluated during END_TURN. Reintroduce this effect only after
            // placement and turn cleanup are stable, preferably using a concrete
            // modifier implementation with no END_TURN hook.
        }

        private static void ApplyFusionSageSkill(object gamePlayer)
        {
            AddCardToHand(gamePlayer, "Polymerization");
        }

        private static void ApplyFusionRecoverySkill(object gamePlayer)
        {
            if (gamePlayer == null || !LastDefeatedFusionByPlayer.TryGetValue(gamePlayer, out string fusionName))
                return;

            CardDefinition fusion = Definitions.FirstOrDefault(definition =>
                string.Equals(definition.Name, fusionName, StringComparison.Ordinal));
            if (fusion == null || string.IsNullOrWhiteSpace(fusion.FusionMaterialA))
                return;

            string fallbackMaterialB = GetFusionMaterialBNames(fusion).FirstOrDefault();
            (string MaterialA, string MaterialB, string MaterialC) materials =
                LastDefeatedFusionMaterialsByPlayer.TryGetValue(gamePlayer, out var recordedMaterials)
                    ? recordedMaterials
                    : (fusion.FusionMaterialA, fallbackMaterialB, null);

            AddCardToHand(gamePlayer, materials.MaterialA);
            AddCardToHand(gamePlayer, materials.MaterialB);
            if (!string.IsNullOrWhiteSpace(materials.MaterialC))
                AddCardToHand(gamePlayer, materials.MaterialC);
            LastDefeatedFusionByPlayer.Remove(gamePlayer);
            LastDefeatedFusionMaterialsByPlayer.Remove(gamePlayer);

            // Do not lock the card's cost here. ApplySkillAction recalculates the
            // resource cost after DoSkill returns, so changing it here would charge
            // the unavailable sentinel instead of the printed cost. CreateHandAction
            // applies the lockout when the card is next selected.
        }

        private static bool IsFusionTestDefinition(CardDefinition definition)
        {
            if (definition == null)
                return false;

            // Most Fusion results have explicit materials. Flexible recipes can
            // instead declare an Any-Gaia first material, while future Fusion
            // definitions may only expose their Fusion subtype/category. Treat
            // all of those representations as a Fusion for this debug utility.
            bool hasFusionSubtype = (definition.CustomSubtypes ?? Array.Empty<string>())
                .Any(subtype => string.Equals(subtype, "Fusion", StringComparison.OrdinalIgnoreCase));
            bool hasFusionCategory = !string.IsNullOrWhiteSpace(definition.FusionCategory);
            bool hasMaterialDefinition =
                !string.IsNullOrWhiteSpace(definition.FusionMaterialA) ||
                definition.FusionMaterialAAnyGaia ||
                definition.FusionMaterialBAnyGaia ||
                definition.FusionMaterialBAnyDragon ||
                definition.FusionMaterialBAnyExpert ||
                definition.FusionMaterialBAnyCreature ||
                (definition.FusionMaterialBOptions?.Any(name => !string.IsNullOrWhiteSpace(name)) ?? false);

            return hasFusionSubtype || hasFusionCategory || hasMaterialDefinition;
        }

        private static CardDefinition[] GetMissingFusionTestDefinitions(object gamePlayer, out IList zones)
        {
            zones = null;
            if (gamePlayer == null)
                return Array.Empty<CardDefinition>();

            object field = GetValue(gamePlayer, "Field");
            if (GetValue(field, "Zones") is not IList fieldZones)
                return Array.Empty<CardDefinition>();

            zones = fieldZones;
            var namesAlreadyOnField = new HashSet<string>(
                fieldZones.Cast<object>()
                    .Select(GetPlacedCardName)
                    .Where(name => !string.IsNullOrWhiteSpace(name)),
                StringComparer.Ordinal);
            var yMarkedNames = new HashSet<string>(
                FusionPreferenceStore.GetYMarkedFusionNames(),
                StringComparer.Ordinal);
            string[] unmatchedMarkedNames = yMarkedNames
                .Where(name => !Definitions.Any(definition =>
                    string.Equals(definition.Name, name, StringComparison.Ordinal)))
                .ToArray();
            if (unmatchedMarkedNames.Length > 0)
            {
                _addon?.Logger.Warn(
                    "Fusion Test Summon found checked Recipe Book entries without matching card definitions: " +
                    string.Join(", ", unmatchedMarkedNames));
            }

            // Fusion Test Summon is a debug utility, not a Fusion spell. It does
            // not inspect available materials or use Polymerization's 99-MP lock.
            // It simply places the Fusion definitions explicitly marked green Y
            // in the Recipe Book, skipping any copy already on the field.
            return Definitions
                .Where(definition =>
                    yMarkedNames.Contains(definition.Name) &&
                    IsFusionTestDefinition(definition) &&
                    !namesAlreadyOnField.Contains(definition.Name))
                .OrderBy(definition => definition.SaveOrder)
                .ToArray();
        }

        /// <summary>
        /// Adds one XYZ Test Summon to the player's TerraTCG collection.
        /// This is a chat-command helper, not a card-pack reward.
        /// </summary>
        public static bool GrantXyzTestSummon(Player player)
        {
            if (player == null || player.whoAmI != Main.myPlayer)
                return false;

            if (!_initialized || !TryGetTCGPlayer(player, out object tcgPlayer))
            {
                Main.NewText("TerraTCG is not ready or your player data could not be accessed.", Color.OrangeRed);
                return false;
            }

            if (GetValue(tcgPlayer, "GamePlayer") != null)
            {
                Main.NewText("Leave the current TerraTCG match before granting the test card.", Color.Orange);
                return false;
            }

            if (!RegisteredCards.TryGetValue("XyzTestSummon", out object testCard))
            {
                Main.NewText("XYZ Test Summon is not registered. Make sure its card class is installed.", Color.OrangeRed);
                return false;
            }

            object collection = GetValue(tcgPlayer, "Collection");
            object seenCollection = GetValue(tcgPlayer, "SeenCollection");
            if (GetValue(collection, "Cards") is not IList cards ||
                GetValue(seenCollection, "Cards") is not IList seenCards)
            {
                Main.NewText("Could not access your TerraTCG card collection.", Color.OrangeRed);
                return false;
            }

            if (CountCard(cards, "XyzTestSummon") > 0)
            {
                Main.NewText("You already have XYZ Test Summon in your collection.", Color.LightBlue);
                return false;
            }

            cards.Add(testCard);
            if (CountCard(seenCards, "XyzTestSummon") == 0)
                seenCards.Add(testCard);

            player.GetModPlayer<TCGPlayer>().RefreshPersistentCounts();
            Main.NewText("XYZ Test Summon added to your TerraTCG collection.", Color.LightGreen);
            return true;
        }

        private static void ApplyFusionTestSummonSkill(object gamePlayer)
        {
            if (gamePlayer == null)
                return;

            CardDefinition[] markedFusions =
                GetMissingFusionTestDefinitions(gamePlayer, out IList zones);

            if (zones == null || markedFusions.Length == 0)
            {
                Main.NewText(
                    "No unplaced Fusions are marked with a green Y in the Fusion Recipe Book.",
                    Color.LightBlue);
                AddCardToHand(gamePlayer, "FusionTestSummon");
                return;
            }

            object[] emptyZones = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") == null)
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index")))
                .ToArray();

            int summonCount = Math.Min(markedFusions.Length, emptyZones.Length);
            if (markedFusions.Length > summonCount)
            {
                string waitingNames = string.Join(", ", markedFusions
                    .Skip(summonCount).Select(fusion => fusion.Name));
                _addon?.Logger.Info(
                    $"Fusion Test Summon has {emptyZones.Length} empty field zone(s) for {markedFusions.Length} checked Fusion(s). Deferred by field capacity: {waitingNames}.");
            }

            if (summonCount == 0)
            {
                Main.NewText("Fusion Test Summon needs at least one empty creature space.", Color.Orange);
                AddCardToHand(gamePlayer, "FusionTestSummon");
                return;
            }

            try
            {
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                MethodInfo placeCard = zoneType.GetMethod(
                    "PlaceCard", InstanceFlags, null, [_cardType, typeof(int)], null)
                    ?? throw new MissingMethodException(zoneType.FullName, "PlaceCard(Card, int)");

                Type fieldType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Field", throwOnError: true);
                Type gameEventType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
                MethodInfo clearModifiers = fieldType.GetMethod(
                    "ClearModifiers", InstanceFlags, null,
                    [_gamePlayerType, zoneType, gameEventType], null)
                    ?? throw new MissingMethodException(fieldType.FullName, "ClearModifiers(GamePlayer, Zone, GameEvent)");

                object field = GetValue(gamePlayer, "Field");
                object creatureEnteredEvent = Enum.Parse(gameEventType, "CREATURE_ENTERED");
                int summoned = 0;

                // Place as many Y-marked results as will fit. The test tool is not
                // restricted by fusion materials, mana, or a Polymerization limit.
                for (int index = 0; index < summonCount; index++)
                {
                    CardDefinition fusion = markedFusions[index];
                    if (!RegisteredCards.TryGetValue(fusion.Name, out object fusionCard))
                        continue;

                    object destinationZone = emptyZones[index];
                    placeCard.Invoke(destinationZone, [fusionCard, 0]);
                    object placedCard = GetValue(destinationZone, "PlacedCard");
                    if (placedCard == null)
                        continue;

                    QueuePlaceCardAnimation(destinationZone, placedCard);
                    clearModifiers.Invoke(field, [gamePlayer, destinationZone, creatureEnteredEvent]);
                    summoned++;
                }

                Main.NewText(
                    summoned > 0
                        ? $"Fusion Test Summon placed {summoned} marked Fusion creature(s) at full health."
                        : "Fusion Test Summon could not place any of the marked Fusions.",
                    summoned > 0 ? Color.LightGreen : Color.Orange);

                // ApplySkillAction removes the played test card after this handler
                // returns, so put the reusable utility back into the hand now.
                AddCardToHand(gamePlayer, "FusionTestSummon");
            }
            catch (Exception exception)
            {
                _addon?.Logger.Error(
                    $"Fusion Test Summon failed: {exception.GetBaseException()}");
                Main.NewText(
                    "Fusion Test Summon failed. Check the tModLoader log for details.",
                    Color.OrangeRed);
                AddCardToHand(gamePlayer, "FusionTestSummon");
            }
        }

        private static string GetRandomYMarkedXyzCreature()
        {
            // The X/Y setting is the single shared Xyz selection system:
            // Y-marked creatures are eligible for Alphancall Appeal and
            // Magnacarrier's selected-result summon, and are all included by
            // XYZ Test Summon. X and blank entries are not eligible.
            string[] eligible = XyzTestPreferenceStore.GetYMarkedXyzNames()
                .Where(name => !string.IsNullOrWhiteSpace(name) &&
                    IsRegisteredXyzCreature(name) && RegisteredCards.ContainsKey(name))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            return eligible.Length == 0
                ? null
                : eligible[Main.rand.Next(eligible.Length)];
        }

        private static bool IsXyzTestDefinition(CardDefinition definition)
        {
            if (definition == null || !string.Equals(definition.CardType, "CREATURE", StringComparison.Ordinal))
                return false;

            string[] subtypes = definition.CustomSubtypes ?? Array.Empty<string>();
            return subtypes.Any(subtype =>
                    string.Equals(subtype, "Xyz", StringComparison.OrdinalIgnoreCase)) &&
                !subtypes.Any(subtype =>
                    string.Equals(subtype, "Fusion", StringComparison.OrdinalIgnoreCase));
        }

        private static CardDefinition[] GetMissingXyzTestDefinitions(object gamePlayer, out IList zones)
        {
            zones = null;
            if (gamePlayer == null)
                return Array.Empty<CardDefinition>();

            object field = GetValue(gamePlayer, "Field");
            if (GetValue(field, "Zones") is not IList fieldZones)
                return Array.Empty<CardDefinition>();

            zones = fieldZones;
            var namesAlreadyOnField = new HashSet<string>(
                fieldZones.Cast<object>()
                    .Select(GetPlacedCardName)
                    .Where(name => !string.IsNullOrWhiteSpace(name)),
                StringComparer.Ordinal);
            var yMarkedNames = new HashSet<string>(
                XyzTestPreferenceStore.GetYMarkedXyzNames(), StringComparer.Ordinal);

            string[] unmatchedMarkedNames = yMarkedNames
                .Where(name => !Definitions.Any(definition =>
                    string.Equals(definition.Name, name, StringComparison.Ordinal)))
                .ToArray();
            if (unmatchedMarkedNames.Length > 0)
            {
                _addon?.Logger.Warn(
                    "XYZ Test Summon found checked Recipe Book entries without matching card definitions: " +
                    string.Join(", ", unmatchedMarkedNames));
            }

            // This is a debug showcase like Fusion Test Summon: it ignores mana
            // and material requirements, and only includes green-Y-marked Xyz cards.
            // Each placed result is assigned two test materials so its normal
            // material-based Health and summon effects can be evaluated as well.
            return Definitions
                .Where(definition =>
                    yMarkedNames.Contains(definition.Name) &&
                    IsXyzTestDefinition(definition) &&
                    !namesAlreadyOnField.Contains(definition.Name))
                .OrderBy(definition => definition.SaveOrder)
                .ToArray();
        }

        private static void ApplyXyzTestMaterialCount(object destinationZone, int materialCount)
        {
            if (destinationZone == null || GetValue(destinationZone, "PlacedCard") is not object placedCard)
                return;

            string cardName = GetPlacedCardName(destinationZone);
            if (!IsRegisteredXyzCreature(cardName))
                return;

            object template = GetValue(placedCard, "Template")
                ?? throw new InvalidOperationException($"The Xyz test card '{cardName}' has no template.");
            int baseMaxHealth = Convert.ToInt32(GetValue(template, "MaxHealth") ?? 0);
            MethodInfo cloneTemplate = typeof(object).GetMethod(
                "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(typeof(object).FullName, "MemberwiseClone");
            object privateTemplate = cloneTemplate.Invoke(template, null)
                ?? throw new InvalidOperationException("Could not clone the Xyz test card template.");

            int maxHealth = baseMaxHealth + Math.Max(0, materialCount) * 2;
            SetValue(privateTemplate, "MaxHealth", maxHealth);
            SetValue(placedCard, "Template", privateTemplate);
            SetValue(placedCard, "CurrentHealth", maxHealth);
            SetXyzMaterialCount(destinationZone, materialCount);

            if (string.Equals(cardName, "SuperQuantMechBeastGrampulse", StringComparison.Ordinal))
                ApplySuperQuantGrampulseSummonEffect(destinationZone, materialCount);
            else if (string.Equals(cardName, "SuperQuantMechBeastMagnaliger", StringComparison.Ordinal))
                ApplySuperQuantMagnaligerSummonEffect(destinationZone, materialCount);
        }

        private static void ApplyXyzTestSummonSkill(object gamePlayer)
        {
            if (gamePlayer == null)
                return;

            CardDefinition[] markedXyz =
                GetMissingXyzTestDefinitions(gamePlayer, out IList zones);
            if (zones == null || markedXyz.Length == 0)
            {
                Main.NewText(
                    "No unplaced Xyz creatures are marked with a green Y in the Fusion Recipe Book.",
                    Color.LightBlue);
                AddCardToHand(gamePlayer, "XyzTestSummon");
                return;
            }

            object[] emptyZones = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") == null)
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index")))
                .ToArray();
            int summonCount = Math.Min(markedXyz.Length, emptyZones.Length);

            if (summonCount == 0)
            {
                Main.NewText("XYZ Test Summon needs at least one empty creature space.", Color.Orange);
                AddCardToHand(gamePlayer, "XyzTestSummon");
                return;
            }

            if (markedXyz.Length > summonCount)
            {
                string waitingNames = string.Join(", ", markedXyz.Skip(summonCount).Select(xyz => xyz.Name));
                _addon?.Logger.Info(
                    $"XYZ Test Summon has {emptyZones.Length} empty field zone(s) for {markedXyz.Length} checked Xyz creatures. Deferred by field capacity: {waitingNames}.");
            }

            try
            {
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                MethodInfo placeCard = zoneType.GetMethod(
                    "PlaceCard", InstanceFlags, null, [_cardType, typeof(int)], null)
                    ?? throw new MissingMethodException(zoneType.FullName, "PlaceCard(Card, int)");

                Type fieldType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Field", throwOnError: true);
                Type gameEventType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
                MethodInfo clearModifiers = fieldType.GetMethod(
                    "ClearModifiers", InstanceFlags, null,
                    [_gamePlayerType, zoneType, gameEventType], null)
                    ?? throw new MissingMethodException(fieldType.FullName, "ClearModifiers(GamePlayer, Zone, GameEvent)");

                object field = GetValue(gamePlayer, "Field");
                object creatureEnteredEvent = Enum.Parse(gameEventType, "CREATURE_ENTERED");
                int summoned = 0;
                const int testMaterialCount = 2;

                for (int index = 0; index < summonCount; index++)
                {
                    CardDefinition xyz = markedXyz[index];
                    if (!RegisteredCards.TryGetValue(xyz.Name, out object xyzCard))
                        continue;

                    object destinationZone = emptyZones[index];
                    placeCard.Invoke(destinationZone, [xyzCard, 0]);
                    object placedCard = GetValue(destinationZone, "PlacedCard");
                    if (placedCard == null)
                        continue;

                    QueuePlaceCardAnimation(destinationZone, placedCard);
                    clearModifiers.Invoke(field, [gamePlayer, destinationZone, creatureEnteredEvent]);
                    ApplyXyzTestMaterialCount(destinationZone, testMaterialCount);
                    summoned++;
                }

                Main.NewText(
                    summoned > 0
                        ? $"XYZ Test Summon placed {summoned} marked Xyz creature(s) with 2 test materials each."
                        : "XYZ Test Summon could not place any of the marked Xyz creatures.",
                    summoned > 0 ? Color.LightGreen : Color.Orange);

                // ApplySkillAction removes the played test card after the handler,
                // so return it to the hand to keep this debug utility reusable.
                AddCardToHand(gamePlayer, "XyzTestSummon");
            }
            catch (Exception exception)
            {
                _addon?.Logger.Error($"XYZ Test Summon failed: {exception.GetBaseException()}");
                Main.NewText(
                    "XYZ Test Summon failed. Check the tModLoader log for details.",
                    Color.OrangeRed);
                AddCardToHand(gamePlayer, "XyzTestSummon");
            }
        }

        private static void AddCardToHand(object gamePlayer, string cardName)
        {
            // This helper creates/returns an add-on card directly; it does not
            // search the Deck, so Hand Lockdown must not suppress it.
            if (gamePlayer == null || !RegisteredCards.TryGetValue(cardName, out object card))
                return;

            object hand = GetValue(gamePlayer, "Hand");
            if (GetValue(hand, "Cards") is IList cards)
                cards.Add(card);
        }

        private static bool HasFusionCombatPassive(string creatureName)
        {
            // Any card registered with the Super Quant custom subtype receives
            // the shared battle-event tracker, so future Super Quant additions
            // automatically participate in R. Layer's continuous effect.
            return HasCustomSubtype(creatureName, "Super Quant") || creatureName is
                "Grenosaurus" or
                "GaiaTheDragonChampion" or
                "FlameSwordsman" or
                "DarkFireDragon" or
                "FlameGhost" or
                "DMTheKOfDragonM" or
                "GaiaDrake" or
                "LordGaia" or
                "MagicalKOFDragons" or
                "GaiaProminence" or
                "CardcarD" or
                "BlueEyesUltimateDragon";
        }

        private static Delegate CreateFusionPassiveModifierFactory(string creatureName)
        {
            Type factoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            MethodInfo invoke = factoryType.GetMethod("Invoke")
                ?? throw new MissingMethodException(factoryType.FullName, "Invoke");
            MethodInfo factory = typeof(TerraTCGBridge).GetMethod(
                nameof(CreateFusionPassiveModifierList), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(CreateFusionPassiveModifierList));
            Expression call = Expression.Call(factory, Expression.Constant(creatureName));
            return Expression.Lambda(factoryType, Expression.Convert(call, invoke.ReturnType)).Compile();
        }

        private static object CreateFusionPassiveModifierList(string creatureName)
        {
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type listType = typeof(List<>).MakeGenericType(modifierInterface);
            IList modifiers = (IList)Activator.CreateInstance(listType);
            modifiers.Add(Activator.CreateInstance(GetFusionPassiveModifierType(), [creatureName]));
            return modifiers;
        }

        /// <summary>
        /// A deliberately small ICardModifier implementation for Fusion passives.
        /// It only modifies outgoing/incoming attacks. It does not observe game events,
        /// track deaths, modify skills, or run custom code during turn cleanup.
        /// </summary>
        private static Type GetFusionPassiveModifierType()
        {
            if (_fusionPassiveModifierType != null)
                return _fusionPassiveModifierType;

            AssemblyName dynamicAssemblyName = new($"{_addon.Name}.FusionPassiveRuntime.{Guid.NewGuid():N}");
            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
                dynamicAssemblyName, AssemblyBuilderAccess.Run);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule(dynamicAssemblyName.Name);

            Type ignoreAccessChecksAttribute = DefineIgnoreAccessChecksToAttribute(moduleBuilder);
            ConstructorInfo ignoreConstructor = ignoreAccessChecksAttribute.GetConstructor([typeof(string)]);
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_terraTCG.Code.GetName().Name]));
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_addon.Code.GetName().Name]));

            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type eventInfoType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEventInfo", throwOnError: true);
            Type zoneType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
            Type attackType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Attack", throwOnError: true);
            Type skillType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Skill", throwOnError: true);
            Type cardType = _terraTCG.Code.GetType(CardTypeName, throwOnError: true);

            TypeBuilder typeBuilder = moduleBuilder.DefineType(
                $"TerraTCGAddon.Runtime.FusionPassiveModifier_{Guid.NewGuid():N}",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            typeBuilder.AddInterfaceImplementation(modifierInterface);

            FieldBuilder creatureNameField = typeBuilder.DefineField(
                "_creatureName", typeof(string), FieldAttributes.Private | FieldAttributes.InitOnly);
            ConstructorBuilder constructor = typeBuilder.DefineConstructor(
                MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
            ILGenerator constructorIl = constructor.GetILGenerator();
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Ldarg_1);
            constructorIl.Emit(OpCodes.Stfld, creatureNameField);
            constructorIl.Emit(OpCodes.Ret);

            DefineTrackerRefMethod(typeBuilder, modifierInterface, "ModifyAttack", attackType,
                [zoneType, zoneType], nameof(ApplyFusionPassiveAttackModifier), creatureNameField);
            DefineTrackerRefMethod(typeBuilder, modifierInterface, "ModifyIncomingAttack", attackType,
                [zoneType, zoneType], nameof(ApplyFusionPassiveIncomingAttackModifier), creatureNameField);
            // ApplyModifierAction calls ModifyIncomingSkill while validating and
            // charging equipment. Implement the no-op explicitly instead of relying
            // on a default interface method on this Reflection.Emit type.
            DefineNoOpIncomingSkillMethod(typeBuilder, modifierInterface, skillType, cardType);

            // Most Fusion passives remain attached for the life of their placed card.
            // Blue-Eyes Pressure is a field modifier, so it is removed at START_TURN
            // before TerraTCG reapplies the living card's field modifiers, and when
            // Blue-Eyes Ultimate Dragon itself leaves play.
            MethodInfo shouldRemoveInterface = modifierInterface.GetMethod(
                "ShouldRemove", InstanceFlags, null, [eventInfoType], null)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ShouldRemove(GameEventInfo)");
            MethodInfo shouldRemoveHandler = typeof(TerraTCGBridge).GetMethod(
                nameof(ShouldRemoveFusionPassiveModifier), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(ShouldRemoveFusionPassiveModifier));
            MethodBuilder shouldRemove = typeBuilder.DefineMethod(
                "ShouldRemove",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(bool), [eventInfoType]);
            ILGenerator shouldRemoveIl = shouldRemove.GetILGenerator();
            shouldRemoveIl.Emit(OpCodes.Ldarg_0);
            shouldRemoveIl.Emit(OpCodes.Ldfld, creatureNameField);
            shouldRemoveIl.Emit(OpCodes.Ldarg_1);
            if (eventInfoType.IsValueType)
                shouldRemoveIl.Emit(OpCodes.Box, eventInfoType);
            shouldRemoveIl.Emit(OpCodes.Call, shouldRemoveHandler);
            shouldRemoveIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(shouldRemove, shouldRemoveInterface);

            _fusionPassiveModifierType = typeBuilder.CreateType()
                ?? throw new TypeLoadException("Could not create the safe Fusion passive modifier.");
            return _fusionPassiveModifierType;
        }

        private static object ApplyFusionPassiveAttackModifier(
            object boxedAttack, object sourceZone, object targetZone, string creatureName)
        {
            try
            {
                return ApplyTrackedAttackModifier(boxedAttack, sourceZone, targetZone, creatureName);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Fusion passive attack modifier for {creatureName} was skipped: {exception.GetBaseException().Message}");
                return boxedAttack;
            }
        }

        private static object ApplyFusionPassiveIncomingAttackModifier(
            object boxedAttack, object sourceZone, object targetZone, string creatureName)
        {
            try
            {
                return ApplyTrackedIncomingAttackModifier(boxedAttack, sourceZone, targetZone, creatureName);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Fusion passive defense modifier for {creatureName} was skipped: {exception.GetBaseException().Message}");
                return boxedAttack;
            }
        }

        private static bool ShouldRemoveFusionPassiveModifier(string creatureName, object eventInfo)
        {
            if (!string.Equals(creatureName, "BlueEyesUltimateDragonPressure", StringComparison.Ordinal) ||
                eventInfo == null)
                return false;

            string eventName = GetValue(eventInfo, "Event")?.ToString();
            if (string.Equals(eventName, "START_TURN", StringComparison.Ordinal))
                return true;

            if (!string.Equals(eventName, "CREATURE_DIED", StringComparison.Ordinal))
                return false;

            object eventZone = GetValue(eventInfo, "Zone");
            return string.Equals(
                GetPlacedCardName(eventZone), "BlueEyesUltimateDragon", StringComparison.Ordinal);
        }

        private static Delegate CreateFusionDeathTrackerModifierFactory(string creatureName, Delegate originalFactory)
        {
            Type factoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            MethodInfo invoke = factoryType.GetMethod("Invoke")
                ?? throw new MissingMethodException(factoryType.FullName, "Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            MethodInfo factory = typeof(TerraTCGBridge).GetMethod(
                nameof(CreateFusionDeathTrackerModifierList), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(CreateFusionDeathTrackerModifierList));
            Expression call = Expression.Call(
                factory,
                Expression.Constant(creatureName),
                Expression.Constant(originalFactory, typeof(Delegate)));
            return Expression.Lambda(factoryType, Expression.Convert(call, invoke.ReturnType), parameters).Compile();
        }

        private static object CreateFusionDeathTrackerModifierList(string creatureName, Delegate originalFactory)
        {
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type listType = typeof(List<>).MakeGenericType(modifierInterface);
            IList list = (IList)Activator.CreateInstance(listType);

            if (originalFactory != null && originalFactory.DynamicInvoke() is IEnumerable originalModifiers)
            {
                foreach (object modifier in originalModifiers)
                    if (modifier != null)
                        list.Add(modifier);
            }

            object tracker = Activator.CreateInstance(GetFusionDeathTrackerModifierType(), [creatureName]);
            list.Add(tracker);

            // These native modifiers are attached directly to the placed creature
            // so their gameplay keywords do not depend on the summary tooltip factory.
            if (string.Equals(creatureName, "GaiaProminence", StringComparison.Ordinal) ||
                string.Equals(creatureName, "SuperQuantMechBeastLusterrex", StringComparison.Ordinal))
                list.Add(CreateNativeKeywordModifier("RelentlessModifier", creatureName));
            if (string.Equals(creatureName, "SuperQuantMechBeastAeroboros", StringComparison.Ordinal))
                list.Add(CreateNativeKeywordModifier("EvasiveModifier", creatureName));
            if (string.Equals(creatureName, "GaiaDrake", StringComparison.Ordinal))
                list.Add(CreateNativeAmountModifier("LifestealModifier", 2, creatureName));
            if (string.Equals(creatureName, "CardcarD", StringComparison.Ordinal))
                list.Add(CreateNativeZealousModifier("CardcarD"));

            // Use TerraTCG's own keyword modifiers so these Fusions receive
            // the native gameplay rules and tooltip categories.
            if (string.Equals(creatureName, "FlameSwordsman", StringComparison.Ordinal))
            {
                list.Add(CreateNativeKeywordModifier("RelentlessModifier", creatureName));
            }
            else if (string.Equals(creatureName, "DMTheKOfDragonM", StringComparison.Ordinal))
            {
                list.Add(CreateNativeKeywordModifier("EvasiveModifier", creatureName));
            }
            else if (string.Equals(creatureName, "FlameGhost", StringComparison.Ordinal))
            {
                // Native ReduceDamageModifier is TerraTCG's Sturdy 1 modifier.
                // A null removeOn list makes Sturdy last while Flame Ghost remains
                // on the field; it is cleared naturally when the creature leaves.
                list.Add(CreateNativeAmountModifier(
                    "ReduceDamageModifier", 1, creatureName));
            }

            return list;
        }

        private static object CreateNativeKeywordModifier(string modifierName, string sourceCardName)
        {
            Type modifierType = _terraTCG.Code.GetType(
                $"TerraTCG.Common.GameSystem.GameState.Modifiers.{modifierName}",
                throwOnError: true);

            object modifier = Activator.CreateInstance(modifierType, nonPublic: true)
                ?? throw new InvalidOperationException($"Could not create native modifier '{modifierName}'.");

            if (!RegisteredCards.TryGetValue(sourceCardName, out object sourceCard))
                throw new InvalidOperationException($"Could not find source card '{sourceCardName}' for '{modifierName}'.");

            // Both native keyword modifiers expose SourceCard and Texture. Keep
            // these populated so TerraTCG's modifier tooltip can identify them.
            SetValue(modifier, "SourceCard", sourceCard);
            object texture = GetValue(sourceCard, "Texture");
            if (texture != null)
                SetValue(modifier, "Texture", texture);

            return modifier;
        }

        private static object CreateNativeZealousModifier(string sourceCardName)
        {
            Type modifierType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ZealousModifier",
                throwOnError: true);
            object modifier = Activator.CreateInstance(modifierType, nonPublic: true)
                ?? throw new InvalidOperationException("Could not create native ZealousModifier.");

            // Unlike RelentlessModifier and EvasiveModifier, TerraTCG's
            // ZealousModifier does not expose SourceCard; it only needs Texture.
            if (RegisteredCards.TryGetValue(sourceCardName, out object sourceCard))
            {
                object texture = GetValue(sourceCard, "Texture");
                if (texture != null)
                    SetValue(modifier, "Texture", texture);
            }

            return modifier;
        }

        private static object CreateNativeAmountModifier(
            string modifierName, int amount, string sourceCardName)
        {
            Type modifierType = _terraTCG.Code.GetType(
                $"TerraTCG.Common.GameSystem.GameState.Modifiers.{modifierName}",
                throwOnError: true);
            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent",
                throwOnError: true);
            Type eventListType = typeof(List<>).MakeGenericType(gameEventType);

            ConstructorInfo constructor = modifierType.GetConstructor(
                InstanceFlags, null, new[] { typeof(int), eventListType }, null)
                ?? throw new MissingMethodException(
                    modifierType.FullName, ".ctor(int, List<GameEvent>)");

            // null removeOn means the modifier remains until its placed creature
            // leaves the field and TerraTCG clears that creature's modifiers.
            object modifier = constructor.Invoke(new object[] { amount, null });

            if (!RegisteredCards.TryGetValue(sourceCardName, out object sourceCard))
                throw new InvalidOperationException(
                    $"Could not find source card '{sourceCardName}' for '{modifierName}'.");

            SetValue(modifier, "SourceCard", sourceCard);
            object texture = GetValue(sourceCard, "Texture");
            if (texture != null)
                SetValue(modifier, "Texture", texture);

            return modifier;
        }

        private static Type GetFusionDeathTrackerModifierType()
        {
            if (_fusionDeathTrackerModifierType != null)
                return _fusionDeathTrackerModifierType;

            AssemblyName dynamicAssemblyName = new($"{_addon.Name}.FusionDeathTrackerRuntime.{Guid.NewGuid():N}");
            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
                dynamicAssemblyName, AssemblyBuilderAccess.Run);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule(dynamicAssemblyName.Name);

            Type ignoreAccessChecksAttribute = DefineIgnoreAccessChecksToAttribute(moduleBuilder);
            ConstructorInfo ignoreConstructor = ignoreAccessChecksAttribute.GetConstructor([typeof(string)]);
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_terraTCG.Code.GetName().Name]));
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_addon.Code.GetName().Name]));

            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type eventInfoType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEventInfo", throwOnError: true);
            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
            Type zoneType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
            Type attackType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Attack", throwOnError: true);
            Type skillType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Skill", throwOnError: true);
            Type cardType = _terraTCG.Code.GetType(CardTypeName, throwOnError: true);

            TypeBuilder typeBuilder = moduleBuilder.DefineType(
                $"TerraTCGAddon.Runtime.FusionDeathTrackerModifier_{Guid.NewGuid():N}",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            typeBuilder.AddInterfaceImplementation(modifierInterface);

            FieldBuilder creatureNameField = typeBuilder.DefineField(
                "_creatureName", typeof(string), FieldAttributes.Private | FieldAttributes.InitOnly);
            ConstructorBuilder constructor = typeBuilder.DefineConstructor(
                MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
            ILGenerator constructorIl = constructor.GetILGenerator();
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Ldarg_1);
            constructorIl.Emit(OpCodes.Stfld, creatureNameField);
            constructorIl.Emit(OpCodes.Ret);

            // Death tracking and attack/skill hooks share one light runtime modifier.
            DefineTrackerRefMethod(typeBuilder, modifierInterface, "ModifyAttack", attackType,
                [zoneType, zoneType], nameof(ApplyTrackedAttackModifier), creatureNameField);
            DefineTrackerRefMethod(typeBuilder, modifierInterface, "ModifyIncomingAttack", attackType,
                [zoneType, zoneType], nameof(ApplyTrackedIncomingAttackModifier), creatureNameField);
            DefineTrackerRefMethod(typeBuilder, modifierInterface, "ModifyIncomingSkill", skillType,
                [cardType], nameof(ApplyTrackedIncomingSkillModifier), creatureNameField);

            MethodInfo handleEvent = typeof(TerraTCGBridge).GetMethod(
                nameof(HandleTrackedCreatureEvent), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(HandleTrackedCreatureEvent));
            MethodInfo shouldRemoveInterface = modifierInterface.GetMethod(
                "ShouldRemove", InstanceFlags, null, [eventInfoType], null)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ShouldRemove(GameEventInfo)");
            MethodBuilder shouldRemove = typeBuilder.DefineMethod(
                "ShouldRemove",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(bool), [eventInfoType]);
            ILGenerator eventIl = shouldRemove.GetILGenerator();
            eventIl.Emit(OpCodes.Ldarg_0);
            eventIl.Emit(OpCodes.Ldfld, creatureNameField);
            eventIl.Emit(OpCodes.Ldarg_1);
            // GameEventInfo is a value type. The bridge handler accepts object,
            // so the generated IL must box the struct before calling it.
            eventIl.Emit(OpCodes.Box, eventInfoType);
            eventIl.Emit(OpCodes.Call, handleEvent);
            eventIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(shouldRemove, shouldRemoveInterface);

            _fusionDeathTrackerModifierType = typeBuilder.CreateType()
                ?? throw new TypeLoadException("Could not create creature passive / Fusion Recovery modifiers.");
            return _fusionDeathTrackerModifierType;
        }

        private static void DefineNoOpIncomingSkillMethod(
            TypeBuilder typeBuilder, Type modifierInterface, Type skillType, Type cardType)
        {
            MethodInfo interfaceMethod = modifierInterface.GetMethod("ModifyIncomingSkill", InstanceFlags)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ModifyIncomingSkill");
            MethodBuilder method = typeBuilder.DefineMethod(
                "ModifyIncomingSkill",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(void), [skillType.MakeByRefType(), cardType]);
            method.GetILGenerator().Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(method, interfaceMethod);
        }

        private static void DefineTrackerRefMethod(
            TypeBuilder typeBuilder,
            Type modifierInterface,
            string methodName,
            Type valueType,
            Type[] trailingParameterTypes,
            string handlerName,
            FieldBuilder creatureNameField)
        {
            Type[] signature = new[] { valueType.MakeByRefType() }.Concat(trailingParameterTypes).ToArray();
            MethodInfo interfaceMethod = modifierInterface.GetMethod(methodName, InstanceFlags)
                ?? throw new MissingMethodException(modifierInterface.FullName, methodName);
            MethodBuilder method = typeBuilder.DefineMethod(
                methodName,
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(void), signature);

            MethodInfo handler = typeof(TerraTCGBridge).GetMethod(handlerName, StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, handlerName);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_1); // Keep the ref argument for the final stobj.
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldobj, valueType);
            il.Emit(OpCodes.Box, valueType);
            for (int index = 0; index < trailingParameterTypes.Length; index++)
                il.Emit(OpCodes.Ldarg, index + 2);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, creatureNameField);
            il.Emit(OpCodes.Call, handler);
            il.Emit(OpCodes.Unbox_Any, valueType);
            il.Emit(OpCodes.Stobj, valueType);
            il.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(method, interfaceMethod);
        }

        private static object ApplyTrackedAttackModifier(
            object boxedAttack, object sourceZone, object targetZone, string creatureName)
        {
            if (boxedAttack == null || sourceZone == null)
                return boxedAttack;

            const string permanentCostReductionPrefix =
                "GaiaTheDragonChampionPermanentAttackCostReduction:";
            if (creatureName.StartsWith(permanentCostReductionPrefix, StringComparison.Ordinal))
            {
                if (int.TryParse(creatureName[permanentCostReductionPrefix.Length..], out int reduction) &&
                    reduction > 0)
                {
                    int currentCost = Convert.ToInt32(GetValue(boxedAttack, "Cost") ?? 0);
                    SetValue(boxedAttack, "Cost", Math.Max(0, currentCost - reduction));
                }
                return boxedAttack;
            }

            if (targetZone == null)
                return boxedAttack;

            int damageBonus = 0;
            if (string.Equals(creatureName, "FlameSwordsman", StringComparison.Ordinal))
            {
                damageBonus = string.Equals(GetValue(targetZone, "Role")?.ToString(), "DEFENSE", StringComparison.Ordinal) ? 2 : 0;
            }
            else if (string.Equals(creatureName, "GaiaTheDragonChampion", StringComparison.Ordinal))
            {
                damageBonus = HasAnotherFriendlyCreature(sourceZone) ? 2 : 0;
            }
            else if (string.Equals(creatureName, "DarkFireDragon", StringComparison.Ordinal))
            {
                object targetPlacedCard = GetValue(targetZone, "PlacedCard");
                object targetTemplate = GetValue(targetPlacedCard, "Template");
                int currentHealth = Convert.ToInt32(GetValue(targetPlacedCard, "CurrentHealth") ?? 0);
                int maxHealth = Convert.ToInt32(GetValue(targetTemplate, "MaxHealth") ?? 0);
                damageBonus = currentHealth > 0 && currentHealth < maxHealth ? 2 : 0;
            }
            else if (string.Equals(creatureName, "DMTheKOfDragonM", StringComparison.Ordinal))
            {
                RememberKnightDragonMagicAttackTarget(sourceZone, targetZone);
                damageBonus = IsDragonCreature(targetZone) || IsBossCreature(targetZone) ? 2 : 0;
            }
            else if (creatureName is "MagicalKOFDragons" or "GaiaProminence" or "SuperQuantAeroborosTemporary" ||
                HasCustomSubtype(creatureName, "Super Quant"))
            {
                RememberKnightDragonMagicAttackTarget(sourceZone, targetZone);
                if (string.Equals(creatureName, "SuperQuantMechBeastAeroboros", StringComparison.Ordinal) ||
                    string.Equals(creatureName, "SuperQuantAeroborosTemporary", StringComparison.Ordinal))
                {
                    AddNativeStatusModifierToAttack(boxedAttack, "TargetModifiers", "PoisonModifier");
                }
                if (string.Equals(creatureName, "GaiaProminence", StringComparison.Ordinal))
                    damageBonus = HasNativeModifier(targetZone, "BleedModifier") ? 2 : 0;
                else if (string.Equals(creatureName, "MagicalKOFDragons", StringComparison.Ordinal))
                    damageBonus = OpponentHasCardWithHigherAttackThan(sourceZone) ? 2 : 0;

                if (string.Equals(creatureName, "SuperQuantRLayer", StringComparison.Ordinal))
                {
                    AddNativeStatusModifierToAttack(boxedAttack, "TargetModifiers", "BleedModifier");
                }
                else if (string.Equals(creatureName, "SuperQuantGLayer", StringComparison.Ordinal))
                {
                    AddNativeStatusModifierToAttack(boxedAttack, "TargetModifiers", "PoisonModifier");
                }
                else if (string.Equals(creatureName, "SuperQuantWLayer", StringComparison.Ordinal))
                {
                    // White Layer gains exactly +1 printed attack per allied
                    // Super Quant, while its summon buff is a separate +1/+2.
                    damageBonus = CountFriendlySuperQuants(sourceZone);
                }

                // Green Layer and Aeroboros both have Poison Zone: attacks against
                // an already-poisoned creature deal one additional damage. Check
                // the target's current status before the attack applies its own
                // Poison modifier, so this bonus only rewards an existing Poison.
                if ((creatureName is "SuperQuantGLayer" or "SuperQuantMechBeastAeroboros") &&
                    HasNativeModifier(targetZone, "PoisonModifier"))
                {
                    damageBonus += 1;
                }
            }
            else if (string.Equals(creatureName, "Grenosaurus", StringComparison.Ordinal))
            {
                RememberKnightDragonMagicAttackTarget(sourceZone, targetZone);
            }
            else if (string.Equals(creatureName, "LordGaia", StringComparison.Ordinal))
            {
                damageBonus = OpponentHasCardWithHigherAttackThan(sourceZone) ? 2 : 0;
            }
            else if (string.Equals(creatureName, "FlameGhost", StringComparison.Ordinal))
            {
                AddNativeStatusModifierToAttack(boxedAttack, "TargetModifiers", "PoisonModifier");
            }

            if (damageBonus > 0)
            {
                int damage = Convert.ToInt32(GetValue(boxedAttack, "Damage"));
                SetValue(boxedAttack, "Damage", damage + damageBonus);
            }
            return boxedAttack;
        }

        private static object ApplyTrackedIncomingAttackModifier(
            object boxedAttack, object sourceZone, object targetZone, string creatureName)
        {
            if (boxedAttack != null &&
                string.Equals(creatureName, "BlueEyesUltimateDragonPressure", StringComparison.Ordinal) &&
                sourceZone != null && targetZone != null)
            {
                object attacker = GetValue(sourceZone, "Owner");
                object defender = GetValue(targetZone, "Owner");
                if (attacker != null && defender != null && !ReferenceEquals(attacker, defender))
                {
                    int damage = Convert.ToInt32(GetValue(boxedAttack, "Damage") ?? 0);
                    SetValue(boxedAttack, "Damage", Math.Max(0, damage - 2));
                }
                return boxedAttack;
            }

            if (boxedAttack != null &&
                (string.Equals(creatureName, "SuperQuantGLayer", StringComparison.Ordinal) ||
                 string.Equals(creatureName, "SuperQuantMechBeastAeroboros", StringComparison.Ordinal) ||
                 string.Equals(creatureName, "SuperQuantAeroborosTemporary", StringComparison.Ordinal)))
            {
                // Poison Zone poisons an attacker that battles Green Layer or
                // Aeroboros. Temporary creatures empowered by Aeroboros retain
                // the same defensive poison effect for their granted duration.
                AddNativeStatusModifierToAttack(boxedAttack, "SourceModifiers", "PoisonModifier");
            }

            if (boxedAttack != null && string.Equals(creatureName, "FlameGhost", StringComparison.Ordinal))
            {
                // Sturdy 1 is supplied by TerraTCG's native ReduceDamageModifier
                // attached to Flame Ghost. This hook only poisons the attacker
                // when Flame Ghost is attacked.
                AddNativeStatusModifierToAttack(boxedAttack, "SourceModifiers", "PoisonModifier");
            }
            return boxedAttack;
        }

        private static object ApplyTrackedIncomingSkillModifier(
            object boxedSkill, object sourceCard, string targetCreatureName)
        {
            if (boxedSkill == null || sourceCard == null)
                return boxedSkill;

            string sourceName = GetValue(sourceCard, "Name") as string;
            if (string.Equals(targetCreatureName, "GreatKingMagnus", StringComparison.Ordinal) &&
                !HasCustomSubtype(sourceName, "Super Quant"))
            {
                SetValue(boxedSkill, "Cost", UnavailableFusionSkillCost);
                return boxedSkill;
            }

            if (PostResolutionSkillCostsByCard.TryGetValue(sourceCard, out int postResolutionCost))
            {
                PostResolutionSkillCostsByCard.Remove(sourceCard);
                SetValue(boxedSkill, "Cost", postResolutionCost);
                return boxedSkill;
            }

            if (string.Equals(sourceName, "SpiralSpearStrike", StringComparison.Ordinal) &&
                !IsGaiaCreatureName(targetCreatureName))
            {
                SetValue(boxedSkill, "Cost", UnavailableFusionSkillCost);
                return boxedSkill;
            }

            if (IsFusionSkillCard(sourceName))
            {
                object localGamePlayer = null;
                try
                {
                    localGamePlayer = GetProperty(_tcgPlayerType, "LocalGamePlayer").GetValue(null);
                }
                catch
                {
                    // The shared resolver still validates the recipe; this only
                    // controls TerraTCG's target-highlight / disabled-cost display.
                }

                if (localGamePlayer != null)
                {
                    int baseCost = GetFusionSkillBaseCost(sourceName);
                    bool canFuseThisTarget = CanUseFusionSkill(
                        localGamePlayer, sourceName, targetCreatureName);
                    // Always restore the printed cost for a legal target. This also
                    // prevents a previous invalid-target preview from leaving 99 behind.
                    SetValue(boxedSkill, "Cost",
                        canFuseThisTarget ? baseCost : UnavailableFusionSkillCost);
                }
            }

            return boxedSkill;
        }

        private static bool OpponentHasCardWithHigherAttackThan(object sourceZone)
        {
            if (sourceZone == null || GetValue(sourceZone, "PlacedCard") == null)
                return false;

            object owner = GetValue(sourceZone, "Owner");
            object opponent = GetValue(owner, "Opponent");
            object enemyZonesObject = GetValue(GetValue(opponent, "Field"), "Zones");
            if (enemyZonesObject is not IEnumerable enemyZones)
                return false;

            int thisCardAttack = GetPrintedAttackDamage(sourceZone);
            return enemyZones.Cast<object>().Any(enemyZone =>
                GetValue(enemyZone, "PlacedCard") != null &&
                GetPrintedAttackDamage(enemyZone) > thisCardAttack);
        }

        private static int GetPrintedAttackDamage(object zone)
        {
            object placed = GetValue(zone, "PlacedCard");
            object template = GetValue(placed, "Template");
            object attacksObject = TryGetValue(template, "Attacks") ?? TryGetValue(placed, "Attacks");
            if (attacksObject is not IEnumerable attacks)
                return 0;

            // Some cards expose more than one attack option. Gaia's Authority
            // compares against the opponent's strongest printed attack, not only
            // whichever attack happens to be first in the list.
            int highestDamage = 0;
            foreach (object attack in attacks)
            {
                if (attack == null)
                    continue;

                int damage = Convert.ToInt32(TryGetValue(attack, "Damage") ?? 0);
                highestDamage = Math.Max(highestDamage, damage);
            }

            return highestDamage;
        }

        private static bool HasAnotherFriendlyCreature(object sourceZone)
        {
            object owner = GetValue(sourceZone, "Owner");
            object zonesObject = GetValue(GetValue(owner, "Field"), "Zones");
            if (zonesObject is not IList zones)
                return false;
            return zones.Cast<object>().Any(zone => !ReferenceEquals(zone, sourceZone) &&
                GetValue(zone, "PlacedCard") != null);
        }

        private static bool IsGaiaCreatureName(string creatureName)
        {
            return Definitions.Any(definition =>
                definition.IsGaiaCreature && IsFusionMaterialName(creatureName, definition.Name));
        }

        private static bool IsDragonCreature(object zone)
        {
            string name = GetPlacedCardName(zone);
            if (HasCustomSubtype(name, "Dragon"))
                return true;
            if (!string.IsNullOrWhiteSpace(name) && name.Contains("Dragon", StringComparison.OrdinalIgnoreCase))
                return true;

            object placedCard = GetValue(zone, "PlacedCard");
            object template = GetValue(placedCard, "Template");
            if (GetValue(template, "SubTypes") is IEnumerable subtypes)
                return subtypes.Cast<object>().Any(subtype =>
                    string.Equals(subtype?.ToString(), "DRAGON", StringComparison.OrdinalIgnoreCase));
            return false;
        }

        private static bool IsBossCreature(object zone)
        {
            if (zone == null || GetValue(zone, "PlacedCard") == null)
                return false;

            object placedCard = GetValue(zone, "PlacedCard");
            object template = GetValue(placedCard, "Template");
            object[] candidates = { placedCard, template };
            string[] typeMembers =
            {
                "SubTypes", "Subtypes", "Type", "CardType", "CreatureType", "Boss",
                "Category", "Categories", "Tags", "Traits", "NPCType", "BossType"
            };
            string[] bossFlags = { "IsBoss", "Boss", "IsBossCard" };

            foreach (object candidate in candidates)
            {
                if (candidate == null)
                    continue;

                foreach (string memberName in typeMembers)
                {
                    object value = TryGetValue(candidate, memberName) ?? GetFieldValue(candidate, memberName);
                    if (ContainsBossMarker(value))
                        return true;
                }

                foreach (string flagName in bossFlags)
                {
                    object value = TryGetValue(candidate, flagName) ?? GetFieldValue(candidate, flagName);
                    if (value is bool isBoss && isBoss || ContainsBossMarker(value))
                        return true;
                }
            }

            // Some TerraTCG boss templates expose only their canonical card name;
            // retain a small fallback for the named vanilla bosses explicitly called
            // out in this game's boss-card set.
            string name = GetPlacedCardName(zone);
            return !string.IsNullOrWhiteSpace(name) &&
                new[]
                {
                    "KingSlime", "EyeOfCthulhu", "EaterOfWorlds", "BrainOfCthulhu",
                    "QueenBee", "Skeletron", "Deerclops", "WallOfFlesh", "QueenSlime",
                    "TheDestroyer", "Destroyer", "Spazmatism", "Retinazer", "SkeletronPrime",
                    "Plantera", "Golem", "DukeFishron", "EmpressOfLight", "LunaticCultist",
                    "MoonLord"
                }.Any(bossName => name.Contains(bossName, StringComparison.OrdinalIgnoreCase));
        }

        private static bool ContainsBossMarker(object value)
        {
            if (value == null)
                return false;

            if (value is string text)
                return text.Contains("BOSS", StringComparison.OrdinalIgnoreCase);

            if (value is IEnumerable values)
            {
                foreach (object entry in values)
                {
                    if (entry != null && entry.ToString().Contains("BOSS", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }

            return value.ToString().Contains("BOSS", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HandleTrackedCreatureEvent(string creatureName, object eventInfo)
        {
            if (eventInfo == null)
                return false;

            string previousSourceName = _activeCardEffectSourceName;
            try
            {
                _activeCardEffectSourceName = creatureName;
                string eventName = GetValue(eventInfo, "Event")?.ToString();
                object zone = GetValue(eventInfo, "Zone");

                if (eventName == "END_TURN")
                {
                    if (zone != null && creatureName == "SuperQuantAeroborosTemporary" &&
                        AeroborosBattlePoisonTurnsByZone.TryGetValue(zone, out int poisonTurns))
                    {
                        if (poisonTurns <= 1)
                        {
                            AeroborosBattlePoisonTurnsByZone.Remove(zone);
                            PendingAeroborosEvasiveRemovals.Add(zone);
                            return true;
                        }
                        AeroborosBattlePoisonTurnsByZone[zone] = poisonTurns - 1;
                        return false;
                    }

                    if (zone != null && creatureName == "SuperQuantLusterrexSilence" &&
                        LusterrexSilenceTurnsByZone.TryGetValue(zone, out int silenceTurns))
                    {
                        if (silenceTurns <= 1)
                        {
                            LusterrexSilenceTurnsByZone.Remove(zone);
                            PendingLusterrexSkillRestores.Add(zone);
                            return true;
                        }
                        LusterrexSilenceTurnsByZone[zone] = silenceTurns - 1;
                        return false;
                    }

                    if (zone != null && creatureName == "BlueEyesUltimateDragon")
                        BlueEyesUltimateDragonAttackCountsByZone.Remove(zone);
                    if (zone != null && (creatureName is "DMTheKOfDragonM" or "MagicalKOFDragons" or
                        "GaiaProminence" or "Grenosaurus" || HasCustomSubtype(creatureName, "Super Quant")))
                    {
                        lock (PendingKnightDragonMagicTargetsLock)
                            PendingKnightDragonMagicTargetsByZone.Remove(zone);
                    }
                    return false;
                }

                if (eventName == "AFTER_ATTACK" && string.Equals(creatureName, "BlueEyesUltimateDragon", StringComparison.Ordinal))
                {
                    if (zone != null)
                    {
                        int attacks = BlueEyesUltimateDragonAttackCountsByZone.TryGetValue(zone, out int count)
                            ? count : 0;
                        attacks++;
                        BlueEyesUltimateDragonAttackCountsByZone[zone] = attacks;
                        // TerraTCG exerts a creature before DoAttack and validates
                        // IsExerted for future attacks. Un-exert after the first and
                        // second completed attacks, allowing a third attack this turn.
                        if (attacks < 3)
                            SetValue(GetValue(zone, "PlacedCard"), "IsExerted", false);
                    }
                    return false;
                }

                if (eventName == "AFTER_ATTACK" && string.Equals(creatureName, "CardcarD", StringComparison.Ordinal))
                {
                    // Turbo Draw triggers after every completed attack, regardless
                    // of whether the defending creature survives.
                    DrawCardsFromDeck(GetValue(zone, "Owner"), 1, "CardcarD");
                    return false;
                }

                bool isSuperQuant = HasCustomSubtype(creatureName, "Super Quant");
                if (eventName == "AFTER_ATTACK" &&
                    (creatureName is "DMTheKOfDragonM" or "MagicalKOFDragons" or "GaiaProminence" or "Grenosaurus" || isSuperQuant))
                {
                    // Blue Zone searches the deck after every successful attack, even
                    // when the defending creature survives. Magnacarrier creates its
                    // Xyz spell reward after every completed attack.
                    if (creatureName == "SuperQuantBLayer")
                        AddRandomSuperQuantCardFromDeck(GetValue(zone, "Owner"));
                    else if (creatureName == "SuperQuantMagnacarrier")
                        AddCardToHand(GetValue(zone, "Owner"), "AlphancallAppeal");

                    object targetZone = null;
                    if (zone != null)
                    {
                        lock (PendingKnightDragonMagicTargetsLock)
                        {
                            if (PendingKnightDragonMagicTargetsByZone.TryGetValue(zone, out object pendingTarget))
                                targetZone = pendingTarget;
                            PendingKnightDragonMagicTargetsByZone.Remove(zone);
                        }
                    }

                    if (targetZone == null)
                        return false;

                    object sourcePlacedCard = GetValue(zone, "PlacedCard");
                    if (sourcePlacedCard == null)
                        return false;

                    object targetPlacedCard = GetValue(targetZone, "PlacedCard");
                    bool opposingTarget = !ReferenceEquals(
                        GetValue(zone, "Owner"), GetValue(targetZone, "Owner"));
                    int remainingHealth = targetPlacedCard == null
                        ? 0
                        : Convert.ToInt32(GetValue(targetPlacedCard, "CurrentHealth") ?? 0);
                    bool destroyedByThisAttack = opposingTarget &&
                        (targetPlacedCard == null || remainingHealth <= 0);

                    if (destroyedByThisAttack)
                    {
                        if (creatureName == "DMTheKOfDragonM")
                            ApplyKnightDragonMagicOnKill(zone);
                        else if (creatureName == "MagicalKOFDragons")
                            AddPermanentAttackDamage(zone, 3);
                        else if (creatureName == "GaiaProminence")
                            PendingGaiaProminenceZones.Add(zone);
                        else if (creatureName == "Grenosaurus")
                            ApplyGrenosaurusOnKill(zone);
                        else if (isSuperQuant)
                            GrantSuperQuantRLayersHealth(GetValue(zone, "Owner"), 2);
                    }

                    return false;
                }

                if (eventName == "CREATURE_DIED")
                {
                    if (zone != null && creatureName == "BlueEyesUltimateDragon")
                        BlueEyesUltimateDragonAttackCountsByZone.Remove(zone);
                    if (zone != null && creatureName == "SuperQuantAeroborosTemporary")
                        ClearSuperQuantTemporaryStateForZone(zone);
                    if (zone != null && creatureName == "SuperQuantLusterrexSilence")
                        ClearSuperQuantTemporaryStateForZone(zone);
                    object owner = GetValue(zone, "Owner");
                    object defeatedPlacedCard = GetValue(zone, "PlacedCard");
                    if (defeatedPlacedCard != null)
                        XyzMaterialsByPlacedCard.Remove(defeatedPlacedCard);
                    XyzMaterialsByZone.Remove(zone);
                    RecordFusionDefeat(creatureName, owner, zone);
                    if (string.Equals(GetPlacedCardName(zone), "GaiaOrigin", StringComparison.Ordinal))
                        _gaiaOriginAuraRefreshPending = true;
                    return true;
                }
            }
            catch (Exception exception)
            {
                // A Fusion passive event must never interrupt TerraTCG's attack,
                // death-cleanup, or end-turn action pipeline.
                _addon?.Logger.Error(
                    $"Fusion tracker event failed for '{creatureName}' ({GetValue(eventInfo, "Event")}): {exception}");
            }
            finally
            {
                _activeCardEffectSourceName = previousSourceName;
            }

            return false;
        }

        private static void RememberKnightDragonMagicAttackTarget(object sourceZone, object targetZone)
        {
            try
            {
                if (sourceZone == null)
                    return;

                object sourcePlacedCard = GetValue(sourceZone, "PlacedCard");
                bool actualOpposingAttack =
                    sourcePlacedCard != null &&
                    GetValue(sourcePlacedCard, "IsExerted") is bool exerted && exerted &&
                    targetZone != null &&
                    GetValue(targetZone, "PlacedCard") != null &&
                    !ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner"));

                lock (PendingKnightDragonMagicTargetsLock)
                {
                    if (actualOpposingAttack)
                        PendingKnightDragonMagicTargetsByZone[sourceZone] = targetZone;
                    else
                        PendingKnightDragonMagicTargetsByZone.Remove(sourceZone);
                }
            }
            catch (Exception exception)
            {
                _addon?.Logger.Error(
                    $"Knight of Dragon Magic could not record its attack target: {exception}");
            }
        }

        private static void ApplyKnightDragonMagicOnKill(object attackerZone)
        {
            object owner = GetValue(attackerZone, "Owner");
            object opponent = GetValue(owner, "Opponent");
            object opponentField = GetValue(opponent, "Field");
            if (GetValue(opponentField, "Zones") is not IList opponentZones)
                return;

            // Deal 1 damage to every opposing creature that is still alive,
            // in either row. The creature already killed by the attack is
            // already at zero health and does not need additional damage.
            foreach (object opposingZone in opponentZones.Cast<object>().ToArray())
            {
                object placedCard = GetValue(opposingZone, "PlacedCard");
                if (placedCard == null)
                    continue;

                int currentHealth = Convert.ToInt32(
                    GetValue(placedCard, "CurrentHealth") ?? 0);
                if (currentHealth > 0)
                    DamageZone(opposingZone, 1);
            }
        }

        /// <summary>
        /// Called during TerraTCG's attack calculation. This records only the target
        /// on this specific equipment instance; it does not wrap DoAttack, mutate the
        /// defender, or add a temporary modifier to the enemy.
        /// </summary>
        private static void RememberSpearAttackTarget(object modifier, object sourceZone, object targetZone)
        {
            // This callback is also reached during attack previews. It must never
            // be allowed to break UI updates or the normal attack calculation.
            try
            {
                if (modifier == null)
                    return;

                object sourcePlacedCard = GetValue(sourceZone, "PlacedCard");
                bool isRealAttack = sourceZone != null && targetZone != null &&
                    sourcePlacedCard != null &&
                    GetValue(sourcePlacedCard, "IsExerted") is bool exerted && exerted &&
                    GetValue(targetZone, "PlacedCard") != null;
                if (!isRealAttack ||
                    ReferenceEquals(GetValue(sourceZone, "Owner"), GetValue(targetZone, "Owner")))
                {
                    lock (PendingSpearAttacksLock)
                        PendingSpearAttacksByModifier.Remove(modifier);
                    return;
                }

                lock (PendingSpearAttacksLock)
                    PendingSpearAttacksByModifier[modifier] = (sourceZone, targetZone);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Error(
                    "Spiral Spear Strike could not record an attack target. The attack calculation will continue.",
                    exception);
            }
        }

        /// <summary>
        /// Called by TerraTCG during modifier cleanup, including END_TURN. This
        /// method must never throw: Turn.End() calls ShouldRemove synchronously
        /// while changing the active player, so an escaped exception prevents the
        /// end-turn action from completing.
        /// </summary>
        private static void HandleSpearAttackAfterAttack(object modifier, object eventInfo)
        {
            try
            {
                if (modifier == null || eventInfo == null)
                    return;

                string eventName = GetValue(eventInfo, "Event")?.ToString();
                if (eventName != "AFTER_ATTACK" && eventName != "CREATURE_DIED")
                    return;

                (object SourceZone, object TargetZone) pending;
                lock (PendingSpearAttacksLock)
                {
                    if (!PendingSpearAttacksByModifier.TryGetValue(modifier, out pending))
                        return;
                }

                object eventZone = GetValue(eventInfo, "Zone");
                if (eventName == "CREATURE_DIED" && ReferenceEquals(eventZone, pending.SourceZone))
                {
                    lock (PendingSpearAttacksLock)
                        PendingSpearAttacksByModifier.Remove(modifier);
                    return;
                }

                if (!ReferenceEquals(eventZone, pending.SourceZone) || eventName != "AFTER_ATTACK")
                    return;

                lock (PendingSpearAttacksLock)
                    PendingSpearAttacksByModifier.Remove(modifier);

                object targetPlacedCard = GetValue(pending.TargetZone, "PlacedCard");
                int remainingHealth = targetPlacedCard == null
                    ? 0
                    : Convert.ToInt32(GetValue(targetPlacedCard, "CurrentHealth") ?? 0);
                if (targetPlacedCard != null && remainingHealth > 0)
                    return;

                DrawOneCard(GetValue(pending.SourceZone, "Owner"));
            }
            catch (Exception exception)
            {
                // Never let a custom equipment modifier interrupt TerraTCG's
                // end-turn cleanup or attack event pipeline.
                _addon?.Logger.Error(
                    "Spiral Spear Strike event processing failed; the game action will continue.",
                    exception);
            }
        }

        private static void DrawOneCard(object gamePlayer)
        {
            if (gamePlayer == null)
                return;

            object deck = GetValue(gamePlayer, "Deck");
            object hand = GetValue(gamePlayer, "Hand");
            if (deck == null || hand == null)
                return;

            MethodInfo draw = deck.GetType().GetMethod("Draw", InstanceFlags, null, Type.EmptyTypes, null)
                ?? throw new MissingMethodException(deck.GetType().FullName, "Draw()");
            object drawnCard = draw.Invoke(deck, null);
            if (drawnCard == null)
                return;

            MethodInfo add = hand.GetType().GetMethod("Add", InstanceFlags, null, [drawnCard.GetType()], null)
                ?? hand.GetType().GetMethods(InstanceFlags).FirstOrDefault(method =>
                    method.Name == "Add" && method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType.IsInstanceOfType(drawnCard));
            if (add == null)
                throw new MissingMethodException(hand.GetType().FullName, "Add(Card)");
            add.Invoke(hand, [drawnCard]);
        }

        private static void RecordFusionDefeat(string creatureName, object gamePlayer, object defeatedZone)
        {
            if (gamePlayer == null || string.IsNullOrWhiteSpace(creatureName))
                return;

            CardDefinition definition = Definitions.FirstOrDefault(entry =>
                string.Equals(entry.Name, creatureName, StringComparison.Ordinal));
            if (definition != null &&
                (!string.IsNullOrWhiteSpace(definition.FusionMaterialA) || definition.FusionMaterialAAnyGaia) &&
                GetFusionMaterialBNames(definition).Length > 0)
            {
                LastDefeatedFusionByPlayer[gamePlayer] = creatureName;

                object defeatedPlacedCard = GetValue(defeatedZone, "PlacedCard");
                (string MaterialA, string MaterialB, string MaterialC) exactMaterials = default;
                bool foundExactMaterials = defeatedPlacedCard != null &&
                    FusionMaterialsByPlacedCard.TryGetValue(defeatedPlacedCard, out exactMaterials);
                if (!foundExactMaterials && defeatedZone != null &&
                    FusionMaterialsByZone.TryGetValue(defeatedZone, out exactMaterials))
                    foundExactMaterials = true;

                LastDefeatedFusionMaterialsByPlayer[gamePlayer] = foundExactMaterials
                    ? exactMaterials
                    : (definition.FusionMaterialA, GetFusionMaterialBNames(definition)[0], null);
                if (defeatedPlacedCard != null)
                    FusionMaterialsByPlacedCard.Remove(defeatedPlacedCard);
                if (defeatedZone != null)
                    FusionMaterialsByZone.Remove(defeatedZone);

                if (RegisteredCards.TryGetValue("FusionRecovery", out object recoveryCard))
                    SetCardSkillCost(recoveryCard, 2);
            }
        }

        private static Delegate CreateSpiralSpearStrikeEquipmentModifierFactory(object spearCard)
        {
            Type factoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            MethodInfo invoke = factoryType.GetMethod("Invoke")
                ?? throw new MissingMethodException(factoryType.FullName, "Invoke");
            MethodInfo factory = typeof(TerraTCGBridge).GetMethod(
                nameof(CreateSpiralSpearStrikeEquipmentModifierList), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(CreateSpiralSpearStrikeEquipmentModifierList));

            Expression call = Expression.Call(factory, Expression.Constant(spearCard, typeof(object)));
            return Expression.Lambda(factoryType, Expression.Convert(call, invoke.ReturnType)).Compile();
        }

        private static object CreateSpiralSpearStrikeEquipmentModifierList(object spearCard)
        {
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type listType = typeof(List<>).MakeGenericType(modifierInterface);
            IList modifiers = (IList)Activator.CreateInstance(listType);

            object texture = GetValue(spearCard, "Texture");
            object modifier = Activator.CreateInstance(
                GetSpiralSpearStrikeEquipmentModifierType(), [texture]);
            modifiers.Add(modifier);
            return modifiers;
        }

        private static Delegate CreateSpearTargetPredicate(Type delegateType, bool shouldTarget)
        {
            MethodInfo invoke = delegateType.GetMethod("Invoke")
                ?? throw new MissingMethodException(delegateType.FullName, "Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            if (parameters.Length != 1)
                throw new InvalidOperationException($"Unexpected target predicate signature: {delegateType.FullName}");

            MethodInfo predicate = typeof(TerraTCGBridge).GetMethod(
                shouldTarget ? nameof(ShouldSpearTargetZone) : nameof(CanSpearTargetZone), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName,
                    shouldTarget ? nameof(ShouldSpearTargetZone) : nameof(CanSpearTargetZone));
            Expression call = Expression.Call(predicate, Expression.Convert(parameters[0], typeof(object)));
            return Expression.Lambda(delegateType, call, parameters).Compile();
        }

        private static bool CanSpearTargetZone(object zone)
        {
            string creatureName = GetPlacedCardName(zone);
            return !string.IsNullOrWhiteSpace(creatureName) && IsGaiaCreatureName(creatureName);
        }

        private static bool ShouldSpearTargetZone(object zone)
        {
            if (!CanSpearTargetZone(zone))
                return false;

            object placedCard = GetValue(zone, "PlacedCard");
            return GetValue(placedCard, "IsExerted") is not bool isExerted || !isExerted;
        }

        private static Type GetSpiralSpearStrikeEquipmentModifierType()
        {
            if (_spiralSpearEquipmentModifierType != null)
                return _spiralSpearEquipmentModifierType;

            AssemblyName assemblyName = new($"{_addon.Name}.SpiralSpearEquipmentRuntime.{Guid.NewGuid():N}");
            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
                assemblyName, AssemblyBuilderAccess.Run);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule(assemblyName.Name);

            Type ignoreAccessChecksAttribute = DefineIgnoreAccessChecksToAttribute(moduleBuilder);
            ConstructorInfo ignoreConstructor = ignoreAccessChecksAttribute.GetConstructor([typeof(string)]);
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_terraTCG.Code.GetName().Name]));
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreConstructor, [_addon.Code.GetName().Name]));

            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            Type attackType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Attack", throwOnError: true);
            Type zoneType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
            Type skillType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Skill", throwOnError: true);
            Type cardType = _terraTCG.Code.GetType(CardTypeName, throwOnError: true);
            Type eventInfoType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEventInfo", throwOnError: true);
            Type subtypeType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.CardSubtype", throwOnError: true);
            Type textureType = modifierInterface.GetProperty("Texture", InstanceFlags).PropertyType;

            TypeBuilder typeBuilder = moduleBuilder.DefineType(
                $"TerraTCGAddon.Runtime.SpiralSpearStrikeEquipmentModifier_{Guid.NewGuid():N}",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            typeBuilder.AddInterfaceImplementation(modifierInterface);

            FieldBuilder textureField = typeBuilder.DefineField(
                "_texture", textureType, FieldAttributes.Private | FieldAttributes.InitOnly);
            ConstructorBuilder constructor = typeBuilder.DefineConstructor(
                MethodAttributes.Public, CallingConventions.Standard, [textureType]);
            ILGenerator constructorIl = constructor.GetILGenerator();
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
            constructorIl.Emit(OpCodes.Ldarg_0);
            constructorIl.Emit(OpCodes.Ldarg_1);
            constructorIl.Emit(OpCodes.Stfld, textureField);
            constructorIl.Emit(OpCodes.Ret);

            MethodBuilder getTexture = typeBuilder.DefineMethod(
                "get_Texture",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.NewSlot,
                textureType, Type.EmptyTypes);
            ILGenerator textureIl = getTexture.GetILGenerator();
            textureIl.Emit(OpCodes.Ldarg_0);
            textureIl.Emit(OpCodes.Ldfld, textureField);
            textureIl.Emit(OpCodes.Ret);
            PropertyBuilder textureProperty = typeBuilder.DefineProperty(
                "Texture", PropertyAttributes.None, textureType, Type.EmptyTypes);
            textureProperty.SetGetMethod(getTexture);
            typeBuilder.DefineMethodOverride(getTexture,
                modifierInterface.GetProperty("Texture", InstanceFlags).GetMethod);

            // ApplyModifierAction assigns modifier.SourceCard = card before it
            // adds this modifier to the creature. The previous emitted type did
            // not implement SourceCard, so it inherited ICardModifier's default
            // no-op setter / null getter. TerraTCG's field tooltip then crashed at
            // group.First().SourceCard.CardName for every equipped copy.
            FieldBuilder sourceCardField = typeBuilder.DefineField(
                "_sourceCard", cardType, FieldAttributes.Private);
            PropertyInfo sourceCardInterfaceProperty = modifierInterface.GetProperty(
                "SourceCard", InstanceFlags)
                ?? throw new MissingMemberException(modifierInterface.FullName, "SourceCard");

            MethodBuilder getSourceCard = typeBuilder.DefineMethod(
                "get_SourceCard",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.NewSlot,
                cardType, Type.EmptyTypes);
            ILGenerator getSourceCardIl = getSourceCard.GetILGenerator();
            getSourceCardIl.Emit(OpCodes.Ldarg_0);
            getSourceCardIl.Emit(OpCodes.Ldfld, sourceCardField);
            getSourceCardIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(getSourceCard, sourceCardInterfaceProperty.GetMethod);

            MethodBuilder setSourceCard = typeBuilder.DefineMethod(
                "set_SourceCard",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.NewSlot,
                typeof(void), [cardType]);
            ILGenerator setSourceCardIl = setSourceCard.GetILGenerator();
            setSourceCardIl.Emit(OpCodes.Ldarg_0);
            setSourceCardIl.Emit(OpCodes.Ldarg_1);
            setSourceCardIl.Emit(OpCodes.Stfld, sourceCardField);
            setSourceCardIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(setSourceCard, sourceCardInterfaceProperty.SetMethod);

            PropertyBuilder sourceCardProperty = typeBuilder.DefineProperty(
                "SourceCard", PropertyAttributes.None, cardType, Type.EmptyTypes);
            sourceCardProperty.SetGetMethod(getSourceCard);
            sourceCardProperty.SetSetMethod(setSourceCard);

            MethodBuilder getSource = typeBuilder.DefineMethod(
                "get_Source",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.NewSlot,
                subtypeType, Type.EmptyTypes);
            ILGenerator sourceIl = getSource.GetILGenerator();
            // Avoid classifying an unassigned modifier as equipment. Once the
            // native action sets SourceCard, the tooltip and other equipment
            // systems see the correct EQUIPMENT source.
            Label sourceIsUnassigned = sourceIl.DefineLabel();
            sourceIl.Emit(OpCodes.Ldarg_0);
            sourceIl.Emit(OpCodes.Ldfld, sourceCardField);
            sourceIl.Emit(OpCodes.Brfalse_S, sourceIsUnassigned);
            sourceIl.Emit(OpCodes.Ldc_I4, Convert.ToInt32(Enum.Parse(subtypeType, "EQUIPMENT")));
            sourceIl.Emit(OpCodes.Ret);
            sourceIl.MarkLabel(sourceIsUnassigned);
            sourceIl.Emit(OpCodes.Ldc_I4, Convert.ToInt32(Enum.Parse(subtypeType, "NONE")));
            sourceIl.Emit(OpCodes.Ret);
            PropertyBuilder sourceProperty = typeBuilder.DefineProperty(
                "Source", PropertyAttributes.None, subtypeType, Type.EmptyTypes);
            sourceProperty.SetGetMethod(getSource);
            typeBuilder.DefineMethodOverride(getSource,
                modifierInterface.GetProperty("Source", InstanceFlags).GetMethod);

            MethodInfo rememberTarget = typeof(TerraTCGBridge).GetMethod(
                nameof(RememberSpearAttackTarget), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(RememberSpearAttackTarget));
            MethodInfo modifyAttackInterface = modifierInterface.GetMethod("ModifyAttack", InstanceFlags)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ModifyAttack");
            MethodBuilder modifyAttack = typeBuilder.DefineMethod(
                "ModifyAttack",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(void), [attackType.MakeByRefType(), zoneType, zoneType]);
            ILGenerator attackIl = modifyAttack.GetILGenerator();
            attackIl.Emit(OpCodes.Ldarg_0);
            attackIl.Emit(OpCodes.Ldarg_2);
            attackIl.Emit(OpCodes.Ldarg_3);
            attackIl.Emit(OpCodes.Call, rememberTarget);
            attackIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(modifyAttack, modifyAttackInterface);
            DefineNoOpIncomingSkillMethod(typeBuilder, modifierInterface, skillType, cardType);

            MethodInfo handleAttack = typeof(TerraTCGBridge).GetMethod(
                nameof(HandleSpearAttackAfterAttack), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(HandleSpearAttackAfterAttack));
            MethodInfo shouldRemoveInterface = modifierInterface.GetMethod(
                "ShouldRemove", InstanceFlags, null, [eventInfoType], null)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ShouldRemove(GameEventInfo)");
            MethodBuilder shouldRemove = typeBuilder.DefineMethod(
                "ShouldRemove",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(bool), [eventInfoType]);
            ILGenerator shouldRemoveIl = shouldRemove.GetILGenerator();
            shouldRemoveIl.Emit(OpCodes.Ldarg_0);
            shouldRemoveIl.Emit(OpCodes.Ldarg_1);
            // GameEventInfo is a struct, but HandleSpearAttackAfterAttack
            // accepts object. Without boxing, this method body is invalid IL;
            // the CLR throws InvalidProgramException when Turn.End calls it.
            shouldRemoveIl.Emit(OpCodes.Box, eventInfoType);
            shouldRemoveIl.Emit(OpCodes.Call, handleAttack);
            shouldRemoveIl.Emit(OpCodes.Ldc_I4_0);
            shouldRemoveIl.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(shouldRemove, shouldRemoveInterface);

            _spiralSpearEquipmentModifierType = typeBuilder.CreateType()
                ?? throw new TypeLoadException("Could not create Spiral Spear Strike's equipment modifier.");
            return _spiralSpearEquipmentModifierType;
        }

        private static void SetCardSkillCost(object card, int cost)
        {
            if (GetValue(card, "Skills") is not IList skills || skills.Count == 0)
                return;

            // Skill is a struct in TerraTCG, so modify the boxed copy and write
            // it back into the list.
            object skill = skills[0];
            SetValue(skill, "Cost", cost);
            skills[0] = skill;
        }

        private static void AddTimedCardModifier(
            object placedCard, string modifierName, int amount, string removeOnEvent, object sourceCard = null)
        {
            if (placedCard == null)
                return;

            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent",
                throwOnError: true);
            Type eventListType = typeof(List<>).MakeGenericType(gameEventType);
            IList removeOn = (IList)Activator.CreateInstance(eventListType);
            removeOn.Add(Enum.Parse(gameEventType, removeOnEvent));

            Type modifierType = _terraTCG.Code.GetType(
                $"TerraTCG.Common.GameSystem.GameState.Modifiers.{modifierName}",
                throwOnError: true);
            ConstructorInfo constructor = modifierType.GetConstructor(
                InstanceFlags, null, [typeof(int), eventListType], null)
                ?? throw new MissingMethodException(modifierType.FullName, ".ctor(int, List<GameEvent>)");
            object modifier = constructor.Invoke([amount, removeOn]);
            if (sourceCard != null)
            {
                SetValue(modifier, "SourceCard", sourceCard);
                object texture = GetValue(sourceCard, "Texture");
                if (texture != null)
                    SetValue(modifier, "Texture", texture);
            }

            if (GetValue(placedCard, "CardModifiers") is not IList modifiers)
                throw new InvalidOperationException("Could not access the selected card's modifiers.");
            modifiers.Add(modifier);
        }

        private static void AddPermanentFlatDamageModifier(object placedCard, int amount)
        {
            if (placedCard == null || amount <= 0)
                return;

            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
            Type eventListType = typeof(List<>).MakeGenericType(gameEventType);
            IList removeOn = (IList)Activator.CreateInstance(eventListType);
            Type modifierType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.FlatDamageModifier", throwOnError: true);
            ConstructorInfo constructor = modifierType.GetConstructor(
                InstanceFlags, null, [typeof(int), eventListType], null)
                ?? throw new MissingMethodException(modifierType.FullName, ".ctor(int, List<GameEvent>)");

            if (GetValue(placedCard, "CardModifiers") is not IList modifiers)
                throw new InvalidOperationException("Could not access the Fusion creature's modifiers.");
            modifiers.Add(constructor.Invoke([amount, removeOn]));
        }

        private static bool HasCardOnFriendlyField(object sourceZone, string cardName)
        {
            if (sourceZone == null)
                return false;

            object owner = GetValue(sourceZone, "Owner");
            object field = GetValue(owner, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return false;

            foreach (object zone in zones)
            {
                if (ReferenceEquals(zone, sourceZone))
                    continue;
                if (string.Equals(GetPlacedCardName(zone), cardName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static string GetPlacedCardName(object zone)
        {
            object placedCard = GetValue(zone, "PlacedCard");
            object template = GetValue(placedCard, "Template");
            return GetValue(template, "Name") as string;
        }

        private static Delegate CreateTriHornedDragonModifierFactory()
        {
            Type modifierType = GetTriHornedDragonModifierType();
            Type factoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            MethodInfo factoryMethod = modifierType.GetMethod("CreateModifierList", StaticFlags)
                ?? throw new MissingMethodException(modifierType.FullName, "CreateModifierList");
            return Delegate.CreateDelegate(factoryType, factoryMethod);
        }

        /// <summary>
        /// Adds Tri-Horned Dragon's conditional bonus in ModifyAttack(ref Attack),
        /// so both the damage dealt and TerraTCG's attack log use the modified value.
        /// </summary>
        private static Type GetTriHornedDragonModifierType()
        {
            if (_triHornedDragonModifierType != null)
                return _triHornedDragonModifierType;

            AssemblyName dynamicAssemblyName = new($"{_addon.Name}.TriHornedRuntime");
            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
                dynamicAssemblyName,
                AssemblyBuilderAccess.Run);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule(dynamicAssemblyName.Name);

            Type ignoreAccessChecksAttribute = DefineIgnoreAccessChecksToAttribute(moduleBuilder);
            ConstructorInfo ignoreAccessChecksConstructor = ignoreAccessChecksAttribute.GetConstructor([typeof(string)]);
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreAccessChecksConstructor,
                [_terraTCG.Code.GetName().Name]));
            assemblyBuilder.SetCustomAttribute(new CustomAttributeBuilder(
                ignoreAccessChecksConstructor,
                [_addon.Code.GetName().Name]));

            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier",
                throwOnError: true);
            Type attackType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Attack",
                throwOnError: true);
            Type zoneType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Zone",
                throwOnError: true);

            TypeBuilder typeBuilder = moduleBuilder.DefineType(
                "TerraTCGAddon.Runtime.TriHornedDragonModifier",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
            typeBuilder.AddInterfaceImplementation(modifierInterface);
            ConstructorBuilder modifierConstructor = typeBuilder.DefineDefaultConstructor(MethodAttributes.Public);

            Type modifierListType = typeof(List<>).MakeGenericType(modifierInterface);
            ConstructorInfo listConstructor = modifierListType.GetConstructor(Type.EmptyTypes);
            MethodInfo addMethod = modifierListType.GetMethod("Add", [modifierInterface]);
            MethodBuilder createModifierList = typeBuilder.DefineMethod(
                "CreateModifierList",
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
                modifierListType,
                Type.EmptyTypes);
            ILGenerator factoryIl = createModifierList.GetILGenerator();
            factoryIl.Emit(OpCodes.Newobj, listConstructor);
            factoryIl.Emit(OpCodes.Dup);
            factoryIl.Emit(OpCodes.Newobj, modifierConstructor);
            factoryIl.Emit(OpCodes.Callvirt, addMethod);
            factoryIl.Emit(OpCodes.Ret);

            MethodInfo interfaceMethod = modifierInterface.GetMethod("ModifyAttack", InstanceFlags)
                ?? throw new MissingMethodException(modifierInterface.FullName, "ModifyAttack");
            MethodBuilder modifyAttack = typeBuilder.DefineMethod(
                "ModifyAttack",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final |
                    MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(void),
                [attackType.MakeByRefType(), zoneType, zoneType]);

            MethodInfo handler = typeof(TerraTCGBridge).GetMethod(
                nameof(ApplyTriHornedDamageModifier), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(ApplyTriHornedDamageModifier));
            ILGenerator il = modifyAttack.GetILGenerator();
            // Keep the managed reference on the stack so the boxed, modified
            // Attack value can be written back through the ref parameter.
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldobj, attackType);
            il.Emit(OpCodes.Box, attackType);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Call, handler);
            il.Emit(OpCodes.Unbox_Any, attackType);
            il.Emit(OpCodes.Stobj, attackType);
            il.Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(modifyAttack, interfaceMethod);

            _triHornedDragonModifierType = typeBuilder.CreateType()
                ?? throw new TypeLoadException("Could not create Tri-Horned Dragon's passive modifier.");
            return _triHornedDragonModifierType;
        }

        private static object ApplyTriHornedDamageModifier(object boxedAttack, object sourceZone, object targetZone)
        {
            if (boxedAttack != null && sourceZone != null && HasAnotherFriendlyDragon(sourceZone))
            {
                int damage = Convert.ToInt32(GetValue(boxedAttack, "Damage"));
                SetValue(boxedAttack, "Damage", damage + 1);
            }

            return boxedAttack;
        }

        private static bool HasAnotherFriendlyDragon(object sourceZone)
        {
            object owner = GetValue(sourceZone, "Owner");
            object field = GetValue(owner, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return false;

            string[] dragonNames =
            [
                "BlueEyesWhiteDragon",
                "RedEyesBlackDragon",
                "TriHornedDragon",
                "CurseOfDragon",
                "GaiaTheDragonChampion"
            ];

            foreach (object zone in zones)
            {
                if (ReferenceEquals(zone, sourceZone))
                    continue;
                string name = GetPlacedCardName(zone);
                if (dragonNames.Contains(name, StringComparer.Ordinal) ||
                    (name?.Contains("Dragon", StringComparison.OrdinalIgnoreCase) ?? false))
                    return true;
            }
            return false;
        }

        private static void ApplyRaigekiSkill(object gamePlayer, object unusedCardZone, object targetZone)
        {
            // Raigeki also powers up Silver Fang for the rest of this turn. Apply it
            // to copies already on the field; copies summoned later check the same flag.
            if (gamePlayer == null)
                return;

            PlayersWithRaigekiThisTurn.Add(gamePlayer);
            ApplyRaigekiBuffToExistingSilverFangs(gamePlayer);

            // The player selects one friendly creature as the ApplySkillAction
            // target. That selection only activates the trainer; all enemy
            // creatures in the Offense Zone are damaged below.
            object opponent = GetValue(gamePlayer, "Opponent");
            object field = GetValue(opponent, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return;

            // TerraTCG's first three zones are the opponent's Offense Zone.
            for (int index = 0; index < Math.Min(3, zones.Count); index++)
                DamageZone(zones[index], 5);
        }

        private static bool CanMonsterReborn(object gamePlayer)
        {
            if (gamePlayer == null || !LastDestroyedMonsterByPlayer.ContainsKey(gamePlayer))
                return false;

            object field = GetValue(gamePlayer, "Field");
            return GetValue(field, "Zones") is IList zones &&
                zones.Cast<object>().Any(zone => GetValue(zone, "PlacedCard") == null);
        }

        private static void ApplyMonsterRebornSkill(object gamePlayer)
        {
            if (gamePlayer == null || !LastDestroyedMonsterByPlayer.TryGetValue(gamePlayer, out DestroyedMonsterRecord record))
            {
                Main.NewText("Monster Reborn has no destroyed creature to summon.", Color.Orange);
                AddCardToHand(gamePlayer, "MonsterReborn");
                return;
            }

            object field = GetValue(gamePlayer, "Field");
            if (GetValue(field, "Zones") is not IList zones)
            {
                AddCardToHand(gamePlayer, "MonsterReborn");
                return;
            }

            object destinationZone = zones.Cast<object>()
                .Where(zone => GetValue(zone, "PlacedCard") == null)
                .OrderBy(zone => Convert.ToInt32(GetValue(zone, "Index") ?? int.MaxValue))
                .FirstOrDefault();
            if (destinationZone == null)
            {
                Main.NewText("Monster Reborn needs an empty space on your field.", Color.Orange);
                AddCardToHand(gamePlayer, "MonsterReborn");
                return;
            }

            try
            {
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                MethodInfo placeCard = zoneType.GetMethod(
                    "PlaceCard", InstanceFlags, null, [_cardType, typeof(int)], null)
                    ?? throw new MissingMethodException(zoneType.FullName, "PlaceCard(Card, int)");
                placeCard.Invoke(destinationZone, [record.Template, 0]);
                // Consume the one-shot reference as soon as placement succeeds so a
                // later animation/event exception cannot let the same creature be revived twice.
                ClearLastDestroyedMonsterRecord(gamePlayer);

                object revivedCard = GetValue(destinationZone, "PlacedCard");
                QueuePlaceCardAnimation(destinationZone, revivedCard);

                Type fieldType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Field", throwOnError: true);
                Type gameEventType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
                MethodInfo clearModifiers = fieldType.GetMethod(
                    "ClearModifiers", InstanceFlags, null,
                    [_gamePlayerType, zoneType, gameEventType], null)
                    ?? throw new MissingMethodException(fieldType.FullName, "ClearModifiers(GamePlayer, Zone, GameEvent)");
                clearModifiers.Invoke(field, [gamePlayer, destinationZone, Enum.Parse(gameEventType, "CREATURE_ENTERED")]);
                Main.NewText($"Monster Reborn summoned {record.Name}.", Color.LightGreen);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Error($"Monster Reborn failed: {exception.GetBaseException()}");
                Main.NewText("Monster Reborn failed. Check the tModLoader log for details.", Color.OrangeRed);
                AddCardToHand(gamePlayer, "MonsterReborn");
            }
        }

        private static void ClearLastDestroyedMonsterRecord(object gamePlayer)
        {
            if (gamePlayer == null)
                return;

            LastDestroyedMonsterByPlayer.Remove(gamePlayer);
            object opponent = GetValue(gamePlayer, "Opponent");
            if (opponent != null)
                LastDestroyedMonsterByPlayer.Remove(opponent);
        }

        private static void ApplyRaigekiBuffToExistingSilverFangs(object gamePlayer)
        {
            object field = GetValue(gamePlayer, "Field");
            if (GetValue(field, "Zones") is not IList zones)
                return;

            foreach (object zone in zones)
            {
                if (string.Equals(GetPlacedCardName(zone), "SilverFang", StringComparison.Ordinal))
                    ApplySilverFangRaigekiBuff(zone);
            }
        }

        private static void ApplySilverFangRaigekiBuff(object zone)
        {
            if (zone == null)
                return;

            object placedCard = GetValue(zone, "PlacedCard");
            if (placedCard == null || !string.Equals(GetPlacedCardName(zone), "SilverFang", StringComparison.Ordinal))
                return;

            // Raigeki readies Silver Fang as well as granting its temporary combat
            // bonuses. Do this before the duplicate-buff check so a repeated Raigeki
            // resolution can still ready a Silver Fang that was paused again.
            try
            {
                SetValue(placedCard, "IsExerted", false);
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Silver Fang could not be readied by Raigeki: {exception.GetBaseException().Message}");
            }

            if (SilverFangTurnKeywordModifiersByZone.ContainsKey(zone))
                return;

            try
            {
                object sourceCard = RegisteredCards.TryGetValue("SilverFang", out object registered)
                    ? registered
                    : GetValue(placedCard, "Template");
                object zealous = CreateNativeZealousModifier("SilverFang");
                object relentless = CreateNativeKeywordModifier("RelentlessModifier", "SilverFang");
                object evasive = CreateNativeKeywordModifier("EvasiveModifier", "SilverFang");
                AddTimedCardModifier(placedCard, "FlatDamageModifier", 1, "END_TURN", sourceCard);

                if (GetValue(placedCard, "CardModifiers") is not IList modifiers)
                    throw new InvalidOperationException("Could not access Silver Fang's card modifiers.");

                modifiers.Add(zealous);
                modifiers.Add(relentless);
                modifiers.Add(evasive);
                SilverFangTurnKeywordModifiersByZone[zone] = new List<object> { zealous, relentless, evasive };
                _addon?.Logger.Info("Silver Fang was readied and gained Zealous, +1 damage, Relentless, and Evasive from Raigeki.");
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn($"Silver Fang's Raigeki bonus was skipped: {exception.GetBaseException().Message}");
            }
        }

        private static void RemoveSilverFangTurnBuff(object zone)
        {
            if (zone == null || !SilverFangTurnKeywordModifiersByZone.TryGetValue(zone, out List<object> modifiersToRemove))
                return;

            object placedCard = GetValue(zone, "PlacedCard");
            if (GetValue(placedCard, "CardModifiers") is IList modifiers)
            {
                foreach (object modifier in modifiersToRemove)
                    modifiers.Remove(modifier);
            }

            SilverFangTurnKeywordModifiersByZone.Remove(zone);
        }

        private static void HandleFieldClearModifiers(object gamePlayer, object zone, object gameEvent)
        {
            try
            {
                string eventName = gameEvent?.ToString();
                if (eventName == "CREATURE_DIED")
                {
                    // If Silver Fang itself was destroyed, release that zone's temporary
                    // keyword references so a replacement Silver Fang can receive the buff.
                    RemoveSilverFangTurnBuff(zone);
                    RecordLastDestroyedMonster(gamePlayer, zone);
                    object destroyedOwner = GetValue(zone, "Owner") ?? gamePlayer;
                    RecordLastDestroyedAllyFire(destroyedOwner, zone);
                    if (string.Equals(GetPlacedCardName(zone), "GaiaOrigin", StringComparison.Ordinal))
                        _gaiaOriginAuraRefreshPending = true;
                }
                else if (eventName == "END_TURN")
                {
                    RemoveSilverFangTurnBuff(zone);
                    if (gamePlayer != null)
                    {
                        PlayersWithRaigekiThisTurn.Remove(gamePlayer);
                    }
                }
            }
            catch (Exception exception)
            {
                // This observer must never interfere with TerraTCG's native event cleanup.
                _addon?.Logger.Warn($"TerraTCG event observer skipped {gameEvent}: {exception.GetBaseException().Message}");
            }
        }

        private static void RecordLastDestroyedMonster(object gamePlayer, object zone)
        {
            object placedCard = GetValue(zone, "PlacedCard");
            object template = GetValue(placedCard, "Template");
            if (template == null)
                return;

            string cardType = GetValue(template, "CardType")?.ToString();
            if (!string.IsNullOrEmpty(cardType) && !string.Equals(cardType, "CREATURE", StringComparison.Ordinal))
                return;

            string name = GetValue(template, "Name") as string ?? GetPlacedCardName(zone) ?? "Unknown Creature";
            object owner = GetValue(zone, "Owner") ?? gamePlayer;
            object opponent = GetValue(owner, "Opponent") ?? GetValue(gamePlayer, "Opponent");
            var record = new DestroyedMonsterRecord(template, name);

            if (owner != null)
                LastDestroyedMonsterByPlayer[owner] = record;
            if (opponent != null)
                LastDestroyedMonsterByPlayer[opponent] = record;
        }

        private static void RecordLastDestroyedAllyFire(object owner, object zone)
        {
            if (owner == null || zone == null)
                return;
            object placed = GetValue(zone, "PlacedCard");
            object template = GetValue(placed, "Template");
            string name = GetValue(template, "Name") as string ?? GetPlacedCardName(zone);
            if (template != null && HasCustomSubtype(name, "Fire"))
                LastDestroyedAllyFireByPlayer[owner] = new DestroyedMonsterRecord(template, name);
        }

        private static bool HasGaiaOrigin(object owner)
        {
            if (owner == null || GetValue(GetValue(owner, "Field"), "Zones") is not IList zones)
                return false;

            return zones.Cast<object>().Any(zone =>
                string.Equals(GetPlacedCardName(zone), "GaiaOrigin", StringComparison.Ordinal));
        }

        private static void RefreshGaiaOriginAura(object owner, object newlyPlacedGaiaZone = null)
        {
            if (owner == null || GetValue(GetValue(owner, "Field"), "Zones") is not IList zones)
                return;

            // Remove this owner's previous aura copies before rebuilding the set.
            // This also removes Zealous immediately when Gaia Origin leaves play.
            foreach (var entry in GaiaOriginAuraModifiersByZone.ToArray())
            {
                if (!ReferenceEquals(GetValue(entry.Key, "Owner"), owner))
                    continue;
                if (GetValue(GetValue(entry.Key, "PlacedCard"), "CardModifiers") is IList modifiers)
                    modifiers.Remove(entry.Value);
                GaiaOriginAuraModifiersByZone.Remove(entry.Key);
            }

            if (!HasGaiaOrigin(owner))
                return;

            foreach (object zone in zones)
            {
                string creatureName = GetPlacedCardName(zone);
                if (GetValue(zone, "PlacedCard") is not object placed ||
                    !IsGaiaCreatureName(creatureName))
                    continue;
                if (GetValue(placed, "CardModifiers") is not IList modifiers)
                    continue;

                if (string.Equals(creatureName, "GaiaOrigin", StringComparison.Ordinal))
                {
                    // Gaia Origin carries its own native Zealous from its card
                    // modifier factory. This fallback also repairs an already-live
                    // copy that was created before the intrinsic modifier was added.
                    bool alreadyHasZealous = modifiers.Cast<object>().Any(modifier =>
                        modifier?.GetType().Name == "ZealousModifier");
                    if (!alreadyHasZealous)
                        modifiers.Add(CreateNativeZealousModifier("GaiaOrigin"));
                }
                else
                {
                    // Other Gaia creatures receive an aura-owned Zealous modifier.
                    // Refresh removes and rebuilds only these tracked copies, so
                    // Gaia Origin's innate keyword and unrelated turn buffs remain.
                    object zealous = CreateNativeZealousModifier("GaiaOrigin");
                    modifiers.Add(zealous);
                    GaiaOriginAuraModifiersByZone[zone] = zealous;
                }

                // Apply readiness only to the creature that just entered. Refreshing
                // the aura must not ready older Gaia creatures that already attacked.
                if (ReferenceEquals(zone, newlyPlacedGaiaZone))
                    SetValue(placed, "IsExerted", false);
            }
        }

        public static void ProcessDeferredCardEffects()
        {
            ProcessDeferredSuperQuantTimedEffects();
            ProcessDeferredCardcarDZealous();
            ProcessDeferredGaiaProminenceSummons();
            ProcessDeferredGaiaOriginAuraRefresh();

            if (PendingGaiaProminenceZones.Count == 0)
                return;

            object[] pendingZones = PendingGaiaProminenceZones.ToArray();
            foreach (object zone in pendingZones)
            {
                PendingGaiaProminenceZones.Remove(zone);
                try
                {
                    if (string.Equals(GetPlacedCardName(zone), "GaiaProminence", StringComparison.Ordinal))
                        ApplyGaiaProminenceRekindle(zone);
                }
                catch (Exception ex)
                {
                    _addon?.Logger.Warn($"Gaia Prominence Rekindle was deferred but could not complete: {ex.GetBaseException().Message}");
                }
            }
        }

        private static void ProcessDeferredCardcarDZealous()
        {
            foreach (object zone in PendingCardcarDZealousZones.ToArray())
            {
                PendingCardcarDZealousZones.Remove(zone);
                try
                {
                    if (!string.Equals(GetPlacedCardName(zone), "CardcarD", StringComparison.Ordinal))
                        continue;

                    object placedCard = GetValue(zone, "PlacedCard");
                    if (placedCard == null)
                        continue;

                    if (GetValue(placedCard, "CardModifiers") is IList modifiers &&
                        !modifiers.Cast<object>().Any(modifier =>
                            modifier?.GetType().Name == "ZealousModifier"))
                    {
                        modifiers.Add(CreateNativeZealousModifier("CardcarD"));
                    }

                    // Zealous is native TerraTCG behavior: the creature can attack
                    // immediately after being summoned. This delayed readying runs
                    // after the summon action has finished setting its exerted state.
                    SetValue(placedCard, "IsExerted", false);
                }
                catch (Exception exception)
                {
                    _addon?.Logger.Warn(
                        $"CardcarD could not receive Zealous after entering play: {exception.GetBaseException().Message}");
                }
            }
        }

        private static void ProcessDeferredGaiaProminenceSummons()
        {
            foreach (object sourceZone in PendingGaiaProminenceSummonZones.ToArray())
            {
                PendingGaiaProminenceSummonZones.Remove(sourceZone);
                try
                {
                    if (!string.Equals(GetPlacedCardName(sourceZone), "GaiaProminence", StringComparison.Ordinal))
                        continue;

                    object owner = GetValue(sourceZone, "Owner");
                    if (owner == null)
                        continue;
                    object opponent = GetValue(owner, "Opponent");
                    if (opponent == null)
                        continue;
                    object zonesObject = GetValue(GetValue(opponent, "Field"), "Zones");
                    if (zonesObject is not IEnumerable zones)
                        continue;

                    int applied = 0;
                    foreach (object targetZone in zones)
                    {
                        if (GetValue(targetZone, "PlacedCard") == null)
                            continue;

                        if (GetValue(GetValue(targetZone, "PlacedCard"), "CardModifiers") is not IList targetModifiers)
                            continue;

                        if (CreateNativeStatusModifierList(targetZone, "BleedModifier") is IEnumerable newModifiers)
                        {
                            foreach (object modifier in newModifiers)
                            {
                                if (modifier == null)
                                    continue;
                                targetModifiers.Add(modifier);
                                applied++;
                            }
                        }
                    }

                    _addon?.Logger.Info(
                        $"Gaia Prominence entered play and inflicted Bleeding on {applied} opposing creature(s).");
                }
                catch (Exception exception)
                {
                    _addon?.Logger.Warn(
                        $"Gaia Prominence could not apply its summon Bleeding: {exception.GetBaseException().Message}");
                }
            }
        }

        private static bool HasNativeModifier(object zone, string modifierName)
        {
            object placedCard = GetValue(zone, "PlacedCard");
            if (placedCard == null || GetValue(placedCard, "CardModifiers") is not IEnumerable modifiers)
                return false;

            return modifiers.Cast<object>().Any(modifier =>
                modifier != null && string.Equals(modifier.GetType().Name, modifierName, StringComparison.Ordinal));
        }

        private static void HealPlacedCard(object zone, int amount)
        {
            object placedCard = GetValue(zone, "PlacedCard");
            object template = GetValue(placedCard, "Template");
            if (placedCard == null || template == null || amount <= 0)
                return;

            int maximumHealth = Convert.ToInt32(GetValue(template, "MaxHealth") ?? 0);
            int currentHealth = Convert.ToInt32(GetValue(placedCard, "CurrentHealth") ?? 0);
            if (maximumHealth <= 0 || currentHealth <= 0)
                return;

            SetValue(placedCard, "CurrentHealth", Math.Min(maximumHealth, currentHealth + amount));
        }

        public static void ProcessDeferredGaiaOriginAuraRefresh()
        {
            if (_tcgPlayerType == null)
                return;

            // Process individual Gaia entries after the complete summon action has
            // finished. Doing this inside Zone.PlaceCard is too early: the outer
            // DeployCreatureAction can still mark the new creature exerted again.
            foreach (object zone in PendingGaiaOriginEntryZones.ToArray())
            {
                PendingGaiaOriginEntryZones.Remove(zone);
                try
                {
                    if (zone == null || !IsGaiaCreatureName(GetPlacedCardName(zone)))
                        continue;

                    object owner = GetValue(zone, "Owner");
                    if (owner == null)
                        continue;

                    RefreshGaiaOriginAura(owner, zone);
                    object placed = GetValue(zone, "PlacedCard");
                    if (placed != null && HasGaiaOrigin(owner))
                    {
                        // Apply readiness after the full summon action. This covers
                        // Gaia Origin itself and allies, including entries that do
                        // not have a separately tracked aura copy (for example, the
                        // source card's own intrinsic Zealous).
                        SetValue(placed, "IsExerted", false);
                        _addon?.Logger.Info(
                            $"Gaia Origin granted Zealous and readied {GetPlacedCardName(zone)} after it entered play.");
                    }
                }
                catch (Exception ex)
                {
                    _addon?.Logger.Warn(
                        $"Gaia Origin could not ready a newly summoned Gaia creature: {ex.GetBaseException().Message}");
                }
            }

            if (!_gaiaOriginAuraRefreshPending)
                return;

            try
            {
                object localPlayer = GetProperty(_tcgPlayerType, "LocalGamePlayer")?.GetValue(null);
                if (localPlayer == null)
                    return;

                RefreshGaiaOriginAura(localPlayer);
                object opponent = GetValue(localPlayer, "Opponent");
                if (opponent != null)
                    RefreshGaiaOriginAura(opponent);

                _gaiaOriginAuraRefreshPending = false;
            }
            catch (Exception ex)
            {
                _addon?.Logger.Warn($"Gaia Origin aura refresh was skipped: {ex.GetBaseException().Message}");
            }
        }

        private static void InstallFieldClearModifiersHook()
        {
            if (_fieldClearModifiersHook != null || _terraTCG == null)
                return;

            try
            {
                Type fieldType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Field", throwOnError: true);
                Type zoneType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Zone", throwOnError: true);
                Type gameEventType = _terraTCG.Code.GetType(
                    "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
                MethodInfo clearModifiers = fieldType.GetMethod(
                    "ClearModifiers", InstanceFlags, null,
                    [_gamePlayerType, zoneType, gameEventType], null)
                    ?? throw new MissingMethodException(fieldType.FullName, "ClearModifiers(GamePlayer, Zone, GameEvent)");

                _fieldClearModifiersHook = new ILHook(clearModifiers, EditFieldClearModifiers);
                _addon?.Logger.Info("Installed TerraTCG event observer for Monster Reborn and Silver Fang.");
            }
            catch (Exception exception)
            {
                _fieldClearModifiersHook?.Dispose();
                _fieldClearModifiersHook = null;
                _addon?.Logger.Error($"Could not install Monster Reborn / Silver Fang event hook: {exception}");
            }
        }

        private static void EditFieldClearModifiers(ILContext il)
        {
            Type gameEventType = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.GameEvent", throwOnError: true);
            ILCursor cursor = new(il) { Index = 0 };
            cursor.Emit(CecilOpCodes.Ldarg_1);
            cursor.Emit(CecilOpCodes.Ldarg_2);
            cursor.Emit(CecilOpCodes.Ldarg_3);
            if (gameEventType.IsValueType)
                cursor.Emit(CecilOpCodes.Box, gameEventType);
            cursor.EmitDelegate<Action<object, object, object>>(HandleFieldClearModifiers);
        }

        private static void DamageZone(object zone, int amount, string sourceCardName = null)
        {
            string effectSource = string.IsNullOrWhiteSpace(sourceCardName)
                ? _activeCardEffectSourceName
                : sourceCardName;
            if (string.Equals(GetPlacedCardName(zone), "GreatKingMagnus", StringComparison.Ordinal) &&
                !HasCustomSubtype(effectSource, "Super Quant"))
                return;

            object placedCard = GetValue(zone, "PlacedCard");
            if (placedCard == null)
                return;

            int previousHealth = Convert.ToInt32(GetValue(placedCard, "CurrentHealth"));
            int newHealth = Math.Max(0, previousHealth - Math.Max(0, amount));
            SetValue(placedCard, "CurrentHealth", newHealth);

            Type animationType = _terraTCG.Code.GetType(DamageAnimationTypeName, throwOnError: true);
            ConstructorInfo constructor = animationType.GetConstructors(InstanceFlags)
                .First(candidate =>
                {
                    ParameterInfo[] parameters = candidate.GetParameters();
                    return parameters.Length == 2 && parameters[0].ParameterType.IsInstanceOfType(placedCard) &&
                        parameters[1].ParameterType == typeof(int);
                });
            object animation = constructor.Invoke([placedCard, previousHealth]);
            MethodInfo queueAnimation = zone.GetType().GetMethod("QueueAnimation", InstanceFlags);
            queueAnimation?.Invoke(zone, [animation]);
        }

        private static void PatchExistingLordGaiaCard(IList allCards)
        {
            try
            {
                object lordGaia = allCards.Cast<object>().FirstOrDefault(card =>
                    string.Equals(GetValue(card, "Name") as string, "LordGaia", StringComparison.Ordinal));
                if (lordGaia == null)
                {
                    _addon?.Logger.Warn(
                        "Lord Gaia was not found in TerraTCG's card registry; Gaia's Authority was not attached to that card.");
                    return;
                }

                // Use a shallow display-only template alias so the existing native
                // card's icon/name can be retained while its keyword summary comes
                // from this add-on's localization (without changing TerraTCG's data).
                MethodInfo cloneMethod = typeof(object).GetMethod(
                    "MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(typeof(object).FullName, "MemberwiseClone");
                object summaryCard = cloneMethod.Invoke(lordGaia, null)
                    ?? throw new InvalidOperationException("Could not clone Lord Gaia's card template for its keyword summary.");
                SetValue(summaryCard, "Name", "LordGaiaAuthoritySummary");
                SetValue(summaryCard, "Mod", _addon.Name);

                string localizationKey = $"Mods.{_addon.Name}.Cards.LordGaiaAuthoritySummary";
                Language.GetOrRegister($"{localizationKey}.Name", () => "Lord Gaia");
                Language.GetOrRegister($"{localizationKey}.Modifier.Description", () =>
                    "Gaia's Authority\nWhile your opponent controls a creature with more Attack than this card, this card gains +2 Attack.");

                Delegate summaryFactory = CreateAttributeSupportModifierFactory(summaryCard, "LordGaia");
                Delegate originalFactory = GetValue(lordGaia, "Modifiers") as Delegate;
                Delegate combinedFactory = CreateCombinedModifierFactory(originalFactory, summaryFactory);
                SetValue(lordGaia, "Modifiers",
                    CreateFusionDeathTrackerModifierFactory("LordGaia", combinedFactory));

                _addon?.Logger.Info("Attached Gaia's Authority to TerraTCG's native Lord Gaia card.");
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Lord Gaia's Authority could not be attached safely: {exception.GetBaseException().Message}");
            }
        }

        private static Delegate CreateCombinedModifierFactory(Delegate firstFactory, Delegate secondFactory)
        {
            Type factoryType = GetProperty(_cardType, "Modifiers").PropertyType;
            MethodInfo invoke = factoryType.GetMethod("Invoke")
                ?? throw new MissingMethodException(factoryType.FullName, "Invoke");
            ParameterExpression[] parameters = invoke.GetParameters()
                .Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name))
                .ToArray();
            MethodInfo combine = typeof(TerraTCGBridge).GetMethod(
                nameof(CombineModifierLists), StaticFlags)
                ?? throw new MissingMethodException(typeof(TerraTCGBridge).FullName, nameof(CombineModifierLists));
            Expression call = Expression.Call(
                combine,
                Expression.Constant(firstFactory, typeof(Delegate)),
                Expression.Constant(secondFactory, typeof(Delegate)));
            return Expression.Lambda(factoryType, Expression.Convert(call, invoke.ReturnType), parameters).Compile();
        }

        private static object CombineModifierLists(Delegate firstFactory, Delegate secondFactory)
        {
            Type modifierInterface = _terraTCG.Code.GetType(
                "TerraTCG.Common.GameSystem.GameState.Modifiers.ICardModifier", throwOnError: true);
            IList combined = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(modifierInterface));
            foreach (Delegate factory in new[] { firstFactory, secondFactory })
            {
                if (factory?.DynamicInvoke() is not IEnumerable modifiers)
                    continue;
                foreach (object modifier in modifiers)
                    if (modifier != null)
                        combined.Add(modifier);
            }
            return combined;
        }

        private static void InstallCustomKeywordDrawHooks()
        {
            if (Main.dedServ || CustomKeywordDrawHooks.Count > 0)
                return;

            try
            {
                InstallDynamicSpriteFontDrawHooks();

                MethodInfo[] drawMethods = typeof(SpriteBatch).GetMethods(InstanceFlags)
                    .Where(method => method.Name == "DrawString")
                    .Where(method =>
                    {
                        ParameterInfo[] parameters = method.GetParameters();
                        bool hasSupportedText = parameters.Length > 1 &&
                            (parameters[1].ParameterType == typeof(string) ||
                             parameters[1].ParameterType == typeof(StringBuilder));
                        if (!hasSupportedText)
                            return false;

                        if (parameters.Length == 4)
                        {
                            return parameters[0].ParameterType.Name == "SpriteFont" &&
                                parameters[2].ParameterType == typeof(Vector2) &&
                                parameters[3].ParameterType == typeof(Color);
                        }

                        // SpriteBatch's full string overload:
                        // font, text, position, color, rotation, origin, scale,
                        // effects, and layer depth.
                        return parameters.Length == 9 &&
                            parameters[0].ParameterType.Name == "SpriteFont" &&
                            parameters[2].ParameterType == typeof(Vector2) &&
                            parameters[3].ParameterType == typeof(Color) &&
                            parameters[4].ParameterType == typeof(float) &&
                            parameters[5].ParameterType == typeof(Vector2) &&
                            parameters[6].ParameterType == typeof(float) &&
                            parameters[7].ParameterType == typeof(SpriteEffects) &&
                            parameters[8].ParameterType == typeof(float);
                    })
                    .ToArray();

                foreach (MethodInfo drawMethod in drawMethods)
                {
                    try
                    {
                        CustomKeywordDrawHooks.Add(new ILHook(drawMethod, EditCustomKeywordDrawString));
                    }
                    catch (Exception exception)
                    {
                        _addon?.Logger.Warn(
                            $"Could not add custom keyword color support to {drawMethod}: {exception.GetBaseException().Message}");
                    }
                }

                _addon?.Logger.Info(
                    $"Installed custom keyword highlighting on {CustomKeywordDrawHooks.Count} dynamic-font and SpriteBatch text draw hook(s).");
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"Custom keyword color support could not be installed: {exception.GetBaseException().Message}");
            }
        }

        private static void InstallDynamicSpriteFontDrawHooks()
        {
            try
            {
                MethodInfo[] methods = typeof(DynamicSpriteFontExtensionMethods)
                    .GetMethods(StaticFlags)
                    .Where(method => method.Name == "DrawString" && method.IsStatic &&
                        method.ReturnType == typeof(void))
                    .ToArray();

                _dynamicFontSimpleDrawString = methods.FirstOrDefault(method =>
                {
                    ParameterInfo[] p = method.GetParameters();
                    return p.Length == 5 &&
                        p[0].ParameterType == typeof(SpriteBatch) &&
                        p[1].ParameterType == typeof(DynamicSpriteFont) &&
                        p[2].ParameterType == typeof(string) &&
                        p[3].ParameterType == typeof(Vector2) &&
                        p[4].ParameterType == typeof(Color);
                });

                _dynamicFontFullDrawString = methods.FirstOrDefault(method =>
                {
                    ParameterInfo[] p = method.GetParameters();
                    return p.Length == 12 &&
                        p[0].ParameterType == typeof(SpriteBatch) &&
                        p[1].ParameterType == typeof(DynamicSpriteFont) &&
                        p[2].ParameterType == typeof(string) &&
                        p[3].ParameterType == typeof(Vector2) &&
                        p[4].ParameterType == typeof(Color) &&
                        p[5].ParameterType == typeof(float) &&
                        p[6].ParameterType == typeof(Vector2) &&
                        p[7].ParameterType == typeof(float) &&
                        p[8].ParameterType == typeof(SpriteEffects) &&
                        p[9].ParameterType == typeof(float) &&
                        !p[10].ParameterType.IsByRef && !p[10].ParameterType.IsPointer &&
                        !p[11].ParameterType.IsByRef && !p[11].ParameterType.IsPointer;
                });

                _dynamicFontMeasureString = typeof(DynamicSpriteFont).GetMethod(
                    "MeasureString", InstanceFlags, null, new[] { typeof(string) }, null);

                if (_dynamicFontSimpleDrawString == null)
                {
                    _addon?.Logger.Warn(
                        "DynamicSpriteFontExtensionMethods.DrawString(SpriteBatch, DynamicSpriteFont, string, Vector2, Color) was not found; only regular SpriteFont keyword drawing can be intercepted.");
                }
                else
                {
                    CustomKeywordDrawHooks.Add(new ILHook(
                        _dynamicFontSimpleDrawString, EditDynamicSpriteFontDrawString));
                }

                if (_dynamicFontFullDrawString != null)
                {
                    CustomKeywordDrawHooks.Add(new ILHook(
                        _dynamicFontFullDrawString, EditDynamicSpriteFontDrawString));
                }
            }
            catch (Exception exception)
            {
                _addon?.Logger.Warn(
                    $"DynamicSpriteFont card-face keyword hooks could not be installed: {exception.GetBaseException().Message}");
            }
        }

        private static void EditDynamicSpriteFontDrawString(ILContext il)
        {
            ILCursor cursor = new(il) { Index = 0 };
            ILLabel continueOriginal = cursor.DefineLabel();

            // Our own segment draws go through the same dynamic-font method.
            // Skip splitting them again, but still allow the exact keyword segment
            // to receive its blue color below.
            cursor.EmitDelegate<Func<bool>>(() => _drawingCustomKeywordBlock);
            cursor.Emit(CecilOpCodes.Brtrue, continueOriginal);

            var parameters = il.Method.Parameters;
            if (parameters.Count == 5)
            {
                for (int index = 0; index < parameters.Count; index++)
                    cursor.Emit(CecilOpCodes.Ldarg, parameters[index]);
                cursor.EmitDelegate<Func<SpriteBatch, object, string, Vector2, Color, bool>>(
                    TryDrawDynamicCustomKeywordBlock);
            }
            else if (parameters.Count == 12)
            {
                for (int index = 0; index < parameters.Count; index++)
                {
                    cursor.Emit(CecilOpCodes.Ldarg, parameters[index]);
                    if (index >= 10 && parameters[index].ParameterType.IsValueType)
                        cursor.Emit(CecilOpCodes.Box, parameters[index].ParameterType);
                }
                cursor.EmitDelegate<Func<SpriteBatch, object, string, Vector2, Color,
                    float, Vector2, float, SpriteEffects, float, object, object, bool>>(
                    TryDrawDynamicCustomKeywordBlock);
            }
            else
            {
                return;
            }

            cursor.Emit(CecilOpCodes.Brfalse, continueOriginal);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueOriginal);

            // DynamicSpriteFontExtensionMethods.DrawString is static, so its
            // string and color are arguments 2 and 4 respectively.
            cursor.Emit(CecilOpCodes.Ldarg, parameters[2]);
            cursor.Emit(CecilOpCodes.Ldarg, parameters[4]);
            cursor.EmitDelegate<Func<string, Color, Color>>(GetCustomKeywordDrawColor);
            cursor.Emit(CecilOpCodes.Starg, parameters[4]);
        }

        private static bool TryDrawDynamicCustomKeywordBlock(
            SpriteBatch spriteBatch,
            object font,
            string text,
            Vector2 position,
            Color originalColor)
        {
            if (_dynamicFontSimpleDrawString == null ||
                !TryGetCustomKeywordLines(text, out string[] lines))
                return false;

            bool previousGuard = _drawingCustomKeywordBlock;
            _drawingCustomKeywordBlock = true;
            try
            {
                float lineSpacing = GetDynamicSpriteFontLineSpacing(font);
                for (int index = 0; index < lines.Length; index++)
                {
                    Vector2 linePosition = position + new Vector2(0f, lineSpacing * index);
                    DrawDynamicSpriteFontKeywordLine(
                        spriteBatch, font, lines[index], linePosition, originalColor);
                }
            }
            finally
            {
                _drawingCustomKeywordBlock = previousGuard;
            }

            return true;
        }

        private static bool TryDrawDynamicCustomKeywordBlock(
            SpriteBatch spriteBatch,
            object font,
            string text,
            Vector2 position,
            Color originalColor,
            float rotation,
            Vector2 origin,
            float scale,
            SpriteEffects effects,
            float layerDepth,
            object optionalA,
            object optionalB)
        {
            if (_dynamicFontFullDrawString == null ||
                !TryGetCustomKeywordLines(text, out string[] lines))
                return false;

            bool previousGuard = _drawingCustomKeywordBlock;
            _drawingCustomKeywordBlock = true;
            try
            {
                float lineSpacing = GetDynamicSpriteFontLineSpacing(font);
                for (int index = 0; index < lines.Length; index++)
                {
                    Vector2 lineOrigin = origin - new Vector2(0f, lineSpacing * index);
                    DrawDynamicSpriteFontKeywordLine(
                        spriteBatch, font, lines[index], position, originalColor,
                        rotation, lineOrigin, scale, effects, layerDepth,
                        optionalA, optionalB);
                }
            }
            finally
            {
                _drawingCustomKeywordBlock = previousGuard;
            }

            return true;
        }

        private static void DrawDynamicSpriteFontKeywordLine(
            SpriteBatch spriteBatch,
            object font,
            string text,
            Vector2 position,
            Color originalColor)
        {
            if (!TryGetCustomKeywordPrefix(text, out int highlightedLength))
            {
                _dynamicFontSimpleDrawString.Invoke(
                    null, new object[] { spriteBatch, font, text, position, originalColor });
                return;
            }

            string keywordPart = text[..highlightedLength];
            string descriptionPart = text[highlightedLength..];
            _dynamicFontSimpleDrawString.Invoke(
                null, new object[] { spriteBatch, font, keywordPart, position, Color.CornflowerBlue });
            if (descriptionPart.Length > 0)
            {
                float offset = MeasureDynamicSpriteFontText(font, keywordPart).X;
                _dynamicFontSimpleDrawString.Invoke(
                    null, new object[]
                    {
                        spriteBatch, font, descriptionPart,
                        position + new Vector2(offset, 0f), originalColor
                    });
            }
        }

        private static void DrawDynamicSpriteFontKeywordLine(
            SpriteBatch spriteBatch,
            object font,
            string text,
            Vector2 position,
            Color originalColor,
            float rotation,
            Vector2 lineOrigin,
            float scale,
            SpriteEffects effects,
            float layerDepth,
            object optionalA,
            object optionalB)
        {
            if (!TryGetCustomKeywordPrefix(text, out int highlightedLength))
            {
                _dynamicFontFullDrawString.Invoke(null, new object[]
                {
                    spriteBatch, font, text, position, originalColor,
                    rotation, lineOrigin, scale, effects, layerDepth,
                    optionalA, optionalB
                });
                return;
            }

            string keywordPart = text[..highlightedLength];
            string descriptionPart = text[highlightedLength..];
            _dynamicFontFullDrawString.Invoke(null, new object[]
            {
                spriteBatch, font, keywordPart, position, Color.CornflowerBlue,
                rotation, lineOrigin, scale, effects, layerDepth,
                optionalA, optionalB
            });
            if (descriptionPart.Length > 0)
            {
                float offset = MeasureDynamicSpriteFontText(font, keywordPart).X;
                Vector2 descriptionOrigin = lineOrigin - new Vector2(offset, 0f);
                _dynamicFontFullDrawString.Invoke(null, new object[]
                {
                    spriteBatch, font, descriptionPart, position, originalColor,
                    rotation, descriptionOrigin, scale, effects, layerDepth,
                    optionalA, optionalB
                });
            }
        }

        private static float GetDynamicSpriteFontLineSpacing(object font)
        {
            object lineSpacing = TryGetValue(font, "LineSpacing");
            if (lineSpacing != null)
                return Convert.ToSingle(lineSpacing);

            return MeasureDynamicSpriteFontText(font, "Ag").Y;
        }

        private static Vector2 MeasureDynamicSpriteFontText(object font, string text)
        {
            if (_dynamicFontMeasureString == null)
                return Vector2.Zero;

            object measurement = _dynamicFontMeasureString.Invoke(font, new object[] { text });
            return measurement is Vector2 size ? size : Vector2.Zero;
        }

        private static void EditCustomKeywordDrawString(ILContext il)
        {
            ILCursor cursor = new(il) { Index = 0 };
            ILLabel continueOriginal = cursor.DefineLabel();

            // Calls made by DrawCustomKeywordBlock must use the original draw
            // method rather than recursively splitting the same lines again.
            cursor.EmitDelegate<Func<bool>>(() => _drawingCustomKeywordBlock);
            cursor.Emit(CecilOpCodes.Brtrue, continueOriginal);

            var parameters = il.Method.Parameters;
            bool usesStringBuilder = string.Equals(parameters[1].ParameterType.FullName, typeof(StringBuilder).FullName, StringComparison.Ordinal);
            if (parameters.Count == 4)
            {
                cursor.Emit(CecilOpCodes.Ldarg_0);
                cursor.Emit(CecilOpCodes.Ldarg, parameters[0]);
                cursor.Emit(CecilOpCodes.Ldarg, parameters[1]);
                cursor.Emit(CecilOpCodes.Ldarg, parameters[2]);
                cursor.Emit(CecilOpCodes.Ldarg, parameters[3]);
                if (usesStringBuilder)
                    cursor.EmitDelegate<Func<SpriteBatch, SpriteFont, StringBuilder, Vector2, Color, bool>>(
                        TryDrawCustomKeywordBlock);
                else
                    cursor.EmitDelegate<Func<SpriteBatch, SpriteFont, string, Vector2, Color, bool>>(
                        TryDrawCustomKeywordBlock);
            }
            else
            {
                cursor.Emit(CecilOpCodes.Ldarg_0);
                for (int index = 0; index < parameters.Count; index++)
                    cursor.Emit(CecilOpCodes.Ldarg, parameters[index]);
                if (usesStringBuilder)
                    cursor.EmitDelegate<Func<SpriteBatch, SpriteFont, StringBuilder, Vector2, Color,
                        float, Vector2, float, SpriteEffects, float, bool>>(
                        TryDrawCustomKeywordBlock);
                else
                    cursor.EmitDelegate<Func<SpriteBatch, SpriteFont, string, Vector2, Color,
                        float, Vector2, float, SpriteEffects, float, bool>>(
                        TryDrawCustomKeywordBlock);
            }

            cursor.Emit(CecilOpCodes.Brfalse, continueOriginal);
            cursor.Emit(CecilOpCodes.Ret);
            cursor.MarkLabel(continueOriginal);

            // When TerraTCG draws a keyword line by itself, color that line
            // directly. This retains support for its existing line-by-line card UI.
            var textParameter = il.Method.Parameters[1];
            var colorParameter = il.Method.Parameters[3];
            cursor.Emit(CecilOpCodes.Ldarg, textParameter);
            cursor.Emit(CecilOpCodes.Ldarg, colorParameter);
            if (usesStringBuilder)
                cursor.EmitDelegate<Func<StringBuilder, Color, Color>>(GetCustomKeywordDrawColor);
            else
                cursor.EmitDelegate<Func<string, Color, Color>>(GetCustomKeywordDrawColor);
            cursor.Emit(CecilOpCodes.Starg, colorParameter);
        }

        private static bool TryDrawCustomKeywordBlock(
            SpriteBatch spriteBatch,
            SpriteFont font,
            string text,
            Vector2 position,
            Color originalColor)
        {
            if (!TryGetCustomKeywordLines(text, out string[] lines))
                return false;

            bool previousGuard = _drawingCustomKeywordBlock;
            _drawingCustomKeywordBlock = true;
            try
            {
                for (int index = 0; index < lines.Length; index++)
                {
                    Vector2 linePosition = position + new Vector2(0f, font.LineSpacing * index);
                    DrawCustomKeywordLine(
                        spriteBatch, font, lines[index], linePosition, originalColor);
                }
            }
            finally
            {
                _drawingCustomKeywordBlock = previousGuard;
            }

            return true;
        }

        private static bool TryDrawCustomKeywordBlock(
            SpriteBatch spriteBatch,
            SpriteFont font,
            string text,
            Vector2 position,
            Color originalColor,
            float rotation,
            Vector2 origin,
            float scale,
            SpriteEffects effects,
            float layerDepth)
        {
            if (!TryGetCustomKeywordLines(text, out string[] lines))
                return false;

            bool previousGuard = _drawingCustomKeywordBlock;
            _drawingCustomKeywordBlock = true;
            try
            {
                for (int index = 0; index < lines.Length; index++)
                {
                    // Moving the origin upward by the line offset preserves the
                    // original transform for rotated/scaled multiline descriptions.
                    Vector2 lineOrigin = origin - new Vector2(0f, font.LineSpacing * index);
                    DrawCustomKeywordLine(
                        spriteBatch, font, lines[index], position, originalColor,
                        rotation, lineOrigin, scale, effects, layerDepth);
                }
            }
            finally
            {
                _drawingCustomKeywordBlock = previousGuard;
            }

            return true;
        }

        private static bool TryDrawCustomKeywordBlock(
            SpriteBatch spriteBatch,
            SpriteFont font,
            StringBuilder text,
            Vector2 position,
            Color originalColor)
        {
            return TryDrawCustomKeywordBlock(
                spriteBatch, font, text?.ToString(), position, originalColor);
        }

        private static bool TryDrawCustomKeywordBlock(
            SpriteBatch spriteBatch,
            SpriteFont font,
            StringBuilder text,
            Vector2 position,
            Color originalColor,
            float rotation,
            Vector2 origin,
            float scale,
            SpriteEffects effects,
            float layerDepth)
        {
            return TryDrawCustomKeywordBlock(
                spriteBatch, font, text?.ToString(), position, originalColor,
                rotation, origin, scale, effects, layerDepth);
        }

        private static bool TryGetCustomKeywordLines(string text, out string[] lines)
        {
            lines = null;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] candidateLines = normalized.Split('\n');
            if (!candidateLines.Any(line => TryGetCustomKeywordPrefix(line, out _)))
                return false;

            lines = candidateLines;
            return true;
        }

        private static bool TryGetCustomKeywordPrefix(string text, out int highlightedLength)
        {
            highlightedLength = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            int leadingWhitespace = text.Length - text.TrimStart().Length;
            foreach (string keyword in CustomBlueKeywordPrefixes)
            {
                if (text.Length - leadingWhitespace < keyword.Length ||
                    !text.AsSpan(leadingWhitespace).StartsWith(keyword.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    continue;

                int end = leadingWhitespace + keyword.Length;
                if (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != ':')
                    continue;

                highlightedLength = end;
                // A colon belongs to the blue keyword label. Lifesteal's numeric
                // amount is also part of its native keyword label (for example,
                // "Lifesteal 2.") rather than part of the explanatory body text.
                if (end < text.Length && text[end] == ':')
                {
                    highlightedLength++;
                }
                else if (string.Equals(keyword, "Lifesteal", StringComparison.OrdinalIgnoreCase))
                {
                    int amountStart = end;
                    while (amountStart < text.Length && char.IsWhiteSpace(text[amountStart]))
                        amountStart++;
                    int amountEnd = amountStart;
                    while (amountEnd < text.Length && char.IsDigit(text[amountEnd]))
                        amountEnd++;
                    if (amountEnd > amountStart)
                        highlightedLength = amountEnd;
                }
                return true;
            }

            // TerraTCG also highlights any label that ends in a colon. Preserve
            // that behavior when a custom-keyword line causes the whole block to
            // be redrawn one line at a time (for example "Fusion Summon:").
            int colonIndex = text.IndexOf(':', leadingWhitespace);
            if (colonIndex > leadingWhitespace)
            {
                highlightedLength = colonIndex + 1;
                return true;
            }

            return false;
        }

        private static bool IsCustomBlueKeywordLine(string text)
        {
            return TryGetCustomKeywordPrefix(text, out int highlightedLength) &&
                highlightedLength == text.TrimEnd().Length;
        }

        private static void DrawCustomKeywordLine(
            SpriteBatch spriteBatch,
            SpriteFont font,
            string text,
            Vector2 position,
            Color originalColor)
        {
            if (!TryGetCustomKeywordPrefix(text, out int highlightedLength))
            {
                spriteBatch.DrawString(font, text, position, originalColor);
                return;
            }

            string keywordPart = text[..highlightedLength];
            string descriptionPart = text[highlightedLength..];
            spriteBatch.DrawString(font, keywordPart, position, Color.CornflowerBlue);
            if (descriptionPart.Length > 0)
            {
                float offset = font.MeasureString(keywordPart).X;
                spriteBatch.DrawString(
                    font, descriptionPart, position + new Vector2(offset, 0f), originalColor);
            }
        }

        private static void DrawCustomKeywordLine(
            SpriteBatch spriteBatch,
            SpriteFont font,
            string text,
            Vector2 position,
            Color originalColor,
            float rotation,
            Vector2 lineOrigin,
            float scale,
            SpriteEffects effects,
            float layerDepth)
        {
            if (!TryGetCustomKeywordPrefix(text, out int highlightedLength))
            {
                spriteBatch.DrawString(
                    font, text, position, originalColor, rotation, lineOrigin,
                    scale, effects, layerDepth);
                return;
            }

            string keywordPart = text[..highlightedLength];
            string descriptionPart = text[highlightedLength..];
            spriteBatch.DrawString(
                font, keywordPart, position, Color.CornflowerBlue, rotation, lineOrigin,
                scale, effects, layerDepth);
            if (descriptionPart.Length > 0)
            {
                float offset = font.MeasureString(keywordPart).X;
                Vector2 descriptionOrigin = lineOrigin - new Vector2(offset, 0f);
                spriteBatch.DrawString(
                    font, descriptionPart, position, originalColor, rotation,
                    descriptionOrigin, scale, effects, layerDepth);
            }
        }

        private static Color GetCustomKeywordDrawColor(string text, Color originalColor)
        {
            return IsCustomBlueKeywordLine(text)
                ? Color.CornflowerBlue
                : originalColor;
        }

        private static Color GetCustomKeywordDrawColor(StringBuilder text, Color originalColor)
        {
            return GetCustomKeywordDrawColor(text?.ToString(), originalColor);
        }

        private static void RegisterLocalization(CardDefinition definition)
        {
            string key = $"Mods.TerraTCG.Cards.{definition.Name}";
            Language.GetOrRegister($"{key}.Name", () => definition.DisplayName);

            if (!string.IsNullOrWhiteSpace(definition.AttackName))
                Language.GetOrRegister($"{key}.Attack.Name", () => definition.AttackName);
            if (!string.IsNullOrWhiteSpace(definition.AttackDescription))
                Language.GetOrRegister($"{key}.Attack.Description", () => definition.AttackDescription);
            if (!string.IsNullOrWhiteSpace(definition.SkillName))
                Language.GetOrRegister($"{key}.Skill.Name", () => definition.SkillName);
            if (!string.IsNullOrWhiteSpace(definition.SkillDescription))
                Language.GetOrRegister($"{key}.Skill.Description", () => definition.SkillDescription);
            if (!string.IsNullOrWhiteSpace(definition.ModifierDescription))
                Language.GetOrRegister($"{key}.Modifier.Description", () => definition.ModifierDescription);
        }

        private static void RestoreCollection(object collection, IList<int> targetCounts)
        {
            if (collection == null || GetValue(collection, "Cards") is not IList cards)
                return;

            for (int index = 0; index < Definitions.Length; index++)
            {
                int desired = Definitions[index].IsCollectable && targetCounts != null && index < targetCounts.Count
                    ? Math.Max(0, targetCounts[index]) : 0;
                object card = RegisteredCards[Definitions[index].Name];
                int existing = CountCard(cards, Definitions[index].Name);
                while (existing < desired)
                {
                    cards.Add(card);
                    existing++;
                }
            }
        }

        private static int CountCard(IList cards, string name)
        {
            int count = 0;
            foreach (object card in cards)
            {
                if (card != null &&
                    string.Equals(GetValue(card, "Name") as string, name, StringComparison.Ordinal) &&
                    string.Equals(GetValue(card, "Mod") as string, _addon?.Name, StringComparison.Ordinal))
                    count++;
            }

            return count;
        }

        private static PropertyInfo GetProperty(Type type, string propertyName)
        {
            return type.GetProperty(propertyName, InstanceFlags | StaticFlags)
                ?? throw new MissingMemberException(type.FullName, propertyName);
        }

        private static object GetFieldValue(object instance, string fieldName)
        {
            if (instance == null)
                return null;

            FieldInfo field = instance.GetType().GetField(fieldName, InstanceFlags);
            return field?.GetValue(instance);
        }

        private static object GetValue(object instance, string propertyName)
        {
            if (instance == null)
                return null;
            return GetProperty(instance.GetType(), propertyName).GetValue(instance);
        }

        private static object TryGetValue(object instance, string propertyName)
        {
            if (instance == null)
                return null;
            PropertyInfo property = instance.GetType().GetProperty(propertyName, InstanceFlags | StaticFlags);
            return property?.GetValue(instance);
        }

        private static void SetValue(object instance, string propertyName, object value)
        {
            if (instance == null)
                throw new ArgumentNullException(nameof(instance));
            GetProperty(instance.GetType(), propertyName).SetValue(instance, value);
        }


    }

}
