using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using ReLogic.Content;
using ReLogic.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using TerraTCGNaturiumAddOn.Content.Cards;

namespace TerraTCGNaturiumAddOn.Common
{
    /// <summary>
    /// Adds a small Fusion Recipe Book button to TerraTCG's duel field UI.
    /// The recipes are generated from the same card definitions used by the add-on,
    /// so newly-added Fusion classes automatically appear in the book.
    /// </summary>
    [Autoload(true, Side = ModSide.Client)]
    public sealed class FusionRecipeBookSystem : ModSystem
    {
        private const string TerraTCGGameFieldElementTypeName =
            "TerraTCG.Common.UI.GameFieldUI.GameFieldElement";

        private const BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private const string TCGPlayerTypeName =
            "TerraTCG.Common.GameSystem.TCGPlayer";

        private const string GameFieldStateTypeName =
            "TerraTCG.Common.UI.GameFieldUI.GameFieldState";

        private readonly List<ILHook> _hooks = new();
        private FusionRecipeBookOverlay _overlay;
        private PropertyInfo _localGamePlayerProperty;
        private bool _setupFailed;
        private bool _initializedLogWritten;
        private bool _duelStateWarningLogged;
        private bool _drawLogged;
        private bool? _lastLoggedDuelVisibility;

        private static FusionRecipeBookSystem _activeSystem;

        public override void PostSetupContent()
        {
            if (Main.dedServ)
                return;

            try
            {
                if (!ModLoader.TryGetMod("TerraTCG", out Mod terraTCG))
                    throw new InvalidOperationException("TerraTCG was not found.");

                // TerraTCG sets TCGPlayer.LocalGamePlayer when a duel starts and
                // clears it when the duel ends. Use that state instead of depending
                // on the display name of TerraTCG's interface layer.
                Type tcgPlayerType = terraTCG.Code.GetType(
                    TCGPlayerTypeName,
                    throwOnError: true);
                _localGamePlayerProperty = tcgPlayerType.GetProperty(
                    "LocalGamePlayer",
                    StaticFlags);

                if (_localGamePlayerProperty == null)
                    throw new MissingMemberException(TCGPlayerTypeName, "LocalGamePlayer");

                _overlay = new FusionRecipeBookOverlay();
                _activeSystem = this;

                // Draw inside TerraTCG's actual GameFieldState. TerraTCG opens this
                // state through IngameFancyUI, so a regular top-level interface
                // layer is not a reliable place to attach this control.
                Type gameFieldStateType = terraTCG.Code.GetType(
                    GameFieldStateTypeName,
                    throwOnError: true);
                MethodInfo gameFieldDrawMethod = gameFieldStateType.GetMethod(
                    "Draw",
                    InstanceFlags,
                    binder: null,
                    types: new[] { typeof(SpriteBatch) },
                    modifiers: null);

                if (gameFieldDrawMethod == null)
                    throw new MissingMethodException(GameFieldStateTypeName, "Draw(SpriteBatch)");

                _hooks.Add(new ILHook(
                    gameFieldDrawMethod,
                    AddRecipeBookDrawHook));

                // Prevent TerraTCG's broad field click handler from consuming clicks
                // on the book button or its open recipe panel.
                Type gameFieldElementType = terraTCG.Code.GetType(
                    TerraTCGGameFieldElementTypeName,
                    throwOnError: true);

                MethodInfo isClickedMethod = gameFieldElementType.GetMethod(
                    "IsClicked",
                    InstanceFlags,
                    binder: null,
                    types: Type.EmptyTypes,
                    modifiers: null);

                if (isClickedMethod == null)
                    throw new MissingMethodException(
                        TerraTCGGameFieldElementTypeName,
                        "IsClicked");

                _hooks.Add(new ILHook(
                    isClickedMethod,
                    il => AddRecipeBookMouseCaptureGuard(il, returnsBoolean: true)));

                // Guard TerraTCG's click-sensitive controls while the pointer is
                // over the custom book UI. The book itself is drawn from the same
                // GameFieldState.Draw call as TerraTCG's Concede control.
                TryAddUpdateGuard(terraTCG,
                    "TerraTCG.Common.UI.GameFieldUI.HandElement");
                TryAddUpdateGuard(terraTCG,
                    "TerraTCG.Common.UI.GameFieldUI.UseSkillButton");
                TryAddUpdateGuard(terraTCG,
                    "TerraTCG.Common.UI.GameFieldUI.PassTurnButton");
                TryAddUpdateGuard(terraTCG,
                    "TerraTCG.Common.UI.GameFieldUI.CancelResumeGameButton");

                if (!_initializedLogWritten)
                {
                    Mod.Logger.Info(
                        "Fusion Recipe Book UI initialized and attached directly to TerraTCG GameFieldState.Draw.");
                    _initializedLogWritten = true;
                }
            }
            catch (Exception exception)
            {
                _setupFailed = true;
                DisposeHooks();
                _overlay?.Unload();
                _overlay = null;
                Mod.Logger.Error(
                    $"Could not initialize the Fusion Recipe Book UI: {exception}");
            }
        }

        public override void UpdateUI(GameTime gameTime)
        {
            if (_setupFailed || _overlay == null)
                return;

            UpdateDuelVisibility();

            if (_overlay.IsDuelVisible)
                _overlay.Update(gameTime);
        }

        private void UpdateDuelVisibility()
        {
            if (_overlay == null)
                return;

            bool duelVisible = false;
            if (!Main.gameMenu && !Main.dedServ && _localGamePlayerProperty != null)
            {
                try
                {
                    duelVisible = _localGamePlayerProperty.GetValue(null) != null;
                    _duelStateWarningLogged = false;
                }
                catch (Exception exception)
                {
                    if (!_duelStateWarningLogged)
                    {
                        Mod.Logger.Warn(
                            $"Could not read TerraTCG's active duel state for the Fusion Recipe Book: {exception.Message}");
                        _duelStateWarningLogged = true;
                    }
                }
            }

            _overlay.SetDuelVisible(duelVisible);

            if (_lastLoggedDuelVisibility != duelVisible)
            {
                Mod.Logger.Info(
                    $"Fusion Recipe Book duel state changed: {(duelVisible ? "active" : "inactive")} (LocalGamePlayer {(duelVisible ? "present" : "null")}).");
                _lastLoggedDuelVisibility = duelVisible;
            }
        }

        public override void Unload()
        {
            DisposeHooks();
            _overlay?.Unload();
            _overlay = null;
            _localGamePlayerProperty = null;
            if (ReferenceEquals(_activeSystem, this))
                _activeSystem = null;
            _setupFailed = false;
            _initializedLogWritten = false;
            _duelStateWarningLogged = false;
            _drawLogged = false;
            _lastLoggedDuelVisibility = null;
        }

        private void DisposeHooks()
        {
            foreach (ILHook hook in _hooks)
                hook?.Dispose();
            _hooks.Clear();
        }

