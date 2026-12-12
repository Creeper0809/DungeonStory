using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/World Settlement")]
    public sealed class WorldSettlementSO : WorldSiteSO
    {
        [Tooltip("Optional battlefield, garrison and economy template. Runtime identity and owner come from this site.")]
        [SerializeField] private FortressSiteSO battlefieldTemplate;
        public override FortressSiteSO Battlefield => battlefieldTemplate;
    }
}
