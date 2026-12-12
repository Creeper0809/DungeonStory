using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Actions/Play Together")]
    public sealed class ResidentPlaySO : ResidentExecutorSO
    {
        [Serializable] private struct Game
        {
            public ResidentPlayRulesSO rules;
            [Tooltip("Both players must be younger than this age. Use zero for all ages.")]
            [Min(0)] public double beforeAge;
            public WorkProficiencySO proficiency;
            [Min(0)] public double xpPerRound;
            [Min(0)] public double xpCeiling;
        }

        [SerializeField] private Game[] games = Array.Empty<Game>();
        [SerializeField, Min(.01f)] private float seconds = 2.5f;
        [SerializeField, Min(0)] private int affinityGain = 1;

        [Tooltip("Grid cells discounted per point of shared affinity when choosing a playmate.")]
        [SerializeField, Min(0)] private int cellsPerAffinity = 1;
        [Tooltip("Largest distance advantage a familiar playmate can receive.")]
        [SerializeField, Min(0)] private int maximumDistanceBonus = 3;

        [SerializeField] private ResidentNeedSO need;
        [SerializeField, Range(0, 1)] private float relief;
        internal override ResidentExecutor Compile(ResidentActionContent content)
        {
            int slot = -1;
            if ((need || relief != 0) && (!need || !content.NeedSlots.TryGetValue(need, out slot) || !(relief > 0 && relief <= 1)))
                throw new ArgumentException($"Invalid play recovery on {name}.");
            // Existing play definitions predate the game list and run tag.
            var rounds = games == null || games.Length == 0
                ? new[] { new ResidentPlayGame(ResidentTagPlaySO.CreateRound, 0, null, 0, 0) }
                : Array.ConvertAll(games, game =>
                {
                    string skill = game.proficiency
                        ? content.RequireProficiency?.Invoke(game.proficiency) ?? throw new ArgumentException("Missing proficiency catalog on " + name)
                        : null;
                    if (!game.rules) throw new ArgumentException("Missing play rules on " + name);
                    return new ResidentPlayGame(game.rules.Factory, game.beforeAge, skill, game.xpPerRound, game.xpCeiling);
                });
            return new ResidentPlayExecutor(seconds, affinityGain, slot, relief, cellsPerAffinity, maximumDistanceBonus, rounds);
        }
    }
}
