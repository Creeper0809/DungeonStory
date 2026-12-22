using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Production;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    // A physical processor has one working position. The queue counts primary product units,
    // even when a recipe also produces by-products.
    internal sealed partial class FacilityProduction
    {
        private ProductionQueue<FacilityRecipe> orders = new();
        private long identityOrder;
        private string orderIdentity;
        private readonly FacilityNode node;
        private readonly StockExchange stock;
        private readonly Func<FacilityRecipe,bool> canStart;
        private readonly string reservationOwner;
        private readonly Construction.WorkArea workArea;
        private bool present;
        private ItemServiceWork Service => node.ItemService;
        private SavedItemService pendingItemService;
        private SavedHeldItemService[] pendingServiceHolds;
        private bool Servicing => pendingItemService != null || Service?.Active == true;
        internal void RestoreItemServiceClaims()
        {
            if (pendingItemService != null) { Service.Restore(pendingItemService); pendingItemService = null; }
            if (pendingServiceHolds != null) { Service.RestoreHolds(pendingServiceHolds); pendingServiceHolds = null; }
        }
        private StockExchange.Reservation intakeClaim;
        private bool PreparingIntake => intakeClaim.State == StockReservationState.Held;
        private bool CanIntake(FacilityRecipe recipe) => node.SupportsStaffedIntake(recipe);
        private static StockLoad Inputs(FacilityRecipe recipe) => StockLoad.FromRequirements(recipe.Inputs, row => (row.item, row.units));
        private static StockLoad Outputs(FacilityRecipe recipe) => StockLoad.FromRequirements(recipe.Outputs, row => (row.item, row.units));
        private bool CanPrepareIntake(FacilityRecipe recipe, bool requireSource = true) => CanIntake(recipe) &&
            (!requireSource || node.CanSupplyIntake(recipe)) &&
            node.WorkStockAvailability(Inputs(recipe), Outputs(recipe), null, 0) == StockExchangeAvailability.Ready;
        private bool ReserveIntake(bool requireSource = true)
        {
            if (!CanPrepareIntake(Recipe, requireSource)) return false;
            if (!node.TryReserveWorkStock(reservationOwner, Inputs(Recipe), Outputs(Recipe), null, 0, out intakeClaim)) return false;
            // The reservation notifies before intakeClaim receives its ticket and the queue projection changes.
            node.ProductionSupplyChanged();
            return true;
        }
        internal int IntakeDemand
        {
            get
            {
                Reconcile();
                return Worker != null && present && PreparingIntake && CanIntake(Recipe)
                    ? Math.Max(0, Recipe.FluidUnits - node.AvailableIntakeFluid(Recipe.Fluid, Recipe.FluidUnits)) : 0;
            }
        }
        private sealed class Automatic
        {
            internal string WorkIdentity;
            internal FacilityRecipe Recipe;
            internal ProductionRefillPlan Plan;
            internal ProductionStockScope Scope;
            internal ProductionOrder Batch;
            internal double Progress;
        }
        private readonly Dictionary<string,Automatic> plans=new(StringComparer.Ordinal);
        private Automatic automatic;
        private bool HasBatch => !Servicing && (automatic != null ? automatic.Batch?.InProgress>0 : orders.InProgress>0);
        internal bool HoldsProcessingPosition => present && (HasBatch || PreparingIntake || Servicing);
        private ProductionSupply Supply(Automatic row) => node.ReadProductionSupply(row.Scope,row.Recipe.Product);
        internal static int NetUnits(FacilityRecipe recipe,string item)
        {
            int units=0;
            for(int i=0;i<recipe.Outputs.Count;i++)
            {
                var row=recipe.Outputs[i];
                if(row.item==item)units+=row.units;
            }
            for(int i=0;i<recipe.Inputs.Count;i++)
            {
                var row=recipe.Inputs[i];
                if(row.item==item)units-=row.units;
            }
            if (recipe.Fluids != null)
            {
                foreach (var row in recipe.Fluids.Outputs) if (row.Kind == item) units = checked(units + row.Units);
                foreach (var row in recipe.Fluids.Inputs) if (row.Kind == item) units = checked(units - row.Units);
            }
            return units;
        }
        private Automatic FindAutomatic(bool showWaiting = false)
        {
            Automatic waiting = null;
            foreach (var row in plans.Values)
            {
                var recipe = row.Recipe;
                if (!node.IsRecipeUnlocked(recipe)) continue;
                if (row.Batch?.InProgress > 0) return row;
                if (!row.Plan.CanStart(Supply(row), NetUnits(recipe, recipe.Product))) continue;
                if (CanStartUnlocked(recipe)) return row;
                if (showWaiting && waiting == null) waiting = row;
            }
            return waiting;
        }
        private bool Select()
        {
            if(HasBatch || PreparingIntake)return true;
            long ready = orders.FindReady(canStart,Worker,!node.Definition.RequiresProductionResident);
            if (ready != 0) orders.Select(ready);
            automatic=ready==0?FindAutomatic():null;
            if(automatic!=null)orders.Deselect();
            return ready!=0 || automatic!=null;
        }
        private bool CanStart(FacilityRecipe recipe) => node.IsRecipeUnlocked(recipe) && CanStartUnlocked(recipe);
        private bool CanStartUnlocked(FacilityRecipe recipe) =>
            node.HasProductionSpace(recipe) && recipe.PossibleBatches(stock)>0 || CanPrepareIntake(recipe);
        internal bool Configure(FacilityRecipe recipe,int start,int target,ProductionStockScope scope)
        {
            if(recipe==null || start<0 || target<=start || !Enum.IsDefined(typeof(ProductionStockScope),scope) ||
                NetUnits(recipe,recipe.Product)<=0 || scope==ProductionStockScope.Facility && target>node.ProductionCapacity(recipe))return false;
            if(!plans.TryGetValue(recipe.Key,out var row))
                plans.Add(recipe.Key,row=new Automatic{Recipe=recipe,Plan=new ProductionRefillPlan(start,target),Scope=scope});
            else {row.Plan.Configure(start,target);row.Scope=scope;}
            Reconcile();row.Plan.Observe(Supply(row));return true;
        }
        internal bool Pause(string recipe)
        {
            if (Service?.Active == true && recipe == Service.RuleId) return HoldService(true);
            if(recipe==null || !plans.TryGetValue(recipe,out var row) || row.Plan.Paused)return false;
            row.Plan.Pause();if(automatic==row)StopBatch();else StopAutomatic(row);return true;
        }
        internal bool ReadStoredPlan(string recipe,out double progress)
        {
            progress=0;
            if(recipe==null || !plans.TryGetValue(recipe,out var row) || row==automatic || !(row.Batch?.InProgress>0))return false;
            progress=row.Progress;return true;
        }
        internal bool ReadPlan(string recipe,out ProductionRefillSnapshot view)
        {
            view=default;if(recipe==null || !plans.TryGetValue(recipe,out var row))return false;
            var supply=Supply(row);
            var waiting=!node.HasProductionWater?ProductionRefillStatus.WaitingResources:
                node.WorkPowerFraction<=0?ProductionRefillStatus.WaitingPower:
                !(CanStartUnlocked(row.Recipe) || automatic == row && PreparingIntake)?ProductionRefillStatus.WaitingResources:
                node.Definition.RequiresProductionResident && Worker==null?ProductionRefillStatus.WaitingWorker:ProductionRefillStatus.Refilling;
            view=row.Plan.Read(supply,row.Batch?.InProgress??0,NetUnits(row.Recipe,row.Recipe.Product),row.Scope,waiting);return true;
        }
        private static void StopAutomatic(Automatic row)
        {
            if (row.Batch?.InProgress > 0) row.Batch.Cancel();
            row.Batch = null; row.Progress = 0;
        }
        private void Reconcile()
        {
            if (Servicing) return;
            if (orders.ReleaseExpiredStoredBatches()) node.ProductionSupplyChanged();
            foreach (var row in plans.Values)
                if (row != automatic && row.Batch?.InProgress > 0 &&
                    (row.Batch.InputsExpired || row.Plan.Paused || Supply(row).Coverage > row.Plan.Target))
                { StopAutomatic(row); node.ProductionSupplyChanged(); }
            if (orders.InputsExpired || automatic?.Batch?.InputsExpired == true || Worker != null && !HasBatch && !PreparingIntake) StopBatch();
            if(automatic!=null && (HasBatch || PreparingIntake) && (automatic.Plan.Paused || Supply(automatic).Coverage>automatic.Plan.Target))StopBatch();
            foreach(var row in plans.Values)if(!row.Plan.Paused)row.Plan.Observe(Supply(row));
        }
        internal long QueuedNet(string item)
        {
            long result=0;
            var queue=orders.ReadQueue();
            for(int index=0;index<queue.Count;index++)
            {
                var entry=queue[index];
                var recipe=node.Definition.FindProductionRecipe(entry.RecipeKey);
                int batches=(entry.Target-entry.Completed)/recipe.UnitsPerBatch;
                if(entry.InProgress>0 || entry.IsCurrent && PreparingIntake && automatic==null)batches--;
                result+=(long)batches*NetUnits(recipe,item);
            }
            return result;
        }

        internal FacilityProduction(FacilityNode node, StockExchange stock)
        {
            this.node = node;
            this.stock = stock;
            canStart = CanStart;
            reservationOwner = "production/" + node.Id;
            foreach(var plan in node.Definition.ProductionPlans) Configure(node.Definition.FindProductionRecipe(plan.RecipeKey),plan.Start,plan.Target,plan.Scope);
            if (node.Definition.RequiresProductionResident && !node.Definition.RequiresWaterBank)
                workArea = new Construction.WorkArea(node.Cell, node.Definition.ShapeAt(node.Rotation)).WithBodyHeightSideApproaches();
        }

        internal string Worker { get; private set; }
        internal string IncomingWorker { get; private set; }
        internal bool HoldsWorker(string resident) => resident!=null && (Worker==resident || IncomingWorker==resident);
        internal bool OffersClaim => OffersWork && (Worker==null || IncomingWorker==null && (automatic!=null || orders.HasHigherPriority));
        internal double Progress => Servicing ? Service.Progress : automatic?.Progress ?? orders.Progress;
        private void AddWork(double fraction)
        { if (automatic != null) automatic.Progress += fraction; else orders.AdvanceWork(fraction); }
        private FacilityRecipe Recipe => automatic?.Recipe ?? orders.CurrentRecipe ?? node.Definition.Recipe;
        // An incoming replacement has not taken possession of the batch yet.
        internal string AssignedProduct(string resident) =>
            resident != null && Worker == resident && !Servicing ? (automatic?.Recipe ?? orders.CurrentRecipe)?.Product : null;
        internal bool TryReadCurrentRecipe(string resident, out string formula, out string product)
        {
            formula = product = null;
            if (resident == null || Worker != resident || !present || Servicing || PreparingIntake || !HasBatch)
                return false;
            var recipe = Recipe;
            if (recipe == null || string.IsNullOrEmpty(recipe.WorkSpeedFormula) || string.IsNullOrEmpty(recipe.Product))
                return false;
            formula = recipe.WorkSpeedFormula;
            product = recipe.Product;
            return true;
        }

        private bool HasInputs
        {
            get
            {
                var recipe = Recipe;
                return node.HasProductionSpace(recipe) && recipe.PossibleBatches(stock) > 0;
            }
        }
        internal bool OffersWork
        {
            get
            {
                if (!node.Definition.RequiresProductionResident || !node.HasProductionWater) return false;
                if(Worker!=null || Servicing)return true;
                if(node.WorkPowerFraction<=0)return false;
                if(orders.FindReady(canStart)!=0)return true;
                return FindAutomatic()!=null || Service?.Available == true;
            }
        }

        internal ProductionOrderView Read()
        {
            if (Servicing && pendingItemService == null) return ProductionOrderView.ItemService(Service.Product, Service.RuleId, Service.Dismantle);
            var selected=HasBatch || PreparingIntake?automatic:orders.CurrentRecipe==null?FindAutomatic(showWaiting: true):null;
            if(selected!=null && ReadPlan(selected.Recipe.Key,out var plan))
                return ProductionOrderView.Automatic(selected.Recipe,node.Definition.RequiresProductionResident,plan,orders.ReadQueue().Count);
            return orders.Read(node.Definition.Recipe,node.Definition.RequiresProductionResident);
        }
        internal IReadOnlyList<ProductionQueueEntry> ReadQueue() => orders.ReadQueue();
        internal bool TryEnqueue(FacilityRecipe recipe, int units)
        {
            if(!orders.TryEnqueue(recipe,units))return false;
            node.ProductionSupplyChanged();return true;
        }

        private bool StartBatch(bool alreadySelected=false)
        {
            if(!alreadySelected) { Reconcile();if(!Select())return false; }
            if(HasBatch)return true;
            if(node.HasKitchenPreparation)return false;
            // The same synchronous command transfers the existing stock/space claim to the normal batch.
            if (PreparingIntake)
            {
                if (node.AvailableIntakeFluid(Recipe.Fluid, Recipe.FluidUnits) < Recipe.FluidUnits) return false;
                if (!intakeClaim.Release()) throw new InvalidOperationException("Intake preparation claim was lost.");
            }
            if(!HasInputs)return false;
            bool started;
            if(automatic==null)started=orders.TryStart(stock,reservationOwner);
            else
            {
                if(!automatic.Plan.CanStart(Supply(automatic),NetUnits(automatic.Recipe,automatic.Recipe.Product)))return false;
                automatic.Batch=new ProductionOrder(automatic.Recipe.UnitsPerBatch);
                started=automatic.Batch.TryStart(0,new ProductionBatchInputs(automatic.Recipe,stock),reservationOwner+"/automatic/"+automatic.Recipe.Key);
                if (started) automatic.WorkIdentity = "automatic/" + Guid.NewGuid().ToString("N");
            }
            // Inventory notifies before the queue updates its in-progress quantity.
            if(started)node.ProductionSupplyChanged();
            return started;
        }

        internal void AdoptRunningBatch(double progress)
        {
            if (StartBatch()) AddWork(progress);
        }

        private long ReadyFor(string resident) => orders.FindReady(canStart,resident,false);
        internal string CaptureWork(string resident)
        {
            if (Worker == resident && Servicing) return Service.Identity ?? "service/" + pendingItemService.instance;
            if (Worker != resident || !HasBatch) return null;
            if (automatic != null) return automatic.WorkIdentity;
            if (identityOrder != orders.CurrentId)
            {
                identityOrder = orders.CurrentId;
                orderIdentity = identityOrder.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return orderIdentity;
        }
        internal bool HasWork(string resident, string work)
        {
            if (work == null) return false;
            if (Servicing && (Service.Identity ?? "service/" + pendingItemService.instance) == work) return true;
            if (work.StartsWith("automatic/", StringComparison.Ordinal))
            {
                foreach (var plan in plans.Values) if (plan.WorkIdentity == work) return plan.Batch?.InProgress > 0;
                return false;
            }
            if (!long.TryParse(work, out long id)) return false;
            foreach (var row in orders.ReadQueue())
                if (row.OrderId == id) return row.InProgress > 0 && (row.AssignedWorker == null || row.AssignedWorker == resident);
            return false;
        }
        internal bool TryResumeWork(string resident, string work)
        {
            if (!HasWork(resident, work) || Worker != null || IncomingWorker != null) return false;
            if (Servicing && Service.Identity == work) return TryAssign(resident);
            long ready = ReadyFor(resident);
            if (work.StartsWith("automatic/", StringComparison.Ordinal))
            {
                if (ready != 0 || FindAutomatic()?.WorkIdentity != work) return false;
            }
            else if (!long.TryParse(work, out long id) || ready != id) return false;
            return TryAssign(resident);
        }
        internal bool CanAssign(string resident)
        {
            if(string.IsNullOrWhiteSpace(resident) || !OffersWork)return false;
            if(HoldsWorker(resident))return true;
            if(IncomingWorker!=null)return false;
            long ready=ReadyFor(resident);
            if(Worker==null)return ready!=0 || FindAutomatic()!=null || Service?.Available == true;
            if(Servicing)return false;
            return ready!=0 && (automatic!=null || orders.IsHigherPriority(ready,orders.CurrentId));
        }
        private void ParkCurrent()
        {
            if(PreparingIntake && !intakeClaim.Release())throw new InvalidOperationException("Lost intake preparation claim.");
            orders.Deselect();automatic=null;Worker=null;present=false;
        }
        private bool BeginWork(string resident,long ready)
        {
            if (Servicing) { Worker = resident; present = false; node.ProductionSupplyChanged(); return true; }
            if(ready!=0) { orders.Select(ready);automatic=null; }
            else { automatic=FindAutomatic();orders.Deselect(); }
            if(ready==0 && automatic==null)
            {
                if (Service?.TryStart() != true) return false;
                Worker = resident; node.ProductionSupplyChanged(); return true;
            }
            Worker=resident;
            if(!HasBatch && !(CanIntake(Recipe)?ReserveIntake():StartBatch(true)))
            {Worker=null;return false;}
            node.ProductionSupplyChanged();return true;
        }
        internal bool TryAssign(string resident)
        {
            Reconcile();
            if(!CanAssign(resident))return false;
            if(HoldsWorker(resident))return true;
            if(Worker!=null) { IncomingWorker=resident;node.ProductionSupplyChanged();return true; }
            return BeginWork(resident,ReadyFor(resident));
        }
        internal void ReportPresence(string resident, CellCoord? stand)
        {
            bool atStation = stand.HasValue;
            if (atStation && node.Definition.RequiresWaterBank)
            {
                if (!CheckWorkArea(out var area)) return;
                atStation = stand.Value == area.Origin;
            }
            if(IncomingWorker==resident && atStation)
            {
                long ready=ReadyFor(resident);
                if(ready==0 || Worker!=null && automatic==null && !orders.IsHigherPriority(ready,orders.CurrentId))
                {IncomingWorker=null;node.ProductionSupplyChanged();return;}
                IncomingWorker=null;ParkCurrent();
                if(!BeginWork(resident,ready))return;
            }
            if (Worker != null && Worker == resident) present = atStation;
        }

        private void StopBatch()
        {
            bool hadBatch=HasBatch || PreparingIntake || Servicing;
            Service?.Cancel();
            if (PreparingIntake && !intakeClaim.Release()) throw new InvalidOperationException("Intake preparation claim could not be released.");
            if(automatic!=null)StopAutomatic(automatic);else orders.StopBatch();
            automatic=null;
            Worker = null;
            present = false;
            if(hadBatch)node.ProductionSupplyChanged();
        }
        internal void Suspend()
        {
            IncomingWorker=null; StopBatch(); orders.StopAllBatches();
            foreach (var row in plans.Values) StopAutomatic(row);
            node.ProductionSupplyChanged();
        }
        internal void StopForDestruction()
        {
            Suspend();
            while (orders.ReadQueue().Count > 0)
                if (!orders.CancelOrder()) throw new InvalidOperationException("Could not cancel destroyed facility production: " + node.Id);
            foreach (var plan in plans.Values) plan.Plan.Pause();
            node.ProductionSupplyChanged();
        }
        internal void Release(string resident)
        {
            if(IncomingWorker==resident){IncomingWorker=null;node.ProductionSupplyChanged();return;}
            if (Worker == null || Worker != resident) return;
            // Intake has no workpiece yet; its temporary extraction claim can be retried.
            if (PreparingIntake) { StopBatch(); return; }
            Worker = null;
            present = false;
            orders.Deselect();
            node.ProductionSupplyChanged();
        }
        internal bool CancelHead()
            => Service?.Active == true ? HoldService(false) : CancelSelectedOrder();
        private bool HoldService(bool keepProgress)
        {
            if (!Service.Hold(keepProgress)) return false;
            Worker = null;
            present = false;
            node.ProductionSupplyChanged();
            return true;
        }
        private bool CancelSelectedOrder()
        {
            if (!orders.CancelOrder()) return false;
            if (PreparingIntake && automatic == null && !intakeClaim.Release())
                throw new InvalidOperationException("Cancelled intake preparation claim could not be released.");
            node.ProductionSupplyChanged();
            if(Servicing || automatic != null && (HasBatch || PreparingIntake))return true;
            Worker = null;
            present = false;
            return true;
        }

        internal bool Prioritize(long orderId)
        {
            var queue=orders.ReadQueue();
            return queue.Count>0 && MoveBefore(orderId,queue[0].OrderId);
        }
        internal bool MoveBefore(long orderId,long beforeId)
        {
            if(!orders.MoveBefore(orderId,beforeId))return false;
            ReconsiderWorker();node.ProductionSupplyChanged();return true;
        }
        internal bool AssignOrderWorker(long orderId,string resident)
        {
            if(!orders.AssignWorker(orderId,resident))return false;
            ReconsiderWorker();node.ProductionSupplyChanged();return true;
        }
        internal bool Cancel(long orderId)
        {
            if(orders.CurrentId==orderId)return CancelSelectedOrder();
            if(!orders.CancelOrder(orderId))return false;
            ReconsiderWorker();node.ProductionSupplyChanged();return true;
        }
        internal bool ReconsiderWorker()
        {
            if (!CheckWorkArea(out var area)) return false;
            if (IncomingWorker != null && !node.CanProductionWorkerOperate(IncomingWorker, area, false)) Release(IncomingWorker);
            if (Worker != null && !node.CanProductionWorkerOperate(Worker, area, present)) Release(Worker);
            if (Servicing) return true;
            if(IncomingWorker!=null)
            {
                long incoming=ReadyFor(IncomingWorker);
                if(incoming==0 || Worker!=null && automatic==null && !orders.IsHigherPriority(incoming,orders.CurrentId))
                    IncomingWorker=null;
            }
            if (Worker == null) return true;
            long ready=ReadyFor(Worker);
            bool allowed=automatic!=null || orders.AllowsWorker(orders.CurrentId,Worker);
            if(!allowed || ready!=0 && (automatic!=null || orders.IsHigherPriority(ready,orders.CurrentId)))
            {
                string resident=Worker;bool wasPresent=present;
                ParkCurrent();
                if(ready!=0 && BeginWork(resident,ready))present=wasPresent;
                node.ProductionSupplyChanged();
            }
            return true;
        }
        private bool CheckWorkArea(out Construction.WorkArea area)
        {
            area = workArea;
            if (!node.Definition.RequiresWaterBank) return true;
            if (node.TryGetWaterBank(out var stand))
            {
                area = Construction.WorkArea.ForStandingCell(stand);
                return true;
            }
            // Release the station, keeping the reserved batch and work already done.
            if (IncomingWorker != null) Release(IncomingWorker);
            if (Worker != null) Release(Worker);
            return false;
        }

        private double WorkRate(FacilityRecipe recipe) => Worker != null && recipe.WorkSpeedFormula != null
            ? node.ProductionRate(Worker, recipe.WorkSpeedFormula) : 1;

        internal double PrepareExtraction(double poweredSeconds)
        {
            Reconcile();
            if(poweredSeconds<=0 || node.Definition.RequiresProductionResident&&!present || !Select() || !HasBatch&&!StartBatch())return 0;
            var recipe = Recipe;
            // A speed-adjusted staffed batch releases its worker before another cycle can start.
            bool staffedRate = Worker != null && recipe.WorkSpeedFormula != null;
            double batches = 1 - Progress + (staffedRate ? 0 : recipe.PossibleBatches(stock));
            double work = Math.Min(poweredSeconds * WorkRate(recipe), batches * recipe.Seconds);
            return work * recipe.UnitsPerBatch / recipe.Seconds;
        }
        internal double Advance(double poweredSeconds,double resourceUnits=double.PositiveInfinity)
        {
            if (Servicing)
            {
                if (!present || Worker == null || poweredSeconds <= 0) return 0;
                string producer = Worker, product = Service.Product; bool dismantled = Service.Dismantle;
                bool completed = Service.Advance(poweredSeconds, out double serviceUsed);
                if (completed)
                {
                    Worker = null; present = false; node.ProductionSupplyChanged();
                    node.FinishedItemService(producer, product, dismantled);
                }
                return serviceUsed;
            }
            Reconcile();
            if(!node.Definition.RequiresProductionResident)
            {
                long ready=orders.FindReady(canStart);
                if(ready!=0 && (automatic!=null || orders.IsHigherPriority(ready,orders.CurrentId)))
                { ParkCurrent();orders.Select(ready);node.ProductionSupplyChanged(); }
            }
            if (poweredSeconds <= 0 || node.Definition.RequiresProductionResident && !present) return 0;
            double remaining = poweredSeconds;
            while (remaining > 0 && resourceUnits > 1e-12 && Select())
            {
                if (!HasBatch && !StartBatch()) break;
                var recipe = Recipe;
                double rate = WorkRate(recipe);
                if (rate == 0) break;
                // Progress and practice use recipe work. Power and emissions use elapsed operating time.
                double work = Math.Min(Math.Min(remaining * rate, (1 - Progress) * recipe.Seconds),
                    resourceUnits * recipe.Seconds / recipe.UnitsPerBatch);
                if (!double.IsPositiveInfinity(resourceUnits))
                    resourceUnits = Math.Max(0, resourceUnits - work * recipe.UnitsPerBatch / recipe.Seconds);
                remaining = Math.Max(0, remaining - work / rate);
                bool trained = Worker != null && recipe.WorkSpeedFormula != null && work > 0;
                if (Progress + work / recipe.Seconds < 1 - 1e-12)
                {
                    AddWork(work / recipe.Seconds);
                    if (trained) node.CreditProduction(Worker, recipe.WorkSpeedFormula, work);
                    break;
                }

                if(automatic!=null)
                {
                    automatic.Batch.Finish();automatic.Batch=null;automatic.Progress=0;
                    node.ProductionSupplyChanged();
                    automatic.Plan.Observe(Supply(automatic));
                }
                else {orders.FinishBatch();node.ProductionSupplyChanged();}
                automatic=null;
                var producer = Worker;
                Worker = null;
                present = false;
                if (producer != null)
                {
                    if (trained) node.CreditProduction(producer, recipe.WorkSpeedFormula, work);
                    node.HandledProcessingInputs(producer, recipe.Inputs);
                }
                node.FinishedProduction(producer, recipe.Product, recipe.UnitsPerBatch);
                if (producer != null) break;
            }
            return poweredSeconds - remaining;
        }

        internal SavedProductionQueue Capture()
        {
            var queue = orders.ReadWorkpieces();
            var entries = new SavedProductionEntry[queue.Count];
            for (int i = 0; i < entries.Length; i++)
                entries[i] = new SavedProductionEntry { id = queue[i].OrderId, recipe = queue[i].RecipeKey, units = queue[i].Target,
                    priority=queue[i].Priority, assignedWorker=queue[i].AssignedWorker,
                    completed = i==0 ? 0 : queue[i].Completed, started = queue[i].InProgress > 0,
                    progress = i == 0 && automatic==null && !Servicing ? 0 : orders.ReadProgress(i) };
            var savedPlans=new List<SavedProductionPlan>();
            foreach(var row in plans.Values)savedPlans.Add(new SavedProductionPlan{workIdentity=row.WorkIdentity,recipe=row.Recipe.Key,start=row.Plan.Start,target=row.Plan.Target,scope=row.Scope,paused=row.Plan.Paused,refilling=row.Plan.Refilling,started=row.Batch?.InProgress>0,progress=row==automatic?0:row.Progress});
            var itemService = Service?.Capture(Worker);
            return new SavedProductionQueue { lastId=orders.LastId,orders=entries,completed=orders.Completed,started=HasBatch,worker=Servicing?null:Worker,
                hasItemService=itemService!=null,itemService=itemService,heldItemServices=Service?.CaptureHolds(),incomingWorker=IncomingWorker,plans=savedPlans.ToArray(),automaticRecipe=automatic!=null && (HasBatch || PreparingIntake)?automatic.Recipe.Key:null };
        }

        private bool RestoreBatch()
        {
            if(automatic==null)return orders.TryStart(stock,reservationOwner);
            automatic.Batch=new ProductionOrder(automatic.Recipe.UnitsPerBatch);
            return HasInputs && automatic.Batch.TryStart(0,new ProductionBatchInputs(automatic.Recipe,stock),reservationOwner+"/automatic/"+automatic.Recipe.Key);
        }

        private IEnumerable<(FacilityRecipe, int)> ReadSavedOrders(SavedProductionQueue saved, int version)
        {
            if (version == 41)
            {
                if (saved.targets == null || saved.orders is { Length: > 0 })
                    throw new ArgumentException("Invalid legacy production queue for " + node.Id);
                foreach (int target in saved.targets) yield return (node.Definition.Recipe, target);
            }
            else
            {
                if (saved.orders == null || saved.targets is { Length: > 0 })
                    throw new ArgumentException("Invalid production queue for " + node.Id);
                foreach (var entry in saved.orders)
                {
                    var recipe = node.Definition.FindProductionRecipe(entry.recipe);
                    if (recipe == null) throw new ArgumentException("Unknown production recipe '" + entry.recipe + "' for " + node.Id);
                    yield return (recipe, entry.units);
                }
            }
        }

        internal void Restore(SavedProductionQueue saved, double progress, int version)
        {
            if (!double.IsFinite(progress) || progress < 0 || progress >= 1)
                throw new ArgumentException("Invalid production progress for " + node.Id);
            orders = ProductionQueue<FacilityRecipe>.Restore(ReadSavedOrders(saved, version), saved.completed);
            if (version >= 100)
            {
                var ids = new long[saved.orders.Length];
                for (int i = 0; i < ids.Length; i++) ids[i] = saved.orders[i].id;
                orders.RestoreIdentities(ids, saved.lastId);
            }
            if(version>=98)
            {
                var priorities=new HashSet<int>();
                for(int i=0;i<saved.orders.Length;i++)
                {
                    var entry=saved.orders[i];
                    if(!priorities.Add(entry.priority))throw new ArgumentException("Duplicate saved production priority.");
                    orders.RestoreSettings(i,entry.priority,string.IsNullOrEmpty(entry.assignedWorker)?null:entry.assignedWorker);
                }
                if(!string.IsNullOrEmpty(saved.incomingWorker) && (string.IsNullOrWhiteSpace(saved.incomingWorker) || saved.incomingWorker==saved.worker || !node.Definition.RequiresProductionResident))
                    throw new ArgumentException("Invalid incoming production worker.");
                IncomingWorker=string.IsNullOrEmpty(saved.incomingWorker)?null:saved.incomingWorker;
            }
            if (version >= 97)
                for (int i=0; i<saved.orders.Length; i++)
                {
                    var entry=saved.orders[i];
                    if (i==0 && entry.completed!=0 || !double.IsFinite(entry.progress) || entry.progress<0 || entry.progress>=1 ||
                        (!entry.started || i==0 && !saved.hasItemService && (version<98 || string.IsNullOrEmpty(saved.automaticRecipe))) && entry.progress!=0)
                        throw new ArgumentException("Invalid stored production workpiece: "+node.Id);
                    if (i>0) orders.RestoreOrder(i,entry.completed);
                    if ((i>0 || saved.hasItemService || version>=98 && !string.IsNullOrEmpty(saved.automaticRecipe)) && entry.started && !orders.RestoreBatch(i,stock,reservationOwner,entry.progress))
                        throw new ArgumentException("Unavailable stored workpiece materials: "+node.Id);
                }
            node.ProductionSupplyChanged();
            plans.Clear();automatic=null;
            if(version>=76)
            {
                if(saved.plans==null)throw new ArgumentException("Missing saved production plans: "+node.Id);
                foreach(var row in saved.plans)
                {
                    if(row==null || plans.ContainsKey(row.recipe??"") || !Configure(node.Definition.FindProductionRecipe(row.recipe),row.start,row.target,row.scope))
                        throw new ArgumentException("Invalid saved production plan: "+node.Id);
                    plans[row.recipe].Plan=new ProductionRefillPlan(row.start,row.target,row.paused,row.refilling);
                    if (version >= 100 && row.started && (row.workIdentity == null || !row.workIdentity.StartsWith("automatic/", StringComparison.Ordinal) || !Guid.TryParseExact(row.workIdentity.Substring(10), "N", out _)))
                        throw new ArgumentException("Invalid automatic work identity.");
                    plans[row.recipe].WorkIdentity = version >= 100 ? row.workIdentity : "automatic/" + Guid.NewGuid().ToString("N");
                }
                if(!string.IsNullOrEmpty(saved.automaticRecipe))
                {
                    if((!saved.started && string.IsNullOrEmpty(saved.worker)) || !plans.TryGetValue(saved.automaticRecipe,out automatic) || automatic.Plan.Paused)
                        throw new ArgumentException("Invalid active automatic production: "+node.Id);
                }
            }
            bool staffed = !string.IsNullOrEmpty(saved.worker);
            if (staffed && string.IsNullOrWhiteSpace(saved.worker) ||
                staffed && !node.Definition.RequiresProductionResident ||
                staffed && !saved.started && (!node.Definition.RequiresProductionResident || !ReserveIntake(false)) ||
                (saved.started ? !RestoreBatch() : progress != 0))
                throw new ArgumentException("Invalid or unavailable production reservation for " + node.Id);
            if(automatic!=null || saved.hasItemService)orders.Deselect();
            if(staffed && automatic==null && !orders.AllowsWorker(orders.CurrentId,saved.worker))
                throw new ArgumentException("Active production worker is excluded by the order.");
            Worker = staffed ? saved.worker : null;
            if (saved.started) AddWork(progress);
            if (version >= 97)
            {
                if (saved.orders.Length>0 && !saved.hasItemService && (version<98 || automatic==null) && saved.orders[0].started != (saved.started && automatic==null))
                    throw new ArgumentException("Invalid active workpiece state: "+node.Id);
                foreach (var state in saved.plans)
                {
                    var row=plans[state.recipe];
                    if (!double.IsFinite(state.progress) || state.progress<0 || state.progress>=1 ||
                        (!state.started || row==automatic) && state.progress!=0 || state.started && state.paused)
                        throw new ArgumentException("Invalid stored automatic workpiece: "+node.Id);
                    if(row==automatic)
                    { if(state.started!=saved.started)throw new ArgumentException("Invalid automatic batch state."); continue; }
                    if(!state.started)continue;
                    row.Batch=new ProductionOrder(row.Recipe.UnitsPerBatch);
                    if(!row.Batch.TryStart(0,new ProductionBatchInputs(row.Recipe,stock),reservationOwner+"/automatic/"+row.Recipe.Key))
                        throw new ArgumentException("Unavailable automatic workpiece materials: "+node.Id);
                    row.Progress=state.progress;
                }
            }
            var service = saved.itemService;
            if (saved.hasItemService)
            {
                if (Service == null || service == null || string.IsNullOrWhiteSpace(service.rule) || string.IsNullOrWhiteSpace(service.instance) ||
                    saved.started || Worker != null || IncomingWorker != null)
                    throw new ArgumentException("Conflicting saved item service: " + node.Id);
                pendingItemService = service;
                Worker = string.IsNullOrEmpty(service.worker) ? null : service.worker;
                if (Worker != null && string.IsNullOrWhiteSpace(Worker)) throw new ArgumentException("Invalid item service worker.");
            }
            else if (service != null && (!string.IsNullOrEmpty(service.rule) || !string.IsNullOrEmpty(service.instance) ||
                !string.IsNullOrEmpty(service.worker) || service.progress != 0))
                throw new ArgumentException("Inactive item service contains work: " + node.Id);
            if (saved.heldItemServices is { Length: > 0 })
            {
                if (Service == null) throw new ArgumentException("Held maintenance at a station without item services: " + node.Id);
                pendingServiceHolds = saved.heldItemServices;
            }
        }
    }
}
