using TerrainGenerationTestProfiles = DungeonStory.Tests.WorldContracts.TerrainGenerationTestProfiles;
using System;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;

namespace DungeonStory.World.Contracts.Tests
{
    public sealed class TerrainGenerationContractTests
    {
        [TestCase(61429, 128)]
        [TestCase(73911, 192)]
        public void CenteredStart_GeneratesBothSidesAndPreservesDryFootprint(int seed, int width)
        {
            var start = new TerrainStartFootprint(2, 9, 9, 3, CellArea.Exterior, true);
            var settings = TerrainGenerationTestProfiles.Settings(4, 3, 3, 0, 3, 3, 0, 100, 100);
            var profile = TerrainGenerationTestProfiles.Profile(24, 4, 4, 2, 1000, "spring", "ore", distribution: settings);
            var result = LocalTerrainGenerator.Generate(seed, "home/center", width, 40, profile, start);
            var cells = result.CopyCells();
            int left = start.X + result.StartOffset.X, bottom = start.Y + result.StartOffset.Y;
            Assert.AreEqual((width - start.Width) / 2, left);
            CollectionAssert.AreEqual(cells, LocalTerrainGenerator.Generate(seed, "home/center", width, 40, profile, start).CopyCells());
            for (int x = left; x < left + start.Width; x++)
            {
                Assert.AreEqual(CellArea.Blocked, cells[(bottom - 1) * width + x].Area);
                for (int y = bottom; y < bottom + start.Height; y++)
                    Assert.AreEqual(CellArea.Exterior, cells[y * width + x].Area);
            }
            bool waterLeft = false, waterRight = false, oreLeft = false, oreRight = false;
            foreach (var water in result.Lakes)
            {
                Assert.IsFalse(water.Cell.X >= left && water.Cell.X < left + start.Width && water.Cell.Y >= bottom - 1);
                waterLeft |= water.Cell.X < left; waterRight |= water.Cell.X >= left + start.Width;
            }
            foreach (var site in result.Sites)
                if (site.RuleKey == "ore")
                { oreLeft |= site.Cell.X < left; oreRight |= site.Cell.X >= left + start.Width; }
            Assert.IsTrue(waterLeft && waterRight, "Lake candidates must cover both sides of a central start.");
            Assert.IsTrue(oreLeft && oreRight, "Ore candidates must cover both sides of a central start.");
            int previous = -1; var leftHeights = new System.Collections.Generic.HashSet<int>();
            for (int x = 0; x < left; x++)
            {
                int top = 0;
                for (int y = 39; y >= 0; y--) if (cells[y * width + x].Area == CellArea.Blocked) { top = y + 1; break; }
                if (top >= bottom) leftHeights.Add(top);
                if (previous >= bottom && top >= bottom) Assert.LessOrEqual(Math.Abs(top - previous), 1);
                previous = top;
            }
            Assert.Greater(leftHeights.Count, 1, "The left half must not become one starting plateau.");
        }

        [TestCase(CellArea.Exterior)]
        [TestCase(CellArea.Interior)]
        public void StartingFootprint_PreservesAuthoredAreaAndSupport(CellArea area)
        {
            const int width = 80;
            var start = new TerrainStartFootprint(2, 9, 9, 3, area);
            var profile = TerrainGenerationTestProfiles.Profile(9, 2, 6, 2, 1000, "spring", "ore", 0, 0, 0);
            var result = LocalTerrainGenerator.Generate(61429, "home/start-area", width, 27, profile, start);
            var cells = result.CopyCells();
            int bottom = start.Y + result.StartOffset.Y;
            int left = start.X + result.StartOffset.X;
            for (int x = left; x < left + start.Width; x++)
            {
                Assert.AreEqual(CellArea.Blocked, cells[(bottom - 1) * width + x].Area);
                for (int y = bottom; y < bottom + start.Height; y++)
                    Assert.AreEqual(area, cells[y * width + x].Area);
            }
            Assert.AreEqual(CellArea.Interior, new TerrainStartFootprint(2, 9, 9, 3).Area);
            Assert.Throws<ArgumentException>(() => new TerrainStartFootprint(2, 9, 9, 3, CellArea.Blocked));
        }

