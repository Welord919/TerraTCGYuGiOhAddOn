
using System;
using System.Linq;
using System.Reflection;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using Terraria;
using Terraria.ModLoader;

namespace TerraTCGNaturiumAddOn.Common
{
    internal static class TypeLineHook
    {
        private const string TerraTCGCardType =
            "TerraTCG.Common.GameSystem.GameState.Card";

        private static ILHook _typeLineHook;
        private static Mod _addon;

        private static PropertyInfo _modProperty;
        private static PropertyInfo _nameProperty;

        private static bool _errorLogged;

        private const BindingFlags InstanceFlags =
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        public static void Install(Mod addon)
        {
            if (Main.dedServ || _typeLineHook != null)
                return;

            try
            {
                if (!ModLoader.TryGetMod("TerraTCG", out Mod terraTCG))
                    throw new InvalidOperationException(
                        "TerraTCG was not found.");

                Type cardType = terraTCG.Code.GetType(
                    TerraTCGCardType,
                    throwOnError: true);

                PropertyInfo typeLineProperty =
                    cardType.GetProperty("TypeLine", InstanceFlags);

                MethodInfo getter =
                    typeLineProperty?.GetGetMethod(true);

                if (getter == null)
                    throw new MissingMethodException(
                        TerraTCGCardType,
                        "get_TypeLine");

                _modProperty =
                    cardType.GetProperty("Mod", InstanceFlags);

                _nameProperty =
                    cardType.GetProperty("Name", InstanceFlags);

                if (_modProperty == null || _nameProperty == null)
                    throw new MissingMemberException(
                        "Could not find TerraTCG Card.Mod or Card.Name.");

                _addon = addon;

                // Modify the original getter directly.
                // No DynamicMethod detour is required.
                _typeLineHook = new ILHook(
                    getter,
                    EditTypeLine);

                addon.Logger.Info(
                    "custom type-line IL hook installed successfully.");
            }
            catch (Exception exception)
            {
                addon.Logger.Error(
                    $"Could not install custom type-line IL hook: {exception}");

                Unload();
            }
        }

        private static void EditTypeLine(ILContext il)
        {
            ILCursor cursor = new ILCursor(il);

            ILLabel originalBody = il.DefineLabel();

            // Load the Card instance.
            cursor.Emit(OpCodes.Ldarg_0);

            // Ask the add-on whether this card has custom subtypes.
            cursor.EmitDelegate<Func<object, string>>(
                ResolveCustomTypeLine);

            // Keep a copy of the result.
            cursor.Emit(OpCodes.Dup);

            // If no custom type line exists, continue with
            // TerraTCG's original implementation.
            cursor.Emit(OpCodes.Brfalse, originalBody);

            // Return the custom type line.
            cursor.Emit(OpCodes.Ret);

            // Original TypeLine getter starts here.
            cursor.MarkLabel(originalBody);

            // Remove the null result from the stack.
            cursor.Emit(OpCodes.Pop);
        }

        private static string ResolveCustomTypeLine(object card)
        {
            try
            {
                if (card == null || _addon == null)
                    return null;

                string cardMod =
                    _modProperty.GetValue(card) as string;

                // Only replace the type line for custom cards.
                if (!string.Equals(
                    cardMod,
                    _addon.Name,
                    StringComparison.Ordinal))
                {
                    return null;
                }

                string cardName =
                    _nameProperty.GetValue(card) as string;

                if (string.IsNullOrWhiteSpace(cardName))
                    return null;

                string[] customSubtypes =
                    TerraTCGBridge.GetCustomSubtypes(cardName);

                if (customSubtypes == null ||
                    customSubtypes.Length == 0)
                {
                    return null;
                }

                string result = string.Join(
                    " ",
                    customSubtypes
                        .Where(subtype =>
                            !string.IsNullOrWhiteSpace(subtype))
                        .Select(subtype => subtype.Trim()));

                return string.IsNullOrWhiteSpace(result)
                    ? null
                    : result;
            }
            catch (Exception exception)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;

                    _addon?.Logger.Error(
                        $"custom subtype lookup failed: {exception}");
                }

                // Fall back to TerraTCG's original type line.
                return null;
            }
        }

        public static void Unload()
        {
            _typeLineHook?.Dispose();
            _typeLineHook = null;

            _modProperty = null;
            _nameProperty = null;

            _addon = null;
            _errorLogged = false;
        }
    }
}
