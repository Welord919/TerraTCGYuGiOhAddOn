using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace TerraTCGNaturiumAddOn.Common
{
    /// <summary>
    /// TerraTCG's CardCollection.DeSerialize only restores BaseCardTemplate cards
    /// from TerraTCG itself. Keep counts for this add-on's cards separately and
    /// put them back after both mods have loaded their player data.
    /// </summary>
    public sealed class TCGPlayer : ModPlayer
    {
        // Keep the old tModLoader ModPlayer registration key so existing player
        // saves still find this component after the source class was renamed.
        public override string Name => "NaturiumTCGPlayer";

        private const string CollectionKey = "NaturiumTCG_Collection";
        private const string SeenKey = "NaturiumTCG_Seen";
        private const string FoilKey = "NaturiumTCG_Foil";
        private const string DecksKey = "NaturiumTCG_Decks";
        private const string DataVersionKey = "NaturiumTCG_DataVersion";
        private const string BlueEyesUltimateDragonUnlockedKey = "NaturiumTCG_BlueEyesUltimateDragonUnlocked";

        // These legacy stride values exist only to decode older saved count arrays.
        // They are not card versions or public-release identifiers; the release
        // catalog keeps stable SaveOrder values so existing characters migrate safely.
        private const int LegacyStride01CardCount = 3;
        private const int LegacyStride02CardCount = 5;
        private const int LegacyStride03CardCount = 12;
        private const int LegacyStride04CardCount = 16;
        private const int LegacyStride05CardCount = 28;
        private const int LegacyStride06CardCount = 29;
        private const int LegacyStride07CardCount = 32;
        private const int LegacyStride08CardCount = 31;
        private const int LegacyStride09CardCount = 32;
        private const int LegacyStride10CardCount = 34;
        private const int LegacyStride11CardCount = 36;
        private const int LegacyStride12CardCount = 46;
        private const int LegacyStride13CardCount = 48;
        private const int LegacyStride16CardCount = 50;
        private const int LegacyStride17CardCount = 57;
        private const int LegacyStride17WithSuperQuantCardCount = 68;
        private const int LegacyStride18CardCount = 70;
        private const int LegacyStride19CardCount = 71;
        private const int XyzTestSummonCardIndex = 70;
        private const int TheCursedDragonCardIndex = 46;
        private const int FlashFusionCardIndex = 47;
        private const int SuperQuantRLayerCardIndex = 48;
        private const int SuperQuantBLayerCardIndex = 49;
        private const int UpstartGoblinCardIndex = 50;
        private const int CardcarDCardIndex = 51;
        private const int IntoTheVoidCardIndex = 52;
        private const int SpellbookOfSecretsCardIndex = 53;
        private const int SpellbookOfKnowledgeCardIndex = 54;
        private const int SpellbookMOfProphecyCardIndex = 55;
        private const int CardTraderCardIndex = 56;
        private const int CurrentDataVersion = 21; // Release save-data schema.

        private int[] _collectionCounts = new int[TerraTCGBridge.CardCount];
        private int[] _seenCounts = new int[TerraTCGBridge.CardCount];
        private int[] _foilCounts = new int[TerraTCGBridge.CardCount];
        private List<int> _deckCounts = new();
        private bool _restored;
        private int _restoreGraceTicks;

        public bool BlueEyesUltimateDragonUnlocked { get; private set; }

        public bool UnlockBlueEyesUltimateDragon()
        {
            if (BlueEyesUltimateDragonUnlocked)
                return false;
            BlueEyesUltimateDragonUnlocked = true;
            return true;
        }

        public override void LoadData(TagCompound tag)
        {
            bool hasExistingPlayerData = tag.ContainsKey(DataVersionKey) ||
                tag.ContainsKey(CollectionKey) || tag.ContainsKey(SeenKey) ||
                tag.ContainsKey(FoilKey) || tag.ContainsKey(DecksKey);
            int dataVersion = tag.ContainsKey(DataVersionKey) ? tag.GetInt(DataVersionKey) : 1;
            BlueEyesUltimateDragonUnlocked = tag.ContainsKey(BlueEyesUltimateDragonUnlockedKey) &&
                tag.GetBool(BlueEyesUltimateDragonUnlockedKey);

            // These arrays use the same stable card ordering as the release catalog.
            // Legacy compact layouts are decoded below before counts are restored.
            _collectionCounts = ReadAndMigrateCounts(tag, CollectionKey, dataVersion);
            _seenCounts = ReadAndMigrateCounts(tag, SeenKey, dataVersion);
            _foilCounts = ReadAndMigrateCounts(tag, FoilKey, dataVersion);

            // Ensure the cards added during development are present in existing
            // characters' owned + seen collections during the final release migration.
            // This does not change saved deck contents or add duplicate copies.
            if (hasExistingPlayerData && dataVersion < CurrentDataVersion)
            {
                EnsureAtLeastOne(_collectionCounts, TheCursedDragonCardIndex);
                EnsureAtLeastOne(_collectionCounts, FlashFusionCardIndex);
                EnsureAtLeastOne(_seenCounts, TheCursedDragonCardIndex);
                EnsureAtLeastOne(_seenCounts, FlashFusionCardIndex);
                EnsureAtLeastOne(_collectionCounts, SuperQuantRLayerCardIndex);
                EnsureAtLeastOne(_collectionCounts, SuperQuantBLayerCardIndex);
                EnsureAtLeastOne(_seenCounts, SuperQuantRLayerCardIndex);
                EnsureAtLeastOne(_seenCounts, SuperQuantBLayerCardIndex);

                EnsureAtLeastOne(_collectionCounts, UpstartGoblinCardIndex);
                EnsureAtLeastOne(_collectionCounts, CardcarDCardIndex);
                EnsureAtLeastOne(_collectionCounts, IntoTheVoidCardIndex);
                EnsureAtLeastOne(_collectionCounts, SpellbookOfSecretsCardIndex);
                EnsureAtLeastOne(_collectionCounts, SpellbookOfKnowledgeCardIndex);
                EnsureAtLeastOne(_collectionCounts, SpellbookMOfProphecyCardIndex);
                EnsureAtLeastOne(_collectionCounts, CardTraderCardIndex);
                EnsureAtLeastOne(_seenCounts, UpstartGoblinCardIndex);
                EnsureAtLeastOne(_seenCounts, CardcarDCardIndex);
                EnsureAtLeastOne(_seenCounts, IntoTheVoidCardIndex);
                EnsureAtLeastOne(_seenCounts, SpellbookOfSecretsCardIndex);
                EnsureAtLeastOne(_seenCounts, SpellbookOfKnowledgeCardIndex);
                EnsureAtLeastOne(_seenCounts, SpellbookMOfProphecyCardIndex);
                EnsureAtLeastOne(_seenCounts, CardTraderCardIndex);

                // Keep the debug-only XYZ Test Summon available to existing test
                // characters; it remains excluded from every normal booster pack.
                EnsureAtLeastOne(_collectionCounts, XyzTestSummonCardIndex);
                EnsureAtLeastOne(_seenCounts, XyzTestSummonCardIndex);
            }

            // New characters may still use the debug card in the Deck Box, but it
            // is excluded from normal packs and the Naturium card pack.
            if (!hasExistingPlayerData)
            {
                EnsureAtLeastOne(_collectionCounts, XyzTestSummonCardIndex);
                EnsureAtLeastOne(_seenCounts, XyzTestSummonCardIndex);
            }

            List<int> savedDeckCounts = tag.ContainsKey(DecksKey)
                ? tag.GetList<int>(DecksKey).Select(value => Math.Max(0, value)).ToList()
                : new List<int>();

            int oldDeckStride = dataVersion switch
            {
                <= 1 => LegacyStride01CardCount,
                2 => LegacyStride02CardCount,
                3 => LegacyStride03CardCount,
                4 => LegacyStride04CardCount,
                5 => LegacyStride05CardCount,
                6 => LegacyStride06CardCount,
                7 => LegacyStride07CardCount,
                8 => LegacyStride08CardCount,
                9 => LegacyStride09CardCount,
                10 => LegacyStride10CardCount,
                11 => LegacyStride11CardCount,
                12 => LegacyStride12CardCount,
                13 or 14 or 15 => LegacyStride13CardCount,
                16 => LegacyStride16CardCount,
                17 => savedDeckCounts.Count > 0 && savedDeckCounts.Count % LegacyStride17WithSuperQuantCardCount == 0
                    ? LegacyStride17WithSuperQuantCardCount : LegacyStride17CardCount,
                18 => LegacyStride18CardCount,
                19 => LegacyStride19CardCount,
                _ => TerraTCGBridge.CardCount
            };
            _deckCounts = dataVersion < CurrentDataVersion
                ? MigrateDeckCounts(savedDeckCounts, oldDeckStride, dataVersion)
                : savedDeckCounts;

            _restored = false;
            _restoreGraceTicks = 0;
        }

        public override void SaveData(TagCompound tag)
        {
            // Do not overwrite loaded custom-card counts until TerraTCG's own
            // ModPlayer has finished loading and our deferred restore has run.
            if (_restored)
                CaptureCurrentState();

            tag[CollectionKey] = _collectionCounts.ToList();
            tag[SeenKey] = _seenCounts.ToList();
            tag[FoilKey] = _foilCounts.ToList();
            tag[DecksKey] = _deckCounts.ToList();
            tag[DataVersionKey] = CurrentDataVersion;
            tag[BlueEyesUltimateDragonUnlockedKey] = BlueEyesUltimateDragonUnlocked;
        }

        public override void OnEnterWorld()
        {
            // Reapply for a short grace window in case TerraTCG finishes its own
            // ModPlayer collection setup after this ModPlayer receives OnEnterWorld.
            _restored = false;
            _restoreGraceTicks = 120;
        }

        public override void PostUpdate()
        {
            if (Main.gameMenu)
                return;

            if (!_restored)
            {
                // Try repeatedly for the first two seconds after entering a world.
                // This covers cases where TerraTCG has created its ModPlayer but a
                // collection/deck deserialize is still completing later in the load cycle.
                bool restoredThisTick = TerraTCGBridge.RestorePlayerCollections(
                    Player,
                    _collectionCounts,
                    _seenCounts,
                    _foilCounts,
                    _deckCounts);

                if (_restoreGraceTicks > 0)
                {
                    _restoreGraceTicks--;
                    if (_restoreGraceTicks > 0)
                        return;
                }

                _restored = restoredThisTick || TerraTCGBridge.RestorePlayerCollections(
                    Player,
                    _collectionCounts,
                    _seenCounts,
                    _foilCounts,
                    _deckCounts);
            }

            // Keep a current snapshot while in-world. TerraTCG's own save loader
            // filters this add-on's cards, so its state is restored from these counts.
            if (_restored)
                CaptureCurrentState();
        }

        /// <summary>
        /// Refresh the saved custom-card counts immediately after a pack mutates
        /// TerraTCG's live collections. For older characters, finish the deferred
        /// restoration first so the next save cannot replace their collection with
        /// a partial snapshot.
        /// </summary>
        public void RefreshPersistentCounts()
        {
            if (!_restored)
            {
                if (!TerraTCGBridge.RestorePlayerCollections(
                    Player, _collectionCounts, _seenCounts, _foilCounts, _deckCounts))
                    return;

                _restored = true;
                _restoreGraceTicks = 0;
            }

            CaptureCurrentState();
        }

        private bool CaptureCurrentState()
        {
            if (!TerraTCGBridge.TryGetTCGPlayer(Player, out object tcgPlayer))
                return false;

            object collection = GetPropertyValue(tcgPlayer, "Collection");
            object seenCollection = GetPropertyValue(tcgPlayer, "SeenCollection");
            object foilCollection = GetPropertyValue(tcgPlayer, "FoilCollection");
            if (collection == null || GetPropertyValue(collection, "Cards") is not System.Collections.IList ||
                seenCollection == null || GetPropertyValue(seenCollection, "Cards") is not System.Collections.IList ||
                foilCollection == null || GetPropertyValue(foilCollection, "Cards") is not System.Collections.IList ||
                GetPropertyValue(tcgPlayer, "SavedDecks") is not System.Collections.IList)
                return false;

            _collectionCounts = TerraTCGBridge.CaptureCounts(collection);
            _seenCounts = TerraTCGBridge.CaptureCounts(seenCollection);
            _foilCounts = TerraTCGBridge.CaptureCounts(foilCollection);
            _deckCounts = TerraTCGBridge.CaptureDeckCounts(Player);
            return true;
        }

        private static void EnsureAtLeastOne(int[] counts, int index)
        {
            if (counts != null && index >= 0 && index < counts.Length)
                counts[index] = Math.Max(1, counts[index]);
        }

        private static int[] ReadAndMigrateCounts(TagCompound tag, string key, int dataVersion)
        {
            List<int> saved = tag.ContainsKey(key)
                ? tag.GetList<int>(key).Select(value => Math.Max(0, value)).ToList()
                : new List<int>();

            int[] result = new int[TerraTCGBridge.CardCount];
            for (int newIndex = 0; newIndex < result.Length; newIndex++)
            {
                int oldIndex = GetOldCardIndex(newIndex, dataVersion);
                if (oldIndex >= 0 && oldIndex < saved.Count)
                    result[newIndex] = saved[oldIndex];
            }
            return result;
        }

        private static List<int> MigrateDeckCounts(IReadOnlyList<int> oldCounts, int oldStride, int dataVersion)
        {
            var migrated = new List<int>();
            int newStride = TerraTCGBridge.CardCount;

            // Preserve every saved deck while omitting the retired index-28 card.
            // In v7, the three Spiral-era cards after it shift down by one.
            for (int oldOffset = 0; oldOffset < oldCounts.Count; oldOffset += oldStride)
            {
                for (int newIndex = 0; newIndex < newStride; newIndex++)
                {
                    int oldIndex = GetOldCardIndex(newIndex, dataVersion);
                    int value = oldIndex >= 0 && oldIndex < oldStride && oldOffset + oldIndex < oldCounts.Count
                        ? Math.Max(0, oldCounts[oldOffset + oldIndex])
                        : 0;
                    migrated.Add(value);
                }
            }

            return migrated;
        }

        private static int GetOldCardIndex(int newIndex, int dataVersion)
        {
            // One early compact save layout contained a retired entry at index 28.
            if (dataVersion == 6)
                return newIndex < 28 ? newIndex : -1;

            // The following compact layout placed three later entries after that retired slot.
            if (dataVersion == 7)
                return newIndex < 28 ? newIndex : newIndex + 1;

            // Earlier and later layouts use their respective stable index arrangement.
            return newIndex;
        }

        private static object GetPropertyValue(object instance, string propertyName)
        {
            return instance.GetType().GetProperty(
                propertyName,
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic)?.GetValue(instance);
        }
    }
}