        private static void AddRecipeBookDrawHook(ILContext il)
        {
            ILCursor cursor = new ILCursor(il);

            // GameFieldState.Draw calls base.Draw(spriteBatch), then draws chat.
            // Inject before the chat call, so our book is drawn after all field
            // elements (including Concede) but remains inside TerraTCG's own draw.
            if (!cursor.TryGotoNext(
                    MoveType.Before,
                    instruction =>
                        (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
                        instruction.Operand is Mono.Cecil.MethodReference method &&
                        method.Name == "InvokeMainDrawPlayerChat"))
            {
                throw new InvalidOperationException(
                    "Could not find TerraTCG's InvokeMainDrawPlayerChat call in GameFieldState.Draw.");
            }

            // Instance method arguments: arg0 = GameFieldState, arg1 = SpriteBatch.
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.EmitDelegate<Action<SpriteBatch>>(DrawRecipeBookAfterTerraTCGField);
        }

        private static void DrawRecipeBookAfterTerraTCGField(SpriteBatch spriteBatch)
        {
            FusionRecipeBookSystem system = _activeSystem;
            if (system == null || system._setupFailed || system._overlay == null)
                return;

            if (!system._drawLogged)
            {
                system.Mod.Logger.Info(
                    "Fusion Recipe Book draw hook reached TerraTCG GameFieldState.Draw.");
                system._drawLogged = true;
            }

            // Reaching this hook proves the actual duel field is being drawn.
            // Set visible here as a safeguard against timing differences between
            // TerraTCG opening IngameFancyUI and tModLoader's UpdateUI callbacks.
            system._overlay.SetDuelVisible(true);
            system._overlay.Draw(spriteBatch);
        }

        private void TryAddUpdateGuard(Mod terraTCG, string typeName)
        {
            try
            {
                Type targetType = terraTCG.Code.GetType(typeName, throwOnError: true);
                MethodInfo updateMethod = targetType.GetMethod(
                    "Update",
                    InstanceFlags,
                    binder: null,
                    types: new[] { typeof(GameTime) },
                    modifiers: null);

                if (updateMethod == null)
                    throw new MissingMethodException(typeName, "Update(GameTime)");

                _hooks.Add(new ILHook(updateMethod,
                    il => AddRecipeBookMouseCaptureGuard(
                        il,
                        returnsBoolean: updateMethod.ReturnType == typeof(bool))));
            }
            catch (Exception exception)
            {
                Mod.Logger.Warn(
                    $"Could not install recipe book input guard for {typeName}: {exception.Message}");
            }
        }

        private static void AddRecipeBookMouseCaptureGuard(
            ILContext il,
            bool returnsBoolean)
        {
            ILCursor cursor = new ILCursor(il);
            ILLabel continueLabel = il.DefineLabel();

            cursor.EmitDelegate<Func<bool>>(
                FusionRecipeBookOverlay.ShouldCaptureFieldClick);
            cursor.Emit(OpCodes.Brfalse, continueLabel);

            if (returnsBoolean)
                cursor.Emit(OpCodes.Ldc_I4_0);

            cursor.Emit(OpCodes.Ret);
            cursor.MarkLabel(continueLabel);
        }
    }

    internal sealed record FusionRecipeBookEntry(
        string CardInternalName,
        string FusionDisplayName,
        string MaterialADisplayName,
        string MaterialBDisplayName,
        string TypeLine,
        string StatsLine,
        string AttackDetails,
        string SkillDetails,
        string EffectDetails);

    internal sealed record FusionRecipeSkillEntry(
        string CardInternalName,
        string CardDisplayName,
        string SkillName,
        int SkillCost,
        string SkillType,
        string SkillDescription,
        string SkillHandler);

    internal sealed record FusionRecipeXyzEntry(
        string CardInternalName,
        string DisplayName,
        string TypeLine,
        string StatsLine);

    /// <summary>
    /// Lightweight overlay drawn above TerraTCG's duel UI. It deliberately uses
    /// only vanilla UI textures and the custom card catalog; it does not alter
    /// TerraTCG's gameplay actions or card data.
    /// </summary>
    internal sealed class FusionRecipeBookOverlay
    {
        private enum PressTarget
        {
            None,
            BookButton,
            CloseButton,
            FusionTab,
            KeywordsTab,
            XyzTab,
            FusionPreferenceButton,
            XyzPreferenceButton,
            Panel
        }

        private const int BookButtonWidth = 38;
        private const int BookButtonHeight = 48;
        private const int RecipeRowHeight = 88;
        private const int KeywordRowHeight = 68;
        private const int XyzRowHeight = 62;

        private static readonly (string Name, string Description)[] KeywordEntries =
        {
            ("Fusion Summon", "Use a Fusion Spell to target a creature you control. That creature and another ally will fuse into a new Fusion creature. You can select the fusion preferred in the Fusion Preference toggles in the Fusion Recipe Book." +
                "If no Fusion is summoned by targeting the wrong creature, Mana will be refunded and return a copy of that Spell to your hand. "),
            ("Xyz Summon", "Use an effect of a card to target a creature you control. That creature and another ally will overlay into a new Fusion creature that has the same health, also into an Xyz with the same health. These cards rememeber how much Xyz Materials they have/were summoned with, and if they have an effect to 'Detach' you may use it up to the number of materials." +
                "Note that all Xyzs gain 2 health per material used if summoned this way. Again, most effects of cards wont reset if you do not Xyz summon properly."), 
            ("Cycle", "Choose 1 card from your hand and place it on the bottom of your deck, then draw 1 card. This is the same effect as Card Trader's Trade In ability."),
            ("R-Search", "Randomly select a card from your deck and add it to your hand."),
            ("Expert/Ex", "Promote an Expert type creature over a matching allied creature instead of using an empty space (This is a base TerraTCG mechanic). My custom types use the same system, but some Expert cards have multiple types, and if so you can choose 1 of the Type/Attribute match to use." +
                "For example: Curse of Dragon Fire accepts either Dark Dragon or Fire Dragon because it is an Expert Dark Fire Dragon. Ex: is for special cases such as Gaia Blaze or White Layer which can also use Experts/Fusion or Super Quants as an extra correct type of tribute material."),
            ("Hexproof", "This creature cannot be targeted by abilities controlled by the opposing player."),
            ("Elusive", "This creature cannot be targeted by attacks or abilities from either player. It does not protect cards behind it."),
            ("Dragon Buster", "Only for Knight of Dragon Magic for now, but it deals +2 attack damage when attacking a Dragon or a creature with the Boss type (Like Eye of Chuthlu)."),
            ("Gaia's Authority", "While the opponent controls a creature with more Attack than this creature, it gains +2 Attack."),
            ("Force of the Sun", "Gaia Blaze creates a copy of the last allied Fire creature destroyed. Each destroyed card can be copied only once, and this is shared by all Gaia Blazes on the field."),
            ("Prominence Rekindle", "When Gaia Prominence destroys a creature by battle, revive the last allied Fire creature in Offense, if all spots full Defense. If both are full, create Spiral Fusion in your hand as a backup bonus."),
            ("S.Q. Unstoppable", "Great King Magnus is unaffected by card effects unless the source card has the Super Quant subtype. Attacks still work normally."),
            ("S.Q. Refuel", "When Great King Magnus leaves the field for any reason, summon up to 2 Colored Mech Beasts. Green-Y checked Mech Beasts in the Fusion Book are prioritized, followed by blank entries, then red-X entries. These summoned Beasts have 0 Xyz Materials."),
            ("Hand Lockdown", "While Great King Magnus is on the field, the opponent cannot add cards from their Deck to their hand with card effects, and card-effect draws are suppressed. The normal start-of-turn draw is unaffected."),
            ("Pressure", "While Blue-Eyes Ultimate Dragon is on your field, all attacks made by opposing creatures deal 2 less damage to your creatures."),
            ("Triple Strike", "Blue-Eyes Ultimate Dragon can attack up to three times during each turn."),
        };

        private static FusionRecipeBookOverlay _activeOverlay;

        private FusionRecipeBookEntry[] _recipes;
        private bool _lastBlueEyesUltimateDragonUnlocked;
        private readonly FusionRecipeSkillEntry[] _skills;
        private readonly FusionRecipeXyzEntry[] _xyzEntries;
        private readonly Asset<Texture2D> _bookIcon;

