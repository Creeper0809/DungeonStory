using System;
using System.Text;
using DungeonStory.World.Relationships;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResidentSleepPanel
    {
        private readonly Foldout panel;
        private readonly Label restMood;
        private readonly Label pregnancy;
        private readonly Action<string> selectResident;
        private readonly VisualElement roster;
        private readonly Label empty;
        private long rosterRevision = -1, relationshipRevision = -1;
        private readonly List<(string id, string name, string label, int rank, int outgoing, int incoming)> rows = new();
        private (string stage, int percent, string otherParent)? displayedHealth;
        private GridWorld world;
        private string selected;
        private double? shownBonus, shownPenalty;
        internal GridResidentSleepPanel(VisualElement toolbar, Action<string> selectResident)
        {
            panel = toolbar.Q<Foldout>("resident-sleep");
            restMood = panel.Q<Label>("resident-rest-mood");
            pregnancy = panel.Q<Label>("resident-pregnancy");
            pregnancy.AddToClassList("hud-hint");
            this.selectResident = selectResident;
            roster = panel.Q("social-rows");
            empty = panel.Q<Label>("social-empty");
            panel.style.display = DisplayStyle.None;
        }

        internal void Refresh(GridWorld current, string resident)
        {
            if (world != current) { world = current; rosterRevision = -1; selected = null; panel.style.display = DisplayStyle.None; }
            if (resident == null || !world.Residents.TryReadAllegiance(resident, out var allegiance) ||
                allegiance != CharacterAllegiance.Ally)
            {
                if (selected != null) panel.style.display = DisplayStyle.None;
                selected = null;
                return;
            }
            bool changed = selected != resident;
            if (changed)
            {
                selected = resident;
                displayedHealth = null;
                rosterRevision = -1;
                panel.style.display = DisplayStyle.Flex;
            }
            if (!panel.value) return;

            bool active = world.Residents.TryRead(resident, out var state);
            double? currentBonus = active ? state.SharedRestMoodBonus : null;
            double? currentPenalty = active ? state.UncomfortableRestPenalty : null;
            if (changed || shownBonus != currentBonus || shownPenalty != currentPenalty)
            {
                shownBonus = currentBonus;
                shownPenalty = currentPenalty;
                string bonus = currentBonus > 0 ? $"함께 잔 기분 +{currentBonus.Value * 100:0.#}" : "";
                string discomfort = currentPenalty > 0 ? $"불편한 동침 −{currentPenalty.Value * 100:0.#}" : "";
                restMood.text = bonus.Length > 0 && discomfort.Length > 0 ? $"{bonus}  ·  {discomfort}" : bonus + discomfort;
                restMood.style.display = restMood.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            RefreshReproductiveHealth(resident);
            RefreshRelationships(resident);
        }

        private void RefreshRelationships(string resident)
        {
            var residents = world.Residents;
            if (rosterRevision == residents.WorkSettingsRevision && relationshipRevision == residents.RelationshipRevision) return;
            rosterRevision = residents.WorkSettingsRevision;
            relationshipRevision = residents.RelationshipRevision;
            residents.TryReadPartnership(resident, out var partner, out var stage);
            residents.TryReadParents(resident, out var parent, out var otherParent);
            rows.Clear();
            foreach (string id in residents.EnrolledResidents)
            {
                if (id == resident) continue;
                int outgoing = residents.AffinityBetween(resident, id);
                int incoming = residents.AffinityBetween(id, resident);
                residents.TryReadParents(id, out var first, out var second);
                (string label, int rank) = id == partner ? (stage == PartnershipStage.Married ? "배우자" : "연인", 0)
                    : id == parent || id == otherParent ? ("부모", 1)
                    : resident == first || resident == second ? ("자녀", 1)
                    : first != null && (parent == first || parent == second || otherParent == first || otherParent == second) ? ("형제자매", 1)
                    : residents.ReadIntimacy(resident, id).HasAffair ? ("외도 관계", 2)
                    : outgoing < 0 || incoming < 0 ? ("불화", 3)
                    : outgoing > 0 && incoming > 0 ? ("친구", 3)
                    : outgoing > 0 || incoming > 0 ? ("지인", 3) : ("동료", 3);
                rows.Add((id, GridDisplayNames.Character(world, id), label, rank, outgoing, incoming));
            }
            rows.Sort((a, b) =>
            {
                int order = a.rank.CompareTo(b.rank);
                if (order == 0) order = b.outgoing.CompareTo(a.outgoing);
                if (order == 0) order = b.incoming.CompareTo(a.incoming);
                if (order == 0) order = string.CompareOrdinal(a.name, b.name);
                return order != 0 ? order : string.CompareOrdinal(a.id, b.id);
            });
            while (roster.childCount > rows.Count) roster.RemoveAt(roster.childCount - 1);
            for (int i = 0; i < rows.Count; i++)
            {
                if (i == roster.childCount) roster.Add(new RelationshipRow(this));
                var row = rows[i];
                ((RelationshipRow)roster[i]).Bind(row.id, row.name, row.label, row.outgoing, row.incoming, (i & 1) == 1);
            }
            empty.style.display = rows.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private sealed class RelationshipRow : Button, IHudHint
        {
            private readonly GridResidentSleepPanel owner;
            private readonly Label resident = Column("social-person"), relation = Column("social-kind"),
                outgoing = Column("social-score"), incoming = Column("social-score");
            private string other;
            internal RelationshipRow(GridResidentSleepPanel owner)
            {
                this.owner = owner;
                AddToClassList("social-row");
                AddToClassList("hud-owned");
                AddToClassList("hud-hint");
                Add(resident); Add(relation); Add(outgoing); Add(incoming);
                clicked += () => owner.selectResident(other);
            }

            private static Label Column(string style)
            {
                var cell = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
                cell.AddToClassList(style);
                return cell;
            }

            internal void Bind(string id, string displayName, string label, int mine, int theirs, bool alternate)
            {
                other = id;
                name = "social-row-" + id;
                EnableInClassList("alternate", alternate);
                resident.text = displayName;
                relation.text = label;
                SetScore(outgoing, mine);
                SetScore(incoming, theirs);
            }

            private static void SetScore(Label cell, int score)
            {
                cell.text = score.ToString("+0;-0;0");
                cell.EnableInClassList("positive", score > 0);
                cell.EnableInClassList("negative", score < 0);
            }

            public string ReadHint() => owner.RelationshipHint(other);
        }

        private string RelationshipHint(string other)
        {
            var residents = world.Residents;
            string mine = GridDisplayNames.Character(world, selected);
            string theirs = GridDisplayNames.Character(world, other);
            var text = new StringBuilder(mine).Append(" ↔ ").Append(theirs);
            void Explain(string observer, string target, string display)
            {
                string cause = residents.LastAffinityChange(observer, target) switch
                {
                    AffinityCause.SharedPlay => "함께 놀았음",
                    AffinityCause.Hospitality => "접대를 받음",
                    AffinityCause.Comfort => "위로를 받음",
                    AffinityCause.Rejection => "추파를 거절당함",
                    AffinityCause.Witness => "배우자가 다른 사람과 함께 있는 모습을 목격함",
                    _ => null
                };
                text.Append("\n").Append(display).Append("의 친밀도  ").Append(residents.AffinityBetween(observer, target).ToString("+0;-0;0"));
                if (cause != null) text.Append("  ").Append(cause);
            }
            Explain(selected, other, mine);
            Explain(other, selected, theirs);
            var record = residents.ReadIntimacy(selected, other);
            bool together = residents.TryReadPartnership(selected, out var partner, out _) && partner == other;
            if (record.SharedNights > 0) text.Append($"\n함께 잔 횟수  {record.SharedNights}회");
            if (record.HasAffair) text.Append("\n외도 관계");
            else if (record.SharedNights > 0 && record.NextAffairChance > 0)
                text.Append($"\n외도 가능성  {record.NextAffairChance:P0}");
            if ((together || record.HasAffair || record.SharedNights > 0) && displayedHealth?.stage == null)
                text.Append(world.Bodies.CanConceiveTogether(selected, other) ? "\n현재 임신 가능" : "\n현재 임신 불가");
            AppendBelief(text, selected, other);
            foreach (var rumor in residents.GetRumors(selected))
            {
                if (rumor.LastSpeakerId != other && !rumor.Concerns(other)) continue;
                text.Append(rumor.IsDirect ? "\n목격  " : "\n소문  ")
                    .Append(rumor.DescribeForDisplay(id => GridDisplayNames.Character(world, id)));
                break;
            }
            return text.ToString();
        }

        private void RefreshReproductiveHealth(string resident)
        {
            bool pregnant = world.Bodies.TryReadPregnancy(resident, out var gestation);
            string stage = pregnant ? gestation.Stage : null;
            int percent = pregnant ? UnityEngine.Mathf.RoundToInt((float)(gestation.Progress * 100)) : 0;
            var next = (stage, percent, gestation.OtherParent);
            if (displayedHealth == next) return;
            displayedHealth = next;
            pregnancy.style.display = pregnant ? DisplayStyle.Flex : DisplayStyle.None;
            pregnancy.tooltip = pregnant ? $"실제 친부  {GridDisplayNames.Character(world, gestation.OtherParent)}" : "";
            if (pregnant) pregnancy.text = $"임신 · {stage} · {percent}%";
        }

        private void AppendBelief(StringBuilder text, string carrier, string observer)
        {
            if (displayedHealth?.stage == null ||
                !world.Residents.TryReadPregnancyKnowledge(carrier, observer, out var view)) return;
            string Name(string id) => GridDisplayNames.Character(world, id);
            string suspect = string.IsNullOrEmpty(view.ReportedParent) ? null : Name(view.ReportedParent);
            string belief = view.Belief switch
            {
                PregnancyBelief.Unknown => "임신 사실을 모름",
                PregnancyBelief.PregnancyKnown => "임신은 알지만 친부는 모름",
                PregnancyBelief.AssumesParent => "자기 아이라고 믿음",
                PregnancyBelief.ParentageRumor when view.CandidateCount > 1 => $"친부로 {view.CandidateCount}명을 의심함",
                PregnancyBelief.ParentageRumor when view.IsSelfClaim => "자기 아이일 수도 있다고 봄",
                PregnancyBelief.ParentageRumor when !string.IsNullOrEmpty(suspect) => $"{suspect}{ObjectParticle(suspect)} 의심함",
                PregnancyBelief.ParentageRumor => "친부에 관한 소문을 들음",
                PregnancyBelief.ParentageKnown when view.LastSpeaker == carrier => $"{Name(carrier)}에게 직접 들음",
                PregnancyBelief.ParentageKnown => view.ReportedParent == observer ? "자신이 친부임을 앎" : "친부가 누구인지 앎",
                _ => throw new System.ArgumentOutOfRangeException(nameof(view.Belief))
            };
            string evidence = $"{Name(observer)}  {belief}";
            if (view.Belief == PregnancyBelief.ParentageKnown && suspect != null)
                evidence += $"\n친부로 알고 있는 사람  {suspect}";
            if (view.Belief == PregnancyBelief.ParentageRumor && view.CandidateCount > 1)
            {
                if (suspect != null) evidence += $"\n{suspect} 외 {view.CandidateCount - 1}명";
                if (view.IsSelfClaim && view.ReportedParent != observer) evidence += " (자신 포함)";
            }
            if (view.WitnessedAffair) evidence += "\n두 사람이 함께 자는 모습을 직접 봄";
            if (view.Belief == PregnancyBelief.ParentageRumor && !string.IsNullOrEmpty(view.FirstWitness))
                evidence += view.FirstWitness == observer ? "\n함께 잔 시기와 임신 시기가 겹침" :
                    $"\n처음 이야기한 사람  {Name(view.FirstWitness)}";
            if (!string.IsNullOrEmpty(view.LastSpeaker) &&
                !(view.Belief == PregnancyBelief.ParentageKnown && view.LastSpeaker == carrier))
                evidence += view.LastSpeaker == carrier ? $"\n{Name(carrier)}에게 임신 소식을 들음" :
                    $"\n{Name(view.LastSpeaker)}에게 전해 들음";
            if (view.Confided) evidence += $"\n{Name(carrier)}의 고민을 들음";
            if (view.Asked) evidence += $"\n{Name(carrier)}에게 직접 물어봄";
            if (view.AffairAdmitted) evidence += $"\n{Name(carrier)}의 외도 고백을 들음";
            text.Append("\n").Append(evidence);
        }

        private static string ObjectParticle(string name)
        {
            char last = name[^1];
            return last >= '가' && last <= '힣' && (last - '가') % 28 != 0 ? "을" : "를";
        }

        internal void Unbind()
        {
            roster.Clear();
            pregnancy.RemoveFromClassList("hud-hint");
            pregnancy.tooltip = "";
        }
    }
}
