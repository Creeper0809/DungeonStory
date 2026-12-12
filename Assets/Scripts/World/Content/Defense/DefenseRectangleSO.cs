using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Areas/Centered Rectangle")]
    public sealed class DefenseRectangleSO : DefenseAreaSO
    {
        [SerializeField, Min(1)] private int width = 5, height = 3;
        internal override DefenseArea Compile() => DefenseArea.Rectangle(width, height);
    }
}
