#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class HarnessSingleSnapshotVerifier
{
    internal static JObject VerifyExactSnapshots(IWorldItemStackRuntime actualItems)
    {
        var fixture = new Fixture();
        for (int index = 0; index < 6; index++)
        {
            var row = Record(index, index == 5 ? Other : Item, index == 4 ? 0 : 2,
                WorldItemStackState.FacilityBuffer, "equipment-repair:qa");
            row.itemInstanceId = "instance:" + index;
            fixture.Repository.Records.Add(row);
            fixture.Repository.RecordsById.Add(row.stackId, row);
        }
        var native = DispatchProxy.Create<IWorldItemStackRuntime, ExactSnapshotReadProxy>();
        var port = (ExactSnapshotReadProxy)(object)native;
        port.ReadAll = fixture.Query.GetAllStacks;
        port.ReadExact = fixture.Query.GetStackSnapshot;
        port.ReadFiltered = fixture.Query.GetFilteredSnapshots;
        var legacy = LegacyRuntime(native);
        int comparisons = 0;
        foreach (string id in new[] { "qa:single:0", "qa:single:4", "missing", "QA:single:0", "", null })
        {
            Require(View(WorldItemSnapshotLookup.FindByStackId(native, id))
                == View(WorldItemSnapshotLookup.FindByStackId(legacy, id)), "Exact live stack selection changed.");
            comparisons++;
        }
        foreach (string id in new[] { "instance:1", "instance:4", "missing" })
            Require(View(WorldItemSnapshotLookup.FindByItemInstanceId(native, id))
                == View(WorldItemSnapshotLookup.FindByItemInstanceId(legacy, id)), "Exact instance selection changed.");

        var selected = fixture.Repository.Records[0];
        var held = WorldItemSnapshotLookup.FindByStackId(native, selected.stackId);
        held.Components[0].values[0].stringValue = "detached";
        selected.quantity = 3; selected.reservedQuantity = 2; selected.position = new(7, 9);
        fixture.Repository.MarkChanged();
        var refreshed = WorldItemSnapshotLookup.FindByStackId(native, selected.stackId);
        Require(refreshed.Quantity == 3 && refreshed.AvailableQuantity == 1
            && refreshed.Position == new Vector2Int(7, 9)
            && refreshed.Components[0].values[0].stringValue != "detached" && held.Quantity == 2,
            "Exact lookup retained stale data or exposed component ownership.");
        fixture.ErrorItem = Item; fixture.MassError = true;
        fixture.Error = new InvalidOperationException("qa:exact-mass-failure");
        Outcome(() => WorldItemSnapshotLookup.FindByStackId(native, selected.stackId), out var error);
        Require(ReferenceEquals(error, fixture.Error), "Selected item failure was hidden.");
        fixture.ErrorItem = null;
        Require(WorldItemSnapshotLookup.FindByStackId(native, selected.stackId).Quantity == 3,
            "Exact read did not recover after a failed query.");
        fixture.Repository.Records.Remove(selected); fixture.Repository.RecordsById.Remove(selected.stackId);
        fixture.Repository.MarkChanged();
        Require(WorldItemSnapshotLookup.FindByStackId(native, selected.stackId) == null, "Removed stack remained visible.");

        VerifyMaintenanceReads(native, legacy, fixture);
        Require(actualItems is IWorldItemExactSnapshotQuery, "Actual runtime lacks the live exact query.");
        var actual = actualItems.GetAllStacks().Where(value => value != null).Take(6).ToArray();
        var oldActual = LegacyRuntime(actualItems);
        foreach (var row in actual)
        {
            Require(View(WorldItemSnapshotLookup.FindByStackId(actualItems, row.StackId))
                == View(WorldItemSnapshotLookup.FindByStackId(oldActual, row.StackId)), "Actual live stack lookup changed data.");
            if (!string.IsNullOrEmpty(row.ItemInstanceId))
                Require(View(WorldItemSnapshotLookup.FindByItemInstanceId(actualItems, row.ItemInstanceId))
                    == View(WorldItemSnapshotLookup.FindByItemInstanceId(oldActual, row.ItemInstanceId)),
                    "Actual instance lookup changed data.");
        }
        JArray cpu = actual.Length == 0 ? new JArray() : Measure(
            () => ConsumeSnapshot(WorldItemSnapshotLookup.FindByStackId(oldActual, actual[0].StackId)),
            () => ConsumeSnapshot(WorldItemSnapshotLookup.FindByStackId(actualItems, actual[0].StackId)), 24);
        return new JObject { ["passed"] = true, ["exactCases"] = comparisons,
            ["actualCompared"] = actual.Length, ["readCpu"] = cpu,
            ["scope"] = "Live/legacy stack and instance reads; reservation, revision, detached components, removal, selected failure/retry; maintenance route/material reads. No restore-candidate substitution." };
    }

    private static void VerifyMaintenanceReads(IWorldItemStackRuntime native, IWorldItemStackRuntime legacy, Fixture fixture)
    {
        object Owner(IWorldItemStackRuntime items)
        {
            // These two read methods depend only on items and their explicit order/instance inputs.
            object owner = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(EquipmentMaintenancePolicyRuntime));
            typeof(EquipmentMaintenancePolicyRuntime).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, items);
            return owner;
        }
        object current = Owner(native), prior = Owner(legacy);
        var order = new CombatEquipmentRepairOrder { equipmentInstanceId = "qa", materialItemId = Item, requiredMaterialAmount = 3 };
        var source = fixture.Repository.Records[0];
        var instance = new CombatEquipmentInstance { sourceStackId = source.stackId, worldState = CombatEquipmentWorldState.Loose };
        bool Call(object owner, string name, params object[] args) =>
            (bool)typeof(EquipmentMaintenancePolicyRuntime).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(owner, args);
        foreach (bool delivered in new[] { true, false })
        {
            source.destinationId = delivered ? order.FacilityDestinationId : "other";
            fixture.Repository.MarkChanged();
            Require(Call(current, "HasEquipmentEnRoute", order, instance) == delivered
                && Call(prior, "HasEquipmentEnRoute", order, instance) == delivered, "Repair accepted another route.");
            Require(Call(current, "HasDeliveredMaterials", order) == Call(prior, "HasDeliveredMaterials", order),
                "Repair material quantity changed.");
        }
        order.requiredMaterialAmount = 100;
        Require(!Call(current, "HasDeliveredMaterials", order), "Repair accepted insufficient material.");
        order.materialItemId = string.Empty;
        Require(!Call(current, "HasDeliveredMaterials", order), "Repair accepted a missing material identity.");
    }

    internal static JObject VerifyEcologyAndFireReads(IWorldItemStackRuntime actualItems)
    {
        var get = typeof(WildlifeBehaviorRuntime).GetMethod("GetCachedItemStacks", BindingFlags.Instance | BindingFlags.NonPublic);
        object Behavior(IWorldItemStackRuntime items)
        {
            // Plain C# read fixture; the tested method depends only on these three fields.
            object instance = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(WildlifeBehaviorRuntime));
            foreach (var field in new[] { ("itemStackRuntime", (object)items), ("cachedItemStackVersion", (object)(-1)),
                ("cachedItemStacks", (object)Array.Empty<WorldItemStackSnapshot>()) })
                typeof(WildlifeBehaviorRuntime).GetField(field.Item1, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(instance, field.Item2);
            return instance;
        }
        IReadOnlyList<WorldItemStackSnapshot> Read(object behavior) => (IReadOnlyList<WorldItemStackSnapshot>)get.Invoke(behavior, null);
        var source = new List<WorldItemStackSnapshot> {
            new() { ItemId = "resource:hide", Quantity = 4 },
            new() { ItemId = "wild:carcass:shadow_hare", Quantity = 2, Position = new(2, 3) },
            new() { ItemId = "wild:carcass: ", Quantity = 3 },
            new() { ItemId = "wild:carcass:cave_rat", Quantity = 1, Forbidden = true, Position = new(4, 2) } };
        int version = 0; bool fail = false;
        var native = DispatchProxy.Create<IWorldItemStackRuntime, SpoilageWarningReadProxy>();
        var proxy = (SpoilageWarningReadProxy)(object)native;
        proxy.Call = (method, args) => method.Name switch {
            "get_ItemStackVersion" => version,
            "GetAllStacks" => source.Select(value => value.Clone()).ToArray(),
            _ => throw new InvalidOperationException("Unexpected wildlife read: " + method.Name) };
        proxy.Read = matches => fail ? throw new InvalidOperationException("qa:carcass-read")
            : source.Where(value => matches(value.ItemId, value.ItemInstanceId)).Select(value => value.Clone()).ToArray();
        object selected = Behavior(native), legacy = Behavior(LegacyRuntime(native));
        var first = Read(selected);
        Require(first.Count == 2 && first[0].Position == new Vector2Int(2, 3) && first[1].Forbidden
            && Views(first) == Views(Read(legacy)), "Carcass filter changed data, order or legacy behavior.");
        Require(ReferenceEquals(first, Read(selected)), "Unchanged ecology view was rebuilt.");
        source[1].Quantity = 1; source[3].Forbidden = false; version++;
        var refreshed = Read(selected);
        Require(refreshed[0].Quantity == 1 && !refreshed[1].Forbidden && first[0].Quantity == 2 && first[1].Forbidden,
            "Carcass revision refresh mutated a held snapshot or missed current state.");
        version++; fail = true;
        try { Read(selected); throw new InvalidOperationException("Expected carcass capture failure."); }
        catch (TargetInvocationException error) { Require(error.InnerException?.Message == "qa:carcass-read", "Unexpected capture error."); }
        fail = false; source.RemoveAt(1);
        Require(Read(selected).Count == 1, "Failed carcass capture poisoned the retry revision.");
        source.Clear(); version++;
        Require(Read(selected).Count == 0 && Read(legacy).Count == 0, "Removed carcasses remained in the ecology view.");

        Require(actualItems is IWorldItemFilteredSnapshotQuery, "Actual runtime lacks filtered item reads.");
        Func<string, string, bool> carcass = (id, instance) => WildlifeItemDefinitions.TryGetSpeciesIdFromCarcass(id, out _);
        var full = actualItems.GetAllStacks();
        var actualSelected = ((IWorldItemFilteredSnapshotQuery)actualItems).GetFilteredSnapshots(carcass);
        Require(Views(full.Where(value => value != null && carcass(value.ItemId, value.ItemInstanceId)).ToArray()) == Views(actualSelected),
            "Actual ecology data differs from the previous full read.");
        var measured = Measure(
            () => consumed += actualItems.GetAllStacks().Count(value => value != null),
            () => consumed += ((IWorldItemFilteredSnapshotQuery)actualItems).GetFilteredSnapshots(carcass).Count, 16);
        return new JObject { ["passed"] = true, ["carcassRead"] = "native/legacy, ordering, forbidden/quantity/position, detached revision, removal and failed-read retry",
            ["actualStacks"] = full.Count, ["actualCarcasses"] = actualSelected.Count, ["readCpu"] = measured,
            ["electrical"] = VerifyElectricalFireReads(),
            ["scope"] = "Ecology input equivalence and actual filtered read; controlled electrical producer Tick requests. CPU-only read cost, no allocation or whole-game claim." };
    }

    private static JObject VerifyElectricalFireReads()
    {
        T Port<T>(Func<MethodInfo, object[], object> handler) where T : class =>
            KnowledgeResearchOutcomeDebugScenarios.StrictPort.Create<T>(handler);
        float delta = 2f, now = 31f;
        var clock = Port<IGameClock>((method, args) => method.Name switch {
            "get_IsPaused" => false, "get_DeltaTime" => delta,
            _ => throw new InvalidOperationException(method.Name) });
        var calendar = Port<IGameCalendar>((method, args) => method.Name switch {
            "get_IsRunning" => true, "get_Day" => 1, "get_ElapsedSeconds" => now,
            _ => throw new InvalidOperationException(method.Name) });
        var network = new PowerNetworkSnapshot { NetworkId = "qa:network", AvailableSourcePerSecond = 10, DemandPerSecond = 5 };
        var power = Port<IPowerInfrastructureQuery>((method, args) => method.Name == "get_Networks"
            ? new[] { network } : throw new InvalidOperationException(method.Name));
        var live = new List<BuildableObject>(); int liveReads = 0;
        var world = Port<IBuildingWorldQuery>((method, args) => {
            if (method.Name != "get_Buildings") throw new InvalidOperationException(method.Name);
            liveReads++; return live; });
        var requests = new List<DungeonStory.Environment.EnvironmentalFireIgnitionRequest>();
        var fire = Port<IEnvironmentalFireCommand>((method, args) => {
            if (method.Name != "TryIgnite") throw new InvalidOperationException(method.Name);
            requests.Add((DungeonStory.Environment.EnvironmentalFireIgnitionRequest)args[0]);
            return new DungeonStory.Environment.EnvironmentalFireIgnitionResult(
                DungeonStory.Environment.EnvironmentalFireIgnitionDisposition.Ignited, "qa:fire", ""); });
        var producer = new ElectricalEnvironmentalFireProducer(clock, calendar, power, world, fire);
        producer.Tick();
        Require(liveReads == 0 && requests.Count == 0, "Safe network built the unused world lookup or ignited.");
        var objects = new List<GameObject>(); var definitions = new List<BuildingSO>();
        var ability = new BuildingEnvironmentalFireAbility {
            acceptedSources = (DungeonStory.Environment.EnvironmentalFireIgnitionSources)(1 << (int)DungeonStory.Environment.EnvironmentalFireIgnitionKind.ElectricalFault),
            electricalIgnitionChancePerWindow = 1f };
        try
        {
            foreach (string id in new[] { "building:qa:fire:b", "building:qa:fire:a" })
            {
                var go = new GameObject(id); go.SetActive(false); objects.Add(go);
                var building = go.AddComponent<BuildableObject>();
                var data = ScriptableObject.CreateInstance<BuildingSO>(); data.name = id; definitions.Add(data);
                data.AbilityModules.Add(ability);
                typeof(BuildableObject).GetProperty("BuildingData").GetSetMethod(true).Invoke(building, new object[] { data });
                typeof(BuildableObject).GetField("persistentInstanceId", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(building, id);
                live.Add(building);
            }
            network.Nodes = live.Select(building => new PowerNodeSnapshot { BuildingId = building.PersistentInstanceId,
                ConnectionEnabled = true, Heat = 100, Fault = 10 }).ToArray();
            network.DemandPerSecond = 20;
            producer.Tick();
            Require(requests.Count == 1 && requests[0].Target.TargetId == "building:qa:fire:a"
                && requests[0].CauseId.EndsWith(":1", StringComparison.Ordinal), "Electrical target ordering or first window changed.");
            string firstCause = requests[0].CauseId;
            requests.Clear(); now = 90; delta = 61;
            producer.Tick();
            Require(requests.Count == 3 && requests[0].CauseId == firstCause
                && requests[2].CauseId.EndsWith(":3", StringComparison.Ordinal), "Crossed electrical windows or stable cause IDs changed.");
            requests.Clear(); delta = 0.01f; now = 90.5f; producer.Tick();
            Require(requests.Count == 0, "Electrical fire occurred without crossing a window.");
            now = 120; delta = 1; network.Tripped = true; producer.Tick();
            Require(requests.Count == 0, "Tripped network ignited.");
            network.Tripped = false; ability.electricalIgnitionChancePerWindow = 0; producer.Tick();
            Require(requests.Count == 0, "Zero chance ignited.");
            ability.electricalIgnitionChancePerWindow = 1;
            foreach (var node in network.Nodes) node.Heat = 0;
            producer.Tick(); Require(requests.Count == 0, "Cold network ignited.");
            foreach (var node in network.Nodes) node.Heat = 100;
            live[1].isDestroy = true; producer.Tick();
            Require(requests.Count == 1 && requests[0].Target.TargetId == "building:qa:fire:b", "Live building replacement/removal was not observed.");
            delta = float.NaN;
            bool rejected = false;
            try { producer.Tick(); } catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Invalid game time was hidden.");
            return new JObject { ["passed"] = true, ["scope"] = "safe/overloaded/tripped networks, ordinal node selection, crossing multiple windows, stable cause IDs, chance, heat, destroyed building and invalid time" };
        }
        finally
        {
            foreach (var go in objects) UnityEngine.Object.DestroyImmediate(go);
            foreach (var data in definitions) UnityEngine.Object.DestroyImmediate(data);
        }
    }

    internal static readonly string[] FilteredReadNames = {
        "Audit.FilteredRead.Apparel.Before", "Audit.FilteredRead.Apparel.After",
        "Audit.FilteredRead.Corpse.Before", "Audit.FilteredRead.Corpse.After" };
    internal const string BeforeName="Audit.HarnessLookup.Before",AfterName="Audit.HarnessLookup.After";
    internal static readonly string[] CostNames={
        "Audit.HarnessCost.WarmPresent.Before","Audit.HarnessCost.WarmPresent.After",
        "Audit.HarnessCost.WarmAbsent.Before","Audit.HarnessCost.WarmAbsent.After",
        "Audit.HarnessCost.ColdPresent.Before","Audit.HarnessCost.ColdPresent.After",
        "Audit.HarnessCost.ColdAbsent.Before","Audit.HarnessCost.ColdAbsent.After"};
    private static readonly ProfilerMarker Before=new(BeforeName),After=new(AfterName),Setup=new("Audit.HarnessCost.Setup");
    private static readonly ProfilerMarker[] CostMarkers=CostNames.Select(value=>new ProfilerMarker(value)).ToArray();
    private const string Item="item:qa:single",Other="item:qa:other",Destination="equipped:qa:single";
    private static long consumed;
    private delegate bool Find(out WorldItemStackSnapshot stack);

    internal static JObject VerifyFilteredSnapshots(IWorldItemStackRuntime actualItems, IApparelDefinitionCatalog apparel)
    {
        string View(IEnumerable<WorldItemStackSnapshot> snapshots) => JsonConvert.SerializeObject(
            snapshots.Select(value => { var copy = value.Clone(); copy.Sprite = null; return copy; }));
        var fixture = Fixture.Prepared(4);
        fixture.Repository.Records.Add(Record(9, Other, 3, WorldItemStackState.Stored, "qa:stored"));
        int controlled = 0;
        void Compare(Func<string, string, bool> matches)
        {
            string expected = View(fixture.Reference.GetAllStacks()
                .Where(value => matches(value.ItemId, value.ItemInstanceId)));
            var actual = fixture.Query.GetFilteredSnapshots(matches);
            Require(expected == View(actual), "Filtered snapshots changed selected data/order.");
            if (actual.Count > 0)
            {
                var component = actual[0].Components.First(value => value != null);
                component.values.First(value => value != null).stringValue = "external filtered mutation";
                Require(expected == View(fixture.Query.GetFilteredSnapshots(matches)),
                    "Filtered result leaked a component mutation into the private cache.");
            }
            controlled++;
        }
        Compare((id, instance) => true);
        fixture.Query.GetAllStacks(); // Exercise the already-built cache branch as well.
        Compare((id, instance) => id == Item);
        Compare((id, instance) => instance == "same");
        Compare((id, instance) => id == Other || instance == "same");
        Compare((id, instance) => false);
        fixture.Repository.Records[0].quantity = 7;
        fixture.Repository.MarkChanged();
        Compare((id, instance) => id == Item);
        int selectedFailures = 0, fullFailures = 0;
        foreach (bool mass in new[] { false, true })
        {
            fixture.Repository.MarkChanged(); fixture.ErrorItem = Other; fixture.MassError = mass;
            fixture.Error = new InvalidOperationException("qa:filtered-authority-" + mass);
            Require(fixture.Query.GetFilteredSnapshots((id, instance) => id == Item).Count > 0,
                "Unrelated record blocked selected snapshots.");
            Outcome(() => fixture.Query.GetFilteredSnapshots((id, instance) => id == Other).FirstOrDefault(), out var selectedError);
            Require(ReferenceEquals(selectedError, fixture.Error), "Selected filtered item lost its authority failure."); selectedFailures++;
            Outcome(() => fixture.Query.GetAllStacks().FirstOrDefault(), out var fullError);
            Require(ReferenceEquals(fullError, fixture.Error), "Public full read lost its authority failure."); fullFailures++;
            fixture.ErrorItem = null;
        }
        Require(actualItems is IWorldItemFilteredSnapshotQuery, "Actual item runtime lacks filtered snapshots.");
        var filtered = (IWorldItemFilteredSnapshotQuery)actualItems;
        var all = actualItems.GetAllStacks();
        Require(all.Count > 0, "Actual physical comparison has no items.");
        string firstItem = all[0].ItemId;
        int actualCases = 0;
        foreach (Func<string, string, bool> matches in new Func<string, string, bool>[] {
            (id, instance) => id == firstItem,
            (id, instance) => id == DarkSurvivalItemDefinitions.HumanoidCorpseItemId,
            (id, instance) => apparel.TryGetByItemId(id, out var definition) })
        {
            var expected = all.Where(value => matches(value.ItemId, value.ItemInstanceId)).ToArray();
            var actual = filtered.GetFilteredSnapshots(matches);
            Require(View(expected) == View(actual), "Actual selected physical snapshots differ.");
            Require(expected.Length == actual.Count && expected.Select((value, index) =>
                ReferenceEquals(value.Sprite, actual[index].Sprite)).All(value => value),
                "Filtered snapshot changed its sprite reference.");
            actualCases++;
        }
        return new JObject { ["status"] = "PASS_FILTERED_ITEM_SNAPSHOTS", ["controlled_cases"] = controlled,
            ["actual_cases"] = actualCases, ["selected_authority_failures"] = selectedFailures, ["full_read_authority_failures"] = fullFailures, ["detached_components"] = true, ["version_refresh"] = true,
            ["actual_stack_count"] = all.Count };
    }

    internal static Action CreateFilteredReadProbe(IWorldItemStackRuntime items, IApparelDefinitionCatalog apparel,
        out JObject scope)
    {
        Require(items is IWorldItemFilteredSnapshotQuery, "Filtered snapshot probe requires the actual capability.");
        var filtered = (IWorldItemFilteredSnapshotQuery)items;
        Func<string, string, bool>[] matches = {
            (id, instance) => apparel.TryGetByItemId(id, out var definition),
            (id, instance) => id == DarkSurvivalItemDefinitions.HumanoidCorpseItemId };
        var all = items.GetAllStacks();
        int[] counts = matches.Select(match => all.Count(value => match(value.ItemId, value.ItemInstanceId))).ToArray();
        scope = new JObject { ["physical_stacks"] = all.Count, ["apparel_matches"] = counts[0],
            ["corpse_matches"] = counts[1], ["scope"] = "Warm private cache; same paused physical state; one full-read+ID-selection and one filtered-clone read per group/frame; alternating order." };
        var markers = FilteredReadNames.Select(name => new ProfilerMarker(name)).ToArray();
        bool reverse = false;
        return () => {
            for (int group = 0; group < matches.Length; group++)
                if (reverse) { Run(group, true); Run(group, false); }
                else { Run(group, false); Run(group, true); }
            reverse = !reverse;
        };
        void Run(int group, bool useFiltered)
        {
            IReadOnlyList<WorldItemStackSnapshot> result;
            using (markers[group * 2 + (useFiltered ? 1 : 0)].Auto())
                result = useFiltered ? filtered.GetFilteredSnapshots(matches[group])
                    : items.GetAllStacks().Where(value => matches[group](value.ItemId, value.ItemInstanceId)).ToArray();
            Require(result.Count == counts[group], "Filtered read probe selected a different result count.");
            consumed += result.Count;
        }
    }

    internal static JObject VerifyControlled()
    {
        var fixture=new Fixture();int comparisons=0,failures=0,fullFailures=0;var boundaries=new JArray();
        foreach(WorldItemStackState state in Enum.GetValues(typeof(WorldItemStackState)))
            foreach(int quantity in new[]{-1,0,1,2})
                foreach(string item in new[]{Item,Other})
                    foreach(string destination in new[]{(string)null,"",Destination,"other"})
                        fixture.Repository.Records.Add(Record(fixture.Repository.Records.Count,item,quantity,state,destination));
        fixture.Repository.Records.Add(null);
        var random=new System.Random(45);
        for(int i=fixture.Repository.Records.Count-1;i>0;i--){int j=random.Next(i+1);var temp=fixture.Repository.Records[i];fixture.Repository.Records[i]=fixture.Repository.Records[j];fixture.Repository.Records[j]=temp;}
        void Compare(string item,string destination)
        {
            string state=JsonConvert.SerializeObject(fixture.Repository.Records);int version=fixture.Repository.ItemStackVersion;
            fixture.Calls.Clear();Exception expectedError,actualError;
            string expected=Outcome(()=>LegacyFind(fixture.Reference.GetAllStacks(),item,destination),out expectedError);
            fixture.Calls.Clear();
            string actual=Outcome(()=>{fixture.Query.TryFindFirstSingleUnit(item,destination,out var value);return value;},out actualError);
            Require(expected==actual,"Single snapshot result/error changed: "+item+"/"+destination+" / "+expected+" / "+actual);
            if(expectedError!=null){failures++;Require(ReferenceEquals(expectedError,actualError),"Snapshot authority exception identity changed.");}
            Require(version==fixture.Repository.ItemStackVersion && state==JsonConvert.SerializeObject(fixture.Repository.Records),"Single snapshot query changed its repository owner.");comparisons++;
        }
        void Matrix()
        {
            foreach(string item in new[]{(string)null,""," ",Item," "+Item+" ",Item.ToUpperInvariant(),Other,"missing"})
                foreach(string destination in new[]{(string)null,""," ",Destination," "+Destination+" ",Destination.ToUpperInvariant(),"missing"})Compare(item,destination);
        }
        Matrix();Matrix();boundaries.Add("cold-and-warm-matrix");
        var selected=fixture.Repository.Records.First(value=>value!=null&&value.quantity==1&&value.itemId==Item&&value.destinationId==Destination);
        foreach(string instance in new[]{(string)null,"","A","a","same"})
        {selected.itemInstanceId=instance;fixture.Repository.MarkChanged();Compare(Item,Destination);}
        foreach(var value in fixture.Repository.Records.Where(value=>value!=null&&value.quantity==1&&value.itemId==Item&&value.destinationId==Destination))value.itemInstanceId="z";
        selected.itemInstanceId="same";var tied=Record(999,Item,1,WorldItemStackState.Carried,Destination);tied.itemInstanceId=selected.itemInstanceId;
        fixture.Repository.Records.Insert(0,tied);fixture.Repository.MarkChanged();Compare(Item,Destination);
        fixture.Query.TryFindFirstSingleUnit(Item,Destination,out var tieWinner);
        Require(tieWinner.StackId==tied.stackId,"Ordinal tie did not preserve input order.");boundaries.Add("null-empty-case-order-and-stable-tie");
        var expectedView=View(tieWinner);tieWinner.ItemId="changed";tieWinner.DestinationId="changed";
        tieWinner.Components[0].values[0].stringValue="changed";tieWinner.Components[0].values.Clear();
        fixture.Query.TryFindFirstSingleUnit(Item,Destination,out var detached);
        Require(View(detached)==expectedView&&!ReferenceEquals(tieWinner,detached),"Selected snapshot or nested components escaped private cache isolation.");
        string allExpected=Views(fixture.Reference.GetAllStacks());var all=fixture.Query.GetAllStacks();
        Require(Views(all)==allExpected,"Public full snapshots changed values/order.");
        all[0].Quantity=123;all[0].Components[0].values[0].key="changed";
        Require(Views(fixture.Query.GetAllStacks())==allExpected,"Public GetAllStacks stopped returning detached full copies.");boundaries.Add("selected-and-public-full-deep-isolation");
        foreach(Action change in new Action[]{()=>tied.quantity=2,()=>tied.quantity=1,()=>tied.itemId=Other,()=>tied.itemId=Item,
            ()=>tied.destinationId="other",()=>tied.destinationId=Destination,()=>tied.components=null,
            ()=>tied.components=new(){null,new(){componentTypeId=" qa:component ",schemaVersion=0,values=null}},
            ()=>fixture.Repository.Records.Reverse(),()=>fixture.Repository.Records.Remove(tied)})
        {change();fixture.Repository.MarkChanged();Compare(Item,Destination);}
        boundaries.Add("versioned-mutation-remove-reorder-null-components");
        fixture.Repository.Records.Clear();fixture.Repository.Records.Add(Record(1,Item,1,WorldItemStackState.Carried,Destination));
        fixture.Repository.MarkChanged();Compare(Item,Destination);
        var unrelated=Record(2,Other,1,WorldItemStackState.Stored,"elsewhere");fixture.Repository.Records.Add(unrelated);fixture.Repository.MarkChanged();
        foreach(bool mass in new[]{false,true})
        {
            fixture.ErrorItem=Other;fixture.MassError=mass;fixture.Error=new InvalidOperationException("qa-unrelated-"+(mass?"mass":"catalog"));
            Require(fixture.Query.TryFindFirstSingleUnit(Item,Destination,out var valid)
                && valid.ItemId==Item,"Unrelated item blocked the selected valid item.");
            Require(!fixture.Query.TryFindFirstSingleUnit("missing",Destination,out _),
                "Missing single item did not return no match.");
            Outcome(()=>{fixture.Query.GetAllStacks();return null;},out var fullError);
            Require(ReferenceEquals(fullError,fixture.Error),"Full stock read lost unrelated authority failure.");fullFailures++;
            fixture.ErrorItem=Item;Compare(Item,Destination);
            fixture.ErrorItem=null;Compare(Item,Destination);
            fixture.Repository.MarkChanged();
        }
        boundaries.Add("selected-authority-failure-retry-and-full-read-validation");
        var live=fixture.Repository.Records;
        RootBoundary(fixture.Roots,"BeginRestoreStaging");var candidate=new WorldItemRepositoryState{ItemStackVersion=fixture.Repository.ItemStackVersion+1};
        candidate.Records.Add(Record(50,Item,1,WorldItemStackState.Carried,Destination));fixture.Roots.Replace(candidate);Compare(Item,Destination);
        RootBoundary(fixture.Roots,"DiscardRestoreStaging");Compare(Item,Destination);Require(ReferenceEquals(live,fixture.Repository.Records),"Discard lost the live root.");
        RootBoundary(fixture.Roots,"BeginRestoreStaging");candidate=new WorldItemRepositoryState{ItemStackVersion=fixture.Repository.ItemStackVersion+2};
        candidate.Records.Add(Record(51,Item,1,WorldItemStackState.Carried,Destination));fixture.Roots.Replace(candidate);Compare(Item,Destination);
        RootBoundary(fixture.Roots,"PublishRestoreStaging");Compare(Item,Destination);Require(ReferenceEquals(candidate.Records,fixture.Repository.Records),"Publish lost the candidate root.");
        boundaries.Add("restore-staging-discard-publish");
        var consumer=VerifyConsumer();
        return new JObject{["status"]="PASS_HARNESS_SINGLE_SNAPSHOT_CONTROLLED",["comparisons"]=comparisons,["matched_authority_failures"]=failures,
            ["boundaries"]=boundaries,["consumer"]=consumer,["public_full_and_selected_deep_isolation"]=true,
            ["selected_authority_failures_preserved"]=true,["full_read_authority_failures"]=fullFailures,["new_long_lived_cache_fields"]=0,
            ["clone_scope"]="Sealed snapshots/components and owned array/List fields; clone normalization is idempotent and has no injected callback/error branch. Allocation failure and unsupported concurrent collection writes are not simulated."};
    }

    private static JObject VerifyConsumer()
    {
        var host=new GameObject("QA harness single snapshot");WorldItemStackRuntime runtime=null;
        try
        {
            var actor=(CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{host});
            var carry=CharacterCarryInventory.Ensure(actor)??host.AddComponent<CharacterCarryInventory>();
            runtime=PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(out WorldItemRepository repository,out CombatEquipmentRuntime _);runtime.Start();
            var legacy=LegacyRuntime(runtime);Require(legacy is not IWorldItemSingleUnitSnapshotQuery,"Legacy proxy unexpectedly exposes the new capability.");
            var live=Bind(carry);var reference=new HarnessLookupB44Reference(carry);int cases=0;
            string destination=CharacterApparelAggregate.EquippedDestinationPrefix+actor.Identity.PersistentId;
            string firstId=WorldItemRepositoryEditorAccess.AddStack(repository,DurableToolItemRules.HaulingHarness,1,WorldItemStackState.Carried,
                destinationId:destination,itemInstanceId:"item-instance:qa:harness:b",components:new[]{DurableToolItemRules.CreateDurability(DurableToolItemRules.HaulingHarness,37f)});
            string chosenId=WorldItemRepositoryEditorAccess.AddStack(repository,DurableToolItemRules.HaulingHarness,1,WorldItemStackState.Carried,
                destinationId:destination,itemInstanceId:"item-instance:qa:harness:a",components:new[]{DurableToolItemRules.CreateDurability(DurableToolItemRules.HaulingHarness,37f)});
            var first=repository.Records.Single(value=>value.stackId==firstId);var chosen=repository.Records.Single(value=>value.stackId==chosenId);
            foreach(IWorldItemStackRuntime port in new[]{(IWorldItemStackRuntime)runtime,legacy})
            {
                SetRuntime(actor,port);SetCarryActor(carry,actor);
                string owner=JsonConvert.SerializeObject(runtime.Capture());
                Require(Capture(reference.TryGetEquippedHaulingHarness)==Capture(live),"Actual carry helper changed optimized/legacy selection.");cases++;
                Require(live(out var snapshot)&&snapshot.StackId==chosen.stackId,"Actual consumer did not select the ordinal-first physical harness.");
                Require(owner==JsonConvert.SerializeObject(runtime.Capture()),"Carry helper changed physical state.");
                SetCarryActor(carry,null);string expected=Capture(reference.TryGetEquippedHaulingHarness);
                SetCarryActor(carry,null);Require(expected==Capture(live),"Null cached actor behavior changed.");cases++;
            }
            SetRuntime(actor,runtime);SetCarryActor(carry,actor);var commands=new WorkwearSpy();carry.ConstructHaulingHarness(commands,commands);
            Require(carry.TryPrepareHaulingHarness(out bool equipped)&&!equipped&&commands.Equips==0,"Existing harness preparation changed its command boundary.");cases++;
            carry.CompleteHaulingHarness(true,true);
            Require(commands.Unequips==1,"Harness completion did not issue the original unequip command.");
            var worn=runtime.GetAllStacks().Single(value=>value.StackId==chosen.stackId);
            var untouched=runtime.GetAllStacks().Single(value=>value.StackId==first.stackId);
            Require(DurableToolItemRules.ReadCurrentDurability(worn.ItemId,worn.Components)==36f
                &&DurableToolItemRules.ReadCurrentDurability(untouched.ItemId,untouched.Components)==37f,"Completion wore the wrong physical harness.");cases++;
            chosen.destinationId="other";first.destinationId="other";repository.MarkChanged();
            Require(!carry.TryPrepareHaulingHarness(out equipped)&&!equipped&&commands.Equips==1,"Missing harness did not use its original equip command.");cases++;
            SetRuntime(actor,null);Require(Capture(reference.TryGetEquippedHaulingHarness)==Capture(live)&&!live(out _),"Absent physical runtime behavior changed.");cases++;
            SetRuntime(actor,runtime);string id=actor.Identity.PersistentId;
            typeof(CharacterIdentity).GetField("persistentId",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(actor.Identity,"");
            Require(Capture(reference.TryGetEquippedHaulingHarness)==Capture(live)&&!live(out _),"Invalid actor ID behavior changed.");cases++;
            typeof(CharacterIdentity).GetField("persistentId",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(actor.Identity,id);
            return new JObject{["cases"]=cases,["optimized_and_legacy_runtime"]=true,["selected_physical_wear_exact"]=true,["prepare_complete_command_boundaries"]=true};
        }
        finally{runtime?.Dispose();UnityEngine.Object.DestroyImmediate(host);}
    }

    internal static JObject VerifyActual(IReadOnlyList<CharacterActor> actors, bool measureCpu = true)
    {
        Require(actors.Count>=2,"Actual harness comparison needs two actors.");var checks=new JArray();
        foreach(var actor in actors.Take(2))
        {
            var carry=actor.CarryInventory;var reference=new HarnessLookupB44Reference(carry);Find live=Bind(carry);
            string owner=JsonConvert.SerializeObject(actor.WorldItemStackRuntime.Capture());
            Require(Capture(reference.TryGetEquippedHaulingHarness)==Capture(live),"Actual physical harness result changed.");
            Require(owner==JsonConvert.SerializeObject(actor.WorldItemStackRuntime.Capture()),"Actual physical query changed authority.");
            checks.Add(new JObject{["result_equal"]=true,["owner_unchanged"]=true,["capability_present"]=actor.WorldItemStackRuntime is IWorldItemSingleUnitSnapshotQuery});
        }
        var first=actors[0].CarryInventory;var old=new HarnessLookupB44Reference(first);Find current=Bind(first),prior=old.TryGetEquippedHaulingHarness;
        Action before=()=>Consume(prior,out _),after=()=>Consume(current,out _);
        var cpu=measureCpu?Measure(before,after,16):new JArray();
        return new JObject{["status"]="PASS_HARNESS_SINGLE_SNAPSHOT_ACTUAL",["actors"]=checks,["cpu"]=cpu,["fixture_cpu"]=measureCpu?MeasureFixtureCpu():new JArray(),
            ["allocationMeasured"]=false,["reference_scope"]="Frozen B44 complete query class and carry helper body; typed actor/id access delegates bound outside measurement, their call overhead remains in reference. Live worlds read only. Synthetic128-stack cold/warm present/absent costs are separate."};
    }

    internal static Action CreateRawProbe(CharacterActor actor)
    {
        var old=new HarnessLookupB44Reference(actor.CarryInventory);Find current=Bind(actor.CarryInventory),prior=old.TryGetEquippedHaulingHarness;
        var warm=Fixture.Prepared(128);warm.Reference.GetAllStacks();warm.Query.GetAllStacks();bool reverse=false;
        for(int i=0;i<8;i++){Consume(prior,out _);Consume(current,out _);}
        return ()=>{
            Fixture[][] cold;
            using(Setup.Auto())cold=Enumerable.Range(0,2).Select(_=>Enumerable.Range(0,5).Select(i=>Fixture.Prepared(128)).ToArray()).ToArray();
            for(int i=0;i<5;i++)if(reverse){Run(true);Run(false);}else{Run(false);Run(true);}
            for(int turn=0;turn<8;turn++)
            {
                int index=reverse?7-turn:turn;bool after=(index&1)==1,absent=(index/2&1)==1,coldCase=index>=4;
                using(CostMarkers[index].Auto())for(int i=0;i<5;i++)
                {var fixture=coldCase?cold[absent?1:0][i]:warm;string destination=absent?"absent":Destination;ConsumeSnapshot(after?Read(fixture,destination):LegacyFixtureFind(fixture.Reference.GetAllStacks(),destination));}
            }
            reverse=!reverse;
            void Run(bool after){using((after?After:Before).Auto())if(after)Consume(current,out _);else Consume(prior,out _);}
        };
    }

    private static JArray MeasureFixtureCpu()
    {
        var result=new JArray();
        foreach(bool cold in new[]{false,true})foreach(bool absent in new[]{false,true})for(int pair=0;pair<8;pair++)for(int turn=0;turn<2;turn++)
        {
            bool after=(turn==0)==((pair&1)==0);var fixtures=Enumerable.Range(0,8).Select(_=>Fixture.Prepared(128)).ToArray();
            if(!cold)foreach(var fixture in fixtures){fixture.Reference.GetAllStacks();fixture.Query.GetAllStacks();}
            string destination=absent?"absent":Destination;int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<8;i++)ConsumeSnapshot(after?Read(fixtures[i],destination):LegacyFixtureFind(fixtures[i].Reference.GetAllStacks(),destination));
            result.Add(new JObject{["case"]=(cold?"cold":"warm")+(absent?"-absent":"-present"),["pair"]=pair,["variant"]=after?"selected":"full",["calls"]=8,["ms"]=Elapsed(start),["gen0"]=GC.CollectionCount(0)-gc});
        }
        return result;
    }
    private static JArray Measure(Action before,Action after,int calls)
    {
        for(int i=0;i<8;i++){before();after();}var rows=new JArray();
        for(int pair=0;pair<8;pair++)for(int turn=0;turn<2;turn++)
        {bool selected=(turn==0)==((pair&1)==0);int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<calls;i++)if(selected)after();else before();
            rows.Add(new JObject{["pair"]=pair,["variant"]=selected?"selected":"full",["calls"]=calls,["ms"]=Elapsed(start),["gen0"]=GC.CollectionCount(0)-gc});}
        return rows;
    }
    private static double Elapsed(long start)=>(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
    private static WorldItemStackSnapshot Read(Fixture fixture,string destination){fixture.Query.TryFindFirstSingleUnit(Item,destination,out var result);return result;}
    private static WorldItemStackSnapshot LegacyFind(IReadOnlyList<WorldItemStackSnapshot> stacks,string item,string destination)=>stacks.Where(value=>value!=null&&value.Quantity==1
        &&string.Equals(value.ItemId,item,StringComparison.Ordinal)&&string.Equals(value.DestinationId,destination,StringComparison.Ordinal)).OrderBy(value=>value.ItemInstanceId,StringComparer.Ordinal).FirstOrDefault();
    private static WorldItemStackSnapshot LegacyFixtureFind(IReadOnlyList<WorldItemStackSnapshot> stacks,string destination)=>stacks.Where(value=>value!=null&&value.Quantity==1
        &&string.Equals(value.ItemId,Item,StringComparison.Ordinal)&&string.Equals(value.DestinationId,destination,StringComparison.Ordinal)).OrderBy(value=>value.ItemInstanceId,StringComparer.Ordinal).FirstOrDefault();
    private static void Consume(Find find,out WorldItemStackSnapshot result){bool found=find(out result);consumed=unchecked(consumed+(found?1:0)+(result?.Quantity??0));}
    private static void ConsumeSnapshot(WorldItemStackSnapshot value)=>consumed=unchecked(consumed+(value?.Quantity??0));
    private static Find Bind(CharacterCarryInventory source)=>(Find)typeof(CharacterCarryInventory).GetMethod("TryGetEquippedHaulingHarness",BindingFlags.Instance|BindingFlags.NonPublic).CreateDelegate(typeof(Find),source);
    private static string Capture(Find find){find(out var value);return View(value);}
    private static string Outcome(Func<WorldItemStackSnapshot> read,out Exception error)
    {try{error=null;return "value:"+View(read());}catch(Exception caught){error=caught;return "error:"+caught.GetType().FullName+":"+caught.Message;}}
    private static string Views(IReadOnlyList<WorldItemStackSnapshot> values)=>string.Join("\n",values.Select(View));
    private static string View(WorldItemStackSnapshot value)
    {
        if(value==null)return "<none>";var output=new JObject();
        foreach(var property in typeof(WorldItemStackSnapshot).GetProperties().Where(info=>info.CanRead&&info.CanWrite).OrderBy(info=>info.Name,StringComparer.Ordinal))
        {object field=property.GetValue(value);output[property.Name]=field==null?JValue.CreateNull():field is Sprite sprite?new JValue(sprite.GetInstanceID()):JToken.FromObject(field);}
        return output.ToString(Formatting.None);
    }
    private static void SetRuntime(CharacterActor actor,IWorldItemStackRuntime runtime)=>typeof(CharacterActorRuntimeBridge).GetProperty("WorldItemStackRuntime").GetSetMethod(true).Invoke(actor.GetComponent<CharacterActorRuntimeBridge>(),new object[]{runtime});
    private static void SetCarryActor(CharacterCarryInventory carry,CharacterActor actor)=>typeof(CharacterCarryInventory).GetField("actor",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(carry,actor);
    private static void RootBoundary(DungeonRuntimeAggregateRootStore roots,string name)=>(typeof(DungeonRuntimeAggregateRootStore).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)
        ??throw new MissingMethodException(typeof(DungeonRuntimeAggregateRootStore).FullName,name)).Invoke(roots,null);
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}

    private static WorldItemStackRecord Record(int index,string item,int quantity,WorldItemStackState state,string destination)=>new(){
        stackId="qa:single:"+index,itemInstanceId=index%4==0?null:index%4==1?"":index%4==2?"same":"a",itemId=item,quantity=quantity,state=state,destinationId=destination,
        reservedQuantity=index%3,forbidden=(index&1)==0,position=new Vector2Int(index%7,index%11),sourceDisplayName="source",contamination=3f,
        components=new(){null,new(){componentTypeId=" qa:component ",schemaVersion=0,values=new(){null,new(){key=" qa:key ",stringValue=" value ",integerValue=long.MaxValue,decimalValue=-0d,booleanValue=true}}}}};
    private sealed class Fixture
    {
        internal readonly DungeonRuntimeAggregateRootStore Roots=new();internal readonly WorldItemRepository Repository;
        internal readonly WorldItemQueryService Query;internal readonly WorldItemQueryB44Reference Reference;internal readonly List<string> Calls=new();
        internal bool Trace=true,MassError;internal string ErrorItem;internal Exception Error;
        internal Fixture(){Repository=new WorldItemRepository(new GuidPersistentIdGenerator(),Roots);var catalog=new Catalog(this);var mass=new Mass(this);Query=new(catalog,mass,Repository,EditorNullItemMarkerPresenter.Instance);Reference=new(catalog,mass,Repository,EditorNullItemMarkerPresenter.Instance);}
        internal static Fixture Prepared(int count)
        {var value=new Fixture{Trace=false};for(int i=0;i<count;i++)value.Repository.Records.Add(Record(i,Item,1,WorldItemStackState.Carried,i<count-2?"elsewhere":Destination));return value;}
        private sealed class Catalog:IDungeonItemCatalogProvider
        {
            private readonly Fixture owner;private readonly DungeonItemDefinition[] values={new(Item,"Single","",StockCategory.General,1,null,1f,75),new(Other,"Other","",StockCategory.General,1,null,1f,75)};
            internal Catalog(Fixture owner){this.owner=owner;}public IReadOnlyList<DungeonItemDefinition> All=>values;
            public DungeonItemDefinition GetDefinition(string id){if(owner.Trace)owner.Calls.Add("catalog:"+id);if(id==owner.ErrorItem&&!owner.MassError)throw owner.Error;return values.Single(value=>value.ItemId==id);}
            public bool TryGetDefinition(string id,out DungeonItemDefinition value){value=values.FirstOrDefault(item=>item.ItemId==id);return value!=null;}
        }
        private sealed class Mass:IPhysicalItemMassQuery
        {
            private readonly Fixture owner;internal Mass(Fixture owner){this.owner=owner;}public long AuthorityRevision=>0;
            public PhysicalMassGrams GetDefinitionUnitMass(ItemDefinitionId id){if(owner.Trace)owner.Calls.Add("mass:"+id.Value);if(id.Value==owner.ErrorItem&&owner.MassError)throw owner.Error;return new(1000);}
            public PhysicalMassGrams GetPreparedStackUnitMass(PhysicalItemMassSubject subject)=>throw new NotSupportedException();
            public PhysicalMassGrams GetStackUnitMass(ItemDefinitionId id,PhysicalItemMassSubject subject)=>throw new NotSupportedException();
            public PhysicalMassGrams GetStackTotalMass(PhysicalItemLotSnapshot lot)=>throw new NotSupportedException();
            public PhysicalMassGrams GetQuantityMass(ItemDefinitionId id,PhysicalItemMassSubject subject,int quantity)=>throw new NotSupportedException();
        }
    }
    private sealed class WorkwearSpy:IEnvironmentalWorkwearQuery,IEnvironmentalWorkwearCommand
    {
        internal int Equips,Unequips;public int Version=>0;
        public bool TryGetEquipped(CharacterId id,out EnvironmentalWorkwearSO value){value=null;return false;}
        public bool TryGetEquippedItemInstance(CharacterId id,out ItemInstanceId instance,out EnvironmentalWorkwearSO value){instance=default;value=null;return false;}
        public int GetAvailableStock(string id)=>0;
        public bool CanAutoEquipForCold(CharacterActor actor,Vector2Int destination,out DomainFailure failure){failure=default;return false;}
        public bool TryEquip(CharacterActor actor,string id,out DomainFailure failure){Equips++;failure=default;return false;}
        public bool TryAutoEquipForCold(CharacterActor actor,Vector2Int destination,out DomainFailure failure){failure=default;return false;}
        public bool TryUnequip(CharacterId id,out DomainFailure failure){Unequips++;failure=default;return true;}
    }
    private static IWorldItemStackRuntime LegacyRuntime(IWorldItemStackRuntime target)
    {
        // Forward the established public interface while intentionally omitting the new internal capability.
        // Reflection.Emit is setup-only and never used by a gameplay or measured query.
        var assembly=AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("QA_HarnessLegacyRuntime"),AssemblyBuilderAccess.Run);
        var type=assembly.DefineDynamicModule("proxy").DefineType("LegacyRuntimeProxy",TypeAttributes.Public|TypeAttributes.Sealed);
        type.AddInterfaceImplementation(typeof(IWorldItemStackRuntime));var field=type.DefineField("target",typeof(IWorldItemStackRuntime),FieldAttributes.Private);
        var ctor=type.DefineConstructor(MethodAttributes.Public,CallingConventions.Standard,new[]{typeof(IWorldItemStackRuntime)});var il=ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Call,typeof(object).GetConstructor(Type.EmptyTypes));il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Stfld,field);il.Emit(OpCodes.Ret);
        int ordinal=0;
        foreach(var contract in new[]{typeof(IWorldItemStackRuntime)}.Concat(typeof(IWorldItemStackRuntime).GetInterfaces()))foreach(var method in contract.GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.DeclaredOnly))
        {
            Require(!method.ContainsGenericParameters,"Legacy proxy needs an explicit generic forwarding contract.");var parameters=method.GetParameters();
            var emitted=type.DefineMethod("forward_"+ordinal++,MethodAttributes.Private|MethodAttributes.Virtual|MethodAttributes.Final|MethodAttributes.NewSlot,method.ReturnType,parameters.Select(value=>value.ParameterType).ToArray());
            il=emitted.GetILGenerator();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,field);for(int i=0;i<parameters.Length;i++)il.Emit(OpCodes.Ldarg,i+1);il.Emit(OpCodes.Callvirt,method);il.Emit(OpCodes.Ret);type.DefineMethodOverride(emitted,method);
        }
        return (IWorldItemStackRuntime)Activator.CreateInstance(type.CreateType(),target);
    }
}

public class ExactSnapshotReadProxy : DispatchProxy, IWorldItemExactSnapshotQuery, IWorldItemFilteredSnapshotQuery
{
    internal Func<IReadOnlyList<WorldItemStackSnapshot>> ReadAll;
    internal Func<string, WorldItemStackSnapshot> ReadExact;
    internal Func<Func<string, string, bool>, IReadOnlyList<WorldItemStackSnapshot>> ReadFiltered;
    protected override object Invoke(MethodInfo method, object[] args) => method.Name == "GetAllStacks"
        ? ReadAll() : throw new InvalidOperationException("Unexpected exact lookup port call: " + method.Name);
    WorldItemStackSnapshot IWorldItemExactSnapshotQuery.GetStackSnapshot(string stackId) => ReadExact(stackId);
    IReadOnlyList<WorldItemStackSnapshot> IWorldItemFilteredSnapshotQuery.GetFilteredSnapshots(Func<string, string, bool> matches) => ReadFiltered(matches);
}
#endif
