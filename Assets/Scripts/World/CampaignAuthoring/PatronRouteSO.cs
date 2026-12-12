using System;
using DungeonStory.World.PatronJourneys;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Patron Route")]
    public sealed class PatronRouteSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private WorldSiteSO settlement;
        [SerializeField] private DungeonOriginSO origin;
        [SerializeField] private TravelPartySO party;
        [SerializeField, Min(.01f)] private float interval = 120;
        [SerializeField, Min(1)] private int partySize = 1;
        [SerializeField, Min(0)] private int wallet = 100;
        [SerializeField, Min(1)] private int maxItems = 1;
        [SerializeField, Min(1)] private int maxActiveParties = 1;
        [SerializeField, Min(.01f)] private float admissionWaitSeconds = 30;
        public string Id => WorldContentKey.Require(id, name);
        public string Label => label;
        internal WorldSiteSO Settlement => settlement;
        internal string OriginId => origin ? origin.Id : null;
        internal TravelPartySO Party => party;
        internal PatronRouteDefinition Compile()
        {
            if (!settlement || !origin || !party) throw new ArgumentException("Missing settlement, dungeon origin or travel party on " + name);
            if (!settlement.AllowsPatronHome) throw new ArgumentException("Site does not allow patron departures on " + name);
            return new PatronRouteDefinition(Id, label, settlement.Id, origin.Id, party.Id, interval,
                partySize, wallet, maxItems, maxActiveParties, admissionWaitSeconds);
        }
    }
}
