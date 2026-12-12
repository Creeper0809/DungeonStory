using System;

namespace DungeonStory.World.Industry
{
    public sealed partial class ShopSystem
    {
        private ICustomerExperiences experiences;

        internal void ConfigureExperiences(ICustomerExperiences provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (experiences != null && !ReferenceEquals(experiences, provider))
                throw new InvalidOperationException("Customer experiences are already configured.");
            experiences = provider;
        }

        private void CancelCustomerExperience(Shopper actor)
        {
            experiences?.Cancel(actor.CharacterId);
            ClearCustomerExperienceRoute(actor);
        }

        private static void ClearCustomerExperienceRoute(Shopper actor)
        {
            if (!actor.Experience.HasValue) return;
            actor.Experience = null;
            actor.Transition(actor.Phase <= ShopPhase.Picking ? ShopPhase.ToShelf : actor.Phase);
        }

        private bool StepCustomerExperience(Shopper actor, double seconds)
        {
            if (experiences == null) return false;
            if (actor.Basket.Count != 0)
            { CancelCustomerExperience(actor); return false; }
            if (!experiences.TryReadActive(actor.CharacterId, out var current))
            {
                if (actor.Experience.HasValue) CancelCustomerExperience(actor);
                return false;
            }
            if (!actor.Experience.HasValue || actor.Experience.Value.Id != current.Id || actor.Experience.Value.Cell != current.Cell)
            {
                actor.Path = null; actor.Step = 0; actor.Travel = actor.StepDuration = 0;
            }
            actor.Experience = current;
            if(actor.PendingStep.HasValue)return true;
            bool arrived = actor.Cell == current.Cell;
            if (!arrived)
            {
                actor.Path ??= Route(actor.Cell, current.Cell, true, CustomerPolicy(actor));
                if (actor.Path == null) { CancelCustomerExperience(actor); return true; }
                arrived = Move(actor, seconds);
                if (actor.Path == null) { CancelCustomerExperience(actor); return true; }
                // Arrival consumes this movement tick. Time at the destination begins on the next tick.
                experiences.Advance(actor.CharacterId, actor.Cell, arrived, 0);
            }
            else experiences.Advance(actor.CharacterId, actor.Cell, true, seconds);
            if (arrived) { actor.Path = null; actor.Step = 0; actor.Travel = actor.StepDuration = 0; }
            if (!experiences.TryReadActive(actor.CharacterId, out _)) ClearCustomerExperienceRoute(actor);
            return true;
        }
    }
}
