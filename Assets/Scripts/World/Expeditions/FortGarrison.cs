using DungeonStory.World.Tactics;
using System;
using DungeonStory.World.Combat;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using DungeonStory.World.Residents;
using DungeonStory.World.Battlefields;

namespace DungeonStory.World.Expeditions
{
    internal sealed class FortGarrison
    {
        private sealed class Guard
        {
            internal readonly string Id;
            internal bool Reserved;
            internal string Source, Recruitment;
            internal long AwayPlan;
            internal readonly FortEntrance Entry;
            internal CellCoord Cell;
            internal ExpeditionGuardActivity Activity;
            internal ExpeditionGuardCondition Condition;
            internal BattlefieldWalker Movement;
            internal readonly DungeonStory.World.Tactics.StrikeCadence Combat = new();
            internal double Remaining, RestElapsed;
            internal int Index, Direction = -1;
            internal readonly List<CellCoord> Track = new();
            internal FortGuardPost Post;
            internal string RestActivity;
            internal bool IsPatrol => Track.Count > 1;
            internal CellCoord DutyCell => IsPatrol ? Track[Index] : Entry.GuardCell;
            internal bool Active => !Reserved && AwayPlan == 0 && !Condition.Down && !Condition.Recruited && !Condition.Captured;
            internal Guard(string fortId, FortEntrance entry, string identity = null)
            {
                Id = identity ?? $"fort-guard:{fortId.Length}:{fortId}:{entry.Id}";
                Entry = entry; Cell = entry.GuardCell;
            }
        }

        private readonly FortDefinition fort;
        private readonly FortLayout layout;
        private readonly FortBattlefield board;
        private readonly IExpeditionGuards actors;
        private StockInventory pantry;
        private readonly List<FortRecruitment> recruitments = new();
        private readonly StockExchange depot;
        private readonly FortEconomy economy;
        internal FortRecruitment Recruitment(string program = null)
        { foreach (var value in recruitments) if (program == null || value.Id == program) return value; return null; }
        internal void AdvanceRecruitment(double seconds, bool blocked)
        { economy?.Advance(seconds, blocked); foreach (var value in recruitments) value.Advance(seconds, blocked); }
        internal void FinishRecruitmentRestore()
        { foreach (var value in recruitments) value.FinishRestore(); economy?.FinishRestore(); }
        private readonly Action<StockInventory, Func<double>, SavedStockLot[]> bindStorage;
        private readonly Dictionary<CellCoord, string> restOwners = new();
        private readonly List<CellCoord> track = new();
        private readonly List<Guard> guards = new();
        private readonly List<SiegeMember> targets = new();
        private Guard patrol;
        private int index, direction = -1;
        private double remaining;

        internal IReadOnlyList<ExpeditionGuardView> Views { get; }
        internal bool TryPull(string actor, CellCoord toward)
        {
            foreach (var guard in guards) if (guard.Id == actor) {
                if (!guard.Active) return false;
                var next = new CellCoord(guard.Cell.X + Math.Sign(toward.X - guard.Cell.X), guard.Cell.Y);
                var movement = new BattlefieldWalker(guard.Cell);
                if (!movement.TryForceStep(board.Terrain, next)) return false;
                // Forced displacement interrupts rest and returns to the original patrol/post.
                EndRest(guard);
                ChangeDuty(guard, ExpeditionGuardActivity.ReturningToDuty);
                guard.Cell = movement.Cell;
                guard.Movement = movement;
                return true;
            }
            return false;
        }
        internal int Rations => pantry.UsableCount(fort.RationItem);
        internal int AvailableRations => pantry.Available(fort.RationItem);
        private void BindPantry(SavedStockLot[] food) => bindStorage?.Invoke(pantry, () => board.Terrain.TemperatureAt(fort.DiningCell), food);
        internal bool Alarm { get; private set; }
        private readonly HashSet<string> openedContainers = new(StringComparer.Ordinal);
        internal FortContainerDefinition FindContainer(string id)
        { foreach (var container in fort.Containers) if (container.Id == id) return container; return null; }
        private StockInventory ContainerStock(string item) => item == fort.RationItem ? pantry : depot?.Inventory;
        internal int AvailableInContainer(FortContainerDefinition container, string item) =>
            container.Offers(item) ? ContainerStock(item)?.ProductAvailable(item) ?? 0 : 0;
        internal bool ContainerOpened(string id) => openedContainers.Contains(id);
        internal void OpenContainer(string id) => openedContainers.Add(id);
        internal bool TakeFromContainer(FortContainerDefinition container, string item, int units, ITravelPack pack) =>
            ContainerOpened(container.Id) && container.Offers(item) && ContainerStock(item) is StockInventory stock &&
            pack.TryReceive(stock.Transfers, item, units);
        private Guard ActivePatrol
        {
            get { foreach (var g in guards) if (g.IsPatrol && g.Active) return g; return null; }
        }
        internal bool PatrolActive => ActivePatrol != null;
        internal CellCoord PatrolCell => ActivePatrol?.Cell ?? layout.PatrolStart;
        internal int PatrolSight => ActivePatrol is Guard current ? Sight(current) : 0;
        internal int Facing => ActivePatrol is Guard active ? FacingOf(active) : 0;

