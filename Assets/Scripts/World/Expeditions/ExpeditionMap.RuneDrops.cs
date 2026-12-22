using System;
using System.Collections.Generic;
using DungeonStory.World.Exploration;

namespace DungeonStory.World.Expeditions
{
    [Serializable]
    public sealed class SavedRuneDrop
    {
        public string fort, id;
        public RuneDropKind kind;
        public int count, floorDepth;
    }

    public sealed partial class ExpeditionMap
    {
        private readonly Dictionary<string, (RuneDropTableDefinition table, int depth, bool stageRewards)> farmingSites =
            new(StringComparer.Ordinal);
        private readonly List<(string fort, RuneDropAward award)> pendingRuneDrops = new();

        public event Action<RuneDropAward> RuneDropAwarded;
        public int PendingRuneDropCount => pendingRuneDrops.Count;
        public RuneDropAward PendingRuneDropAt(int index) => pendingRuneDrops[index].award;

        // Bind after configuring the region and before restoring a campaign.
        public void BindFarmingSite(string fortId, RuneDropTableDefinition drops, int floorDepth = 1, bool stageRewards = false)
        {
            if (Region == null || string.IsNullOrWhiteSpace(fortId) || fortId.Trim() != fortId ||
                !sites.ContainsKey(fortId) || captured.Contains(fortId) || drops == null ||
                floorDepth < 1 || floorDepth > int.MaxValue - sites.Count ||
                !farmingSites.TryAdd(fortId, (drops, floorDepth, stageRewards)))
                throw new ArgumentException("Invalid or duplicate farming site " + fortId);
        }

        private void AwardFarmingSite(string fortId)
        {
            if (!farmingSites.TryGetValue(fortId, out var site)) return;
            int depth = site.depth + (site.stageRewards ? pendingRuneDrops.Count : 0);
            var award = site.table.Roll(Region.Seed, "fort/" + fortId, depth);
            if (site.stageRewards) pendingRuneDrops.Add((fortId, award));
            else RuneDropAwarded?.Invoke(award);
        }

        // Departing for another staged site risks all unbanked rewards in exchange for a deeper roll.
        public bool TryBankRuneDrops(out string reason)
        {
            if (!acceptsCommands() || Phase != ExpeditionPhase.Home)
                return Reject("원정대가 본거지로 돌아온 뒤 보상을 받을 수 있습니다.", out reason);
            if (pendingRuneDrops.Count == 0) return Reject("수령할 원정 보상이 없습니다.", out reason);
            var award = RuneDropAwarded;
            if (award == null) return Reject("원정 보상 수신자가 연결되지 않았습니다.", out reason);
            var batch = pendingRuneDrops.ToArray();
            pendingRuneDrops.Clear();
            foreach (var pending in batch) award(pending.award);
            reason = null;
            return true;
        }

        private SavedRuneDrop[] CaptureRuneDrops()
        {
            if (pendingRuneDrops.Count == 0) return Array.Empty<SavedRuneDrop>();
            var saved = new SavedRuneDrop[pendingRuneDrops.Count];
            for (int i = 0; i < saved.Length; i++)
            {
                var (fort, award) = pendingRuneDrops[i];
                saved[i] = new SavedRuneDrop { fort = fort, floorDepth = award.FloorDepth, kind = award.Entry.Kind,
                    id = award.Entry.Id, count = award.Entry.Count };
            }
            return saved;
        }

        private List<(string, RuneDropAward)> ReadRuneDrops(ExpeditionCheckpoint checkpoint)
        {
            var saved = checkpoint.pendingRuneDrops;
            if (saved == null || saved.Length == 0) return null;
            if (!checkpoint.hasRegion || checkpoint.region == null || saved.Length > checkpoint.captured.Length)
                throw new ArgumentException("Invalid pending rune drop campaign.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var cleared = new HashSet<string>(checkpoint.captured, StringComparer.Ordinal);
            var restored = new List<(string, RuneDropAward)>();
            foreach (var row in saved)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.fort) || !cleared.Contains(row.fort) || !seen.Add(row.fort) ||
                    !farmingSites.TryGetValue(row.fort, out var site) || !site.stageRewards ||
                    row.floorDepth != site.depth + restored.Count)
                    throw new ArgumentException("Invalid pending rune drop site.");
                var award = site.table.Roll(checkpoint.region.Seed, "fort/" + row.fort, row.floorDepth);
                if (award.Entry.Kind != row.kind || award.Entry.Id != row.id || award.Entry.Count != row.count)
                    throw new ArgumentException("Pending rune drop differs from the farming site " + row.fort);
                restored.Add((row.fort, award));
            }
            return restored;
        }
    }
}
