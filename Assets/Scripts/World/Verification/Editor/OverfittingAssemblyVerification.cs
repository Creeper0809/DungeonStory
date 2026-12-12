using System;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Player;

namespace DungeonStory.World.Editor
{
    internal static class OverfittingAssemblyVerification
    {
        internal static void Verify(string report)
        {
            GridSandboxVerification.VerifyBootstrapContracts(report);
            Assert.That(typeof(GridWorldBehaviour).Assembly.GetName().Name, Is.EqualTo("DungeonStory.World.Presentation"));
            Assert.That(typeof(DemoOperatingPreparation).Assembly.GetName().Name, Is.EqualTo("DungeonStory.World.Verification.Player"));
            Assert.That(typeof(WorldEquipmentSetup).Assembly.GetName().Name, Is.EqualTo("DungeonStory.World.Verification.Player"));
            Assert.That(typeof(CharacterAppearanceVisualVerification).Assembly.GetName().Name, Is.EqualTo("DungeonStory.World.Verification.Editor"));
            Assert.That(typeof(GridWorld).GetMethod("TryGrantStartingEquipmentForSetup", BindingFlags.Public | BindingFlags.Instance), Is.Null);
            Assert.That(typeof(GridWorld).GetMethod("TryCreateIndividualItemForSetup", BindingFlags.Public | BindingFlags.Instance), Is.Null);
            Assert.That(typeof(GridWorldBehaviour).Assembly.GetReferencedAssemblies().Any(IsVerification), Is.False);
            Assert.That(typeof(GridWorld).Assembly.GetReferencedAssemblies().Any(IsVerification), Is.False);
            File.AppendAllText(report, "PASS loaded Editor assemblies: presentation has no QA reference; setup extensions in Verification.Player, visual checks in Verification.Editor; production GridWorld has no public setup methods.\n");
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REUSE_SCRIPT_COMPILES") == "1")
            {
                File.AppendAllText(report, "Player script compilation not rerun; use preserved compiler results.\n");
                return;
            }
            Assert.That(EditorUserBuildSettings.activeBuildTarget, Is.EqualTo(BuildTarget.StandaloneWindows64));
            foreach (bool qa in new[] { false, true })
            {
                string directory = Path.Combine(Path.GetDirectoryName(report), qa ? "qa-player-scripts" : "release-player-scripts");
                if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
                    throw new InvalidOperationException("Use a new output directory for script compilation: " + directory);
                Directory.CreateDirectory(directory);
                var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings
                {
                    target = BuildTarget.StandaloneWindows64,
                    group = BuildTargetGroup.Standalone,
                    options = (ScriptCompilationOptions)0,
                    extraScriptingDefines = qa ? new[] { "DUNGEONSTORY_GRID_RENDERED_QA" } : Array.Empty<string>()
                }, directory);
                Assert.That(result.typeDB, Is.Not.Null, "Player script compiler must return its actual type database.");
                Assert.That(result.assemblies, Is.Not.Null.And.Not.Empty);
                var names = result.assemblies.Select(path => Path.GetFileNameWithoutExtension(path)).ToArray();
                Assert.That(names.Contains("DungeonStory.World.Presentation"), Is.True);
                Assert.That(names.Contains("DungeonStory.World.Verification.Player"), Is.EqualTo(qa));
                Assert.That(names.Contains("DungeonStory.World.Verification.Editor"), Is.False);
                Assert.That(names.Contains("DungeonStory.World.Contracts.Tests"), Is.False);
                File.WriteAllLines(Path.Combine(directory, "compiled-assemblies.txt"), names.OrderBy(value => value));
                File.AppendAllText(report, "PASS " + (qa ? "QA" : "normal Release") + " Windows64 Player script compilation; verification assembly " +
                    (qa ? "present" : "excluded") + ". Scripts only, no executable or performance measurement.\n");
            }
        }
        private static bool IsVerification(AssemblyName assembly) => assembly.Name.StartsWith("DungeonStory.World.Verification", StringComparison.Ordinal);
    }
}
