using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class LegacyAuthoringLayoutVerification
    {
        [Serializable] private sealed class Manifest { public Move[] moved; public string[] frozen; }
        [Serializable] private sealed class Move { public string from, to, guid; }

        internal static void Verify(string report)
        {
            string parent = Directory.GetParent(Path.GetDirectoryName(report)).FullName;
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.Combine(parent, "legacy-authoring-moves.json")));
            Assert.That(manifest?.moved, Is.Not.Null.And.Not.Empty);
            Assert.That(manifest.moved.Select(row => row.to).Distinct().Count(), Is.EqualTo(manifest.moved.Length));
            Assert.That(manifest.moved.Select(row => row.guid).Distinct().Count(), Is.EqualTo(manifest.moved.Length));
            foreach (var row in manifest.moved)
            {
                Assert.That(row.from.StartsWith("Assets/Scripts/World/Editor/", StringComparison.Ordinal), Is.True);
                Assert.That(row.to, Is.EqualTo("Assets/Scripts/World/Editor/Legacy/" + Path.GetFileName(row.from)));
                Assert.That(File.Exists(row.from), Is.False);
                Assert.That(AssetDatabase.LoadAssetAtPath<MonoScript>(row.to), Is.Not.Null);
                Assert.That(AssetDatabase.AssetPathToGUID(row.to), Is.EqualTo(row.guid));
                Assert.That(Path.GetFileNameWithoutExtension(CompilationPipeline.GetAssemblyNameFromScriptPath(row.to)),
                    Is.EqualTo("DungeonStory.World.Editor"));
            }
            foreach (string name in manifest.frozen)
                Assert.That(AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/World/Editor/" + name), Is.Not.Null, name);
            foreach (string name in new[] { "WorldContentWindow.cs", "WorldContentLibrary.cs", "HealthSilhouetteWindow.cs",
                "HealthSilhouetteCanvas.cs", "AuthoredCharacterRevisionImporter.cs", "NativePixelAtlasImporter.cs" })
                Assert.That(AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Scripts/World/Editor/" + name), Is.Not.Null, name);
            Assert.That(typeof(WorldPropsAuthoring).Assembly.GetName().Name, Is.EqualTo("DungeonStory.World.Editor"));
            File.WriteAllText(report, "PASS " + manifest.moved.Length + " scoped authoring source moves: imported script GUIDs and World.Editor ownership preserved; generic windows/importers and frozen expedition-related writers stay in their original locations.\n");
            PixelAtlasImportVerification.Verify(Path.Combine(Path.GetDirectoryName(report), "atlas-import-contracts.txt"));
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Art/Import Carried Goods"), Is.True);
            File.AppendAllText(report, "PASS current provider-based crop reader and both real atlas writers; existing carry menu executes after the move. No new resident activity event is introduced by this Editor-only organization.\n");
        }
    }
}