        internal FortGarrison(FortDefinition fort, FortBattlefield board, IExpeditionGuards actors, bool expectExisting,
            Action<StockInventory, Func<double>, SavedStockLot[]> bindStorage, SavedFortGarrison saved = null, IFortRecruitmentEquipment trainingEquipment = null, bool enableRecruitment = true)
        {
            this.fort = fort; this.board = board; this.actors = actors;
            this.bindStorage = bindStorage;
            layout = fort.Layout;
            Views = new SnapshotList<Guard, ExpeditionGuardView>(guards, g =>
                new ExpeditionGuardView(g.Id, g.Entry, g.Cell, g.IsPatrol, g.Activity, g.Condition, FacingOf(g), Sight(g), g.AwayPlan != 0));
            pantry = new StockInventory(fort.InitialRations, fort.RationItem);
            if (fort.InitialRations > 0 && !pantry.TryAdd(fort.RationItem, fort.InitialRations))
                throw new ArgumentException("Invalid garrison rations in " + fort.Id);

            if (fort.GuardPosts.Count == 0)
            {
                track.Add(layout.PatrolStart);
                track.AddRange(board.Route(layout.PatrolStart, layout.PatrolEnd) ?? throw new ArgumentException("Unreachable patrol endpoint."));
                if (track.Count < 2) throw new ArgumentException("Patrol endpoints coincide.");
            }
            remaining = layout.PatrolDwellSeconds;
            if(expectExisting&&saved?.rosterVersion==1) {
                if(saved.guards==null)throw new ArgumentException("Missing saved roster.");
                var identities=new HashSet<string>(StringComparer.Ordinal);
                foreach(var row in saved.guards) {
                    if(row==null||string.IsNullOrWhiteSpace(row.actor)||!identities.Add(row.actor))throw new ArgumentException("Invalid saved garrison identity.");
                    FortEntrance entry=null;foreach(var candidate in fort.Entrances)if(candidate.Id==row.entry&&candidate.GuardStrength>0)entry=candidate;
                    if(entry==null)throw new ArgumentException("Missing saved garrison post.");
                    string program = row.recruitment;
                    if (string.IsNullOrEmpty(program) && saved.hasRecruitment && string.IsNullOrEmpty(saved.recruitment?.program)) program = fort.Recruitment?.Id;
                    Add(entry,row.actor,null,program);
                }
            } else if(fort.GarrisonUnits.Count==0 || expectExisting && saved?.rosterVersion==0) {
                foreach(var entry in fort.Entrances) if(entry.GuardStrength>0) Add(entry,null,null,fort.Recruitment?.Id,species:fort.GuardSpecies);
            } else {
                foreach(var unit in fort.GarrisonUnits) {
                    FortEntrance post=null;foreach(var entry in fort.Entrances)if(entry.Id==unit.PostEntryId)post=entry;
                    for(int n=0;n<unit.Count;n++) Add(post,$"fort-guard:{fort.Id.Length}:{fort.Id}:{unit.Id}:{n}",unit.Equipment,unit.Recruitment ?? (fort.Recruitments.Count == 1 ? fort.Recruitment?.Id : null),unit.EquipmentCapacity,unit.Species);
                }
            }
            if (saved != null && !saved.hasRecruitment && (saved.recruitmentPrograms?.Length > 0 ||
                saved.recruitment is SavedFortRecruitment missing && (missing.active || missing.paused || missing.manpower != 0 || missing.sequence != 0 || missing.elapsed != 0 || !string.IsNullOrEmpty(missing.actor) || !string.IsNullOrEmpty(missing.weapon))))
                throw new ArgumentException("Training contents have no presence marker: " + fort.Id);
            bool restoreEconomy = expectExisting && saved?.hasEconomy == true;
            if (restoreEconomy && (saved.production == null || saved.supplyStock == null)) throw new ArgumentException("Missing saved fortress production or stock: " + fort.Id);
            if (saved != null && !saved.hasEconomy && (saved.production?.Length > 0 || saved.supplyStock?.Length > 0)) throw new ArgumentException("Economy contents have no presence marker: " + fort.Id);
            if (restoreEconomy && fort.Economy == null) throw new ArgumentException("Missing saved fortress economy: " + fort.Id);
            bool useEconomy = restoreEconomy || !expectExisting && enableRecruitment && fort.Economy != null;
            bool useTraining = enableRecruitment && fort.Recruitments.Count > 0 && (!expectExisting || saved?.hasRecruitment == true);
            if (saved?.hasRecruitment == true && !useTraining) throw new ArgumentException("Missing saved recruitment definition: " + fort.Id);
            if (useEconomy || useTraining)
            {
                InventoryStack[] restoredStock = null;
                if (restoreEconomy)
                {
                    restoredStock = new InventoryStack[saved.supplyStock.Length];
                    for (int i=0;i<restoredStock.Length;i++)
                    {
                        var row = saved.supplyStock[i] ?? throw new ArgumentException("Missing fortress stock entry.");
                        restoredStock[i] = new InventoryStack(row.item, row.units);
                    }
                }
                depot = (trainingEquipment ?? throw new ArgumentException("Missing fortress equipment port.")).CreateDepot(
                    fort.Id, fort, expectExisting, restoreEconomy ? restoredStock : useEconomy ? InitialDepotStock(fort) : null, restoreEconomy ? saved.food : null);
                if (useEconomy) pantry = depot.Inventory;
            }
            var records = saved?.recruitmentPrograms;
            if (useTraining)
            {
                var used = new HashSet<string>(StringComparer.Ordinal);
                foreach (var definition in fort.Recruitments)
                {
                    SavedFortRecruitment record = null;
                    if (expectExisting)
                    {
                        if (definition == fort.Recruitment) {
                            record = saved.recruitment;
                            if (!string.IsNullOrEmpty(record?.program) && record.program != definition.Id) throw new ArgumentException("Mismatched primary training program.");
                        }
                        else if (records == null) continue;
                        else foreach (var row in records) if (row != null && row.program == definition.Id) {
                            if (!used.Add(row.program)) throw new ArgumentException("Duplicate training program."); record = row;
                        }
                        if (record == null) throw new ArgumentException("Missing training program: " + definition.Id);
                    }
                    recruitments.Add(new FortRecruitment(fort.Id, fort.RationItem, definition, trainingEquipment,
                        () => pantry, () => Personnel(definition.Id), actor => AdmitTrained(actor, definition), record));
                }
                if (records != null && used.Count != records.Length) throw new ArgumentException("Unknown saved training program.");
            }
            if (useEconomy) economy = new FortEconomy(fort.Id, fort.Economy, depot, Recruitment, restoreEconomy ? saved.production : null);
            if (!expectExisting) BindPantry(null);
            void Add(FortEntrance entry,string identity,IReadOnlyList<string> equipment,string program,int equipmentCapacity=8,string species=null) {
                var guard=new Guard(fort.Id,entry,identity) { Recruitment=program };
                bool away=false;
                if(expectExisting&&saved?.guards!=null)foreach(var record in saved.guards)if(record.actor==guard.Id&&record.awayPlan>0)away=true;
                if(away) { }
                else if(equipment!=null&&equipment.Count>0) {
                    if(actors is not IExpeditionGuardFormation formation)throw new InvalidOperationException("Guard formation equipment is unsupported.");
                    formation.BindFormation(guard.Id,fort.Id,entry.Id,equipment,expectExisting,equipmentCapacity,species);
                } else actors.Bind(guard.Id,fort.Id,entry.Id,expectExisting,species);
                if(!away)ReadCondition(guard);guards.Add(guard);
                ConfigureDuty(guard);
            }
        }