        [TestCase(61429)]
        [TestCase(73911)]
        public void Caverns_KeepFoundationsWaterAndRealWalkableAir(int seed)
        {
            const int width = 128, height = 36;
            var start = new TerrainStartFootprint(0, 9, 36, 3);
            var profile = TerrainGenerationTestProfiles.Profile(24, 3, 6, 2, 1000, "spring", "ore", 3, 3, 1, 2,
                new LocalCaveProfile(4, 18, 3, 3));
            var result = LocalTerrainGenerator.Generate(seed, "home/caverns", width, height, profile, start);
            var cells = result.CopyCells();
            CollectionAssert.AreEqual(cells, LocalTerrainGenerator.Generate(seed, "home/caverns", width, height, profile, start).CopyCells());
            for (int x = 0; x < 36; x++)
                for (int y = 21; y < 24; y++) Assert.AreEqual(CellArea.Blocked, cells[y * width + x].Area);
            var volumes = new System.Collections.Generic.HashSet<CellCoord>();
            foreach (var water in result.Lakes) Assert.IsTrue(volumes.Add(water.Cell), "No duplicated liquid cells.");
            foreach (var water in result.Lakes)
                foreach (var n in new[] { new CellCoord(water.Cell.X - 1, water.Cell.Y),
                    new CellCoord(water.Cell.X + 1, water.Cell.Y), new CellCoord(water.Cell.X, water.Cell.Y - 1) })
                    Assert.IsTrue(volumes.Contains(n) || cells[n.Y * width + n.X].Area == CellArea.Blocked, "Retaining rock cannot be carved away.");
            var world = new WorldGridSimulation(width, height, cells,
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(),
                DungeonStory.Tests.WorldContracts.ContractFacilityContent.CompileGases());
            var policy = new DungeonStory.World.Navigation.TraversalPolicy(standingHeightCells: 3);
            int traversable = 0;
            for (int y = 1; y < 20; y++)
                for (int x = 1; x < width - 7; x++)
                {
                    bool dry = true;
                    for (int c = x; c <= x + 6; c++)
                        if (!cells[y * width + c].IsNaturalCavity || volumes.Contains(new CellCoord(c, y))) dry = false;
                    if (dry && world.Navigation.FindPath(new CellCoord(x, y), new CellCoord(x + 6, y), policy).Status == DungeonStory.World.Navigation.PathStatus.Success)
                        traversable++;
                }
            Assert.Greater(traversable, 8, "Natural cave floors need usable body clearance and real navigation paths.");
            var liquid = new DungeonStory.World.Liquids.LiquidSimulation(world.Grid, new DungeonStory.World.Liquids.LiquidDefinition("water", 1000, 1000));
            long total = 0;
            foreach (var water in result.Lakes) { Assert.IsTrue(liquid.TryDeposit(water.Cell, "water", water.Units)); total += water.Units; }
            Assert.AreEqual(total, liquid.TotalUnits);
            for (int step = 0; step < 20; step++) liquid.Step(.1);
            Assert.AreEqual(total, liquid.TotalUnits, "Cave carving must not leak water out of the world.");
            string saved = liquid.CaptureCheckpoint();
            var restored = new DungeonStory.World.Liquids.LiquidSimulation(world.Grid, new DungeonStory.World.Liquids.LiquidDefinition("water", 1000, 1000));
            restored.RestoreCheckpoint(saved);
            Assert.AreEqual(total, restored.TotalUnits);
            foreach (var water in result.Lakes) Assert.AreEqual(water.Units, restored.UnitsAt(water.Cell));
            bool excavated = false;
            for (int y = 1; y < 20 && !excavated; y++)
                for (int x = 2; x < width - 2 && !excavated; x++)
                for (int direction = -1; direction <= 1 && !excavated; direction += 2)
                {
                    int wallX = x + direction;
                    var from = new CellCoord(x, y); var into = new CellCoord(wallX, y);
                    if (!cells[y * width + x].IsNaturalCavity || volumes.Contains(from) || !world.Navigation.CanOccupy(from, policy)) continue;
                    if (cells[(y - 1) * width + wallX].Area != CellArea.Blocked) continue;
                    bool rock = true;
                    for (int h = 0; h < 3; h++) if (cells[(y + h) * width + wallX].Area != CellArea.Blocked) rock = false;
                    if (!rock) continue;
                    Assert.IsFalse(world.Navigation.CanOccupy(into, policy));
                    for (int h = 0; h < 3; h++) Assert.IsTrue(world.TryExcavate(new CellCoord(wallX, y + h), out _, out _));
                    Assert.AreEqual(DungeonStory.World.Navigation.PathStatus.Success, world.Navigation.FindPath(from, into, policy).Status);
                    excavated = true;
                }
            Assert.IsTrue(excavated, "Generated cave walls must connect through the existing excavation command.");
        }

