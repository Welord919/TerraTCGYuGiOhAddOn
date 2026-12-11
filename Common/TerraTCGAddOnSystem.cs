using System;
using Terraria.ModLoader;

namespace TerraTCGNaturiumAddOn.Common
{
    public sealed class TerraTCGAddOnSystem : ModSystem
    {
        public override void PostSetupContent()
        {
            try
            {
                TerraTCGBridge.RegisterCards(Mod);

                // Install custom card type-line display.
                TypeLineHook.Install(Mod);
            }
            catch (Exception exception)
            {
                Mod.Logger.Error(
                    $"TerraTCG registration failed: {exception}");
            }
        }

        public override void PostUpdateEverything()
        {
            TerraTCGBridge.EnsureDeckbuilderCardsVisible();
            TerraTCGBridge.UpdatePendingPackOpeningAnimation();
            TerraTCGBridge.ProcessDeferredCardEffects();
            TerraTCGBridge.UpdateMagnusRefuelTrackers();
        }

        public override void Unload()
        {
            TypeLineHook.Unload();
            TerraTCGBridge.Clear();
        }
    }
}
