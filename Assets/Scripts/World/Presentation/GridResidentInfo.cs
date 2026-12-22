using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResidentInfo : VisualElement
    {
        private readonly DemoScenarioSO scenario;
        private readonly Label story;
        private Label startingHealth;
        private readonly TraitRows traitRows;
        private readonly ChipRow aptitudes;
        private readonly List<SkillRow> skills = new();
        private IReadOnlyList<ResidentAptitude> shownAptitudes;

        internal GridResidentInfo(DemoScenarioSO scenario)
        {
            this.scenario = scenario;
            name = "resident-info";
            AddToClassList("hud-hint-right");
            var bio = new VisualElement { name = "resident-background" };
            Add(bio);
            var background = Field(bio, "배경");
            background.AddToClassList("hud-hint");
            story = new Label { name = "resident-story", enableRichText = false };
            story.AddToClassList("bio-value");
            background.Add(story);
            traitRows = new TraitRows(bio, scenario);
            aptitudes = new ChipRow(Field(bio, "작업 적성"), "resident-aptitudes", "resident-aptitude-");

            var list = new VisualElement { name = "resident-skills" };
            Add(list);
            Caption(list, "기술");
            foreach (var (skill, label, effect) in scenario.InspectorSkills())
            {
                var row = new SkillRow(skill.Id, string.IsNullOrWhiteSpace(label) ? skill.name : label, effect);
                skills.Add(row);
                list.Add(row);
            }
        }

        private static void Caption(VisualElement parent, string title)
        {
            var label = new Label(title);
            label.AddToClassList("bio-caption");
            parent.Add(label);
        }

        private static VisualElement Field(VisualElement parent, string title)
        {
            var field = new VisualElement();
            field.AddToClassList("bio-field");
            parent.Add(field);
            Caption(field, title);
            return field;
        }

        internal void Refresh(GridWorldBehaviour host, string actor)
        {
            (story.text, story.parent.tooltip) = Background(host, scenario, actor);
            RefreshDetails(host.World, actor);
        }

        internal void RefreshStarter(GridWorld preview, string actor)
        {
            var background = ShowStartingStory(preview, actor);
            if (!background.PreferredWork.IsEmpty)
            {
                var labels = new List<string>();
                foreach (var preferred in background.PreferredWork)
                    foreach (var entry in scenario.InspectorSkills())
                        if (entry.skill == preferred) labels.Add(entry.label);
                story.parent.tooltip += "\n첫 적성 후보   " + string.Join(", ", labels);
            }
            if (startingHealth == null)
            {
                startingHealth = new Label { name = "resident-health", enableRichText = false };
                startingHealth.AddToClassList("bio-value");
                Field(this.Q("resident-background"), "건강").Add(startingHealth);
            }
            var bodies = preview.Bodies;
            int count = bodies.GetIllnessCount(actor);
            var conditions = new List<string>();
            for (int i = 0; i < count; i++)
            {
                if (!bodies.TryReadIllness(actor, i, out var illness))
                    throw new InvalidOperationException("Missing illness for " + actor);
                var label = illness.Label;
                if (illness.SourceSlot != null && bodies.TryReadPart(actor, illness.SourceSlot, out var source))
                    label += " (" + source.Label + ")";
                conditions.Add(illness.Active ? label : label + " (관찰)");
            }
            for (int i = 0; i < bodies.GetPartCount(actor); i++)
            {
                if (!bodies.TryReadPart(actor, i, out var part))
                    throw new InvalidOperationException("Missing body part for " + actor);
                if (part.ImplantId != null) conditions.Add(part.ImplantLabel + " (" + part.Label + ")");
                else if (part.Missing) conditions.Add(part.Label + " 소실");
            }
            startingHealth.text = conditions.Count == 0 ? "양호" : string.Join(", ", conditions);
            startingHealth.EnableInClassList("has-illness", conditions.Count > 0);
            RefreshDetails(preview, actor);
        }

        private void RefreshDetails(GridWorld world, string actor)
        {
            traitRows.Refresh(world.Residents, actor);

            var assigned = world.Residents.ReadAptitudes(actor);
            if (!ReferenceEquals(assigned, shownAptitudes)) RefreshAptitudes(assigned);

            foreach (var skill in skills)
            {
                bool known = world.TryReadProficiency(actor, skill.Id, out double xp);
                skill.Show(known, xp);
            }
        }

        private sealed class TraitRows
        {
            private readonly DemoScenarioSO scenario;
            private readonly ChipRow personality, traits;
            private readonly Dictionary<string, double> axes = new(StringComparer.Ordinal);
            private readonly (double bias, string extra, string hint)[] axisHints;
            private IReadOnlyList<ResidentTraitDefinition> shownTraits;

            internal TraitRows(VisualElement bio, DemoScenarioSO scenario)
            {
                this.scenario = scenario;
                axisHints = new (double bias, string extra, string hint)[scenario.PersonalityAxes.Length];
                personality = new ChipRow(Field(bio, "성격"), "resident-personality", "resident-personality-");
                traits = new ChipRow(Field(bio, "특성"), "resident-trait-names", "resident-trait-");
            }

            internal void Refresh(ResidentSystem residents, string actor)
            {
                var owned = residents.GetTraits(actor);
                if (!ReferenceEquals(owned, shownTraits)) RefreshTraits(owned);

                bool knownAxes = residents.CopyPersonalityAxes(actor, axes);
                if (knownAxes)
                {
                    var definitions = scenario.PersonalityAxes;
                    for (int i = 0; i < definitions.Length; i++)
                    {
                        var axis = definitions[i];
                        ref var cached = ref axisHints[i];
                        axes.TryGetValue(axis.Id, out double bias);
                        // Opposing biases can cancel while the associated mood or work effects remain.
                        if (bias == 0 && cached.extra == null) continue;
                        string label = bias > 0 ? axis.PositiveLabel : bias < 0 ? axis.NegativeLabel : axis.DisplayName;
                        if (cached.hint == null || cached.bias != bias)
                        {
                            cached.bias = bias;
                            cached.hint = $"{label}\n성향 강도 {Math.Round(Math.Abs(bias) * 100)}%" + cached.extra;
                        }
                        personality.Show(axis.Id, label, cached.hint);
                    }
                }
                personality.Finish(knownAxes ? "중립" : "미상");
            }

            private int PersonalitySlot(string id)
            {
                var definitions = scenario.PersonalityAxes;
                for (int i = 0; i < definitions.Length; i++)
                    if (definitions[i].Id == id) return i;
                return -1;
            }

            private void RefreshTraits(IReadOnlyList<ResidentTraitDefinition> owned)
            {
                shownTraits = owned;
                Array.Clear(axisHints, 0, axisHints.Length);
                for (int i = 0; i < owned.Count; i++)
                {
                    var trait = owned[i];
                    bool inPersonality = false;
                    for (int j = 0; j < trait.PersonalityAxes.Count; j++)
                    {
                        int index = PersonalitySlot(trait.PersonalityAxes[j]);
                        if (index < 0) continue;
                        inPersonality = true;
                        if (!string.IsNullOrWhiteSpace(trait.PersonalityEffects))
                            axisHints[index].extra += "\n" + trait.PersonalityEffects;
                    }
                    if (inPersonality) continue;
                    traits.Show(trait.Id, trait.Label, string.IsNullOrWhiteSpace(trait.Description)
                        ? trait.Label : trait.Label + "\n" + trait.Description);
                }
                traits.Finish("없음");
            }
        }

        private void RefreshAptitudes(IReadOnlyList<ResidentAptitude> assigned)
        {
            shownAptitudes = assigned;
            for (int i = 0; i < assigned.Count; i++)
            {
                var aptitude = assigned[i];
                string speed = aptitude.Combat ? "공격 속도" : "작업 속도";
                aptitudes.Show(aptitude.SkillId, aptitude.Label,
                    $"{aptitude.Label} 적성\n{aptitude.Scope}\n" +
                    $"{speed} {aptitude.SpeedMultiplier - 1:+0.##%;-0.##%;0%}   경험치 {aptitude.ExperienceMultiplier - 1:+0.##%;-0.##%;0%}\n" +
                    $"피로 누적 {aptitude.FatigueMultiplier - 1:+0.##%;-0.##%;0%}   기분 최대 {aptitude.MaxMood:+0.##;-0.##;0}점\n" +
                    "여러 기술을 쓰면 기여도만큼 적용");
            }
            aptitudes.Finish("없음");
            foreach (var skill in skills) skill.RefreshAptitude(assigned);
        }

        private sealed class ChipRow : VisualElement
        {
            private readonly string prefix;
            private int count;

            internal ChipRow(VisualElement parent, string id, string prefix)
            {
                name = id;
                this.prefix = prefix;
                AddToClassList("bio-chips");
                parent.Add(this);
            }

            internal void Show(string id, string title, string hint)
            {
                // Keep hovered labels attached across periodic inspector updates.
                if (count == childCount)
                    Add(new Label { enableRichText = false, pickingMode = PickingMode.Position });
                var chip = (Label)this[count++];
                if ((string)chip.userData != id)
                {
                    chip.userData = id;
                    chip.name = id == null ? string.Empty : prefix + id;
                    chip.EnableInClassList("bio-chip", id != null);
                    chip.EnableInClassList("hud-hint", id != null);
                }
                if (chip.text != title) chip.text = title;
                if (chip.tooltip != hint) chip.tooltip = hint;
            }

            internal void Finish(string empty)
            {
                if (count == 0) Show(null, empty, string.Empty);
                while (childCount > count) RemoveAt(childCount - 1);
                count = 0;
            }
        }

        internal static (string title, string description) Background(GridWorldBehaviour host, DemoScenarioSO scenario, string actor)
        {
            var world = host.World;
            if (world.Residents.TryReadParents(actor, out var parent, out var other))
            {
                return ("던전 태생", $"던전에서 태어났다.\n부모는 {world.CharacterDisplayName(parent)}, {world.CharacterDisplayName(other)} 두 사람이다.");
            }
            else if (world.TryReadKinAppearance(actor, out _))
            {
                int count = world.Construction.Workforce.TryReadWorker(actor, out var worker) ? worker.Qualifications.Ids.Count : 0;
                return ("포로 출신", count > 0
                    ? $"포로로 지내다 던전의 권속이 됐다.\n변이 전의 기술 {count}개를 간직하고 있다."
                    : "포로로 지내다 변이를 거쳐 던전의 권속이 됐다.");
            }
            else if (world.TryReadKinOrigin(actor, out string origin, out var favorite))
            {
                var home = host.Definition.Content.DungeonDisplayName(origin);
                return (home + " 출신", $"{home} 출신으로 이 던전에 합류했다." +
                    (string.IsNullOrEmpty(favorite) ? "" : "\n좋아하는 품목은 " + host.Definition.ItemDisplayName(favorite) + "."));
            }
            var story = scenario.StartingStory(world.Residents.ReadStartingBackground(actor) ?? actor);
            return (string.IsNullOrWhiteSpace(story.title) ? "미상" : story.title, story.description ?? string.Empty);
        }

        private DemoScenarioSO.Background ShowStartingStory(GridWorld world, string actor)
        {
            var background = scenario.StartingStory(world.Residents.ReadStartingBackground(actor) ?? actor);
            story.text = string.IsNullOrWhiteSpace(background.title) ? "미상" : background.title;
            story.parent.tooltip = background.description ?? string.Empty;
            return background;
        }

        private sealed class SkillRow : VisualElement
        {
            internal readonly string Id;
            private readonly Label level;
            private readonly VisualElement fill;
            private readonly string title, effect;
            private int shown = int.MinValue;
            private bool partialPoint, hasAptitude;

            internal SkillRow(string id, string title, string effect)
            {
                Id = id;
                this.title = title;
                this.effect = string.IsNullOrWhiteSpace(effect) ? string.Empty : effect.Trim() + "\n";
                AddToClassList("bio-row");
                AddToClassList("hud-hint");
                Add(new Label(title) { enableRichText = false });
                var track = new VisualElement();
                track.AddToClassList("bio-track");
                Add(track);
                fill = new VisualElement();
                fill.AddToClassList("bio-fill");
                track.Add(fill);
                level = new Label { name = id };
                level.AddToClassList("bio-number");
                Add(level);
            }

            internal void RefreshAptitude(IReadOnlyList<ResidentAptitude> assigned)
            {
                bool active = false;
                for (int i = 0; i < assigned.Count; i++)
                    if (assigned[i].SkillId == Id) { active = true; break; }
                if (hasAptitude == active) return;
                hasAptitude = active;
                shown = int.MinValue;
            }

            internal void Show(bool known, double xp)
            {
                int points = known ? (int)Math.Floor(xp) : -1;
                bool belowOne = known && xp > 0 && xp < 1;
                if (points == shown && partialPoint == belowOne) return;
                partialPoint = belowOne;
                shown = points;
                string bonus = hasAptitude ? "   적성 있음" : string.Empty;
                if (!known)
                {
                    level.text = "—";
                    fill.style.width = 0;
                    tooltip = title + " 숙련도 확인 불가" + bonus;
                    return;
                }
                var progress = new ProficiencyProgress(xp);
                level.text = progress.Level.ToString();
                fill.style.width = Length.Percent(100f * progress.Level / ProficiencyProgress.MaximumLevel);
                string tier = progress.Tier switch
                {
                    ProficiencyTier.Novice => "입문",
                    ProficiencyTier.Apprentice => "견습",
                    ProficiencyTier.Skilled => "숙련",
                    ProficiencyTier.Expert => "전문가",
                    ProficiencyTier.Master => "달인",
                    _ => throw new ArgumentOutOfRangeException()
                };
                string amount = belowOne ? "<1" : points.ToString();
                tooltip = $"{title}  Lv.{progress.Level} / {ProficiencyProgress.MaximumLevel}   {tier}{bonus}\n{effect}" +
                    (progress.NextLevelExperience is double next
                        ? $"경험치  {amount} / {next:0}   ({next - points:0} 남음)"
                        : $"경험치  {points}   최고 레벨");
            }
        }
    }
}