        private Rectangle _buttonBounds;
        private Rectangle _panelBounds;
        private Rectangle _closeBounds;
        private Rectangle _fusionTabBounds;
        private Rectangle _keywordsTabBounds;
        private Rectangle _xyzTabBounds;
        private Rectangle _listBounds;
        private Rectangle _tradeInPanelBounds;
        private Rectangle _tradeInListBounds;
        private Rectangle _tradeInCancelBounds;

        private bool _duelVisible;
        private bool _isOpen;
        private bool _showKeywords;
        private bool _showXyzCreatures;
        private bool _mouseWasDown;
        private PressTarget _pressedTarget;
        private int _scrollOffset;
        private int _pressedRecipeIndex = -1;
        private int _pressedXyzIndex = -1;
        private int _tradeInScrollOffset;
        private int _pressedTradeInChoice = -1;
        private bool _tradeInSelectionWasActive;

        private const int TradeInRowHeight = 34;
        private const int TradeInMaxVisibleRows = 8;

        public bool IsDuelVisible => _duelVisible;

        public FusionRecipeBookOverlay()
        {
            _lastBlueEyesUltimateDragonUnlocked =
                !Main.dedServ && Main.LocalPlayer != null && Main.LocalPlayer.active &&
                Main.LocalPlayer.GetModPlayer<TCGPlayer>().BlueEyesUltimateDragonUnlocked;
            _recipes = BuildRecipes(_lastBlueEyesUltimateDragonUnlocked);
            _skills = BuildSkillEntries();
            _xyzEntries = BuildXyzEntries();
            _bookIcon = ModContent.Request<Texture2D>(
                "TerraTCGNaturiumAddOn/Assets/FieldElements/FusionBookIcon");
            _activeOverlay = this;
            UpdateLayout();
        }

        public static bool ShouldCaptureFieldClick()
        {
            return TerraTCGBridge.HasPendingCardTraderSelection ||
                (_activeOverlay?.IsPointerOverBookUI() ?? false);
        }

        public void SetDuelVisible(bool visible)
        {
            if (_duelVisible == visible)
                return;

            _duelVisible = visible;
            if (!visible)
            {
                if (TerraTCGBridge.HasPendingCardTraderSelection)
                    TerraTCGBridge.CancelPendingCardTraderSelection();

                _isOpen = false;
                _pressedTarget = PressTarget.None;
                _pressedRecipeIndex = -1;
                _pressedTradeInChoice = -1;
                _tradeInSelectionWasActive = false;
                _mouseWasDown = Main.mouseLeft;
            }

            UpdateLayout();
        }

        public void Update(GameTime gameTime)
        {
            if (!_duelVisible)
                return;

            bool blueEyesUltimateDragonUnlocked =
                Main.LocalPlayer != null && Main.LocalPlayer.active &&
                Main.LocalPlayer.GetModPlayer<TCGPlayer>().BlueEyesUltimateDragonUnlocked;
            if (blueEyesUltimateDragonUnlocked != _lastBlueEyesUltimateDragonUnlocked)
            {
                _lastBlueEyesUltimateDragonUnlocked = blueEyesUltimateDragonUnlocked;
                _recipes = BuildRecipes(blueEyesUltimateDragonUnlocked);
                _scrollOffset = 0;
            }

            UpdateLayout();

            if (TerraTCGBridge.HasPendingCardTraderSelection)
            {
                if (!_tradeInSelectionWasActive)
                {
                    // Do not interpret the click that activated Trade In as a
                    // click on the newly opened hand-selection modal.
                    _tradeInSelectionWasActive = true;
                    _pressedTradeInChoice = -1;
                    _mouseWasDown = Main.mouseLeft;
                    return;
                }

                UpdateTradeInSelection();
                return;
            }

            _tradeInSelectionWasActive = false;
            Point mouse = Main.MouseScreen.ToPoint();
            bool overBook = _buttonBounds.Contains(mouse);
            bool overPanel = _isOpen && _panelBounds.Contains(mouse);

            if (overBook || overPanel)
                Main.LocalPlayer.mouseInterface = true;

            if (_isOpen && _listBounds.Contains(mouse) && PlayerInput.ScrollWheelDelta != 0)
            {
                _scrollOffset -= Math.Sign(PlayerInput.ScrollWheelDelta);
                _scrollOffset = Math.Clamp(_scrollOffset, 0, GetMaximumScroll());
                Main.LocalPlayer.mouseInterface = true;
            }

            bool mouseDown = Main.mouseLeft;
            bool justPressed = mouseDown && !_mouseWasDown;
            bool justReleased = !mouseDown && _mouseWasDown;

            if (justPressed)
                _pressedTarget = GetPressTarget(mouse);

            if (justReleased)
            {
                switch (_pressedTarget)
                {
                    case PressTarget.BookButton when _buttonBounds.Contains(mouse):
                        _isOpen = !_isOpen;
                        if (!_isOpen)
                            _scrollOffset = 0;
                        break;

                    case PressTarget.CloseButton when _closeBounds.Contains(mouse):
                        _isOpen = false;
                        _scrollOffset = 0;
                        break;

                    case PressTarget.FusionTab when _fusionTabBounds.Contains(mouse):
                        _showKeywords = false;
                        _showXyzCreatures = false;
                        _scrollOffset = 0;
                        break;

                    case PressTarget.KeywordsTab when _keywordsTabBounds.Contains(mouse):
                        _showKeywords = true;
                        _showXyzCreatures = false;
                        _scrollOffset = 0;
                        break;

                    case PressTarget.XyzTab when _xyzTabBounds.Contains(mouse):
                        _showKeywords = false;
                        _showXyzCreatures = true;
                        _scrollOffset = 0;
                        break;

                    case PressTarget.XyzPreferenceButton when
                        _pressedXyzIndex >= 0 && _pressedXyzIndex < _xyzEntries.Length &&
                        GetXyzPreferenceButtonBounds(GetXyzRowBounds(_pressedXyzIndex)).Contains(mouse):
                        XyzTestPreferenceStore.CyclePreference(
                            _xyzEntries[_pressedXyzIndex].CardInternalName);
                        break;

                    case PressTarget.FusionPreferenceButton when
                        _pressedRecipeIndex >= 0 && _pressedRecipeIndex < _recipes.Length &&
                        GetPreferenceButtonBounds(GetRecipeRowBounds(_pressedRecipeIndex)).Contains(mouse):
                        FusionPreferenceStore.CyclePreference(
                            _recipes[_pressedRecipeIndex].CardInternalName);
                        break;
                }

                _pressedRecipeIndex = -1;
                _pressedXyzIndex = -1;
                _pressedTarget = PressTarget.None;
                UpdateLayout();
            }

            _mouseWasDown = mouseDown;
        }

        public void Draw(SpriteBatch spriteBatch)
        {
            if (!_duelVisible || spriteBatch == null)
                return;

            UpdateLayout();
            DrawBookButton(spriteBatch);

            if (_isOpen)
                DrawRecipePanel(spriteBatch);

            if (TerraTCGBridge.HasPendingCardTraderSelection)
                DrawTradeInSelection(spriteBatch);
        }

        public void Unload()
        {
            if (ReferenceEquals(_activeOverlay, this))
                _activeOverlay = null;

            _duelVisible = false;
            _isOpen = false;
            _showKeywords = false;
            _showXyzCreatures = false;
            _pressedXyzIndex = -1;
            _pressedTradeInChoice = -1;
            _tradeInScrollOffset = 0;
            _tradeInSelectionWasActive = false;
        }

