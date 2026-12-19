using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DemoSaveContractTests
    {
        public static void Run()
        {
            LegacyReadHasNoInventedInitialStateAndFreezeThawPreservesTheRecord();
            ExistingRunRequiresExplicitReplacementAndLeavesOriginalUntouched();
            SuccessfulReplacementBacksUpThePreviousRunAndKeepsTheFrozenStart();
            FailedDomainValidationPreservesBothSlotsAndOriginal(false);
            FailedDomainValidationPreservesBothSlotsAndOriginal(true);
            DamagedCurrentCannotDisplaceTheValidBackup();
            InvalidFrozenStartCannotReplaceAValidRun();
            LegacyNullInitialSurvivesANewSlotAndConfirmedReplacement();
        }

        [Test]
        public static void LegacyReadHasNoInventedInitialStateAndFreezeThawPreservesTheRecord()
        {
            using var files = new TemporaryFiles();
            var legacy = files.Data("legacy"); legacy.version = 1;
            GridSandboxSaveFile.Write(files.Save.Original, legacy);
            byte[] original = File.ReadAllBytes(files.Save.Original);
            var read = files.Save.Read(files.Save.Original, out var initial);
            Assert.That(read.version, Is.EqualTo(1));
            Assert.That(read.gasChannel, Is.EqualTo("legacy"));
            Assert.That(initial, Is.Null);
            string frozen = DemoSaveFile.Freeze(files.Data("first-day"));
            var thawed = DemoSaveFile.Thaw(frozen);
            Assert.That(thawed.gasChannel, Is.EqualTo("first-day"));
            files.Validate(thawed, null);
            Assert.Throws<ArgumentException>(() => files.Save.Read(Path.Combine(files.Directory, "unknown.grid.gz"), out _));
            Assert.That(File.Exists(files.Save.Current), Is.False);
            Assert.That(File.Exists(files.Save.Backup), Is.False);
            Assert.That(File.ReadAllBytes(files.Save.Original), Is.EqualTo(original));
        }

        [Test]
        public static void ExistingRunRequiresExplicitReplacementAndLeavesOriginalUntouched()
        {
            using var files = new TemporaryFiles();
            byte[] original = File.ReadAllBytes(files.Save.Original);
            files.Save.Save(files.Data("first"), files.Initial, false, files.Validate);
            byte[] current = File.ReadAllBytes(files.Save.Current);
            Assert.That(File.Exists(files.Save.Backup), Is.False);
            Assert.Throws<IOException>(() => files.Save.Save(files.Data("unconfirmed"), files.Initial, false, files.Validate));
            Assert.That(File.ReadAllBytes(files.Save.Current), Is.EqualTo(current));
            Assert.That(File.ReadAllBytes(files.Save.Original), Is.EqualTo(original));
            Assert.That(File.Exists(files.Save.Backup), Is.False);
            Assert.That(files.Save.Read(files.Save.Current, out var initial).gasChannel, Is.EqualTo("first"));
            Assert.That(initial, Is.EqualTo(files.Initial));
            files.AssertNoTemporaryFiles();
        }

        [Test]
        public static void SuccessfulReplacementBacksUpThePreviousRunAndKeepsTheFrozenStart()
        {
            using var files = new TemporaryFiles();
            byte[] original = File.ReadAllBytes(files.Save.Original);
            files.Save.Save(files.Data("first"), files.Initial, false, files.Validate);
            byte[] first = File.ReadAllBytes(files.Save.Current);
            files.Save.Save(files.Data("second"), files.Initial, true, files.Validate);
            Assert.That(File.ReadAllBytes(files.Save.Backup), Is.EqualTo(first));
            Assert.That(files.Save.Read(files.Save.Current, out var currentStart).gasChannel, Is.EqualTo("second"));
            Assert.That(files.Save.Read(files.Save.Backup, out var backupStart).gasChannel, Is.EqualTo("first"));
            Assert.That(currentStart, Is.EqualTo(files.Initial));
            Assert.That(backupStart, Is.EqualTo(files.Initial));
            byte[] second = File.ReadAllBytes(files.Save.Current);
            files.Save.Save(files.Data("third"), files.Initial, true, files.Validate);
            Assert.That(File.ReadAllBytes(files.Save.Backup), Is.EqualTo(second));
            Assert.That(files.Save.Read(files.Save.Current, out currentStart).gasChannel, Is.EqualTo("third"));
            Assert.That(currentStart, Is.EqualTo(files.Initial));
            Assert.That(File.ReadAllBytes(files.Save.Original), Is.EqualTo(original));
            files.AssertNoTemporaryFiles();
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void FailedDomainValidationPreservesBothSlotsAndOriginal(bool rejectPrevious)
        {
            using var files = new TemporaryFiles();
            files.PrepareTwoRuns();
            var before = files.CaptureFiles();
            int validations = 0;
            void Validate(GridSandboxSaveData data, string initial)
            {
                validations++;
                if (data.gasChannel == (rejectPrevious ? "second" : "rejected"))
                    throw new InvalidDataException("The caller rejected this world checkpoint.");
                files.Validate(data, initial);
            }
            Assert.Throws<InvalidDataException>(() => files.Save.Save(files.Data("rejected"), files.Initial, true, Validate));
            Assert.That(validations, Is.EqualTo(rejectPrevious ? 1 : 2), "Validate the old run before preparing its replacement, then validate the written candidate.");
            files.AssertFilesEqual(before);
            files.AssertNoTemporaryFiles();
        }

        [Test]
        public static void DamagedCurrentCannotDisplaceTheValidBackup()
        {
            using var files = new TemporaryFiles();
            files.PrepareTwoRuns();
            byte[] complete = File.ReadAllBytes(files.Save.Current);
            File.WriteAllBytes(files.Save.Current, complete.Take(complete.Length - 8).ToArray());
            var before = files.CaptureFiles();
            int validations = 0;
            void Validate(GridSandboxSaveData data, string initial) { validations++; files.Validate(data, initial); }
            Assert.Throws<InvalidDataException>(() => files.Save.Save(files.Data("third"), files.Initial, true, Validate));
            Assert.That(validations, Is.Zero, "A damaged package must fail before it can become the next backup.");
            files.AssertFilesEqual(before);
            Assert.That(files.Save.Read(files.Save.Backup, out var initial).gasChannel, Is.EqualTo("first"));
            Assert.That(initial, Is.EqualTo(files.Initial));
            string archived = files.Save.SavePreservingUnreadable(files.Data("third"), files.Initial, files.Validate);
            Assert.That(File.ReadAllBytes(archived), Is.EqualTo(before[1]));
            Assert.That(File.ReadAllBytes(files.Save.Original), Is.EqualTo(before[0]));
            Assert.That(File.ReadAllBytes(files.Save.Backup), Is.EqualTo(before[2]));
            Assert.That(files.Save.Read(files.Save.Current, out _).gasChannel, Is.EqualTo("third"));
            files.AssertNoTemporaryFiles();
        }

        [Test]
        public static void InvalidFrozenStartCannotReplaceAValidRun()
        {
            using var files = new TemporaryFiles();
            files.PrepareTwoRuns();
            var before = files.CaptureFiles();
            Assert.Throws<InvalidDataException>(() => files.Save.Save(files.Data("third"), "{}", true, files.Validate));
            files.AssertFilesEqual(before);
            files.AssertNoTemporaryFiles();
        }

        [Test]
        public static void LegacyNullInitialSurvivesANewSlotAndConfirmedReplacement()
        {
            using var files = new TemporaryFiles();
            var legacy = files.Save.Read(files.Save.Original, out var initial);
            Assert.That(initial, Is.Null);
            byte[] original = File.ReadAllBytes(files.Save.Original);
            files.Save.Save(legacy, initial, false, files.Validate);
            Assert.That(files.Save.Read(files.Save.Current, out initial).gasChannel, Is.EqualTo("legacy"));
            Assert.That(initial, Is.Null);
            files.Save.Save(files.Data("continued-legacy"), initial, true, files.Validate);
            Assert.That(files.Save.Read(files.Save.Current, out var currentStart).gasChannel, Is.EqualTo("continued-legacy"));
            Assert.That(files.Save.Read(files.Save.Backup, out var backupStart).gasChannel, Is.EqualTo("legacy"));
            Assert.That(currentStart, Is.Null);
            Assert.That(backupStart, Is.Null);
            Assert.That(File.ReadAllBytes(files.Save.Original), Is.EqualTo(original));
            files.AssertNoTemporaryFiles();
        }

        private sealed class TemporaryFiles : IDisposable
        {
            private readonly GridWorld definitions = new(2, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            internal string Directory { get; } = Path.Combine(Path.GetTempPath(), "DungeonStory-DemoSave-" + Guid.NewGuid().ToString("N"));
            internal DemoSaveFile Save { get; }
            internal string Initial { get; }
            internal TemporaryFiles()
            {
                System.IO.Directory.CreateDirectory(Directory);
                Save = new DemoSaveFile(Path.Combine(Directory, "world.grid.gz"));
                GridSandboxSaveFile.Write(Save.Original, Data("legacy"));
                Initial = DemoSaveFile.Freeze(Data("first-day"));
            }
            internal GridSandboxSaveData Data(string marker) => new()
            {
                version = GridSandboxSaveFile.CurrentVersion,
                world = GridWorldPersistence.CaptureForSceneReload(definitions),
                cellWidth = 1, cellHeight = 1, speed = 1, gasChannel = marker
            };
            internal void Validate(GridSandboxSaveData data, string initial)
            {
                if (!GridWorldPersistence.TryRestoreForSceneReload(data.world, definitions, out _, out string failure))
                    throw new InvalidDataException(failure);
                if (initial == null) return;
                var start = DemoSaveFile.Thaw(initial);
                if (!GridWorldPersistence.TryRestoreForSceneReload(start.world, definitions, out _, out failure))
                    throw new InvalidDataException(failure);
            }
            internal void PrepareTwoRuns()
            {
                Save.Save(Data("first"), Initial, false, Validate);
                Save.Save(Data("second"), Initial, true, Validate);
            }
            internal byte[][] CaptureFiles() => new[] { Save.Original, Save.Current, Save.Backup }.Select(File.ReadAllBytes).ToArray();
            internal void AssertFilesEqual(byte[][] before)
            {
                var paths = new[] { Save.Original, Save.Current, Save.Backup };
                for (int i = 0; i < paths.Length; i++) Assert.That(File.ReadAllBytes(paths[i]), Is.EqualTo(before[i]), paths[i]);
            }
            internal void AssertNoTemporaryFiles() => Assert.That(System.IO.Directory.GetFiles(Directory, "*.tmp"), Is.Empty);
            public void Dispose()
            {
                foreach (string file in System.IO.Directory.GetFiles(Directory)) File.Delete(file);
                System.IO.Directory.Delete(Directory);
            }
        }
    }
}