        [Test]
        public void Caverns_RejectInsufficientDepthAndInvalidSettings()
        {
            Assert.Throws<ArgumentException>(() => new LocalCaveProfile(1, 6, 2, 3));
            Assert.Throws<ArgumentException>(() => LocalTerrainGenerator.Generate(1, "home/shallow", 80, 15,
                TerrainGenerationTestProfiles.Profile(9, 3, 6, 2, 1000, "spring", "ore", caves: new LocalCaveProfile(2, 18, 3, 3)),
                new TerrainStartFootprint(0, 9, 36, 3)));
        }
        [TestCase(7, 0)]
        [TestCase(814, 3)]
        [TestCase(-16, 5)]
        public void GeneratedSettlement_HasSupportedDryStartAndFiniteUndergroundLake(int seed, int relief)
        {
            var profile = TerrainGenerationTestProfiles.Profile(9, relief, 6, 2, 1000, "spring", "ore");
            var footprint = new TerrainStartFootprint(0, 9, 36, 3);
            var result = LocalTerrainGenerator.Generate(seed, "home/1/2", 80, 27, profile, footprint);
            var cells = result.CopyCells();
            for (int x = 0; x < 36; x++)
            {
                Assert.AreEqual(CellArea.Interior, cells[9 * 80 + x].Area);
                Assert.AreEqual(CellArea.Blocked, cells[8 * 80 + x].Area);
            }
            long total = 0;
            foreach (var water in result.Lakes)
            {
                Assert.AreEqual(CellArea.Interior, cells[water.Cell.Y * 80 + water.Cell.X].Area);
                Assert.IsTrue(cells[water.Cell.Y * 80 + water.Cell.X].IsNaturalCavity);
                Assert.Less(water.Cell.Y, 9);
                total += water.Units;
            }
            Assert.AreEqual(12000, total);
            Assert.AreEqual(4, result.Sites.Count);
            Assert.Less(result.Sites[0].Cell.Y, 9);
            Assert.AreEqual(CellArea.Blocked, cells[result.Sites[0].Cell.Y * 80 + result.Sites[0].Cell.X].Area);
            var repeat = LocalTerrainGenerator.Generate(seed, "home/1/2", 80, 27, profile, footprint);
            CollectionAssert.AreEqual(cells, repeat.CopyCells());
            cells[0] = default;
            Assert.AreEqual(CellArea.Blocked, result.CopyCells()[0].Area, "Caller buffers cannot mutate the result.");
        }

        [TestCase(7, 0, 0)]
        [TestCase(814, 3, 1)]
        [TestCase(-16, 5, 2)]
        public void DrySurfaceStaysAboveDatumAndSourcesRemainUnderground(int seed,int relief,int springs)
        {
            const int width=100,height=30,surface=12;
            var profile=TerrainGenerationTestProfiles.Profile(surface,relief,6,2,1000,"spring","ore",
                lakeCount:2,oreCount:3,springCount:springs);
            var result=LocalTerrainGenerator.Generate(seed,"home/surface",width,height,profile,
                new TerrainStartFootprint(0,9,36,3));
            var cells=result.CopyCells();
            int previous=-1, rises=0,falls=0,flatRun=0;
            int reliefStart=37;
            for(int x=0;x<width;x++)
            {
                int top=height;
                while(top>0&&cells[(top-1)*width+x].Area!=CellArea.Blocked)top--;
                Assert.That(top,Is.InRange(surface,surface+relief),"column "+x);
                if(previous>=0)Assert.That(Math.Abs(top-previous),Is.LessThanOrEqualTo(1),"connected dry ledges and basin banks");
                if(x>reliefStart && relief>0)
                {
                    if(top>previous)rises++;
                    if(top<previous)falls++;
                    flatRun=top==previous?flatRun+1:0;
                    Assert.That(flatRun,Is.LessThan(6),"unbroken dry plateau at column "+x);
                }
                previous=top;
                for(int y=0;y<surface;y++)
                    if(cells[y*width+x].Area==CellArea.Exterior)Assert.Fail("Dry generation must not expose subsoil");
            }
            if(relief>0)
            {
                Assert.That(rises,Is.GreaterThan(0),"dry terrain must form a hill");
                Assert.That(falls,Is.GreaterThan(0),"dry terrain must descend again after the hill");
            }
            Assert.That(result.Lakes.Count,Is.EqualTo(24));
            foreach(var water in result.Lakes)
                Assert.That(cells[water.Cell.Y*width+water.Cell.X].IsNaturalCavity,Is.True);
            CollectionAssert.AreEqual(cells,LocalTerrainGenerator.Generate(seed,"home/surface",width,height,profile,
                new TerrainStartFootprint(0,9,36,3)).CopyCells());
        }