        private void ConfigureDuty(Guard guard)
        {
                foreach(var post in fort.GuardPosts)if(post.EntryId==guard.Entry.Id)guard.Post=post;
                if(guard.Post!=null) {
                    CellCoord previous=guard.Entry.GuardCell;
                    foreach(var cell in guard.Post.Patrol) {
                        if(guard.Track.Count==0)guard.Track.Add(previous);
                        if(previous!=cell)guard.Track.AddRange(board.Route(previous,cell)??throw new ArgumentException("Unreachable guard patrol."));
                        previous=cell;
                    }
                } else if(guard.Entry.GuardCell==layout.PatrolStart)guard.Track.AddRange(track);
                guard.Remaining=Dwell(guard);
                if(guard.IsPatrol&&patrol==null)patrol=guard;
        }
        private int Personnel(string program)
        {
            int count = 0;
            foreach (var guard in guards)
            {
                // Local raiders remain the same people. Capture/conversion changes their roster eligibility.
                if (guard.AwayPlan > 0 && actors.TryRead(guard.Id, out var condition)) guard.Condition = condition;
                if (!guard.Condition.Recruited && !guard.Condition.Captured && (guard.Recruitment == program || guard.Recruitment == null && fort.Recruitments.Count == 1)) count++;
            }
            return count;
        }
        private void AdmitTrained(string identity, FortRecruitmentDefinition definition)
        {
            if (HasIdentity(identity)) throw new InvalidOperationException("Duplicate trained guard: " + identity);
            FortEntrance entry = null;
            foreach (var candidate in fort.Entrances) if (candidate.Id == definition.PostEntryId) entry = candidate;
            var guard = new Guard(fort.Id, entry, identity) { Recruitment = definition.Id };
            ReadCondition(guard); ConfigureDuty(guard); guards.Add(guard);
        }

        private void ReadCondition(Guard guard)
        {
            if (!actors.TryRead(guard.Id, out guard.Condition))
                throw new InvalidOperationException("Missing fortress guard body or profile: " + guard.Id);
            if (!guard.Active) EndRest(guard);
        }
        internal bool ContainsGuard(string id)
        {
            foreach (var guard in guards) if (guard.Id == id && guard.AwayPlan == 0) return true;
            return false;
        }
        internal double GuardRemaining(string entry)
        {
            foreach (var guard in guards)
                if (guard.Entry.Id == entry && guard.Active) return guard.Condition.Readiness;
            return 0;
        }
        internal bool CanSee(CellCoord cell)
        {
            foreach (var guard in guards) if (guard.Active && Spots(guard, cell)) return true;
            return false;
        }
        private int Sight(Guard g) => g.Post?.Sight ?? layout.PatrolSight;
        private double Dwell(Guard g) => g.Post?.DwellSeconds ?? layout.PatrolDwellSeconds;
        private double StepTime(Guard g) => g.Post?.StepSeconds ?? layout.PatrolStepSeconds;
        private int FacingOf(Guard g)
        {
            if (!g.IsPatrol) return 1;
            int adjacent = g.Index + g.Direction;
            return adjacent >= 0 && adjacent < g.Track.Count ? Math.Sign(g.Track[adjacent].X - g.Track[g.Index].X) : Math.Sign(g.Track[g.Index].X - g.Track[g.Index - g.Direction].X);
        }

