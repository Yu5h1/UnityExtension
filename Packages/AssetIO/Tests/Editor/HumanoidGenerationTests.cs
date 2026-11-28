using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Yu5h1Lib.EditorExtension;

namespace Yu5h1Lib.Tests
{
    public class HumanoidGenerationTests
    {
        [Test]
        public void GeneratingTwiceKeepsTheSameAvatarAsset()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(HumanoidGenerationTests).Assembly);
            Assert.IsNotNull(package, "The AssetIO package should contain the humanoid fixture.");

            var folderGuid = AssetDatabase.CreateFolder("Assets", "__HumanoidGenerationTests");
            var folder = AssetDatabase.GUIDToAssetPath(folderGuid);
            Assert.IsNotEmpty(folder, "Unity should create a temporary folder under Assets.");

            try
            {
                var sourcePath = folder + "/punch-character.glb";
                File.Copy(Path.Combine(package.resolvedPath, "Tests", "Data~", "punch-character.glb"), sourcePath);
                AssetDatabase.ImportAsset(sourcePath, ImportAssetOptions.ForceSynchronousImport);
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
                Assert.IsNotNull(source, "punch-character.glb should load as a GameObject through glTFast.");

                var settingsPath = folder + "/punch-character.humanoid.asset";
                var settings = ScriptableObject.CreateInstance<HumanoidImportSettings>();
                settings.source = source;
                AssetDatabase.CreateAsset(settings, settingsPath);

                Assert.IsTrue(HumanoidImporter.Generate(settings).success);
                var first = settings.avatar;
                Assert.IsNotNull(first);
                Assert.IsTrue(first.isValid && first.isHuman);
                Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(first, out string firstGuid, out long firstId));

                settings = AssetDatabase.LoadAssetAtPath<HumanoidImportSettings>(settingsPath);
                Assert.IsNotNull(settings);
                Assert.IsTrue(HumanoidImporter.Generate(settings).success);
                Assert.IsTrue(settings.avatar.isValid && settings.avatar.isHuman);
                Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(settings.avatar, out string secondGuid, out long secondId));
                Assert.AreEqual(firstGuid, secondGuid);
                Assert.AreEqual(firstId, secondId);
                Assert.AreEqual(1, AssetDatabase.LoadAllAssetsAtPath(settingsPath).OfType<Avatar>().Count());
            }
            finally
            {
                Assert.IsTrue(AssetDatabase.DeleteAsset(folder), $"Could not clean up {folder}");
            }
        }
    }
}