        [Test]
        public void MultipleLakesAndSites_KeepDistinctVolumesAndIndependentStableKeys()
        {
            var result = LocalTerrainGenerator.Generate(814, "home/multiple", 100, 30,
                TerrainGenerationTestProfiles.Profile(12, 3, 6, 2, 1000, "spring", "ore", lakeCount: 2, oreCount: 3, springCount: 2),
                new TerrainStartFootprint(0, 9, 36, 3));
            var cells = result.CopyCells();
            var water = new System.Collections.Generic.HashSet<CellCoord>(); long units = 0;
            foreach (var lake in result.Lakes) { Assert.IsTrue(water.Add(lake.Cell)); units += lake.Units; }
            Assert.AreEqual(24000, units);
            var keys = new System.Collections.Generic.HashSet<string>();
            int ores = 0, springs = 0;
            foreach (var site in result.Sites)
            {
                Assert.IsTrue(keys.Add(site.InstanceKey));
                Assert.IsFalse(water.Contains(site.Cell));
                if (site.RuleKey == "ore") { ores++; Assert.AreEqual(CellArea.Blocked, cells[site.Cell.Y * 100 + site.Cell.X].Area); }
                else { springs++; Assert.AreEqual(CellArea.Blocked, cells[site.Cell.Y * 100 + site.Cell.X].Area); }
                foreach (var other in result.Sites)
                    if (other.InstanceKey != site.InstanceKey) Assert.GreaterOrEqual(Math.Abs(site.Cell.X - other.Cell.X) + Math.Abs(site.Cell.Y - other.Cell.Y), 3);
            }
            Assert.AreEqual(3, ores); Assert.AreEqual(2, springs);
            Assert.Throws<ArgumentException>(() => LocalTerrainGenerator.Generate(814, "home/crowded", 80, 27,
                TerrainGenerationTestProfiles.Profile(9, 3, 6, 2, 1000, "spring", "ore", lakeCount: 10), new TerrainStartFootprint(0, 9, 36, 3)));
        }

        [Test]
        public void ZeroResourceCounts_KeepTerrainWithoutAddingSitesOrWater()
        {
            var result = LocalTerrainGenerator.Generate(7, "home/empty", 36, 15,
                TerrainGenerationTestProfiles.Profile(9, 3, 6, 2, 1000, "spring", "ore", lakeCount: 0, oreCount: 0, springCount: 0),
                new TerrainStartFootprint(0, 9, 36, 3));
            Assert.IsEmpty(result.Sites); Assert.IsEmpty(result.Lakes);
        }

        [Test]
        public void ExistingDemoDimensions_FitSurfaceReliefAndStartingRoomIndependently()
        {
            var result = LocalTerrainGenerator.Generate(7, "home/demo", 80, 15,
                TerrainGenerationTestProfiles.Profile(9, 3, 6, 2, 1000, "spring", "ore"), new TerrainStartFootprint(0, 9, 36, 3));
            Assert.AreEqual(1200, result.CopyCells().Length);
            Assert.AreEqual(4, result.Sites.Count);
        }