        internal void Advance(double seconds, IReadOnlyList<SiegeMember> party)
        {
            foreach (var guard in guards)
            {
                if (guard.Condition.Recruited || guard.AwayPlan != 0 || guard.Reserved) continue;
                bool fighting = FightingAtPost(guard, party);
                bool bedAvailable = !fighting && guard.Post?.RestCell is CellCoord bedCell &&
                    (!restOwners.TryGetValue(bedCell, out var owner) || owner == guard.Id);
                bool sleeping = guard.RestActivity != null && guard.Post?.RestCell == guard.Cell && !FightingAtPost(guard, party);
                var action = actors.SelectAtPost(guard.Id, seconds, fort.RationItem, pantry.Available(fort.RationItem) > 0, bedAvailable, !sleeping, out var servingActivity);
                ReadCondition(guard);
                if (!guard.Active) continue;
                if (FightingAtPost(guard, party) && guard.RestActivity != null)
                { EndRest(guard); action = CharacterActionKeys.Patrol; }
                if (action == null && guard.RestActivity == null) continue;
                if (guard.RestActivity != null)
                {
                    if (action == CharacterActionKeys.Eat) EndRest(guard);
                    else
                    {
                        var bed = guard.Post.RestCell.Value;
                        bool arrivedBeforeStep = guard.Cell == bed;
                        if (!arrivedBeforeStep) WalkTo(guard, bed, ExpeditionGuardActivity.GoingToRest, seconds);
                        if (arrivedBeforeStep)
                        {
                            guard.Activity = ExpeditionGuardActivity.Resting;
                            if (!actors.AdvanceRest(guard.Id, guard.RestActivity, seconds, ref guard.RestElapsed, out bool completed)) throw new InvalidOperationException("Cannot resume guard rest: " + guard.Id);
                            if (completed) EndRest(guard);
                        }
                        continue;
                    }
                }
                if (guard.Activity == ExpeditionGuardActivity.ReturningToDuty && action != CharacterActionKeys.Eat)
                {
                    var post = guard.DutyCell;
                    WalkTo(guard, post, ExpeditionGuardActivity.ReturningToDuty, seconds);
                    if (guard.Cell == post) ChangeDuty(guard, ExpeditionGuardActivity.Duty);
                    continue;
                }
                if (action == CharacterActionKeys.Rest && bedAvailable)
                {
                    guard.RestActivity = actors.BeginRest(guard.Id);
                    guard.RestElapsed = 0;
                    if (guard.RestActivity == null) throw new InvalidOperationException("Guard rest became unavailable.");
                    restOwners.Add(guard.Post.RestCell.Value, guard.Id);
                    ChangeDuty(guard, ExpeditionGuardActivity.GoingToRest);
                    continue;
                }
                if (action == CharacterActionKeys.Eat)
                {
                    WalkTo(guard, fort.DiningCell, ExpeditionGuardActivity.GoingToMeal, seconds);
                    if (guard.Cell == fort.DiningCell && pantry.TryReserve(guard.Id, fort.RationItem, 1, out var meal))
                    {
                        if (meal.TryConsumeIf(() => actors.TryEat(guard.Id, fort.RationItem, servingActivity, fort.Id, guard.Cell)))
                        {
                            ReadCondition(guard);
                            ChangeDuty(guard, ExpeditionGuardActivity.ReturningToDuty);
                        }
                        else meal.Release();
                    }
                    continue;
                }
                if (guard.Activity != ExpeditionGuardActivity.Duty)
                {
                    var post = guard.DutyCell;
                    WalkTo(guard, post, ExpeditionGuardActivity.ReturningToDuty, seconds);
                    if (guard.Cell == post) ChangeDuty(guard, ExpeditionGuardActivity.Duty);
                    continue;
                }
                if (guard.IsPatrol && !FightingAtPost(guard, party)) MovePatrol(guard, seconds);
            }
        }

        private void EndRest(Guard guard)
        {
            if (guard.RestActivity == null) return;
            if (guard.Post?.RestCell is CellCoord bed && restOwners.TryGetValue(bed, out var owner) && owner == guard.Id)
                restOwners.Remove(bed);
            guard.RestActivity = null; guard.RestElapsed = 0;
            ChangeDuty(guard, ExpeditionGuardActivity.ReturningToDuty);
        }

        private bool FightingAtPost(Guard guard, IReadOnlyList<SiegeMember> party)
        {
            foreach (var m in party)
                if (m.Entry != null && !m.Down && m.Order == ExpeditionOrder.Assault && InContact(guard.Cell, m.Cell) &&
                    Spots(guard, m.Cell)) return true;
            return false;
        }
        private static void ChangeDuty(Guard guard, ExpeditionGuardActivity activity)
        {
            guard.Activity = activity;
            guard.Movement = null;
        }
        private void WalkTo(Guard guard, CellCoord target, ExpeditionGuardActivity activity, double seconds)
        {
            if (guard.Activity != activity) ChangeDuty(guard, activity);
            if (guard.Cell == target) return;
            guard.Movement ??= new BattlefieldWalker(guard.Cell);
            guard.Movement.Advance(board.Terrain, target, seconds, guard.Condition.Walking, StepTime(guard));
            guard.Cell = guard.Movement.Cell;
        }
        private void MovePatrol(Guard guard, double seconds)
        {
            bool dwelling = guard.Index + guard.Direction < 0 || guard.Index + guard.Direction >= guard.Track.Count;
            guard.Remaining -= seconds * (dwelling ? 1 : guard.Condition.Walking);
            while (guard.Remaining <= 1e-9)
            {
                int next = guard.Index + guard.Direction;
                if (next < 0 || next >= guard.Track.Count)
                {
                    guard.Direction = -guard.Direction;
                    guard.Remaining += layout.StepDuration(guard.Cell, guard.Track[guard.Index + guard.Direction], StepTime(guard));
                }
                else
                {
                    guard.Index = next; guard.Cell = guard.Track[next];
                    guard.Remaining += next == 0 || next == guard.Track.Count - 1 ? Dwell(guard) :
                        layout.StepDuration(guard.Cell, guard.Track[guard.Index + guard.Direction], StepTime(guard));
                }
            }
        }
        private double PatrolTimeLimit(Guard guard)
        {
            double limit = Dwell(guard);
            for (int i = 1; i < guard.Track.Count; i++)
                limit = Math.Max(limit, layout.StepDuration(guard.Track[i - 1], guard.Track[i], StepTime(guard)));
            return limit;
        }

        internal bool InContact(CellCoord a, CellCoord b) => a == b || board.CanStep(a, b);
        private bool Spots(Guard guard, CellCoord cell) => guard.Cell == cell || (guard.IsPatrol || guard.Post != null) && guard.Activity == ExpeditionGuardActivity.Duty && board.CanSee(guard.Cell, cell, FacingOf(guard), Sight(guard));
        internal bool TryFindOpponent(SiegeMember member, out CellCoord cell)
        {
            if (member.Order == ExpeditionOrder.Assault)
                foreach (var guard in guards)
                    if (guard.Active && Spots(guard, member.Cell)) { cell = guard.Cell; return true; }
            cell = default; return false;
        }