        private static FusionRecipeBookEntry[] BuildRecipes(bool blueEyesUltimateDragonUnlocked)
        {
            CardDefinition[] definitions = CardCatalog.BuildDefinitions();
            var definitionsByName = definitions.ToDictionary(
                definition => definition.Name, StringComparer.Ordinal);

            string DisplayNameFor(string name) =>
                definitionsByName.TryGetValue(name ?? string.Empty, out CardDefinition definition)
                    ? definition.DisplayName : name ?? string.Empty;

            return definitions
                .Where(definition =>
                    (definition.Name != "BlueEyesUltimateDragon" || blueEyesUltimateDragonUnlocked) &&
                    (definition.Name == "GreatKingMagnus" ||
                     ((!string.IsNullOrWhiteSpace(definition.FusionMaterialA) || definition.FusionMaterialAAnyGaia) &&
                      (definition.FusionMaterialBAnyGaia || definition.FusionMaterialBAnyDragon ||
                       definition.FusionMaterialBAnyExpert || definition.FusionMaterialBAnyCreature ||
                       (definition.FusionMaterialBOptions?.Any(name => !string.IsNullOrWhiteSpace(name)) ?? false)))))
                .OrderBy(definition => definition.SaveOrder)
                .Select(fusion =>
                {
                    bool isGreatKingMagnus = string.Equals(
                        fusion.Name, "GreatKingMagnus", StringComparison.Ordinal);
                    string materialBDisplay = isGreatKingMagnus ? "via S.Q. Magnacarrier" :
                        fusion.FusionMaterialBAnyGaia ? "Any Gaia Creature" :
                        fusion.FusionMaterialBAnyDragon ? "Any Dragon" :
                        fusion.FusionMaterialBAnyExpert ? "Any Expert Monster" :
                        fusion.FusionMaterialBAnyCreature ? "Any Other Creature" :
                        string.Join(" OR ", (fusion.FusionMaterialBOptions ?? Array.Empty<string>())
                            .Where(name => !string.IsNullOrWhiteSpace(name))
                            .Select(DisplayNameFor)
                            .Distinct(StringComparer.Ordinal));

                    string materialADisplay = isGreatKingMagnus ? "4 Colored Mech Beasts" :
                        fusion.FusionMaterialAAnyGaia
                            ? "Any Gaia Creature" : DisplayNameFor(fusion.FusionMaterialA);
                    if (fusion.FusionMaterialBMayMatchA)
                    {
                        materialADisplay = $"2 × {materialADisplay}";
                        materialBDisplay = fusion.FusionMaterialCAnyDragon ? "Any Dragon" : materialBDisplay;
                    }
                    else if (fusion.FusionMaterialCAnyDragon)
                    {
                        materialBDisplay = $"{materialBDisplay} + Any Dragon";
                    }

                    string typeLine = string.Join(" ", (fusion.CustomSubtypes ?? Array.Empty<string>())
                        .Where(subtype => !string.IsNullOrWhiteSpace(subtype)));
                    string fusionTag = isGreatKingMagnus ? "Special Xyz-Fusion Summon" :
                        fusion.FusionCategory switch
                        {
                            "GAIA" => "Gaia Fusion",
                            "GAIA_RELATED" => "Gaia Related Fusion",
                            _ => string.Empty
                        };
                    if (!string.IsNullOrWhiteSpace(fusionTag))
                        typeLine = string.IsNullOrWhiteSpace(typeLine)
                            ? fusionTag
                            : $"{typeLine} | {fusionTag}";

                    string statsLine = $"Health: {fusion.MaxHealth} | Move: {fusion.MoveCost} | Points: {fusion.Points}";

                    string attackDetails = string.IsNullOrWhiteSpace(fusion.AttackName)
                        ? string.Empty
                        : $"Attack: {fusion.AttackName} | {fusion.AttackDamage} damage | {fusion.AttackCost} MP" +
                            (string.IsNullOrWhiteSpace(fusion.AttackDescription)
                                ? string.Empty
                                : $" — {fusion.AttackDescription}");

                    string skillDetails = string.Empty;
                    if (!string.IsNullOrWhiteSpace(fusion.SkillName) ||
                        !string.IsNullOrWhiteSpace(fusion.SkillDescription))
                    {
                        string skillName = string.IsNullOrWhiteSpace(fusion.SkillName)
                            ? "Special Skill" : fusion.SkillName;
                        string targetDetails = string.Equals(
                            fusion.SkillType, "TARGET_ALLY", StringComparison.Ordinal)
                            ? " | Target: Allied creature" : string.Empty;
                        skillDetails = $"Skill: {skillName} | {fusion.SkillCost} MP{targetDetails}" +
                            (string.IsNullOrWhiteSpace(fusion.SkillDescription)
                                ? string.Empty
                                : $" — {fusion.SkillDescription}");
                    }

                    string effectDetails = isGreatKingMagnus
                        ? "Effects: S.Q. Unstoppable • Hand Lockdown • S.Q. Refuel (see Keywords for explanations)"
                        : string.IsNullOrWhiteSpace(fusion.ModifierDescription)
                            ? string.Empty
                            : $"Effect: {fusion.ModifierDescription}";

                    return new FusionRecipeBookEntry(
                        fusion.Name,
                        fusion.DisplayName,
                        materialADisplay,
                        materialBDisplay,
                        typeLine,
                        statsLine,
                        attackDetails,
                        skillDetails,
                        effectDetails);
                }).ToArray();
        }

        private static FusionRecipeSkillEntry[] BuildSkillEntries()
        {
            // Keep only named add-on abilities. Standard short actions such as
            // Spell Card, Dragon's Pressure, Celtic Guardian, and Mystic Elf are
            // deliberately omitted from this reference page.
            var visibleHandlers = new HashSet<string>(StringComparer.Ordinal)
            {
                "CardTrader",
                "MagicalKOFDragons",
                "SuperQuantBLayer",
                "SuperQuantGLayer",
                "SuperQuantAlphan",
                "SuperQuantMagnacarrierLayerXyz",
                "GreatKingMagnusMechMaster",
                "SuperQuantAeroborosEvasive",
                "SuperQuantMechBeastLusterrex",
                "SuperQuantAlphancallAppeal",
                "Castel"
            };

            var entries = new List<FusionRecipeSkillEntry>();
            foreach (CardDefinition definition in CardCatalog.BuildDefinitions().OrderBy(item => item.SaveOrder))
            {
                if (!string.IsNullOrWhiteSpace(definition.SkillName) &&
                    visibleHandlers.Contains(definition.SkillHandler))
                {
                    entries.Add(new FusionRecipeSkillEntry(
                        definition.Name, definition.DisplayName, definition.SkillName,
                        definition.SkillCost, definition.SkillType,
                        definition.SkillDescription ?? string.Empty, definition.SkillHandler));
                }

                foreach (CardSkillDefinition additional in definition.AdditionalSkills ?? Array.Empty<CardSkillDefinition>())
                {
                    if (additional == null || !visibleHandlers.Contains(additional.Handler))
                        continue;
                    entries.Add(new FusionRecipeSkillEntry(
                        definition.Name, definition.DisplayName, additional.Name,
                        additional.Cost, additional.SkillType,
                        additional.Description ?? string.Empty, additional.Handler));
                }
            }

            return entries.ToArray();
        }

        private static FusionRecipeXyzEntry[] BuildXyzEntries()
        {
            return CardCatalog.BuildDefinitions()
                .Where(definition =>
                    (definition.CustomSubtypes ?? Array.Empty<string>())
                        .Contains("Xyz", StringComparer.OrdinalIgnoreCase))
                .OrderBy(definition => definition.SaveOrder)
                .Select(definition => new FusionRecipeXyzEntry(
                    definition.Name,
                    definition.DisplayName,
                    string.Join(" ", definition.CustomSubtypes ?? Array.Empty<string>()),
                    $"Health: {definition.MaxHealth} | +2 Health per Xyz Material | Attack: {definition.AttackDamage} | Move: {definition.MoveCost}"))
                .ToArray();
        }