        [TestCase(7, 0, 80, 1, 1)]
        [TestCase(814, 3, 80, 1, 1)]
        [TestCase(-16, 5, 100, 2, 2)]
        public void SurfaceLakes_AreOpenFiniteBasinsSeparateFromUndergroundWaterAndResources(
            int seed, int relief, int width, int surfaceLakes, int springs)
        {
            const int height = 20, surface = 9, lakeWidth = 6, lakeHeight = 2;
            var profile = TerrainGenerationTestProfiles.Profile(surface, relief, lakeWidth, lakeHeight, 1000, "spring", "ore",
                springCount: springs, surfaceLakeCount: surfaceLakes);
            var start = new TerrainStartFootprint(0, surface, 36, 3);
            var result = LocalTerrainGenerator.Generate(seed, "home/surface-lakes", width, height, profile, start);
            var cells = result.CopyCells();
            var water = new System.Collections.Generic.HashSet<CellCoord>();
            var surfaceDepth = new int[width];
            var waterline = new int[width];
            int surfaceCells = 0, undergroundCells = 0;
            foreach (var volume in result.Lakes)
            {
                Assert.IsTrue(water.Add(volume.Cell), "Water volume must not be duplicated.");
                Assert.AreEqual(1000, volume.Units);
                var cell = cells[volume.Cell.Y * width + volume.Cell.X];
                if (cell.Area == CellArea.Interior)
                {
                    undergroundCells++;
                    Assert.IsTrue(cell.IsNaturalCavity);
                    continue;
                }
                surfaceCells++;
                surfaceDepth[volume.Cell.X]++;
                waterline[volume.Cell.X] = Math.Max(waterline[volume.Cell.X], volume.Cell.Y + 1);
                Assert.AreEqual(CellArea.Exterior, cell.Area);
                Assert.Greater(volume.Cell.X, start.Width);
                for (int y = volume.Cell.Y; y < height; y++)
                    Assert.AreEqual(CellArea.Exterior, cells[y * width + volume.Cell.X].Area, "Basin must open to the sky.");
                foreach (var site in result.Sites)
                {
                    Assert.AreNotEqual(volume.Cell, site.Cell);
                    if (site.RuleKey == "spring")
                        Assert.Greater(Math.Abs(volume.Cell.X - site.Cell.X), 1, "Basin must not open into a spring.");
                }
            }
            Assert.AreEqual(lakeWidth * lakeHeight, undergroundCells);
            int basinCells = 0;
            for (int x = 0; x < lakeWidth; x++) basinCells += Math.Min(lakeHeight, Math.Min(x + 1, lakeWidth - x));
            Assert.AreEqual(surfaceLakes * basinCells, surfaceCells);
            int basins = 0;
            for (int x = 1; x < width; x++)
            {
                Assert.LessOrEqual(Math.Abs(SurfaceTop(x) - SurfaceTop(x - 1)), 1,
                    "Natural ground, shore approaches and bowl floor must meet in one-cell steps.");
                if (surfaceDepth[x] == 0 || surfaceDepth[x - 1] != 0) continue;
                basins++;
                int line = waterline[x];
                Assert.AreEqual(line, SurfaceTop(x - 1), "Left land bank must meet the waterline.");
                for (int column = 0; column < lakeWidth; column++)
                {
                    Assert.AreEqual(line, waterline[x + column], "Connected basin has a level water surface.");
                    Assert.AreEqual(Math.Min(lakeHeight, Math.Min(column + 1, lakeWidth - column)), surfaceDepth[x + column],
                        "The shore is shallow and the bowl deepens toward its centre.");
                }
                Assert.AreEqual(line, SurfaceTop(x + lakeWidth), "Right land bank must meet the waterline.");
            }
            Assert.AreEqual(surfaceLakes, basins);
            // Every exposed water edge meets another filled cell or solid ground, so the
            // generated volume stays in its own basin when the existing liquid simulation starts.
            foreach (var volume in result.Lakes)
            {
                if (cells[volume.Cell.Y * width + volume.Cell.X].Area != CellArea.Exterior) continue;
                foreach (var neighbour in new[] { new CellCoord(volume.Cell.X - 1, volume.Cell.Y),
                    new CellCoord(volume.Cell.X + 1, volume.Cell.Y), new CellCoord(volume.Cell.X, volume.Cell.Y - 1) })
                    Assert.IsTrue(water.Contains(neighbour) || cells[neighbour.Y * width + neighbour.X].Area == CellArea.Blocked,
                        "Water needs a closed floor and banks.");
            }
            for (int x = 0; x < start.Width; x++)
            {
                Assert.AreEqual(CellArea.Interior, cells[surface * width + x].Area);
                Assert.AreEqual(CellArea.Blocked, cells[(surface - 1) * width + x].Area);
            }
            CollectionAssert.AreEqual(cells,
                LocalTerrainGenerator.Generate(seed, "home/surface-lakes", width, height, profile, start).CopyCells());

            int SurfaceTop(int x)
            {
                for (int y = height - 1; y >= 0; y--)
                    if (cells[y * width + x].Area == CellArea.Blocked) return y + 1;
                return 0;
            }
        }