        internal void Encounter(List<SiegeMember> members, double seconds, IExpeditionRoster roster)
        {
            foreach (var guard in guards)
            {
                if (!guard.Active) continue;
                CharacterAttack guardAttack = default;
                bool armedGuard = actors is ICharacterArmament arms && arms.TryReadAttack(guard.Id, out guardAttack);
                double guardInterval = armedGuard ? guardAttack.Interval : guard.Entry.StrikeInterval;
                targets.Clear();
                // A sentry can raise the alarm on noise from behind. Firing still requires sight and reach.
                bool listening = !Alarm && layout.AssaultSound != null && guard.Activity == ExpeditionGuardActivity.Duty &&
                    (guard.IsPatrol || guard.Post != null);
                double sensitivity = -1;
                foreach (var m in members)
                {
                    if (m.Entry == null || m.Down) continue;
                    if (listening && !Alarm && m.Order == ExpeditionOrder.Assault)
                    {
                        var sound = layout.AssaultSound;
                        if (sensitivity < 0 && (actors is not IGuardPerception senses ||
                            !senses.TryReadCapacity(guard.Id, sound.Capacity, out sensitivity)))
                            throw new InvalidOperationException("Missing guard sense " + sound.Capacity + " on " + guard.Id);
                        if (sound.IsAudible(guard.Cell, m.Cell, sensitivity) && board.Grid.HasLineOfSight(guard.Cell, m.Cell))
                            Alarm = true;
                    }
                    if (Spots(guard, m.Cell) && (!armedGuard || WeaponReaches(guard.Cell, m.Cell, guardAttack.Range))) targets.Add(m);
                }
                if (targets.Count == 0) continue;
                Alarm = true;
                if (actors is ICharacterWeaponUse guardUse && guardUse.TryReadWeapon(guard.Id, out _))
                {
                    var victim = targets[0];
                    EngagementExecutor.Advance(guardUse,new WeaponEngagement(guard.Id, victim.Id, fort.Id, guard.Cell.X, guard.Cell.Y, victim.Cell.X, victim.Cell.Y, board.Grid.HasLineOfSight(guard.Cell, victim.Cell)), seconds);
                    victim.ReadBody(roster); continue;
                }
                guard.Combat.Advance(seconds);
                while (guard.Active && targets.Count > 0 && guard.Combat.Elapsed >= guardInterval)
                {
                    int target = guard.Combat.Count % targets.Count;
                    if (!guard.Combat.TryTake(guardInterval, out uint seed)) throw new InvalidOperationException("Lost ready guard attack.");
                    var member = targets[target];
                    double injury = armedGuard ? guardAttack.InjuryFraction : guard.Entry.StrikeDamage;
                    if (injury > 0 && !roster.TryHit(member.Id, seed, injury))
                        throw new InvalidOperationException("No body for fortress strike: " + member.Id);
                    member.ReadBody(roster);
                    if (member.Down) targets.RemoveAt(target);
                }
                if (!guard.Active || targets.Count == 0) guard.Combat.EndContact(guardInterval);
            }
            // Each assault member owns its attack clock, including unarmed members.
            // A guard using equipment must not skip their retaliation.
            foreach (var member in members)
                {
                    if (member.Entry == null || member.Down || member.Order != ExpeditionOrder.Assault) continue;
                    CharacterAttack attack=default;
                    bool armed=roster is ICharacterArmament memberWeapons && memberWeapons.TryReadAttack(member.Id,out attack);
                    Guard target = null; long nearest = long.MaxValue;
                    foreach (var guard in guards)
                    {
                        if (!guard.Active || !(armed ? WeaponReaches(member.Cell, guard.Cell, attack.Range) : InContact(member.Cell,guard.Cell))) continue;
                        long dx = (long)member.Cell.X - guard.Cell.X, dy = (long)member.Cell.Y - guard.Cell.Y;
                        long distance = dx * dx + dy * dy;
                        if (distance < nearest) { target = guard; nearest = distance; }
                    }
                    double interval=armed?attack.Interval:member.Entry.StrikeInterval;
                    if (target == null) { member.EquipmentCombat.EndContact(interval); continue; }
                    if (roster is ICharacterWeaponUse use && use.TryReadWeapon(member.Id, out _))
                    {
                        EngagementExecutor.Advance(use,new WeaponEngagement(member.Id, target.Id, fort.Id, member.Cell.X, member.Cell.Y, target.Cell.X, target.Cell.Y, board.Grid.HasLineOfSight(member.Cell, target.Cell)), seconds);
                        ReadCondition(target); continue;
                    }
                    member.EquipmentCombat.Advance(seconds);
                    while (target.Active && member.EquipmentCombat.TryTake(interval, out uint seed))
                    {
                        double injury=armed?attack.InjuryFraction:Math.Min(1,interval/target.Entry.GuardStrength);
                        if (!actors.TryHit(target.Id, seed, injury)) throw new InvalidOperationException("Cannot apply assault wound.");
                        ReadCondition(target);
                    }
                }
        }
        private bool WeaponReaches(CellCoord from, CellCoord to, double range)
        {
            long dx = (long)from.X - to.X, dy = (long)from.Y - to.Y;
            return dx * dx + dy * dy <= range * range && board.Grid.HasLineOfSight(from, to);
        }

