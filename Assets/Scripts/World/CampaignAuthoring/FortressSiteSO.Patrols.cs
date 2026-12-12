using System;
using DungeonStory.World.Expeditions;
using UnityEngine;
namespace DungeonStory.World.Content
{
    public sealed partial class FortressSiteSO
    {
        [Serializable] private struct GuardPost
        {
            public string entrance;
            public Vector2Int[] patrol;
            [Min(1)] public int sight;
            [Min(.01f)] public float stepSeconds, dwellSeconds;
            public bool hasBed;
            public Vector2Int bed;
        }
        [SerializeField] private GuardPost[] guardPosts = Array.Empty<GuardPost>();
        private FortGuardPost[] CompileGuardPosts() => Array.ConvertAll(guardPosts ?? throw new ArgumentException("Missing guard posts on " + name),
            p => new FortGuardPost(p.entrance, Array.ConvertAll(p.patrol ?? Array.Empty<Vector2Int>(), Cell), p.sight, p.stepSeconds, p.dwellSeconds,
                p.hasBed ? Cell(p.bed) : null));
    }
}