        [Test]
        public void NarrowSurfaceLake_KeepsShallowBanksAndFitsSmallValidTerrain()
        {
            var result = LocalTerrainGenerator.Generate(7, "home/narrow", 20, 10,
                TerrainGenerationTestProfiles.Profile(5, 0, 2, 2, 1000, "spring", "ore", lakeCount: 0, oreCount: 0,
                    springCount: 0, surfaceLakeCount: 1), new TerrainStartFootprint(0, 5, 4, 1));
            Assert.AreEqual(2, result.Lakes.Count, "A two-cell-wide bowl has only shallow edge cells.");
            foreach (var volume in result.Lakes)
            {
                Assert.AreEqual(4, volume.Cell.Y);
                Assert.AreEqual(1000, volume.Units);
            }
        }

        [Test]
        public void SurfaceLakes_RejectInsufficientSeparateSpaceAndInvalidDepth()
        {
            Assert.Throws<ArgumentException>(() => LocalTerrainGenerator.Generate(7, "home/small", 48, 20,
                TerrainGenerationTestProfiles.Profile(9, 3, 6, 2, 1000, "spring", "ore", surfaceLakeCount: 1),
                new TerrainStartFootprint(0, 9, 36, 3)));
            Assert.Throws<ArgumentException>(() => LocalTerrainGenerator.Generate(7, "home/deep", 80, 20,
                TerrainGenerationTestProfiles.Profile(9, 3, 6, 9, 1000, "spring", "ore", lakeCount: 0, surfaceLakeCount: 1),
                new TerrainStartFootprint(0, 9, 36, 3)));
        }

        [Test]
        public void InsufficientSpace_RejectsInsteadOfReplacingWithFlatTerrain()
        {
            Assert.Throws<ArgumentException>(() => LocalTerrainGenerator.Generate(1, "home", 40, 27,
                TerrainGenerationTestProfiles.Profile(9, 3, 6, 2, 1000, "spring", "ore"), new TerrainStartFootprint(0, 9, 36, 3)));
        }

