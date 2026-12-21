using System;
using DungeonStory.World.Runes;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Runes/Starter kit")]
    public sealed class RuneStarterKitSO : ScriptableObject
    {
        [SerializeField] private RuneDefinitionSO[] runes = Array.Empty<RuneDefinitionSO>();
        [SerializeField] private CircuitPatternSO[] patterns = Array.Empty<CircuitPatternSO>();

        public RuneStarterKitDefinition Compile(Func<RuneDefinitionSO, string> resolveRune,
            Func<CircuitPatternSO, string> resolvePattern) =>
            new(Array.ConvertAll(runes, r => RuneRelations.Require(r, resolveRune, name)),
                Array.ConvertAll(patterns, p => RuneRelations.Require(p, resolvePattern, name)));
    }
}