        private void UpdateLayout()
        {
            // TerraTCG's Concede button is at (16, screenHeight - 64), size
            // 38x48. Put the book directly above it with a four-pixel gap.
            _buttonBounds = new Rectangle(
                16,
                Math.Max(8, Main.screenHeight - 116),
                BookButtonWidth,
                BookButtonHeight);

            int fieldHalfWidth = 321;
            int availableSideWidth = (Main.screenWidth - fieldHalfWidth * 2) / 2 - 28;
            int panelWidth = Math.Clamp(availableSideWidth, 280, 500);
            panelWidth = Math.Min(panelWidth, Math.Max(280, Main.screenWidth - 32));

            int panelHeight = Math.Clamp(Main.screenHeight - 160, 360, 560);
            panelHeight = Math.Min(panelHeight, Main.screenHeight - 32);

            _panelBounds = new Rectangle(
                16,
                Math.Max(16, (Main.screenHeight - panelHeight) / 2),
                panelWidth,
                panelHeight);

            _closeBounds = new Rectangle(
                _panelBounds.Right - 38,
                _panelBounds.Top + 10,
                26,
                26);

            int tabY = _panelBounds.Top + 59;
            _fusionTabBounds = new Rectangle(_panelBounds.Left + 8, tabY, 66, 24);
            _xyzTabBounds = new Rectangle(_panelBounds.Left + 78, tabY, 56, 24);
            _keywordsTabBounds = new Rectangle(_panelBounds.Left + 138, tabY, 82, 24);

            bool compactList = _showKeywords || _showXyzCreatures;
            _listBounds = new Rectangle(
                _panelBounds.Left + 12,
                _panelBounds.Top + (compactList ? 91 : 117),
                _panelBounds.Width - 24,
                _panelBounds.Height - (compactList ? 124 : 150));

            _scrollOffset = Math.Clamp(_scrollOffset, 0, GetMaximumScroll());
        }

        private int GetVisibleRows()
        {
            int rowHeight = _showKeywords ? KeywordRowHeight :
                _showXyzCreatures ? XyzRowHeight : RecipeRowHeight;
            return Math.Max(1, _listBounds.Height / rowHeight);
        }

        private int GetMaximumScroll()
        {
            int count = _showXyzCreatures ? _xyzEntries.Length :
                _showKeywords ? KeywordEntries.Length + _skills.Length : _recipes.Length;
            return Math.Max(0, count - GetVisibleRows());
        }

        private PressTarget GetPressTarget(Point mouse)
        {
            if (_buttonBounds.Contains(mouse))
                return PressTarget.BookButton;

            if (_isOpen && _closeBounds.Contains(mouse))
                return PressTarget.CloseButton;

            if (_isOpen && _fusionTabBounds.Contains(mouse))
                return PressTarget.FusionTab;

            if (_isOpen && _keywordsTabBounds.Contains(mouse))
                return PressTarget.KeywordsTab;

            if (_isOpen && _xyzTabBounds.Contains(mouse))
                return PressTarget.XyzTab;

            if (_isOpen && _showXyzCreatures && _listBounds.Contains(mouse))
            {
                int visibleRows = GetVisibleRows();
                int firstIndex = Math.Clamp(_scrollOffset, 0, Math.Max(0, _xyzEntries.Length - 1));
                int lastIndex = Math.Min(_xyzEntries.Length, firstIndex + visibleRows);
                for (int index = firstIndex; index < lastIndex; index++)
                {
                    Rectangle row = GetXyzRowBounds(index);
                    if (GetXyzPreferenceButtonBounds(row).Contains(mouse))
                    {
                        _pressedXyzIndex = index;
                        return PressTarget.XyzPreferenceButton;
                    }
                }
            }

            if (_isOpen && !_showKeywords && !_showXyzCreatures && _listBounds.Contains(mouse))
            {
                int visibleRows = GetVisibleRows();
                int firstIndex = Math.Clamp(_scrollOffset, 0, Math.Max(0, _recipes.Length - 1));
                int lastIndex = Math.Min(_recipes.Length, firstIndex + visibleRows);
                for (int recipeIndex = firstIndex; recipeIndex < lastIndex; recipeIndex++)
                {
                    Rectangle rowBounds = GetRecipeRowBounds(recipeIndex);
                    if (GetPreferenceButtonBounds(rowBounds).Contains(mouse))
                    {
                        _pressedRecipeIndex = recipeIndex;
                        return PressTarget.FusionPreferenceButton;
                    }
                }
            }

            if (_isOpen && _panelBounds.Contains(mouse))
                return PressTarget.Panel;

            return PressTarget.None;
        }

        private Rectangle GetRecipeRowBounds(int recipeIndex)
        {
            int firstIndex = Math.Clamp(_scrollOffset, 0, Math.Max(0, _recipes.Length - 1));
            int visibleIndex = recipeIndex - firstIndex;
            return new Rectangle(_listBounds.X, _listBounds.Y + visibleIndex * RecipeRowHeight,
                _listBounds.Width, RecipeRowHeight - 5);
        }

        private Rectangle GetXyzRowBounds(int xyzIndex)
        {
            int firstIndex = Math.Clamp(_scrollOffset, 0, Math.Max(0, _xyzEntries.Length - 1));
            int visibleIndex = xyzIndex - firstIndex;
            return new Rectangle(_listBounds.X, _listBounds.Y + visibleIndex * XyzRowHeight,
                _listBounds.Width, XyzRowHeight - 5);
        }

        private static Rectangle GetPreferenceButtonBounds(Rectangle rowBounds) =>
            new(rowBounds.Right - 36, rowBounds.Y + 5, 26, 22);

        private static Rectangle GetXyzPreferenceButtonBounds(Rectangle rowBounds) =>
            new(rowBounds.Right - 36, rowBounds.Y + 19, 26, 22);

        private bool IsPointerOverBookUI()
        {
            if (!_duelVisible)
                return false;

            Point mouse = Main.MouseScreen.ToPoint();
            return _buttonBounds.Contains(mouse) ||
                (_isOpen && _panelBounds.Contains(mouse));
        }

        private void UpdateTradeInSelection()
        {
            string[] choices = TerraTCGBridge.GetPendingCardTraderChoices();
            UpdateTradeInLayout(choices.Length);

            // The modal owns the pointer until a card is selected or cancelled.
            if (Main.LocalPlayer != null)
                Main.LocalPlayer.mouseInterface = true;

            Point mouse = Main.MouseScreen.ToPoint();
            if (_tradeInListBounds.Contains(mouse) && PlayerInput.ScrollWheelDelta != 0)
            {
                _tradeInScrollOffset -= Math.Sign(PlayerInput.ScrollWheelDelta);
                _tradeInScrollOffset = Math.Clamp(
                    _tradeInScrollOffset, 0, GetTradeInMaximumScroll(choices.Length));
            }

            bool mouseDown = Main.mouseLeft;
            bool justPressed = mouseDown && !_mouseWasDown;
            bool justReleased = !mouseDown && _mouseWasDown;

            if (justPressed)
                _pressedTradeInChoice = GetTradeInChoiceAt(mouse, choices.Length);

            if (justReleased)
            {
                int releasedChoice = GetTradeInChoiceAt(mouse, choices.Length);
                if (_pressedTradeInChoice >= 0 && releasedChoice == _pressedTradeInChoice)
                {
                    TerraTCGBridge.SelectPendingCardTraderChoice(_pressedTradeInChoice);
                    _tradeInScrollOffset = 0;
                }
                else if (_pressedTradeInChoice == -2 && _tradeInCancelBounds.Contains(mouse))
                {
                    TerraTCGBridge.CancelPendingCardTraderSelection();
                    _tradeInScrollOffset = 0;
                }

                _pressedTradeInChoice = -1;
            }

            _mouseWasDown = mouseDown;
        }

