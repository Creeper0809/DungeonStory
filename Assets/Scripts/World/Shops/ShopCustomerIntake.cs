using DungeonStory.World.Residents;

namespace DungeonStory.World.Industry
{
    public sealed partial class ShopSystem
    {
        private void AdvanceAwayDinner(Shopper actor, double seconds)
        {
            var order = actor.Dinner;
            if (order == null) return;
            if (order.PortableBuffet)
            {
                order.DishCell = actor.Cell;
                if (CanContinueOrder(order, false)) return;
                ReturnCustomerMeal(actor, deferDrop: true);
                if (order.Prepared && !order.Paid) ReturnedUnits++;
                CloseOrder(order); actor.Dinner = null; actor.Transition(ShopPhase.Leaving);
                return;
            }
            if (AdvanceOrder(order, actor.Cell, false, seconds) != DiningProgress.Cancelled)
            {
                // Publishing the delivered phase must not interrupt the guest's intake route.
                actor.Phase = order.Phase;
                actor.Duration = order.Phase == ShopPhase.Eating ? order.Menu.EatSeconds : 0;
                actor.Elapsed = order.EatElapsed;
                return;
            }
            ReturnCustomerMeal(actor, deferDrop: true);
            if (order.Prepared) ReturnedUnits++;
            CloseOrder(order);
            actor.Dinner = null;
            actor.Transition(ShopPhase.Leaving);
        }

        // The resident intake owner selects an urgent SO activity and reserves a real serving.
        // Shops retains movement and the dining order while a guest goes for a drink.
        private bool StepCustomerIntake(Shopper actor, double seconds)
        {
            if (actor.Intake == null)
            {
                if (characters is not IVisitingIntake intake) return false;
                actor.IntakeRouteCost ??= cell => Route(actor.Cell, cell, true, CustomerPolicy(actor))?.Cost;
                if (!intake.TryBeginIntake(actor.CharacterId, actor.IntakeRouteCost, out var session)) return false;
                if (session.CountsAsMeal && actor.Phase == ShopPhase.Eating)
                { session.Cancel(); return false; }
                CancelCustomerRest(actor);
                CancelCustomerExperience(actor);
                if (session.CountsAsMeal && actor.Dinner is { } order)
                {
                    ReturnCustomerMeal(actor, deferDrop: true);
                    if (order.Prepared && !order.Paid) ReturnedUnits++;
                    CloseOrder(order);
                    actor.Dinner = null;
                    actor.Transition(ShopPhase.Leaving);
                }
                // A customer away from the till cannot hold up its queue.
                // Keep the goods and dining seat. Rejoin on physical arrival.
                if ((actor.Phase is ShopPhase.Waiting or ShopPhase.Paying) && session.Destination != actor.Cell)
                {
                    actor.Ticket = 0;
                    actor.Transition(ShopPhase.ToCheckout);
                    if (actor.Dinner != null) actor.Dinner.Phase = actor.Phase;
                }
                actor.Intake = session;
                actor.Path = null;
                actor.Step = 0;
                actor.Travel = actor.StepDuration = 0;
                // Finish an already started edge before replanning towards the supply.
                if (actor.PendingStep.HasValue) return true;
            }
            if (actor.Cell != actor.Intake.Destination)
            {
                actor.Path ??= Route(actor.Cell, actor.Intake.Destination, true, CustomerPolicy(actor));
                if (actor.Path == null)
                { CancelCustomerIntake(actor); return false; }
                Move(actor, seconds);
                return true;
            }
            if (actor.Intake.AdvanceAt(seconds) != VisitingIntakeProgress.Running)
                CancelCustomerIntake(actor);
            return true;
        }

        private static void CancelCustomerIntake(Shopper actor)
        {
            if (actor.Intake == null) return;
            actor.Intake.Cancel();
            actor.Intake = null;
            actor.Path = null;
            actor.Step = 0;
            actor.Travel = actor.StepDuration = 0;
        }
    }
}
