using System;
using DungeonStory.World.Spatial;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Industry
{
    public sealed partial class ShopSystem
    {
        internal sealed class CustomerActionContext
        {
            private readonly ShopSystem owner;
            private readonly Shopper actor;
            private readonly CharacterActionSet offers = new(4);
            private readonly CharacterActionOffer shop, eat, rest;
            private readonly Func<ServiceLocation,long?> routeCost;
            private readonly Func<CellCoord,long?> experienceRouteCost;
            private readonly Action startExperience;
            private CustomerExperience offeredExperience;
            private int serving;
            private string servingActivity, offeredRestActivity;
            private ServiceLocation offeredRestPlace;
            private bool shopping;
            internal CustomerActionContext(ShopSystem owner, Shopper actor)
            {
                this.owner = owner; this.actor = actor;
                shop = new CharacterActionOffer(CharacterActionKeys.VisitShop, Shop);
                eat = new CharacterActionOffer(CharacterActionKeys.Eat, Eat);
                rest = new CharacterActionOffer(CharacterActionKeys.Rest, Rest);
                routeCost = RouteCost;
                experienceRouteCost = cell => owner.Route(actor.Cell, cell, true, owner.CustomerPolicy(actor))?.Cost;
                startExperience = StartExperience;
            }
            private long? RouteCost(ServiceLocation place) => owner.Route(actor.Cell, place.Cell, true, owner.CustomerPolicy(actor))?.Cost;
            internal bool Choose(int serving, string activity)
            {
                this.serving = serving; servingActivity = activity; shopping = false;
                offers.Clear(); offers.Add(shop);
                if (serving >= 0) offers.Add(eat);
                if (owner.characters.TryOfferRest(actor.CharacterId, routeCost, out offeredRestActivity, out offeredRestPlace)) offers.Add(rest);
                if (actor.Basket.Count == 0 && actor.Dinner == null && actor.RestService == null && owner.experiences != null &&
                    owner.experiences.TryOffer(actor.CharacterId, actor.Cell, experienceRouteCost, out offeredExperience))
                    offers.Add(new CharacterActionOffer(offeredExperience.ActionKey, startExperience));
                owner.characters.ExecuteRoleAction(offers);
                return shopping;
            }
            private void Shop() => shopping = true;
            private void StartExperience()
            {
                if (!owner.experiences.TryStart(actor.CharacterId, in offeredExperience)) return;
                actor.Experience = offeredExperience;
                actor.Path = null; actor.Step = 0; actor.Travel = actor.StepDuration = 0;
            }
            private void Eat()
            {
                var item = actor.BoughtItems[serving];
                if (!actor.Purchases.TryReserve(actor.CharacterId, item, 1, out var portion)) return;
                var exposures = portion.ReadFoodExposures();
                if (!portion.TryConsumeIf(() => owner.characters.ConsumeSelectedServing(actor.CharacterId, item, servingActivity)))
                {
                    if (!portion.Release()) throw new InvalidOperationException("Cannot release rejected customer serving.");
                    return;
                }
                actor.BoughtItems.RemoveAt(serving); actor.NonCarriedPurchases++;
                if (exposures.Count > 0) owner.consumedFood?.Invoke(actor.CharacterId, exposures);
            }
            private void Rest()
            {
                if (!owner.characters.TryBookRest(actor.CharacterId, offeredRestActivity, offeredRestPlace, out var supply)) return;
                actor.RestSupply = supply;
                actor.RestActivity = offeredRestActivity; actor.RestService = offeredRestPlace.Id; actor.RestCell = offeredRestPlace.Cell;
                actor.RestElapsed = 0; actor.RestArrived = false;
                actor.Path = null; actor.Step = 0; actor.Travel = actor.StepDuration = 0;
            }
        }

        private void CancelCustomerRest(Shopper actor)
        {
            if (actor.RestService == null) return;
            characters.EndRest(actor.CharacterId, actor.RestService);
            actor.RestService = actor.RestActivity = actor.RestSupply = null;
            actor.RestElapsed = 0; actor.RestArrived = false;
            actor.Transition(actor.Phase <= ShopPhase.Picking ? ShopPhase.ToShelf : actor.Phase);
        }

        private void StepCustomerRest(Shopper actor, double seconds)
        {
            if (!characters.IsRestPlaceSafe(actor.RestService) || !characters.TryReadRestLocation(actor.RestService, out var place) || place.Cell != actor.RestCell ||
                !characters.HoldsRest(actor.CharacterId, actor.RestService)) { CancelCustomerRest(actor); return; }
            if (!actor.RestArrived)
            {
                actor.Path ??= Route(actor.Cell, actor.RestCell, true, CustomerPolicy(actor));
                if (actor.Path == null) { CancelCustomerRest(actor); return; }
                if (Move(actor, seconds))
                {
                    if (actor.RestSupply != null && !characters.ConsumeRestSupply(actor.CharacterId, actor.RestService))
                    { CancelCustomerRest(actor); return; }
                    actor.RestSupply = null;
                    actor.RestArrived = true;
                    actor.Path = null; actor.Travel = actor.StepDuration = 0; actor.Step = 0;
                }
                return;
            }
            if (actor.Cell != actor.RestCell || !characters.AdvanceRest(actor.CharacterId, actor.RestActivity, seconds,
                ref actor.RestElapsed, out bool completed) || completed) CancelCustomerRest(actor);
        }

        private void RestoreCustomerRest(Shopper actor, ShopCheckpoint.Customer row)
        {
            string supply = string.IsNullOrEmpty(row.restSupply) ? null : row.restSupply;
            if (string.IsNullOrEmpty(row.restService))
            {
                if (!string.IsNullOrEmpty(row.restActivity) || supply != null || row.restElapsed != 0 || row.restArrived)
                    throw new ArgumentException("Customer rest has no sleeping facility.");
                return;
            }
            if (actor.Dinner != null || actor.Basket.Count != 0 || actor.Phase > ShopPhase.Leaving ||
                string.IsNullOrWhiteSpace(row.restActivity) || !grid.Contains(row.restCell.Coordinate) ||
                !double.IsFinite(row.restElapsed) || row.restElapsed < 0 || !row.restArrived && row.restElapsed != 0 ||
                row.restArrived && actor.Cell != row.restCell.Coordinate)
                throw new ArgumentException("Invalid saved customer rest: " + actor.Id);
            double elapsed = row.restElapsed;
            if (!characters.TryReadRestLocation(row.restService, out var place) || place.Cell != row.restCell.Coordinate ||
                !characters.AdvanceRest(actor.CharacterId, row.restActivity, 0, ref elapsed, out _) ||
                !characters.RestoreRest(actor.CharacterId, row.restActivity, row.restService, supply, row.restArrived))
                throw new ArgumentException("Cannot restore customer sleeping facility: " + row.restService);
            actor.RestService = row.restService; actor.RestActivity = row.restActivity; actor.RestSupply = supply;
            actor.RestCell = row.restCell.Coordinate; actor.RestElapsed = row.restElapsed; actor.RestArrived = row.restArrived;
        }
    }
}