        private void UpdateTradeInLayout(int choiceCount)
        {
            int safeScreenWidth = Math.Max(320, Main.screenWidth);
            int safeScreenHeight = Math.Max(240, Main.screenHeight);
            int panelWidth = Math.Min(520, safeScreenWidth - 32);
            int maxPanelHeight = Math.Max(190, safeScreenHeight - 32);
            int maxRowsByHeight = Math.Max(1, (maxPanelHeight - 132) / TradeInRowHeight);
            int visibleRows = Math.Clamp(
                Math.Min(choiceCount, TradeInMaxVisibleRows), 1,
                Math.Min(TradeInMaxVisibleRows, maxRowsByHeight));
            int panelHeight = Math.Min(maxPanelHeight, 132 + visibleRows * TradeInRowHeight);

            _tradeInPanelBounds = new Rectangle(
                (Main.screenWidth - panelWidth) / 2,
                (Main.screenHeight - panelHeight) / 2,
                panelWidth,
                panelHeight);
            _tradeInListBounds = new Rectangle(
                _tradeInPanelBounds.X + 16,
                _tradeInPanelBounds.Y + 84,
                _tradeInPanelBounds.Width - 32,
                visibleRows * TradeInRowHeight);
            _tradeInCancelBounds = new Rectangle(
                _tradeInPanelBounds.Right - 116,
                _tradeInPanelBounds.Bottom - 36,
                100,
                26);
            _tradeInScrollOffset = Math.Clamp(
                _tradeInScrollOffset, 0, GetTradeInMaximumScroll(choiceCount));
        }

        private int GetTradeInVisibleRows() =>
            Math.Max(1, _tradeInListBounds.Height / TradeInRowHeight);

        private int GetTradeInMaximumScroll(int choiceCount) =>
            Math.Max(0, choiceCount - GetTradeInVisibleRows());

        private int GetTradeInChoiceAt(Point mouse, int choiceCount)
        {
            if (_tradeInCancelBounds.Contains(mouse))
                return -2;

            if (!_tradeInListBounds.Contains(mouse))
                return -1;

            int visibleIndex = (mouse.Y - _tradeInListBounds.Y) / TradeInRowHeight;
            int choiceIndex = _tradeInScrollOffset + visibleIndex;
            return choiceIndex >= 0 && choiceIndex < choiceCount ? choiceIndex : -1;
        }

        private void DrawTradeInSelection(SpriteBatch spriteBatch)
        {
            string[] choices = TerraTCGBridge.GetPendingCardTraderChoices();
            UpdateTradeInLayout(choices.Length);

            DrawFilledRectangle(spriteBatch,
                new Rectangle(0, 0, Main.screenWidth, Main.screenHeight),
                new Color(0, 0, 0, 155));
            DrawFilledRectangle(spriteBatch, _tradeInPanelBounds, new Color(18, 22, 34, 250));
            DrawBorder(spriteBatch, _tradeInPanelBounds, Color.Goldenrod, 2);

            DrawText(spriteBatch, "Trade In — Choose a card",
                new Vector2(_tradeInPanelBounds.X + 16, _tradeInPanelBounds.Y + 13),
                Color.Gold, 0.9f);
            DrawText(spriteBatch, "Choose a card from your hand to put on the bottom of your deck.",
                new Vector2(_tradeInPanelBounds.X + 16, _tradeInPanelBounds.Y + 43),
                Color.WhiteSmoke, 0.55f);
            DrawText(spriteBatch, "Then draw 1 card.",
                new Vector2(_tradeInPanelBounds.X + 16, _tradeInPanelBounds.Y + 62),
                Color.LightGray, 0.52f);

            int first = Math.Clamp(_tradeInScrollOffset, 0, Math.Max(0, choices.Length - 1));
            int last = Math.Min(choices.Length, first + GetTradeInVisibleRows());
            for (int i = first; i < last; i++)
            {
                int visibleIndex = i - first;
                Rectangle row = new(
                    _tradeInListBounds.X,
                    _tradeInListBounds.Y + visibleIndex * TradeInRowHeight,
                    _tradeInListBounds.Width,
                    TradeInRowHeight - 3);
                bool hovered = row.Contains(Main.MouseScreen.ToPoint());
                DrawFilledRectangle(spriteBatch, row, hovered
                    ? new Color(67, 78, 103, 250)
                    : (visibleIndex % 2 == 0
                        ? new Color(43, 49, 68, 240)
                        : new Color(32, 38, 56, 240)));
                DrawBorder(spriteBatch, row, new Color(94, 105, 130), 1);
                DrawText(spriteBatch, $"{i + 1}. {choices[i]}",
                    new Vector2(row.X + 10, row.Y + 8), Color.White, 0.62f);
            }

            DrawFilledRectangle(spriteBatch, _tradeInCancelBounds,
                _tradeInCancelBounds.Contains(Main.MouseScreen.ToPoint())
                    ? new Color(110, 48, 52, 250)
                    : new Color(75, 37, 42, 245));
            DrawBorder(spriteBatch, _tradeInCancelBounds, Color.IndianRed, 1);
            DrawText(spriteBatch, "Cancel",
                new Vector2(_tradeInCancelBounds.X + 22, _tradeInCancelBounds.Y + 5),
                Color.White, 0.62f);

            string scrollText = choices.Length > GetTradeInVisibleRows()
                ? $"Scroll to browse ({_tradeInScrollOffset + 1}-{Math.Min(_tradeInScrollOffset + GetTradeInVisibleRows(), choices.Length)} of {choices.Length})."
                : choices.Length == 0 ? "No cards are available in your hand." : "Select a card to complete Trade In.";
            DrawText(spriteBatch, scrollText,
                new Vector2(_tradeInPanelBounds.X + 16, _tradeInPanelBounds.Bottom - 30),
                Color.Gray, 0.52f);
        }

        private void DrawBookButton(SpriteBatch spriteBatch)
        {
            bool hovered = _buttonBounds.Contains(Main.MouseScreen.ToPoint());

            // Draw the supplied PNG directly at the same size as TerraTCG's
            // existing Concede button. The PNG already contains its own artwork;
            // do not add a second button background, border, or inset.
            spriteBatch.Draw(_bookIcon.Value, _buttonBounds, Color.White);

            if (hovered && !_isOpen)
            {
                string tooltip = "Fusion Recipe Book";
                Vector2 textSize = FontAssets.MouseText.Value.MeasureString(tooltip) * 0.8f;
                Rectangle tooltipBounds = new Rectangle(
                    _buttonBounds.Right + 8,
                    _buttonBounds.Y + 4,
                    (int)textSize.X + 18,
                    (int)textSize.Y + 12);

                DrawFilledRectangle(spriteBatch, tooltipBounds, new Color(22, 25, 38, 245));
                DrawBorder(spriteBatch, tooltipBounds, Color.Goldenrod, 1);
                DrawText(spriteBatch, tooltip, new Vector2(tooltipBounds.X + 9, tooltipBounds.Y + 5), Color.White, 0.8f);
            }
        }