        internal string CaptureEscort(string id, string prisonId, IReadOnlyList<SiegeMember> members)
        {
            foreach (var guard in guards)
            {
                if (guard.Id != id || guard.Condition.Recruited || guard.Condition.Captured) continue;
                foreach (var m in members)
                    if (m.Entry != null && !m.Down && InContact(m.Cell, guard.Cell) && actors.CanCapture(id, prisonId, m.Id)) return m.Id;
            }
            return null;
        }
        internal bool TryCapture(string id, string escort, string prisonId, out string reason)
        {
            var guard = guards.Find(candidate => candidate.Id == id);
            if (guard == null) { reason = "경비를 찾을 수 없습니다."; return false; }
            if (!actors.TryCapture(id, fort.Id, escort, guard.Cell, prisonId, out reason)) return false;
            EndRest(guard);
            ReadCondition(guard);
            return true;
        }
        internal bool ReturnCaptives(Predicate<string> returningEscort)
        {
            foreach (var guard in guards)
                if (guard.Condition.Captured && !actors.ReturnCaptured(guard.Id, returningEscort)) return false;
            return true;
        }

        internal void Capture(SavedFortGarrison state)
        {
            state.openedContainers = new string[openedContainers.Count]; openedContainers.CopyTo(state.openedContainers);
            state.hasRecruitment = recruitments.Count > 0;
            state.recruitment = recruitments.Count > 0 ? recruitments[0].Capture() : null;
            state.recruitmentPrograms = new SavedFortRecruitment[Math.Max(0,recruitments.Count-1)];
            for (int i=1;i<recruitments.Count;i++) state.recruitmentPrograms[i-1]=recruitments[i].Capture();
            state.hasEconomy = economy != null; state.production = economy?.Capture();
            state.supplyStock = null;
            if (economy != null)
            {
                var stock = pantry.CaptureDurableStock(); state.supplyStock = new SavedProvisionStack[stock.Length];
                for (int i=0;i<stock.Length;i++) state.supplyStock[i] = new SavedProvisionStack { item = stock[i].Item, units = stock[i].Count };
            }
            state.fort = fort.Id; state.guardLayoutRevision = layout.Revision; state.rosterVersion = 1;
            state.rationItem = fort.RationItem; state.food = pantry.CaptureLots();
            state.rations = economy == null && state.food.Length == 0 ? pantry.Count(fort.RationItem) : 0;
            state.guards = new SavedFortGuard[guards.Count];
            state.patrolIndex = patrol?.Index ?? index; state.patrolDirection = patrol?.Direction ?? direction;
            state.patrolRemaining = patrol?.Remaining ?? remaining; state.alarm = Alarm;
            for (int i = 0; i < guards.Count; i++)
            {
                var g = guards[i];
                state.guards[i] = new SavedFortGuard { entry = g.Entry.Id, actor = g.Id, recruitment = g.Recruitment, source = g.Source, awayPlan = g.AwayPlan,
                    x = g.Cell.X, y = g.Cell.Y, activity = g.Activity, elapsed = g.Combat.Elapsed % g.Entry.StrikeInterval, strikes = g.Combat.Count,
                    hasPostState = true, patrolIndex = g.Index, patrolDirection = g.Direction, patrolRemaining = g.Remaining,
                    restActivity = g.RestActivity, restElapsed = g.RestElapsed };
            }
        }

