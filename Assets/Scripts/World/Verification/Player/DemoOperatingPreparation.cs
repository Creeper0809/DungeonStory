#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    // Controlled population and physical shipments for the actual Demo world, using normal work commands.
    public sealed class DemoOperatingPreparation
    {
        private readonly GridWorldBehaviour host;
        private readonly string output;
        private readonly List<string> kitchens = new();
        private readonly List<string> projects = new();
        private readonly List<string> log = new();
        private readonly List<string> beds = new();
        private readonly List<string> tables = new();
        private readonly List<string> basins = new();
        public IReadOnlyList<string> Kitchens => kitchens.AsReadOnly();
        public string[] Residents { get; private set; }
        public CellCoord Entry { get; private set; }
        public CellCoord RaidEntry => Entry;
        public CellCoord RaidGoal { get; private set; }

        public DemoOperatingPreparation(GridWorldBehaviour host, string output)
        { this.host = host ? host : throw new ArgumentNullException(nameof(host)); this.output = output ?? throw new ArgumentNullException(nameof(output)); }

        // Resume the actual completed construction checkpoint without replaying its history.
        public IEnumerator OpenConstructedDungeon()
        {
            Directory.CreateDirectory(output);
            host.SetSimulationSpeed(0);
            var world = host.World;
            var residents = new List<string>();
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots) residents.Add(worker.Id);
            Require(residents.Count == 100, "Opening checkpoint must retain all 100 residents.");
            Residents = residents.ToArray(); Entry = new CellCoord(0, 9);
            foreach (var facility in world.Facilities.Snapshots)
                if (facility.Definition.Id == "restaurant-kitchen") kitchens.Add(facility.Id);
            kitchens.Sort(StringComparer.Ordinal);
            Require(kitchens.Count == 6, "Opening requires six constructed kitchens.");
            Require(world.Facilities.TryGetSnapshot(kitchens[0], out var firstKitchen), "Opening kitchen missing");
            RaidGoal = firstKitchen.Cell;
            foreach (string kitchen in kitchens)
            {
                Require(world.Facilities.TryRequestStock(kitchen, "survival:preserved_food", 20), "Kitchen food target rejected");
                Require(world.Facilities.TryRequestStock(kitchen, "drinking-water", 4), "Kitchen water target rejected");
                Require(world.Shops.TrySetMenuPrice(kitchen, "stew", 5) && world.Shops.TrySetMenuPrice(kitchen, "ration-plate", 3), "Kitchen prices rejected");
            }
            Require(world.TryAddTraversalLink(new TraversalLink("demo-disposal-service", new CellCoord(60, 11), new CellCoord(60, 12), TraversalKind.Stairs, 100), out var stairFailure), stairFailure.ToString());
            foreach (var placement in new[] { ("demo-disposal-west", new CellCoord(26, 9)), ("demo-disposal-east", new CellCoord(60, 11)) })
                Require(world.Construction.TryStart(placement.Item1, "food-disposal", placement.Item2, 0, out var failure), "Disposal construction: " + failure);
            for (int i = 0; i < Residents.Length; i++)
                Require(world.Residents.TrySetWorkPriority(Residents[i], i < 20 ? ResidentWorkKinds.Cooking : ResidentWorkKinds.Hauling, 1), "Opening work priority rejected");
            int ticks = 0;
            while (true)
            {
                int ready = 0, waste = 0, food = 0;
                foreach (string kitchen in kitchens)
                {
                    world.Facilities.TryGetSnapshot(kitchen, out var facility);
                    int spoiled = facility.Inventory.SpoiledCount("survival:preserved_food");
                    int usable = facility.Inventory.UsableCount("survival:preserved_food");
                    waste += spoiled; food += usable;
                    if (spoiled == 0 && usable >= 20) ready++;
                }
                if (ticks % 120 == 0) Record("Opening cleanup: ticks=" + ticks + "; ready kitchens=" + ready + "; fresh=" + food + "; spoiled=" + waste);
                bool disposalOperating = world.Facilities.TryGetSnapshot("demo-disposal-west", out var westDisposal)
                    && world.Facilities.TryGetSnapshot("demo-disposal-east", out var eastDisposal)
                    && westDisposal.DisposedUnits + eastDisposal.DisposedUnits > 0;
                // Opening requires ingredients for the requested hundred real orders.
                // Ongoing resident meals need not leave every kitchen exactly at its target.
                if (food >= 100 && disposalOperating) break;
                Require(ticks < 2400, "Opening cleanup/restocking stalled; preserve real waste and inventories.");
                world.Tick(.25, host.EnvironmentInputs);
                if (++ticks % 8 == 0) yield return null;
            }
            Record("Prepared from actual construction checkpoint: 100 residents, six kitchens, ingredients for 100 guest meals; disposal and replenishment operating. Remaining waste and original injuries preserved.");
        }

        public IEnumerator Run()
        {
            Directory.CreateDirectory(output);
            host.SetSimulationSpeed(0);
            var world = host.World ?? throw new InvalidOperationException("Demo world has not started.");
            var original = new List<string>();
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots) original.Add(worker.Id);
            Require(original.Count == 6, "Expected the actual six-resident Demo start; got " + original.Count);
            Entry = new CellCoord(0, 9);
            Require(world.Navigation.CanOccupy(Entry, new TraversalPolicy()), "The actual Demo surface entrance (0,9) is not traversable.");
            Record("Actual Demo terrain preserved; originals=" + string.Join(",", original) + "; grid=" + world.Grid.Width + "x" + world.Grid.Height);
            Require(world.Grid.Width == 80 && world.Grid.Height == 15, "Preparation expects the current 80x15 Demo.");
            var scaffoldRows = new List<int>();
            var scaffoldLinks = new List<string>();
            var drainage = new List<string>();
            var issued = new List<string>();
            foreach (var worn in world.EquipmentQuery.ReadLoadout(original[0])) issued.Add(worn.Definition.Item);
            Record("Staged growth: six original residents prepare services, then twenty build the dungeon, then the population reaches one hundred.");
            var protectedWater = new HashSet<CellCoord>();
            if (world.Liquids != null)
                foreach (var cell in world.Liquids.OccupiedCells)
                    if (world.Liquids.DepthAt(cell) > .1f) protectedWater.Add(cell);
            var springBanks = new List<CellCoord>();
            foreach (var site in world.NaturalResourceSites) if (site.EmitsLiquid)
            {
                protectedWater.Add(site.Cell);
                // Preserve the original dry ledges, not only the emitting cell. A retaining
                // wall across that ledge would remove the actual drinking/washing approach.
                foreach (int dx in new[] { -1, 1 })
                {
                    var bank = new CellCoord(site.Cell.X + dx, site.Cell.Y + 1);
                    protectedWater.Add(bank); springBanks.Add(bank);
                }
            }
            var waterVolumes = new HashSet<CellCoord>(protectedWater);
            foreach (var cell in waterVolumes)
                if (cell.Y < 9)
                {
                    int floor = cell.Y / 3 * 3;
                    for (int h = 0; h < 3; h++) protectedWater.Add(new CellCoord(cell.X, floor + h));
                }
            var waterEdges = new List<BoundaryEdit>();
            foreach (var cell in protectedWater)
            {
                if (!protectedWater.Contains(new CellCoord(cell.X - 1, cell.Y))) waterEdges.Add(new BoundaryEdit(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                if (!protectedWater.Contains(new CellCoord(cell.X + 1, cell.Y))) waterEdges.Add(new BoundaryEdit(new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                if (!protectedWater.Contains(new CellCoord(cell.X, cell.Y - 1))) waterEdges.Add(new BoundaryEdit(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                if (!protectedWater.Contains(new CellCoord(cell.X, cell.Y + 1))) waterEdges.Add(new BoundaryEdit(new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            Require(world.TryChangeBoundaries(waterEdges, out _, out var waterFailure), "Preserve natural water: " + waterFailure);
            Record("Preserved natural water/source cells=" + protectedWater.Count + " behind physical water-tight boundaries; no liquid removed or pumped.");
            var upperEdges = new List<BoundaryEdit>();
            AddStory(12, upperEdges);
            // The eastern bank is lower than the original floor. The gallery stair needs
            // an actual supported landing; an air cell is never a valid route endpoint.
            for (int x = 37; x <= 39; x++) upperEdges.Add(new BoundaryEdit(new BoundaryCoord(x, 9, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            for (int x = 0; x < 80; x++) upperEdges.Add(new BoundaryEdit(new BoundaryCoord(x, 15, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            Require(world.TryChangeBoundaries(upperEdges, out _, out var upperFailure), "Upper story: " + upperFailure);
            AddStair(0, 9, 12);
            AddStair(39, 9, 12);
            foreach (var bank in springBanks)
                if (bank.Y == 8) AddStair(bank.X, bank.Y, 9);
            // The original surface floor ends at x=36. Enter natural rock at the open eastern bank,
            // rather than attempting diagonal excavation through the original floor.
            foreach (int y in new[] { 0, 3, 6 }) AddStair(39, y, y + 3);
            foreach (int y in new[] { 0, 3 }) AddStair(78, y, y + 3);
            string supply = "demo-growth-materials";
            bool supplied = false;
            for (int x = 0; x < 79 && !supplied; x++)
                if (world.Construction.TryAddSupply(supply, new CellCoord(x, 9), 4096, out _)) supplied = true;
            Require(supplied, "No unoccupied surface cell accepted the physical construction stockpile.");
            foreach (var shipment in new[] { ("wood", 1000), ("stone", 200), ("ration-plate", 1000), ("drinking-water", 1000), ("survival:preserved_food", 500) })
            {
                Require(world.Construction.TryDepositSupply(supply, shipment.Item1, shipment.Item2), "Finite shipment rejected: " + shipment.Item1);
                Record("Physical input " + supply + ": " + shipment.Item1 + "=" + shipment.Item2);
            }
            // Existing drainage facilities collect wastewater in a finite isolated basin.
            var serviceDeck = new List<BoundaryEdit>();
            for (int x = 0; x < 80; x++) serviceDeck.Add(new BoundaryEdit(new BoundaryCoord(x, 11, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            serviceDeck.Add(new BoundaryEdit(new BoundaryCoord(75, 11, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            serviceDeck.Add(new BoundaryEdit(new BoundaryCoord(80, 11, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Require(world.TryChangeBoundaries(serviceDeck, out _, out var deckFailure), "Sanitation maintenance deck: " + deckFailure);
            AddStair(0, 11, 12); AddStair(39, 11, 12);
            // Existing residents get hygiene and drinking service before any distant expansion.
            Stock("demo-commons", "ration-plate", 12);
            Stock("demo-commons", "drinking-water", 12);
            for (int i = 0; i < 2; i++)
            {
                StartToilet("surface-toilet", i);
                basins.Add(Start("surface-basin", i, "washbasin", 12));
            }
            var surfaceBuilding = Build("original floor hygiene"); while (surfaceBuilding.MoveNext()) yield return surfaceBuilding.Current;
            ActivateDrainage();
            foreach (string basin in basins) SupplyBasin(basin);
            Record("Original floor has two completed toilets and two washbasins with 24 drinking-water each before upper work.");
            AddWorkStock(12);
            Grow(20);
            var upperMining = Mine(12, 14); while (upperMining.MoveNext()) yield return upperMining.Current;
            // Keep the eventual entrance turrets' footprints free, but build all care services first.
            kitchens.Add(Start("kitchen", kitchens.Count, "restaurant-kitchen", 12));
            for (int i = 0; i < 6; i++) tables.Add(Start("table", tables.Count, "commons-table", 12));
            for (int i = 0; i < 2; i++)
            {
                StartToilet("toilet", i);
                basins.Add(Start("basin", i, "washbasin", 12));
            }
            for (int i = 0; i < 4; i++) beds.Add(Start("bed", beds.Count, "bed", 12));
            var earlyUpper = Build("upper first six tables and hygiene"); while (earlyUpper.MoveNext()) yield return earlyUpper.Current;
            ActivateDrainage();
            foreach (var table in tables) { Stock(table, "ration-plate", 10); Stock(table, "drinking-water", 10); }
            foreach (string basin in basins) SupplyBasin(basin);
            Grow(20);
            for (int i = 0; i < 2; i++) kitchens.Add(Start("kitchen", kitchens.Count, "restaurant-kitchen", 12));
            for (int i = 0; i < 6; i++) tables.Add(Start("table", tables.Count, "commons-table", 12));
            var upperBuilding = Build("remaining upper services"); while (upperBuilding.MoveNext()) yield return upperBuilding.Current;
            foreach (var table in tables) { Stock(table, "ration-plate", 10); Stock(table, "drinking-water", 10); }
            Record("Twenty-resident stage: upper 72 seats and four additional beds operational; original-floor hygiene retained.");
            for (int i = 0; i < 2; i++)
            {
                StartToilet("toilet", 7 + i, 60);
                basins.Add(Start("basin", 7 + i, "washbasin", 12, 60));
            }
            StartAt("sanitation-power", "generator", 75, 12);
            StartAt("sanitation-outlet", "drainage-outlet", 78, 12);
            for (int x = 3; x <= 77; x++) StartAt("sewage-pipe-" + x, "pipe", x, 12);
            for (int x = 3; x < 75; x++) StartAt("sanitation-wire-" + x, "wire", x, 12);
            var sanitationBuilding = Build("wastewater collection network"); while (sanitationBuilding.MoveNext()) yield return sanitationBuilding.Current;
            ActivateDrainage();
            foreach (string basin in basins) SupplyBasin(basin);
            const string bankStock = "demo-growth-bank-stock";
            Require(world.Construction.TryAddSupply(bankStock, new CellCoord(39, 9), 8192, out var bankStockFailure), bankStockFailure);
            foreach (var input in new[] { ("wood", 200), ("stone", 100), ("ration-plate", 1000), ("drinking-water", 4000), ("survival:preserved_food", 500) })
            {
                Require(world.Construction.TryDepositSupply(bankStock, input.Item1, input.Item2), "Excavation camp shipment: " + input.Item1);
                Record("Physical input " + bankStock + ": " + input.Item1 + "=" + input.Item2);
            }

            foreach (int y in new[] { 7 })
            {
                var lowerMining = Mine(y, 8); while (lowerMining.MoveNext()) yield return lowerMining.Current;
                var lowerEdges = new List<BoundaryEdit>(); AddStory(y, lowerEdges);
                if (y < 6) foreach (int x in new[] { 40, 78 })
                    lowerEdges.Add(new BoundaryEdit(new BoundaryCoord(x, y + 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                Require(world.TryChangeBoundaries(lowerEdges, out _, out var lowerFailure), "Lower story " + y + ": " + lowerFailure);
                if (y == 7)
                {
                    Require(world.TryAddTraversalLink(new TraversalLink("demo-growth-west-bank", new CellCoord(37, 9), new CellCoord(36, 7), TraversalKind.Stairs, 320), out var westFailure), westFailure.ToString());
                    Require(world.TryAddTraversalLink(new TraversalLink("demo-growth-east-bank", new CellCoord(39, 9), new CellCoord(41, 7), TraversalKind.Stairs, 360), out var eastFailure), eastFailure.ToString());
                }
                AddWorkStock(y);
                AddRestaurant(y);
                for (int i = 0; i < 12; i++) beds.Add(Start("bed", beds.Count, "bed", y));
                var lowerBuilding = Build("lower story " + y); while (lowerBuilding.MoveNext()) yield return lowerBuilding.Current;
                ActivateDrainage();
                int clearTicks = 0;
                while (ScaffoldOccupied())
                {
                    Require(clearTicks++ < 2400, "Workers did not leave the temporary excavation platforms.");
                    world.Tick(.25, host.EnvironmentInputs);
                    if (clearTicks % 8 == 0) yield return null;
                }
                var dismantle = new List<BoundaryEdit>();
                foreach (int row in scaffoldRows) for (int x = 0; x < 80; x++)
                    if (!protectedWater.Contains(new CellCoord(x, row)))
                        dismantle.Add(new BoundaryEdit(new BoundaryCoord(x, row, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Open)));
                Require(world.TryChangeBoundaries(dismantle, out _, out var scaffoldFailure), "Remove empty platforms: " + scaffoldFailure);
                foreach (string id in scaffoldLinks) Require(world.TryRemoveTraversalLink(id, out _), "Remove temporary stair: " + id);
                scaffoldRows.Clear(); scaffoldLinks.Clear();
                foreach (var table in tables) { Stock(table, "ration-plate", 10); Stock(table, "drinking-water", 10); }
            }
            var shaftLandings = new List<BoundaryEdit>();
            foreach (int y in new[] { 3, 6 }) foreach (int x in new[] { 40, 78 }) shaftLandings.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            Require(world.TryChangeBoundaries(shaftLandings, out _, out var landingFailure), "Close completed excavation landings: " + landingFailure);
            foreach (string basin in basins) SupplyBasin(basin);
            // Defense is an independent final construction stage, after the care infrastructure works.
            Start("defense", 0, "watch-turret", 12);
            Start("defense", 1, "burst-turret", 12);
            for (int i = 0; i < 6; i++) Start("prison", i, "prison-workshop");
            var defenseBuilding = Build("final defenses"); while (defenseBuilding.MoveNext()) yield return defenseBuilding.Current;
            Record("Normal construction completed: 20 tables/120 shared seats, 6 kitchens, 16 added beds/22 including originals, 6 toilets, 6 washbasins, 2 turrets, 6 prison workshops/12 custody spaces.");
            Grow(100);
            Residents = original.ToArray();
            Require(world.Construction.TryDepositSupply(bankStock, "survival:preserved_food", 500), "Fresh restaurant delivery rejected");
            Record("Physical input " + bankStock + ": fresh survival:preserved_food=500 before opening; earlier spoiled lots preserved.");

            foreach (var kitchen in kitchens)
            {
                Stock(kitchen, "survival:preserved_food", 20);
                Stock(kitchen, "drinking-water", 10);
                Require(world.Shops.TrySetMenuPrice(kitchen, "stew", 5) && world.Shops.TrySetMenuPrice(kitchen, "ration-plate", 3), "Kitchen menus rejected at " + kitchen);
            }
            // Finite ready meals support the residents while the measured restaurant produces guest meals.
            foreach (var table in tables) { Stock(table, "ration-plate", 10); Stock(table, "drinking-water", 10); }
            for (int i = 0; i < 20; i++)
                Require(world.Residents.TrySetWorkPriority(Residents[i], ResidentWorkKinds.Cooking, 1), "Cooking priority rejected for " + Residents[i]);
            Require(world.Facilities.TryGetSnapshot(kitchens[0], out var firstKitchen), "Upper entrance kitchen missing");
            RaidGoal = firstKitchen.Cell;
            Record("Prepared: residents=100; guest seats=120 shared with residents; additional sleep capacity=16 plus original6 (shared beds); finite food/water only.");
            File.WriteAllLines(Path.Combine(output, "demo-preparation.txt"), log);

            void StartAt(string role, string definition, int x, int y, int rotation = 0)
            {
                string id = "demo-growth-" + role;
                Require(world.Construction.TryStart(id, definition, new CellCoord(x, y), rotation, out var why), "Sanitation " + id + ": " + why);
                projects.Add(id);
            }
            void StartToilet(string role, int number, int minimumX = 1)
            {
                string id = Start(role, number, "toilet", 12, minimumX);
                var cell = default(CellCoord);
                foreach (var site in world.Construction.SiteSnapshots) if (site.Id == id) { cell = site.Cell; break; }
                string pump = "pump-" + cell.X;
                AddStair(cell.X, 11, 12);
                Require(world.Navigation.FindPath(Entry, new CellCoord(cell.X, 11), new TraversalPolicy()).Status == PathStatus.Success,
                    "Pump service deck is unreachable at " + cell.X);
                StartAt(pump, "drainage-pump", cell.X, 11, 1);
                drainage.Add("demo-growth-" + pump);
            }
            void ActivateDrainage()
            {
                foreach (var id in drainage) Require(world.Facilities.TrySetDrainageLevels(id, .001, 0), "Drainage thresholds: " + id);
                Record("Active wastewater pumps=" + drainage.Count + "; isolated finite receiver=(75..79,11), capacity=5000; no wastewater removed.");
            }

            void Grow(int count)
            {
                while (original.Count < count)
                {
                    string id = "demo-growth-resident-" + original.Count;
                    Require(world.Construction.Workforce.TryAdd(id, Entry, 12) && world.Residents.TryEnroll(id), "Population staging rejected " + id);
                    Require(world.TryGrantStartingEquipmentForSetup(id, issued), "New arrival equipment rejected " + id);
                    original.Add(id);
                }
                Record("Staged residents=" + original.Count + "; original loadout issued as actual equipment: " + string.Join(",", issued));
            }
            void AddWorkStock(int y)
            {
                // Physical finite stores beside the work area keep the actual haul and
                // emergency-care route local. These are counted inputs, never refill callbacks.
                foreach (int x in new[] { 0, 39, y < 9 ? 78 : 79 })
                {
                    var cell = new CellCoord(x, y);
                    if (protectedWater.Contains(cell)) continue;
                    string id = "demo-growth-stock-" + x + "-" + y;
                    Require(world.Construction.TryAddSupply(id, cell, 2048, out var reason), "Local work stock rejected: " + reason);
                    foreach (var input in new[] { ("wood", 100), ("stone", 30), ("ration-plate", 300), ("drinking-water", 500), ("survival:preserved_food", 100) })
                    {
                        Require(world.Construction.TryDepositSupply(id, input.Item1, input.Item2), "Local finite input rejected: " + id);
                        Record("Physical input " + id + ": " + input.Item1 + "=" + input.Item2);
                    }
                }
            }
            void AddStory(int y, List<BoundaryEdit> edges)
            {
                for (int x = 0; x < 80; x++)
                    if (!((x == 40 || x == 78) && (y == 3 || y == 6))) edges.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                for (int h = 0; h < 3; h++)
                {
                    edges.Add(new BoundaryEdit(new BoundaryCoord(0, y + h, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                    edges.Add(new BoundaryEdit(new BoundaryCoord(80, y + h, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                }
            }
            void AddStair(int x, int from, int to) => Require(world.TryAddTraversalLink(new TraversalLink("demo-growth-stairs-" + x + "-" + from + "-" + to,
                new CellCoord(x, from), new CellCoord(x, to), TraversalKind.Stairs, 300), out var failure), "Actual bank stairs: " + failure);
            void AddRestaurant(int y)
            {
                int rightBank = 1;
                foreach (var water in protectedWater) if (water.Y >= y && water.Y < y + 3) rightBank = Math.Max(rightBank, water.X + 1);
                for (int i = 0; i < 3; i++) kitchens.Add(Start("kitchen", kitchens.Count, "restaurant-kitchen", y, i == 2 ? rightBank : 1));
                for (int i = 0; i < 8; i++) tables.Add(Start("table", tables.Count, "commons-table", y, i >= 4 ? rightBank : 1));
            }
            bool ScaffoldOccupied()
            {
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    if (scaffoldRows.Contains(worker.Cell.Y) || worker.NextCell.HasValue && scaffoldRows.Contains(worker.NextCell.Value.Y)) return true;
                foreach (var customer in world.Shops.Customers)
                    if (scaffoldRows.Contains(customer.Cell.Y)) return true;
                return false;
            }
            IEnumerator Mine(int bottom, int top)
            {
                foreach (var id in original) Require(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Harvesting, 1), "Mining priority rejected: " + id);
                // Excavate top down. Removing the supporting lower rows first leaves
                // roof rock beyond the residents' actual reach; a broad harvest order is not a shaft.
                for (int row = top; row >= bottom; row--)
                {
                    // Install descent access before excavation. A cleared shaft must be
                    // reachable without relying on a tired miner's ability to jump.
                    if (row < top && scaffoldRows.Count > 0) foreach (int x in new[] { 36, 41 })
                    {
                        // The eastern shaft passes over an existing lake cavity. Its
                        // next landing needs a floor even before the surrounding rock is cut.
                        Require(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(x, row, BoundaryAxis.Horizontal),
                            new CellBoundary(BoundaryKind.Floor)) }, out _, out var landingError), "Excavation landing: " + landingError);
                        string id = "demo-excavation-descent-" + x + "-" + row;
                        Require(world.TryAddTraversalLink(new TraversalLink(id, new CellCoord(x, row),
                            new CellCoord(x == 36 ? 35 : 42, row + 1), TraversalKind.Stairs, 150), out var descentFailure), descentFailure.ToString());
                        scaffoldLinks.Add(id);
                    }
                    var cells = new List<CellCoord>();
                    foreach (var node in world.Construction.Ground.NodeSnapshots)
                        if (node.ExcavatesTerrain && node.Cell.X <= 78 && node.Cell.Y == row && !protectedWater.Contains(node.Cell))
                        {
                            Require(world.Construction.Ground.TryOrderHarvest(node.Cell, node.Units), "Excavation order rejected at " + node.Cell);
                            cells.Add(node.Cell);
                        }
                    Record("Ordered actual excavation row=" + row + "; rock cells=" + cells.Count);
                    int ticks = 0, lastProgress = 0, previousRemaining = cells.Count;
                    var supported = new HashSet<CellCoord>();
                    bool serviceStair = false, eastServiceStair = false;
                    double previousPartial = 0;
                    // Bound a per-cell round trip across the actual map plus care/work,
                    // retaining the independent ten-minute no-progress failure above.
                    int maximumTicks = Math.Max(2400, cells.Count * (2 * (world.Grid.Width + world.Grid.Height) + 60) * 4);
                    while (FirstRock(world, cells) != "none")
                    {
                        Require(ticks < maximumTicks && ticks - lastProgress < 2400, "Excavation row " + row + " stalled or exceeded its per-cell work/travel budget; remaining=" + FirstRock(world, cells));
                        world.Tick(.25, host.EnvironmentInputs);
                        if (++ticks % 120 == 0)
                        {
                            int remaining = 0;
                            double partial = 0;
                            var landingFloors = new List<BoundaryEdit>();
                            foreach (var cell in cells)
                            {
                                if (world.Construction.Ground.TryReadNode(cell, out var node)) { remaining++; partial += node.Units; }
                                else if (row == bottom && supported.Add(cell))
                                    landingFloors.Add(new BoundaryEdit(new BoundaryCoord(cell.X, row, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                            }
                            // The original lake leaves an air cavity below part of this
                            // row. Extend the actual floor as excavation advances across it.
                            if (landingFloors.Count > 0)
                                Require(world.TryChangeBoundaries(landingFloors, out _, out var supportFailure), "Excavation floor extension: " + supportFailure);
                            if (row == bottom && supported.Contains(new CellCoord(19, row)) && !serviceStair)
                            {
                                Require(world.TryAddTraversalLink(new TraversalLink("demo-growth-west-service-stair", new CellCoord(19, row),
                                    new CellCoord(19, 9), TraversalKind.Stairs, (9-row)*100), out var serviceFailure), serviceFailure.ToString());
                                serviceStair = true;
                            }
                            if (row == bottom && supported.Contains(new CellCoord(60, row)) && !eastServiceStair)
                            {
                                Require(world.TryAddTraversalLink(new TraversalLink("demo-growth-east-service-stair", new CellCoord(60, row),
                                    new CellCoord(60, 12), TraversalKind.Stairs, (12-row)*100), out var eastServiceFailure), eastServiceFailure.ToString());
                                eastServiceStair = true;
                            }
                            if (remaining < previousRemaining || partial != previousPartial) { lastProgress = ticks; previousRemaining = remaining; previousPartial = partial; }
                            Record("Excavation row=" + row + "; ticks=" + ticks + "; remaining=" + remaining + "; first=" + FirstRock(world, cells));
                        }
                        if (ticks % 8 == 0) yield return null;
                    }
                    Record("Excavation completed row=" + row + "; ticks=" + ticks);
                    if (cells.Count > 0)
                    {
                        var platforms = new List<BoundaryEdit>();
                        for (int x = 0; x < 80; x++)
                            if (!protectedWater.Contains(new CellCoord(x, row)) && (row == bottom || x != 36 && x != 41))
                                platforms.Add(new BoundaryEdit(new BoundaryCoord(x, row, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                        if (scaffoldRows.Count > 0) foreach (int x in new[] { 36, 41 })
                            platforms.Add(new BoundaryEdit(new BoundaryCoord(x, row + 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                        Require(world.TryChangeBoundaries(platforms, out _, out var platformFailure), "Excavation platforms: " + platformFailure);
                        if (row > bottom) scaffoldRows.Add(row);
                        foreach (int x in new[] { 35, 42 })
                        {
                            string id = "demo-excavation-stair-" + x + "-" + row;
                            Require(world.TryAddTraversalLink(new TraversalLink(id, new CellCoord(x, row), new CellCoord(x == 42 && row == top ? 39 : x, row + 1), TraversalKind.Stairs, x == 42 && row == top ? 320 : 100), out var stairFailure), stairFailure.ToString());
                            scaffoldLinks.Add(id);
                        }
                    }
                }
                foreach (var id in original) Require(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Harvesting, 2), "Mining priority restoration rejected: " + id);
            }
            IEnumerator Build(string stage)
            {
                int ticks = 0, completed = -1, delivered = -1, lastProgress = 0, pending = 0;
                foreach (string id in projects) if (!world.Facilities.TryGetSnapshot(id, out _)) pending++;
                // The plumbing stage contains 147 individual segments, unlike a small
                // furniture stage. Allow the same work/travel budget per queued project.
                int maximumTicks = Math.Max(4800, pending * 240);
                double work = -1;
                while (!Complete(world))
                {
                    int currentCompleted = 0, currentDelivered = 0;
                    double currentWork = 0;
                    foreach (string id in projects) if (world.Facilities.TryGetSnapshot(id, out _)) currentCompleted++;
                    foreach (var site in world.Construction.SiteSnapshots)
                    { currentDelivered += site.Delivered.CountedTotal; currentWork += site.WorkDone; }
                    if (currentCompleted != completed || currentDelivered != delivered || currentWork != work)
                    { completed = currentCompleted; delivered = currentDelivered; work = currentWork; lastProgress = ticks; }
                    Require(ticks < maximumTicks && ticks - lastProgress < 2400,
                        stage + " construction stalled or exceeded its per-project budget; first incomplete=" + FirstIncomplete(world));
                    world.Tick(.25, host.EnvironmentInputs);
                    if (++ticks % 120 == 0) Record(stage + ": ticks=" + ticks + "; completed=" + completed + "; delivered=" + delivered + "; work=" + work + "; residents=" + world.Construction.Workforce.WorkerSnapshots.Count + "; raid=" + world.Defense.RaidInProgress + "; firstIncomplete=" + FirstIncomplete(world));
                    if (ticks % 8 == 0) yield return null;
                }
                Record(stage + " completed; ticks=" + ticks);
            }
            string Start(string role, int number, string definition, int row = -1, int minimumX = 1)
            {
                string id = "demo-growth-" + role + "-" + number;
                string last = "No free expansion footprint";
                foreach (int y in new[] { 12, 9, 7, 6, 3, 0 })
                {
                if (row >= 0 && y != row || row < 0 && y == 9) continue;
                for (int x = minimumX; x < 79; x++)
                {
                    int width = definition is "toilet" or "washbasin" or "watch-turret" or "burst-turret" or "prison-workshop" ? 1 : 3;
                    bool touchesWater = false;
                    foreach (var water in protectedWater)
                        if (water.Y >= y && water.Y < y + 3 && water.X >= x && water.X < x + width) { touchesWater = true; break; }
                    if (y == 12 && (x + width > 75 || role != "defense" && x < 3)) continue;
                    if (y == 9 && x > 35) continue;
                    if (touchesWater || x <= 39 && x + width > 39 || (y == 3 || y == 6) && (x <= 40 && x + width > 40 || x <= 78 && x + width > 78)) continue;
                    if (world.Construction.TryStart(id, definition, new CellCoord(x, y), 0, out last))
                    { projects.Add(id); return id; }
                }
                }
                throw new InvalidOperationException("Cannot construct " + id + "/" + definition + ": " + last);
            }
            void SupplyBasin(string basin)
            {
                Require(world.Facilities.TryRequestStock(basin, "drinking-water", 24), "Basin water target rejected: " + basin);
                Stock(basin, "drinking-water", 24);
                Record("Basin replenishment target " + basin + ": drinking-water=24");
            }
            void Stock(string id, string item, int count)
            {
                Require(world.Facilities.TryGetSnapshot(id, out var facility), "Shipment destination missing: " + id);
                Require(world.Facilities.TryRequestStock(id, item, count), "Service stock target rejected: " + id + "/" + item);
                int added = Math.Max(0, count - facility.Inventory.Count(item));
                if (added == 0) return;
                Require(world.Facilities.TryDepositItem(id, item, added), "Physical shipment rejected: " + id + "/" + item + " x" + added);
                Record("Physical input " + id + ": " + item + "=" + added);
            }
        }

        private static string FirstRock(GridWorld world, List<CellCoord> cells)
        { foreach (var cell in cells) if (world.Construction.Ground.TryReadNode(cell, out _)) return cell.ToString(); return "none"; }
        private bool Complete(GridWorld world) { foreach (string id in projects) if (!world.Facilities.TryGetSnapshot(id, out _)) return false; return true; }
        private string FirstIncomplete(GridWorld world) { foreach (string id in projects) if (!world.Facilities.TryGetSnapshot(id, out _)) return id; return "none"; }
        private void Record(string text) { log.Add(text); File.WriteAllLines(Path.Combine(output, "demo-preparation.txt"), log); }
        private static void Require(bool condition, string failure) { if (!condition) throw new InvalidOperationException(failure); }
    }
}
#endif