        private static LocalTerrainResult FrequencyMap(int seed,int frequency,int size=1,int width=128)
        {
            var settings=TerrainGenerationTestProfiles.Settings(3,frequency,frequency,size,frequency,frequency,frequency,100,100);
            return LocalTerrainGenerator.Generate(seed,"home/frequency",width,36,
                TerrainGenerationTestProfiles.Profile(24,3,6,2,1000,"spring","ore",0,0,0,0,new LocalCaveProfile(1,18,3,3),settings),
                new TerrainStartFootprint(0,9,36,3));
        }
        private static int WaterComponents(LocalTerrainResult map,out double averageWidth)
        {
            var remaining=new System.Collections.Generic.HashSet<CellCoord>();
            foreach(var w in map.Lakes)Assert.That(remaining.Add(w.Cell),Is.True,"Duplicate water cell");
            int count=0,totalWidth=0;var queue=new System.Collections.Generic.Queue<CellCoord>();
            while(remaining.Count>0)
            {
                CellCoord first=default;foreach(var c in remaining){first=c;break;}
                remaining.Remove(first);queue.Enqueue(first);int min=first.X,max=first.X;
                while(queue.Count>0)
                {
                    var c=queue.Dequeue();min=Math.Min(min,c.X);max=Math.Max(max,c.X);
                    foreach(var n in new[]{new CellCoord(c.X-1,c.Y),new CellCoord(c.X+1,c.Y),new CellCoord(c.X,c.Y-1),new CellCoord(c.X,c.Y+1)})
                        if(remaining.Remove(n))queue.Enqueue(n);
                }
                count++;totalWidth+=max-min+1;
            }
            averageWidth=count==0?0:(double)totalWidth/count;return count;
        }
        [Test]
        public void FrequenciesVaryCountsAndWidthsBySeedAndPreserveDeterminismAndRetainingRock()
        {
            var lakeCounts=new System.Collections.Generic.HashSet<int>();var siteCounts=new System.Collections.Generic.HashSet<int>();
            var widths=new System.Collections.Generic.HashSet<double>();int rareTotal=0,commonTotal=0,smallMapSites=0,largeMapSites=0;
            double smallWidths=0,largeWidths=0;
            for(int seed=10;seed<34;seed++)
            {
                var map=FrequencyMap(seed,2);var repeated=FrequencyMap(seed,2);
                CollectionAssert.AreEqual(map.CopyCells(),repeated.CopyCells());
                CollectionAssert.AreEqual(map.Lakes,repeated.Lakes);CollectionAssert.AreEqual(map.Sites,repeated.Sites);
                lakeCounts.Add(WaterComponents(map,out var mean));widths.Add(mean);siteCounts.Add(map.Sites.Count);
                var cells=map.CopyCells();var water=new System.Collections.Generic.HashSet<CellCoord>();foreach(var w in map.Lakes)water.Add(w.Cell);
                bool near=false;
                foreach(var w in map.Lakes)
                {
                    if(cells[w.Cell.Y*128+w.Cell.X].Area==CellArea.Exterior && w.Cell.X<=49)near=true;
                    foreach(var n in new[]{new CellCoord(w.Cell.X-1,w.Cell.Y),new CellCoord(w.Cell.X+1,w.Cell.Y),new CellCoord(w.Cell.X,w.Cell.Y-1)})
                        Assert.That(water.Contains(n)||cells[n.Y*128+n.X].Area==CellArea.Blocked,Is.True,"Uncontained initial water");
                }
                Assert.That(near,Is.True,"Starting shore remains near the dry starting area");
                var firstWater=new CellCoord(128,0);
                foreach(var w in map.Lakes)if(cells[w.Cell.Y*128+w.Cell.X].Area==CellArea.Exterior&&w.Cell.X<firstWater.X)firstWater=w.Cell;
                var gridWorld=new WorldGridSimulation(128,36,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),DungeonStory.Tests.WorldContracts.ContractFacilityContent.CompileGases());
                var bank=new CellCoord(firstWater.X-1,firstWater.Y+1);
                Assert.That(gridWorld.Navigation.FindPath(new CellCoord(36,24),bank,new DungeonStory.World.Navigation.TraversalPolicy(standingHeightCells:3)).Status,
                    Is.EqualTo(DungeonStory.World.Navigation.PathStatus.Success),"Starting party must reach the first dry shore");
                foreach(var site in map.Sites)Assert.That(site.Cell.Y,Is.LessThan(24));
                rareTotal+=FrequencyMap(seed,1).Sites.Count;commonTotal+=FrequencyMap(seed,3).Sites.Count;
                smallMapSites+=map.Sites.Count;largeMapSites+=FrequencyMap(seed,2,1,192).Sites.Count;
                WaterComponents(FrequencyMap(seed,2,0),out var small);WaterComponents(FrequencyMap(seed,2,2),out var large);
                smallWidths+=small;largeWidths+=large;
            }
            Assert.That(lakeCounts.Count,Is.GreaterThan(1));Assert.That(siteCounts.Count,Is.GreaterThan(1));Assert.That(widths.Count,Is.GreaterThan(1));
            Assert.That(commonTotal,Is.GreaterThan(rareTotal));Assert.That(largeMapSites,Is.GreaterThan(smallMapSites));Assert.That(largeWidths,Is.GreaterThan(smallWidths));
            var empty=FrequencyMap(7,0);Assert.That(empty.Sites.Count,Is.Zero);Assert.That(empty.Lakes.Count,Is.Zero);
        }
        [Test]
        public void FrequencyLakeFitsSmallShallowMapsWithoutAnInvalidRandomWidth()
        {
            for(int seed=0;seed<8;seed++)
            {
                var settings=TerrainGenerationTestProfiles.Settings(0,1,0,2,0,0,0,100,100);
                var map=LocalTerrainGenerator.Generate(seed,"small",14,10,
                    TerrainGenerationTestProfiles.Profile(5,0,2,2,1000,"spring","ore",0,0,0,0,null,settings),new TerrainStartFootprint(0,5,4,1));
                Assert.That(map.Lakes.Count,Is.GreaterThan(0));
            }
        }
    }
}