        private void DrawRecipePanel(SpriteBatch spriteBatch)
        {
            DrawFilledRectangle(spriteBatch, _panelBounds, new Color(18, 22, 34, 247));
            DrawBorder(spriteBatch, _panelBounds, Color.Goldenrod, 2);

            string pageTitle = _showXyzCreatures ? "Xyzs" :
                _showKeywords ? "Card Keywords & Abilities" : "Fusion Recipe Book";
            int keywordAndAbilityCount = KeywordEntries.Length + _skills.Length;
            string pageSubtitle = _showXyzCreatures
                ? $"Registered Xyz creatures: {_xyzEntries.Length}  |  Shared X/Y marks for all Xyz result effects"
                : _showKeywords
                    ? $"Keyword and ability entries: {keywordAndAbilityCount}"
                    : $"Known custom Fusions: {_recipes.Length}  |  Check first, blank random, X last";
            DrawText(spriteBatch, pageTitle,
                new Vector2(_panelBounds.X + 16, _panelBounds.Y + 14), Color.Gold, 0.95f);
            DrawText(spriteBatch, pageSubtitle,
                new Vector2(_panelBounds.X + 16, _panelBounds.Y + 42), Color.LightGray, 0.50f);

            DrawTab(spriteBatch, _fusionTabBounds, "Fusions", !_showKeywords && !_showXyzCreatures);
            DrawTab(spriteBatch, _xyzTabBounds, "Xyzs", _showXyzCreatures, 0.50f);
            DrawTab(spriteBatch, _keywordsTabBounds, "Keywords", _showKeywords, 0.48f);

            DrawFilledRectangle(spriteBatch, _closeBounds, new Color(75, 37, 42, 245));
            DrawBorder(spriteBatch, _closeBounds, Color.IndianRed, 1);
            DrawText(spriteBatch, "X", new Vector2(_closeBounds.X + 7, _closeBounds.Y + 3), Color.White, 0.85f);

            if (_showKeywords)
            {
                int totalEntries = KeywordEntries.Length + _skills.Length;
                int first = Math.Clamp(_scrollOffset, 0, Math.Max(0, totalEntries - 1));
                int last = Math.Min(totalEntries, first + GetVisibleRows());
                for (int i = first; i < last; i++)
                {
                    int visible = i - first;
                    Rectangle row = new(_listBounds.X, _listBounds.Y + visible * KeywordRowHeight,
                        _listBounds.Width, KeywordRowHeight - 5);
                    DrawFilledRectangle(spriteBatch, row, visible % 2 == 0
                        ? new Color(43, 49, 68, 235) : new Color(32, 38, 56, 235));
                    DrawBorder(spriteBatch, row, new Color(94, 105, 130), 1);

                    if (i < KeywordEntries.Length)
                    {
                        var entry = KeywordEntries[i];
                        Color keywordColor = entry.Name is
                            "Hexproof" or "Elusive" or "Dragon Buster" or "Gaia's Authority" or "Cycle" or "R-Search" or
                            "Pressure" or "Triple Strike"
                            ? Color.CornflowerBlue
                            : Color.LightGoldenrodYellow;
                        DrawText(spriteBatch, entry.Name,
                            new Vector2(row.X + 10, row.Y + 5), keywordColor, 0.72f);
                        string[] lines = WrapText(FontAssets.MouseText.Value, entry.Description,
                            row.Width - 20, 0.53f, 3);
                        float y = row.Y + 25;
                        foreach (string line in lines)
                        {
                            DrawText(spriteBatch, line, new Vector2(row.X + 10, y), Color.WhiteSmoke, 0.53f);
                            y += 13;
                        }
                    }
                    else
                    {
                        FusionRecipeSkillEntry skill = _skills[i - KeywordEntries.Length];
                        DrawText(spriteBatch, $"{skill.CardDisplayName} — {skill.SkillName}",
                            new Vector2(row.X + 10, row.Y + 4), Color.LightSkyBlue, 0.65f);

                        string targetText = skill.SkillHandler == "CardTrader"
                            ? "Hand selection"
                            : skill.SkillHandler is "Castel" or "MagicalKOFDragons"
                                ? "Enemy card"
                                : skill.SkillType != "TARGET_ALLY"
                                    ? "No field target"
                                    : "Allied card";
                        DrawText(spriteBatch, $"Cost: {skill.SkillCost} Mana  |  Target: {targetText}",
                            new Vector2(row.X + 10, row.Y + 21), Color.LightGoldenrodYellow, 0.49f);

                        string[] lines = WrapText(FontAssets.MouseText.Value, skill.SkillDescription,
                            row.Width - 20, 0.48f, 2);
                        float y = row.Y + 37;
                        foreach (string line in lines)
                        {
                            DrawText(spriteBatch, line, new Vector2(row.X + 10, y), Color.WhiteSmoke, 0.48f);
                            y += 11;
                        }
                    }
                }

                DrawText(spriteBatch, totalEntries > GetVisibleRows()
                        ? $"Scroll to browse ({_scrollOffset + 1}-{Math.Min(_scrollOffset + GetVisibleRows(), totalEntries)} of {totalEntries})."
                        : "All keyword and named ability descriptions are shown.",
                    new Vector2(_panelBounds.X + 16, _panelBounds.Bottom - 25), Color.Gray, 0.55f);
                return;
            }

            if (_showXyzCreatures)
            {
                int first = Math.Clamp(_scrollOffset, 0, Math.Max(0, _xyzEntries.Length - 1));
                int last = Math.Min(_xyzEntries.Length, first + GetVisibleRows());
                for (int index = first; index < last; index++)
                {
                    FusionRecipeXyzEntry entry = _xyzEntries[index];
                    Rectangle row = GetXyzRowBounds(index);
                    int visible = index - first;
                    DrawFilledRectangle(spriteBatch, row, visible % 2 == 0
                        ? new Color(43, 49, 68, 235) : new Color(32, 38, 56, 235));
                    DrawBorder(spriteBatch, row, new Color(94, 105, 130), 1);
                    DrawText(spriteBatch, entry.DisplayName,
                        new Vector2(row.X + 10, row.Y + 6), Color.White, 0.67f);
                    DrawText(spriteBatch, entry.TypeLine,
                        new Vector2(row.X + 10, row.Y + 24), Color.LightSteelBlue, 0.43f);
                    DrawText(spriteBatch, entry.StatsLine,
                        new Vector2(row.X + 10, row.Y + 41), Color.WhiteSmoke, 0.44f);

                    Rectangle preferenceBounds = GetXyzPreferenceButtonBounds(row);
                    bool preferenceHovered = preferenceBounds.Contains(Main.MouseScreen.ToPoint());
                    DrawFilledRectangle(spriteBatch, preferenceBounds,
                        preferenceHovered ? new Color(77, 86, 112, 250) : new Color(25, 31, 47, 245));
                    DrawBorder(spriteBatch, preferenceBounds, Color.Goldenrod, 1);
                    int preference = XyzTestPreferenceStore.GetPreference(entry.CardInternalName);
                    if (preference > 0)
                        DrawText(spriteBatch, "Y",
                            new Vector2(preferenceBounds.X + 7, preferenceBounds.Y + 2), Color.LimeGreen, 0.75f);
                    else if (preference < 0)
                        DrawText(spriteBatch, "X",
                            new Vector2(preferenceBounds.X + 7, preferenceBounds.Y + 2), Color.Red, 0.75f);

                }

                DrawText(spriteBatch,
                    "Y = eligible for Alphancall / Magnacarrier; included in XYZ Test Summon  |  X = excluded",
                    new Vector2(_panelBounds.X + 16, _panelBounds.Bottom - 25), Color.LightGoldenrodYellow, 0.38f);
                return;
            }

            string fusionHelp = "Failed Fusion: Mana is refunded. Spell effects return a copy of the Spell to your hand.";
            string[] helpLines = WrapText(FontAssets.MouseText.Value, fusionHelp, _panelBounds.Width - 32, 0.52f, 2);
            float helpY = _panelBounds.Y + 88;
            foreach (string line in helpLines)
            {
                DrawText(spriteBatch, line, new Vector2(_panelBounds.X + 16, helpY), Color.LightGoldenrodYellow, 0.50f);
                helpY += 13;
            }

            if (_recipes.Length == 0)
            {
                DrawText(spriteBatch, "No Fusion recipes are registered.",
                    new Vector2(_listBounds.X + 8, _listBounds.Y + 8), Color.LightGray, 0.8f);
                return;
            }

            int visibleRows = GetVisibleRows();
            int firstIndex = Math.Clamp(_scrollOffset, 0, Math.Max(0, _recipes.Length - 1));
            int lastIndex = Math.Min(_recipes.Length, firstIndex + visibleRows);
            for (int recipeIndex = firstIndex; recipeIndex < lastIndex; recipeIndex++)
            {
                FusionRecipeBookEntry recipe = _recipes[recipeIndex];
                int visibleIndex = recipeIndex - firstIndex;
                Rectangle rowBounds = GetRecipeRowBounds(recipeIndex);
                DrawFilledRectangle(spriteBatch, rowBounds, visibleIndex % 2 == 0
                    ? new Color(43, 49, 68, 235) : new Color(32, 38, 56, 235));
                DrawBorder(spriteBatch, rowBounds, new Color(94, 105, 130), 1);
                Rectangle preferenceBounds = GetPreferenceButtonBounds(rowBounds);
                bool preferenceHovered = preferenceBounds.Contains(Main.MouseScreen.ToPoint());
                DrawFilledRectangle(spriteBatch, preferenceBounds, preferenceHovered
                    ? new Color(77, 86, 112, 250)
                    : new Color(25, 31, 47, 245));
                DrawBorder(spriteBatch, preferenceBounds, Color.Goldenrod, 1);
                int preference = FusionPreferenceStore.GetPreference(recipe.CardInternalName);
                if (preference > 0)
                    DrawText(spriteBatch, "Y",
                        new Vector2(preferenceBounds.X + 7, preferenceBounds.Y + 2), Color.LimeGreen, 0.75f);
                else if (preference < 0)
                    DrawText(spriteBatch, "X",
                        new Vector2(preferenceBounds.X + 7, preferenceBounds.Y + 2), Color.Red, 0.75f);

                float x = rowBounds.X + 10;
                float y = rowBounds.Y + 4;
                float textWidth = rowBounds.Width - 20;

                DrawText(spriteBatch, recipe.FusionDisplayName,
                    new Vector2(x, y), Color.White, 0.62f);
                y += 12;

                if (!string.IsNullOrWhiteSpace(recipe.TypeLine))
                {
                    DrawText(spriteBatch, recipe.TypeLine,
                        new Vector2(x, y), Color.LightSteelBlue, 0.39f);
                    y += 8;
                }

                string materials = $"Materials: {recipe.MaterialADisplayName} + {recipe.MaterialBDisplayName}";
                string[] materialLines = WrapText(FontAssets.MouseText.Value, materials, textWidth, 0.39f, 2);
                foreach (string line in materialLines)
                {
                    DrawText(spriteBatch, line, new Vector2(x, y), Color.LightGoldenrodYellow, 0.39f);
                    y += 8;
                }

                if (!string.IsNullOrWhiteSpace(recipe.StatsLine))
                {
                    DrawText(spriteBatch, recipe.StatsLine,
                        new Vector2(x, y), Color.WhiteSmoke, 0.39f);
                    y += 8;
                }

                y = DrawRecipeDetail(spriteBatch, recipe.AttackDetails, x, y,
                    textWidth, Color.LightCoral, maxLines: 1);
                y = DrawRecipeDetail(spriteBatch, recipe.SkillDetails, x, y,
                    textWidth, Color.LightSkyBlue, maxLines: 1);
                DrawRecipeDetail(spriteBatch, recipe.EffectDetails, x, y,
                    textWidth, Color.LightGoldenrodYellow, maxLines: 1);
            }

            DrawText(spriteBatch, _recipes.Length > visibleRows
                    ? $"Scroll to browse ({_scrollOffset + 1}-{Math.Min(_scrollOffset + visibleRows, _recipes.Length)} of {_recipes.Length})."
                    : "All registered Fusion recipes are shown.",
                new Vector2(_panelBounds.X + 16, _panelBounds.Bottom - 25), Color.Gray, 0.55f);
        }

