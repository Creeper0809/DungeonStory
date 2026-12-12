using DungeonStory.World.Travel;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Travel Party")]
    public sealed class TravelPartySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private CampaignFactionSO faction;
        [SerializeField] private TravelProfileSO profile;
        [SerializeField] private JourneyCareProfileSO care;
        [Tooltip("생존 프로필을 사용하지 않을 때의 개인 가방 용량(kg). 프로필이 있으면 해당 프로필의 용량을 사용합니다.")]
        [SerializeField, Min(1)] private int capacityWithoutCare = 25;
        [SerializeField] private bool playerControlled;

        public string Id => WorldContentKey.Require(id, name);
        internal CampaignFactionSO Faction => faction;
        internal TravelProfileSO Profile => profile;
        internal JourneyCareProfileSO Care => care;
        internal TravelPartyDefinition Compile(string factionId, TravelProfile compiledProfile) =>
            new TravelPartyDefinition(Id, label, factionId, compiledProfile, playerControlled, care ? care.PersonalCapacity : capacityWithoutCare);
    }
}
