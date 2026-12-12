using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RuntimeAuditTests
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static CellCoord At(int x) => new CellCoord(x, 0);
        private static GridWorld World() => ContractFacilityContent.CreateWorld(12);

        [Test]
        public static void DoorNotificationCannotSaveOrAdvanceAnUnfinishedTick()
        {
            var world = World();
            Assert.That(world.Construction.TryAddSupply("depot", At(1), 8, out _), Is.True);
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 4), Is.True);
            Assert.That(world.Construction.TryStart("table", "table", At(10), 0, out _), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("builder", At(6), 4), Is.True);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(5, 0, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.ClosedDoor), out _, out _), Is.True);
            bool invoked = false, captureRejected = false, tickRejected = false;
            world.Changed += change =>
            {
                if (invoked || change.Kind != GridChangeKind.Boundary) return;
                invoked = true;
                try { GridWorldPersistence.Capture(world); }
                catch (InvalidOperationException) { captureRejected = true; }
                try { world.Tick(.5, Ambient); }
                catch (InvalidOperationException) { tickRejected = true; }
            };
            world.Tick(5, Ambient);
            Assert.That(invoked && captureRejected && tickRejected, Is.True);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.Capture(world), world, out var restored, out var error), Is.True, error);
            for (int i = 0; i < 400 && !restored.Facilities.TryGetSnapshot("table", out _); i++) restored.Tick(.1, Ambient);
            Assert.That(restored.Facilities.TryGetSnapshot("table", out _), Is.True);
        }

        [Test]
        public static void RejectedStepDoesNotPublishNewPower()
        {
            var world = World();
            Assert.That(world.Facilities.TryPlaceForSetup("gen", "generator", At(2), 0, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("lamp", "lamp", At(3), 0, out _), Is.True);
            Assert.That(world.Facilities.TryGetSnapshot("lamp", out var initial), Is.True);
            var invalid = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(At(0), "missing.channel", 1) });
            Assert.That(() => world.Tick(.15, invalid), Throws.InstanceOf<ArgumentException>());
            Assert.That(world.Facilities.TryGetSnapshot("lamp", out var rejected), Is.True);
            Assert.That(rejected.PowerFraction, Is.EqualTo(initial.PowerFraction));
            world.Tick(.1, Ambient);
            Assert.That(world.Facilities.TryGetSnapshot("lamp", out var running), Is.True);
            Assert.That(running.PowerFraction, Is.EqualTo(1));
        }

        [Test]
        public static void NearlyCompleteGasStepAcceptsNextFrame()
        {
            var world = World();
            double beforeQuarter = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(.25d) - 1);
            world.Tick(beforeQuarter, Ambient);
            Assert.That(world.Environment.GetPendingSeconds("gas"), Is.EqualTo(beforeQuarter));
            world.Tick(1, Ambient);
            Assert.That(world.Environment.GetPendingSeconds("gas"), Is.EqualTo(0).Within(1e-15));
            Assert.That(world.Environment.IsFaulted, Is.False);
        }

        [Test]
        public static void RejectTruncatedGzipAndInvalidUtf8()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".grid.gz");
            try
            {
                var data = new GridSandboxSaveData { version = 2, world = GridWorldPersistence.Capture(World()), gasChannel = "연기" };
                GridSandboxSaveFile.Write(path, data);
                Assert.That(GridSandboxSaveFile.Read(path).gasChannel, Is.EqualTo("연기"));
                var complete = File.ReadAllBytes(path);
                foreach (int missing in new[] { 1, 8 })
                {
                    using (var file = File.Create(path)) file.Write(complete, 0, complete.Length - missing);
                    Assert.Throws<InvalidDataException>(() => GridSandboxSaveFile.Read(path));
                }
                using (var file = File.Create(path))
                using (var zip = new GZipStream(file, CompressionMode.Compress))
                {
                    var bytes = Encoding.UTF8.GetBytes("{\"version\":2,\"world\":{},\"gasChannel\":\"X\"}");
                    bytes[Array.IndexOf(bytes, (byte)'X')] = 0xff;
                    zip.Write(bytes, 0, bytes.Length);
                }
                Assert.Throws<DecoderFallbackException>(() => GridSandboxSaveFile.Read(path));
            }
            finally { File.Delete(path); }
        }

        // A ledger independent of the simulation. Only explicit external deposits/withdrawals
        // change its total. Worker bags, floor stacks and depots must account for everything else.
        [TestCase(717)]
        [TestCase(4819)]
        [TestCase(9821)]
        public static void InventoryBalancesAcrossInterleavedCommands(int seed)
        {
            var random = new Random(seed);
            var world = World();
            for (int w = 0; w < 3; w++) Assert.That(world.Construction.Workforce.TryAdd("w" + w, At(4 + w), 4), Is.True);
            var items = new[] { "wood", "stone", "ore" };
            var expected = new int[items.Length];
            for (int i = 0; i < 128; i++)
            {
                int item = random.Next(items.Length), units = random.Next(1, 5), slot = random.Next(2);
                string key = items[item], store = "s" + slot;
                var c = world.Construction;
                switch (random.Next(8))
                {
                    case 0: c.TryAddSupply(store, At(slot == 0 ? 2 : 9), 20, out _); break;
                    case 1: world.TryRemove(store, out _, out _); break;
                    case 2: if (c.TryDepositSupply(store, key, units)) expected[item] += units; break;
                    case 3: if (c.TryWithdrawSupply(store, key, units)) expected[item] -= units; break;
                    case 4: if (c.Ground.TryDrop(At(random.Next(12)), key, units)) expected[item] += units; break;
                    case 5: c.Workforce.SetPaused("w" + random.Next(3), random.Next(2) == 0); break;
                    case 6:
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.Capture(world), world, out var next, out var error),
                            Is.True, $"seed={seed} command={i}: {error}");
                        world = next;
                        break;
                    case 7: world.Tick(random.Next(1, 8) * .5, Ambient); break;
                }
                world.Tick(.2, Ambient);
                var live = world.Construction;
                for (int k = 0; k < items.Length; k++)
                {
                    string kind = items[k];
                    int total = live.SupplySnapshots.Sum(s => s.Inventory.Count(kind)) +
                        live.Ground.PileSnapshots.Sum(s => s.Inventory.Count(kind)) +
                        live.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(kind));
                    Assert.That(total, Is.EqualTo(expected[k]), $"seed={seed} command={i} item={kind}");
                }
            }
        }

        [Test]
        public static void VerifyAdditionalCommandHistories()
        {
            var seeds = new Random(873426);
            for (int i = 0; i < 24; i++) InventoryBalancesAcrossInterleavedCommands(seeds.Next());
        }

        public static void Verify()
        {
            DoorNotificationCannotSaveOrAdvanceAnUnfinishedTick();
            RejectedStepDoesNotPublishNewPower();
            NearlyCompleteGasStepAcceptsNextFrame();
            RejectTruncatedGzipAndInvalidUtf8();
            foreach (int seed in new[] { 717, 4819, 9821 }) InventoryBalancesAcrossInterleavedCommands(seed);
        }
    }
}