        private static void DrawTab(SpriteBatch spriteBatch, Rectangle bounds, string label, bool selected, float scale = 0.52f)
        {
            DrawFilledRectangle(spriteBatch, bounds, selected
                ? new Color(65, 86, 116, 250)
                : new Color(34, 44, 62, 245));
            DrawBorder(spriteBatch, bounds, selected ? Color.Gold : Color.LightSteelBlue, 1);
            Vector2 size = FontAssets.MouseText.Value.MeasureString(label) * scale;
            DrawText(spriteBatch, label,
                new Vector2(bounds.X + (bounds.Width - size.X) / 2f, bounds.Y + 5),
                selected ? Color.White : Color.LightGray, scale);
        }

        private static float DrawRecipeDetail(
            SpriteBatch spriteBatch,
            string detail,
            float x,
            float y,
            float maxWidth,
            Color color,
            int maxLines)
        {
            if (string.IsNullOrWhiteSpace(detail))
                return y;

            string[] lines = WrapText(
                FontAssets.MouseText.Value, detail, maxWidth, 0.37f, maxLines);
            foreach (string line in lines)
            {
                DrawText(spriteBatch, line, new Vector2(x, y), color, 0.37f);
                y += 8;
            }

            return y + 1;
        }

        private static string[] WrapText(
            DynamicSpriteFont font,
            string text,
            float maxWidth,
            float scale,
            int maxLines)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Array.Empty<string>();

            text = text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            var lines = new List<string>();
            string currentLine = string.Empty;

            foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = string.IsNullOrEmpty(currentLine)
                    ? word
                    : currentLine + " " + word;

                if (font.MeasureString(candidate).X * scale <= maxWidth ||
                    string.IsNullOrEmpty(currentLine))
                {
                    currentLine = candidate;
                    continue;
                }

                lines.Add(currentLine);
                if (lines.Count >= maxLines)
                    return lines.ToArray();

                currentLine = word;
            }

            if (!string.IsNullOrEmpty(currentLine) && lines.Count < maxLines)
                lines.Add(currentLine);

            return lines.ToArray();
        }

        private static void DrawFilledRectangle(SpriteBatch spriteBatch, Rectangle bounds, Color color)
        {
            spriteBatch.Draw(TextureAssets.MagicPixel.Value, bounds, color);
        }

        private static void DrawBorder(SpriteBatch spriteBatch, Rectangle bounds, Color color, int thickness)
        {
            DrawFilledRectangle(spriteBatch, new Rectangle(bounds.X, bounds.Y, bounds.Width, thickness), color);
            DrawFilledRectangle(spriteBatch, new Rectangle(bounds.X, bounds.Bottom - thickness, bounds.Width, thickness), color);
            DrawFilledRectangle(spriteBatch, new Rectangle(bounds.X, bounds.Y, thickness, bounds.Height), color);
            DrawFilledRectangle(spriteBatch, new Rectangle(bounds.Right - thickness, bounds.Y, thickness, bounds.Height), color);
        }

        private static void DrawText(
            SpriteBatch spriteBatch,
            string text,
            Vector2 position,
            Color color,
            float scale)
        {
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            spriteBatch.DrawString(
                font,
                text ?? string.Empty,
                position + Vector2.One,
                Color.Black * 0.9f,
                0f,
                Vector2.Zero,
                scale,
                SpriteEffects.None,
                0f);
            spriteBatch.DrawString(
                font,
                text ?? string.Empty,
                position,
                color,
                0f,
                Vector2.Zero,
                scale,
                SpriteEffects.None,
                0f);
        }
    }
}
