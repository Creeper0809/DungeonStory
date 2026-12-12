using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Sustained Need")]
    public sealed class ResidentDistressSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private ResidentConsiderationSO signal;
        [SerializeField] private float unmetAt = .8f, severeAt = .8f, recoveredAt = .1f;
        [SerializeField, Min(.1f)] private float secondsPerEvent = 30, durationSeconds = 120;
        [SerializeField, Range(0, 1)] private float moodLoss = .22f;
        [SerializeField, Min(1)] private int stackLimit = 2;
        [Tooltip("Leave empty for a mood effect without a fixation response.")]
        [SerializeField] private ResidentActivitySO recoveryActivity;
        [SerializeField] private ResidentBreakdownSO[] breakdowns = Array.Empty<ResidentBreakdownSO>();

        internal ResidentConsiderationSO Signal => signal ? signal : throw new ArgumentException($"Missing need signal on {name}.");

        internal DistressRule Compile(Dictionary<ResidentActivitySO, ResidentActivity> activities,
            ResidentConsideration compiledSignal, int reuseFrom, Dictionary<ResidentNeedSO,int> slots)
        {
            ResidentActivity action = null;
            if (recoveryActivity && (!activities.TryGetValue(recoveryActivity, out action) || !action.Executor.SupportsCareTakeover && (breakdowns == null || breakdowns.Length == 0)))
                throw new ArgumentException($"The response on {name} must be a care activity in this routine.");
            var registered = new HashSet<ResidentBreakdownSO>(breakdowns ?? Array.Empty<ResidentBreakdownSO>());
            var episodes = Array.ConvertAll(breakdowns ?? Array.Empty<ResidentBreakdownSO>(), entry => entry ? entry.Compile(activities,slots,registered) : throw new ArgumentException("Missing breakdown on "+name));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var episode in episodes) if (!ids.Add(episode.Id)) throw new ArgumentException("Repeated breakdown on "+name);
            return new DistressRule(WorldContentKey.Require(id, name), string.IsNullOrWhiteSpace(displayName) ? name : displayName, compiledSignal, reuseFrom, action,
                unmetAt, severeAt, recoveredAt, secondsPerEvent, durationSeconds, moodLoss, stackLimit, episodes);
        }
    }
}