        internal void Restore(SavedFortGarrison state, int version)
        {
            openedContainers.Clear();
            foreach (var id in state.openedContainers ?? Array.Empty<string>())
                if (FindContainer(id) == null || !openedContainers.Add(id)) throw new ArgumentException("Unknown or repeated opened container: " + id);
            bool legacy = version < 57;
            if(version>=84&&state.rosterVersion!=1)throw new ArgumentException("Invalid garrison roster format.");
            if (state.guards == null) throw new ArgumentException("Missing fortress guard records.");
            if (version != 55)
            {
                bool perGuard = state.guards.Length > 0 && Array.TrueForAll(state.guards, row => row != null && row.hasPostState);
                if (!perGuard && (state.patrolIndex < 0 || state.patrolIndex >= track.Count || Math.Abs((long)state.patrolDirection) != 1 ||
                    !(state.patrolRemaining >= 0 && state.patrolRemaining <= Math.Max(layout.PatrolDwellSeconds, layout.PatrolStepSeconds) + 1e-6)))
                    throw new ArgumentException("Invalid fortress patrol.");
                index = state.patrolIndex; direction = state.patrolDirection; remaining = state.patrolRemaining; Alarm = state.alarm;
            }
            if (!legacy && economy == null)
            {
                if (state.rationItem != fort.RationItem || state.rations < 0 || state.rations > pantry.Capacity)
                    throw new ArgumentException("Invalid ration stock in " + fort.Id);
                pantry = StockInventory.FromSavedStock(fort.InitialRations,
                    state.rations == 0 ? Array.Empty<InventoryStack>() : new[] { new InventoryStack(fort.RationItem, state.rations) },
                    item => item == fort.RationItem, food: state.food);
            }
            // Pre-v57 guards already received their original fresh pantry in the legacy constructor.
            if (!legacy) BindPantry(state.food);
            restOwners.Clear();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var saved in state.guards)
            {
                if (saved == null || saved.entry == null || !seen.Add(version >= 84 ? saved.actor : saved.entry)) throw new ArgumentException("Duplicate or missing guard post.");
                var guard = guards.Find(g => version >= 84 ? g.Id == saved.actor && g.Entry.Id == saved.entry : g.Entry.Id == saved.entry);
                if (guard == null)
                {
                    // Earlier files had one row per entrance, including unstaffed posts.
                    if (legacy && saved.strength == 0 && saved.strikes == 0 && saved.elapsed == 0 &&
                        IsUnstaffed(saved.entry)) continue;
                    throw new ArgumentException("Unknown guard post: " + saved.entry);
                }
                if (!(saved.elapsed >= 0 && saved.elapsed < guard.Entry.StrikeInterval) || saved.strikes < 0)
                    throw new ArgumentException("Invalid guard combat progress: " + guard.Id);
                guard.Combat.Restore(saved.elapsed, saved.strikes, guard.Entry.StrikeInterval);
                if (saved.hasPostState)
                {
                    if (saved.patrolIndex < 0 || saved.patrolIndex >= Math.Max(1, guard.Track.Count) || Math.Abs((long)saved.patrolDirection) != 1 ||
                        !double.IsFinite(saved.patrolRemaining) || saved.patrolRemaining < 0 || saved.patrolRemaining > PatrolTimeLimit(guard) + 1e-6)
                        throw new ArgumentException("Invalid guard patrol state: " + guard.Id);
                    guard.Index = saved.patrolIndex; guard.Direction = saved.patrolDirection; guard.Remaining = saved.patrolRemaining;
                }
                else if (guard == patrol) { guard.Index = index; guard.Direction = direction; guard.Remaining = remaining; }
                guard.RestActivity = string.IsNullOrEmpty(saved.restActivity) ? null : saved.restActivity;
                guard.RestElapsed = saved.restElapsed;
                if (!double.IsFinite(guard.RestElapsed) || guard.RestElapsed < 0 ||
                    (guard.RestActivity == null ? guard.RestElapsed != 0 : guard.Post?.RestCell == null))
                    throw new ArgumentException("Invalid guard rest: " + guard.Id);
                if (legacy)
                {
                    if (!(saved.strength >= 0 && saved.strength <= guard.Entry.GuardStrength))
                        throw new ArgumentException("Invalid legacy guard strength: " + guard.Id);
                    actors.RestoreLegacyReadiness(guard.Id, saved.strength / guard.Entry.GuardStrength);
                    guard.Cell = guard.DutyCell;
                }
                else
                {
                    if (saved.actor != guard.Id || saved.activity < ExpeditionGuardActivity.Duty || saved.activity > ExpeditionGuardActivity.Resting || saved.activity == ExpeditionGuardActivity.Down || saved.activity == ExpeditionGuardActivity.Recruited)
                        throw new ArgumentException("Invalid guard identity or duty: " + guard.Id);
                    var cell = layout.RestorePosition(new CellCoord(saved.x, saved.y), state.guardLayoutRevision);
                    var post = guard.DutyCell;
                    if (!layout.IsFloor(cell) || board.Route(guard.Entry.GuardCell, cell) == null ||
                        saved.activity == ExpeditionGuardActivity.Duty && cell != post)
                        throw new ArgumentException("Invalid guard location: " + guard.Id);
                    bool resting = saved.activity == ExpeditionGuardActivity.GoingToRest || saved.activity == ExpeditionGuardActivity.Resting;
                    if (resting != (guard.RestActivity != null) || saved.activity == ExpeditionGuardActivity.Resting && cell != guard.Post.RestCell.Value)
                        throw new ArgumentException("Invalid guard bed state: " + guard.Id);
                    if (resting)
                    {
                        double probe = guard.RestElapsed;
                        if (!actors.AdvanceRest(guard.Id, guard.RestActivity, 0, ref probe, out _))
                            throw new ArgumentException("Unknown or completed guard rest: " + guard.Id);
                    }
                    guard.Cell = cell; ChangeDuty(guard, saved.activity);
                }
                if(version>=84) {
                    if(saved.awayPlan<0 || (saved.awayPlan==0)!=string.IsNullOrEmpty(saved.source))throw new ArgumentException("Invalid guard deployment.");
                    guard.AwayPlan=saved.awayPlan;guard.Source=string.IsNullOrEmpty(saved.source)?null:saved.source;
                    if(guard.AwayPlan!=0&&guard.RestActivity!=null)throw new ArgumentException("Away guard owns a bed.");
                }
                if(guard.AwayPlan==0)ReadCondition(guard);
                if (guard.RestActivity != null && !restOwners.TryAdd(guard.Post.RestCell.Value, guard.Id))
                    throw new ArgumentException("Duplicate guard bed reservation: " + guard.Id);
            }
            foreach (var guard in guards)
                if (!seen.Contains(version >= 84 ? guard.Id : guard.Entry.Id)) throw new ArgumentException("Missing guard: " + guard.Id);
        }

