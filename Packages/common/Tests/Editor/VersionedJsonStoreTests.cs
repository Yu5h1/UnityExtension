using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Yu5h1Lib.Serialization;

namespace Yu5h1Lib.Tests
{
    public sealed class VersionedJsonStoreTests
    {
        [Serializable]
        private sealed class SamplePayloadV1
        {
            public string playerName;
            public int score;
            public string[] catalogIds;
        }

        [Serializable]
        private sealed class SamplePayloadV2
        {
            public string playerName;
            public int score;
            public int prestige;
            public string[] catalogIds;
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "Yu5h1Lib_VersionedJsonStoreTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }

        [Test]
        public void SaveAndLoad_RoundTrip_CreatesBackupAndPreservesCatalogIdsRegardlessOfOrder()
        {
            string path = Path.Combine(_tempDir, "save.json");
            var store = new VersionedJsonStore<SamplePayloadV2>(2);

            store.Save(path, new SamplePayloadV2
            {
                playerName = "Yu5h1",
                score = 10,
                prestige = 1,
                catalogIds = new[] { "sword_iron", "helm_steel" }
            });
            Assert.IsTrue(File.Exists(path));
            Assert.IsFalse(File.Exists(VersionedJsonStore<SamplePayloadV2>.GetTempPath(path)));

            // Overwrite with reordered catalog IDs -> creates .bak
            store.Save(path, new SamplePayloadV2
            {
                playerName = "Yu5h1",
                score = 25,
                prestige = 2,
                catalogIds = new[] { "helm_steel", "sword_iron" }
            });
            Assert.IsTrue(File.Exists(VersionedJsonStore<SamplePayloadV2>.GetBackupPath(path)));

            VersionedJsonLoadResult<SamplePayloadV2> loaded = store.Load(path);
            Assert.AreEqual(VersionedJsonLoadStatus.Loaded, loaded.Status);
            Assert.IsTrue(loaded.IsSuccess);
            Assert.AreEqual(25, loaded.Data.score);
            Assert.AreEqual(2, loaded.Data.prestige);
            CollectionAssert.AreEquivalent(new[] { "sword_iron", "helm_steel" }, loaded.Data.catalogIds);
        }

        [Test]
        public void Load_MigratesV1ToV2_ThroughOrderedMigrationChain()
        {
            string path = Path.Combine(_tempDir, "migrate.json");
            var v1Store = new VersionedJsonStore<SamplePayloadV1>(1);
            v1Store.Save(path, new SamplePayloadV1
            {
                playerName = "LegacyHero",
                score = 420,
                catalogIds = new[] { "item_b", "item_a" }
            });

            var migration1To2 = new DelegateSaveMigration(1, 2, v1Json =>
            {
                SamplePayloadV1 oldData = JsonUtility.FromJson<SamplePayloadV1>(v1Json);
                var upgraded = new SamplePayloadV2
                {
                    playerName = oldData.playerName,
                    score = oldData.score,
                    prestige = oldData.score / 100,
                    catalogIds = oldData.catalogIds
                };
                return JsonUtility.ToJson(upgraded, false);
            });

            var v2Store = new VersionedJsonStore<SamplePayloadV2>(2, new ISaveMigration[] { migration1To2 });
            VersionedJsonLoadResult<SamplePayloadV2> result = v2Store.Load(path);

            Assert.AreEqual(VersionedJsonLoadStatus.Migrated, result.Status);
            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual(1, result.LoadedVersion);
            Assert.AreEqual(2, result.FinalVersion);
            Assert.AreEqual("LegacyHero", result.Data.playerName);
            Assert.AreEqual(420, result.Data.score);
            Assert.AreEqual(4, result.Data.prestige);
            CollectionAssert.AreEquivalent(new[] { "item_a", "item_b" }, result.Data.catalogIds);
        }

        [Test]
        public void Load_IgnoresCorruptTempFile_AndRecoversFromBackupWhenPrimaryCorrupted()
        {
            string path = Path.Combine(_tempDir, "recover.json");
            var store = new VersionedJsonStore<SamplePayloadV2>(2);

            store.Save(path, new SamplePayloadV2 { playerName = "SafeV1", score = 100, prestige = 1, catalogIds = new[] { "a" } });
            store.Save(path, new SamplePayloadV2 { playerName = "SafeV2", score = 200, prestige = 2, catalogIds = new[] { "a", "b" } });

            // Simulate interrupted write leaving corrupt .tmp alongside intact primary
            File.WriteAllText(VersionedJsonStore<SamplePayloadV2>.GetTempPath(path), "{corrupt_partial_tmp", Encoding.UTF8);
            VersionedJsonLoadResult<SamplePayloadV2> intactLoad = store.Load(path);
            Assert.AreEqual(VersionedJsonLoadStatus.Loaded, intactLoad.Status);
            Assert.AreEqual(200, intactLoad.Data.score);

            // Simulate primary file truncation/corruption -> must recover cleanly from .bak (SafeV1)
            File.WriteAllText(path, "{truncated_corrupt_primary", Encoding.UTF8);
            VersionedJsonLoadResult<SamplePayloadV2> recovered = store.Load(path);
            Assert.AreEqual(VersionedJsonLoadStatus.RecoveredFromBackup, recovered.Status);
            Assert.IsTrue(recovered.IsSuccess);
            Assert.IsTrue(recovered.UsedBackup);
            Assert.AreEqual("SafeV1", recovered.Data.playerName);
            Assert.AreEqual(100, recovered.Data.score);
        }

        [Test]
        public void Load_RefusesUnsupportedFutureSchemaVersion_WithoutModifyingFileBytes()
        {
            string path = Path.Combine(_tempDir, "future.json");
            var futureStore = new VersionedJsonStore<SamplePayloadV2>(5);
            futureStore.Save(path, new SamplePayloadV2
            {
                playerName = "FutureHero",
                score = 999,
                prestige = 9,
                catalogIds = new[] { "future_blade" }
            });

            byte[] originalBytes = File.ReadAllBytes(path);

            var olderStore = new VersionedJsonStore<SamplePayloadV2>(2);
            VersionedJsonLoadResult<SamplePayloadV2> result = olderStore.Load(path);

            Assert.AreEqual(VersionedJsonLoadStatus.UnsupportedFutureVersion, result.Status);
            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual(5, result.LoadedVersion);
            Assert.IsFalse(string.IsNullOrEmpty(result.Error));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(path), "Unsupported future save file bytes must remain completely untouched.");
        }
    }
}
