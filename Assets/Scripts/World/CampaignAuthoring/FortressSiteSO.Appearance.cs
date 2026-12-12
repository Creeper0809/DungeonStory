using UnityEngine;

namespace DungeonStory.World.Content
{
    public sealed partial class FortressSiteSO
    {
        [SerializeField] private WorldSiteArtSO appearance;
        public WorldSiteArtSO Appearance => WorldSiteArtSO.Resolve(appearance);
    }
}