        internal bool TryFindRemainingOpponent(SiegeMember member,out CellCoord target) {
            target=default;long best=long.MaxValue;bool found=false;
            foreach(var guard in guards) {
                if(guard.AwayPlan!=0)continue;ReadCondition(guard);if(!guard.Active)continue;
                long distance=Math.Abs((long)member.Cell.X-guard.Cell.X)+Math.Abs((long)member.Cell.Y-guard.Cell.Y);
                if(distance>=best||board.Route(member.Cell,guard.Cell)==null)continue;
                best=distance;target=guard.Cell;found=true;
            }
            return found;
        }
        internal bool HasResistance {
            get { foreach(var guard in guards) {if(guard.AwayPlan!=0)continue;ReadCondition(guard);if(guard.Active)return true;}return false; }
        }
        private bool CanMuster(Guard guard)
        {
            if(guard.AwayPlan!=0||guard.Reserved)return false;
            ReadCondition(guard);
            return guard.Active && guard.Condition.Walking>0 && guard.RestActivity==null &&
                (guard.Activity==ExpeditionGuardActivity.Duty||guard.Activity==ExpeditionGuardActivity.ReturningToDuty);
        }
        internal int AvailableForMuster(string recruitment = null)
        { int count=0;foreach(var guard in guards)if(Matches(guard,recruitment)&&CanMuster(guard))count++;return count; }
        private bool Matches(Guard guard,string program) => program == null || guard.Recruitment == program || guard.Recruitment == null && fort.Recruitments.Count == 1 && fort.Recruitment?.Id == program;
        internal bool TryReserve(string source,long plan,int count,out IGarrisonMuster muster,out string reason,int minimumRemaining=0,string recruitment=null) {
            muster=null;
            if(string.IsNullOrWhiteSpace(source)||plan<1||count<1||minimumRemaining<0){reason="잘못된 수비대 동원 요청입니다.";return false;}
            var selected=new List<Guard>();
            int eligible=0;
            foreach(var guard in guards) {
                if(!Matches(guard,recruitment)||!CanMuster(guard))continue;
                eligible++;if(selected.Count<count)selected.Add(guard);
                if((long)eligible>=(long)count+minimumRemaining)break;
            }
            if((long)eligible<(long)count+minimumRemaining){reason="잔류 인원을 남기고 출정할 수 있는 수비대원이 부족합니다.";return false;}
            foreach(var guard in selected)guard.Reserved=true;
            muster=new Muster(selected.ToArray(),source,plan);reason=null;return true;
        }
        private static InventoryStack[] InitialDepotStock(FortDefinition fort)
        {
            var quantities=new Dictionary<string,int>(StringComparer.Ordinal);
            if(fort.InitialRations>0)quantities.Add(fort.RationItem,fort.InitialRations);
            foreach(var row in fort.Economy.InitialStock){quantities.TryGetValue(row.Item,out int count);quantities[row.Item]=checked(count+row.Count);}
            var rows=new InventoryStack[quantities.Count];int i=0;foreach(var pair in quantities)rows[i++]=new(pair.Key,pair.Value);return rows;
        }
        internal int AvailableRaidSupplies(string item)=>depot?.Inventory.Available(item)??0;
        internal bool TryPrepareRaidSupplies(string owner,IReadOnlyList<StockTransferTarget> targets,out StockInventory.TransferBatch batch,out string reason)
        {
            batch=null;
            if(depot==null || !depot.Inventory.TryPrepareTransfers(owner,targets,out batch))
            {reason="The origin lacks unreserved provisions or the selected bags lack capacity.";return false;}
            reason=null;return true;
        }
        internal bool TryReadDeployment(string id,out GarrisonDeploymentView view) {
            foreach(var guard in guards)if(guard.Id==id&&guard.AwayPlan!=0){view=new(fort.Id,guard.Source,guard.AwayPlan);return true;}
            view=default;return false;
        }
        internal bool TryReceiveReturn(string id,out string reason) {
            foreach(var guard in guards)if(guard.Id==id&&guard.AwayPlan!=0) {
                if(!actors.TryRead(id,out var condition)||condition.Recruited||condition.Captured){reason="수비대에 복귀할 수 없는 인물입니다.";return false;}
                guard.AwayPlan=0;guard.Source=null;guard.Condition=condition;guard.Cell=guard.DutyCell;guard.Reserved=false;
                ChangeDuty(guard,ExpeditionGuardActivity.Duty);reason=null;return true;
            }
            reason="복귀를 기다리는 수비대원이 아닙니다.";return false;
        }
        internal bool TryTransferReturn(string id,FortGarrison destination,out string reason) {
            if(ReferenceEquals(this,destination))return TryReceiveReturn(id,out reason);
            var original=guards.Find(g=>g.Id==id&&g.AwayPlan!=0);
            FortEntrance post=null;foreach(var e in destination.fort.Entrances)if(e.GuardStrength>0){post=e;break;}
            if(original==null||post==null||destination.HasIdentity(id)||!actors.TryRead(id,out var condition)||condition.Recruited||condition.Captured)
            {reason="수비대 귀환 인계 조건을 충족하지 않습니다.";return false;}
            var returning=new Guard(destination.fort.Id,post,id){Condition=condition,Recruitment=original.Recruitment};
            foreach(var p in destination.fort.GuardPosts)if(p.EntryId==post.Id)returning.Post=p;
            if(returning.Post!=null) {
                CellCoord previous=post.GuardCell;
                foreach(var cell in returning.Post.Patrol) {
                    if(returning.Track.Count==0)returning.Track.Add(previous);
                    if(previous!=cell)returning.Track.AddRange(destination.board.Route(previous,cell)??throw new ArgumentException("Unreachable return post."));
                    previous=cell;
                }
            }
            returning.Remaining=destination.Dwell(returning);
            guards.Remove(original);destination.guards.Add(returning);reason=null;return true;
        }
        internal bool HasIdentity(string id)=>guards.Exists(g=>g.Id==id);
        internal void CopyIdentities(HashSet<string> output) {foreach(var g in guards)if(!output.Add(g.Id))throw new ArgumentException("Guard belongs to multiple garrisons: "+g.Id);}
        private sealed class Muster : IGarrisonMuster {
            private readonly Guard[] guards;
            private readonly string source;
            private readonly long plan;
            private bool open=true;
            public IReadOnlyList<string> Members {get;}
            internal Muster(Guard[] guards,string source,long plan) {
                this.guards=guards;this.source=source;this.plan=plan;
                var ids=new string[guards.Length];for(int i=0;i<ids.Length;i++)ids[i]=guards[i].Id;Members=Array.AsReadOnly(ids);
            }
            public bool TryDepart(GarrisonDeparture start,out string party,out string reason) {
                party=null;
                if(!open||start==null){reason="만료된 수비대 동원 예약입니다.";return false;}
                try {
                    if(!start(Members,out party,out reason)){Release();return false;}
                    if(string.IsNullOrWhiteSpace(party))throw new InvalidOperationException("Travel accepted a garrison without a party identity.");
                    foreach(var guard in guards){guard.AwayPlan=plan;guard.Source=source;guard.Reserved=false;}
                    open=false;return true;
                }catch {Release();throw;}
            }
            public void Release(){if(!open)return;foreach(var guard in guards)guard.Reserved=false;open=false;}
        }

        private bool IsUnstaffed(string entryId)
        {
            foreach (var entry in fort.Entrances)
                if (entry.Id == entryId) return entry.GuardStrength == 0;
            return false;
        }
    }
}
