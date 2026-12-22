using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class ResidentFilterPanel : VisualElement
    {
        private const string PresetKey = "DungeonStory.Demo.ResidentFilters.v1";
        private readonly ResidentFilterOptions options;
        private readonly Action changed;
        private readonly List<Action> refresh = new();
        private readonly List<Button> tabs = new();
        private readonly List<ScrollView> pages = new();
        private readonly DropdownField presetChoice;
        private readonly TextField presetName;
        private readonly Button savePreset, loadPreset, deletePreset;
        private readonly Label error;
        private PresetCollection presets = new();

        internal ResidentFilterSettings Settings { get; private set; }

        internal ResidentFilterPanel(ResidentFilterOptions options, Action changed)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.changed = changed ?? throw new ArgumentNullException(nameof(changed));
            name = "resident-filter-panel";
            AddToClassList("resident-filter-panel");
            Settings = Defaults();

            var presetRow = Row("filter-presets");
            presetRow.Add(Caption("프리셋"));
            presetChoice = new DropdownField { name = "filter-preset-choice" };
            presetChoice.AddToClassList("filter-preset-choice");
            presetRow.Add(presetChoice);
            loadPreset = Button("불러오기", "filter-preset-load", LoadPreset);
            deletePreset = Button("삭제", "filter-preset-delete", DeletePreset);
            presetRow.Add(loadPreset);
            presetRow.Add(deletePreset);
            presetName = new TextField { name = "filter-preset-name", maxLength = 32, tooltip = "프리셋 이름" };
            presetName.AddToClassList("filter-preset-name");
            presetName.textEdition.placeholder = "새 프리셋 이름";
            presetRow.Add(presetName);
            savePreset = Button("저장", "filter-preset-save", SavePreset);
            presetRow.Add(savePreset);
            presetRow.Add(Button("조건 초기화", "filter-reset", () => Apply(Defaults())));
            Add(presetRow);
            presetName.RegisterValueChangedCallback(_ => UpdatePresetButtons());
            presetChoice.RegisterValueChangedCallback(_ => UpdatePresetButtons());

            var tabRow = Row("filter-tabs");
            Add(tabRow);
            var pageHost = new VisualElement();
            pageHost.AddToClassList("filter-page-host");
            Add(pageHost);
            AddPage(tabRow, pageHost, "일반", "general", BuildGeneral);
            AddPage(tabRow, pageHost, "기술", "skills", BuildSkills);
            AddPage(tabRow, pageHost, "작업 적성", "aptitudes", p => BuildStates(p, options.aptitudes, "aptitude"));
            AddPage(tabRow, pageHost, "성격", "personalities", p => BuildStates(p, options.personalities, "personality"));
            AddPage(tabRow, pageHost, "특성", "traits", p => BuildStates(p, options.traits, "trait"));
            error = new Label { name = "filter-preset-error" };
            error.AddToClassList("filter-preset-error");
            Add(error);
            ShowPage(0);
            RefreshFields();
            try
            {
                if (PlayerPrefs.HasKey(PresetKey))
                {
                    presets = JsonUtility.FromJson<PresetCollection>(PlayerPrefs.GetString(PresetKey));
                    if (presets == null || presets.version != 1 || presets.entries == null ||
                        presets.entries.Any(p => p == null || string.IsNullOrWhiteSpace(p.name)) ||
                        presets.entries.Select(p => p.name).Distinct(StringComparer.Ordinal).Count() != presets.entries.Count)
                        throw new FormatException("프리셋 목록의 형식이 올바르지 않습니다.");
                }
            }
            catch (Exception e)
            {
                presets = new PresetCollection();
                Error("프리셋을 읽지 못했습니다: " + e.Message);
                // Preserve the stored value until the player explicitly saves a preset.
            }
            RefreshPresets(null);
        }

        private ResidentFilterSettings Defaults() => new()
        {
            minAge = options.minAge,
            maxAge = options.maxAge,
            minLevels = new int[options.skills.Length],
            maxLevels = Enumerable.Repeat(10, options.skills.Length).ToArray()
        };

        private static VisualElement Row(string className)
        {
            var row = new VisualElement();
            row.AddToClassList(className);
            return row;
        }

        private static Label Caption(string text)
        {
            var label = new Label(text);
            label.AddToClassList("filter-caption");
            return label;
        }

        private static Button Button(string text, string controlName, Action action)
        {
            var button = new Button(action) { text = text, name = controlName };
            button.AddToClassList("filter-button");
            return button;
        }

        private void AddPage(VisualElement tabRow, VisualElement host, string title, string key, Action<VisualElement> build)
        {
            int index = tabs.Count;
            var tab = Button(title, "filter-tab-" + key, () => ShowPage(index));
            tab.AddToClassList("filter-tab");
            tabRow.Add(tab);
            tabs.Add(tab);
            var page = new ScrollView(ScrollViewMode.Vertical)
            {
                name = "filter-page-" + key,
                verticalScrollerVisibility = ScrollerVisibility.Auto,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden
            };
            page.AddToClassList("filter-page");
            host.Add(page);
            pages.Add(page);
            build(page.contentContainer);
        }

        private void ShowPage(int index)
        {
            for (int i = 0; i < tabs.Count; i++)
            {
                tabs[i].EnableInClassList("selected", i == index);
                pages[i].EnableInClassList("filter-page-hidden", i != index);
            }
        }

        private void BuildGeneral(VisualElement parent)
        {
            var identity = Row("filter-identity-row");
            identity.Add(Caption("나이"));
            AddRange(identity, "age", () => Settings.minAge, () => Settings.maxAge,
                (a, b) => { Settings.minAge = a; Settings.maxAge = b; }, options.minAge, options.maxAge);
            identity.Add(new Label("세") { pickingMode = PickingMode.Ignore });
            var sex = new DropdownField("성별", new List<string> { "무관", "여성", "남성", "무성" }, 0) { name = "filter-sex" };
            sex.AddToClassList("filter-sex");
            string[] sexIds = { "", "Female", "Male", "Asexual" };
            sex.RegisterValueChangedCallback(_ => { Settings.sex = sexIds[sex.index]; Changed(); });
            refresh.Add(() => sex.SetValueWithoutNotify(sex.choices[Array.IndexOf(sexIds, Settings.sex)]));
            identity.Add(sex);
            var healthy = new Toggle("질환·보철 허용") { name = "filter-allow-illness" };
            healthy.RegisterValueChangedCallback(e => { Settings.healthyOnly = !e.newValue; Changed(); });
            refresh.Add(() => healthy.SetValueWithoutNotify(!Settings.healthyOnly));
            identity.Add(healthy);
            parent.Add(identity);
            if (options.species.Length > 1) AddChoices(parent, "수인 종류", "species", options.species, () => Settings.species, v => Settings.species = v);
            AddChoices(parent, "배경", "background", options.backgrounds, () => Settings.backgrounds, v => Settings.backgrounds = v);
            var health = Row("filter-exclusions");
            AddChoices(health, "제외 상태", "illness", options.illnesses, () => Settings.avoidedIllnesses, v => Settings.avoidedIllnesses = v);
            refresh.Add(() => health.SetEnabled(!Settings.healthyOnly));
            parent.Add(health);
        }

        private void AddChoices(VisualElement parent, string title, string prefix, (string id, string label)[] choices,
            Func<string[]> get, Action<string[]> set)
        {
            var section = Row("filter-choice-section");
            section.Add(Caption(title));
            var chips = Row("filter-chip-list");
            var any = Button(prefix == "illness" ? "없음" : "무관", "filter-" + prefix + "-any", () => { set(Array.Empty<string>()); RefreshFields(); Changed(); });
            any.AddToClassList("filter-chip");
            refresh.Add(() => any.EnableInClassList("selected", get().Length == 0));
            chips.Add(any);
            foreach (var choice in choices)
            {
                var chip = Button(choice.label, "filter-" + prefix + "-" + choice.id, () =>
                {
                    var selected = new HashSet<string>(get(), StringComparer.Ordinal);
                    if (!selected.Add(choice.id)) selected.Remove(choice.id);
                    set(choices.Where(c => selected.Contains(c.id)).Select(c => c.id).ToArray());
                    RefreshFields();
                    Changed();
                });
                chip.AddToClassList("filter-chip");
                refresh.Add(() => chip.EnableInClassList("selected", get().Contains(choice.id)));
                chips.Add(chip);
            }
            section.Add(chips);
            parent.Add(section);
        }

        private void BuildSkills(VisualElement parent)
        {
            var heading = new Label("최소 레벨 ~ 최대 레벨");
            heading.AddToClassList("filter-hint");
            parent.Add(heading);
            var grid = Row("filter-skills-grid");
            for (int i = 0; i < options.skills.Length; i++)
            {
                int index = i;
                var row = Row("filter-skill-row");
                row.Add(Caption(options.skills[i].label));
                AddRange(row, "skill-" + options.skills[i].id, () => Settings.minLevels[index], () => Settings.maxLevels[index],
                    (a, b) => { Settings.minLevels[index] = a; Settings.maxLevels[index] = b; }, 0, 10);
                grid.Add(row);
            }
            parent.Add(grid);
        }

        private void AddRange(VisualElement parent, string key, Func<int> min, Func<int> max,
            Action<int, int> set, int floor, int ceiling)
        {
            var lower = new IntegerField { name = "filter-" + key + "-min", isDelayed = true, tooltip = "최소" };
            var upper = new IntegerField { name = "filter-" + key + "-max", isDelayed = true, tooltip = "최대" };
            lower.AddToClassList("filter-number");
            upper.AddToClassList("filter-number");
            lower.RegisterValueChangedCallback(e =>
            {
                int value = Mathf.Clamp(e.newValue, floor, ceiling);
                set(value, Math.Max(value, max()));
                RefreshFields();
                Changed();
            });
            upper.RegisterValueChangedCallback(e =>
            {
                int value = Mathf.Clamp(e.newValue, floor, ceiling);
                set(Math.Min(min(), value), value);
                RefreshFields();
                Changed();
            });
            refresh.Add(() => { lower.SetValueWithoutNotify(min()); upper.SetValueWithoutNotify(max()); });
            parent.Add(lower);
            var separator = new Label("~");
            separator.AddToClassList("filter-range-separator");
            parent.Add(separator);
            parent.Add(upper);
        }

        private void BuildStates(VisualElement parent, (string id, string label)[] choices, string prefix)
        {
            var hint = new Label("클릭할 때마다    ＋ 필수     － 제외     무관");
            hint.AddToClassList("filter-hint");
            parent.Add(hint);
            var chips = Row("filter-chip-list");
            foreach (var choice in choices)
            {
                var chip = Button("", "filter-" + prefix + "-" + choice.id, () =>
                {
                    int state = State(choice.id);
                    Settings.required = Settings.required.Where(id => id != choice.id).ToArray();
                    Settings.excluded = Settings.excluded.Where(id => id != choice.id).ToArray();
                    if (state == 0) Settings.required = Settings.required.Concat(new[] { choice.id }).ToArray();
                    else if (state == 1) Settings.excluded = Settings.excluded.Concat(new[] { choice.id }).ToArray();
                    RefreshFields();
                    Changed();
                });
                chip.AddToClassList("filter-chip");
                chip.AddToClassList("filter-state-chip");
                refresh.Add(() =>
                {
                    int state = State(choice.id);
                    chip.text = (state == 1 ? "＋ " : state == 2 ? "－ " : "") + choice.label;
                    chip.EnableInClassList("required", state == 1);
                    chip.EnableInClassList("excluded", state == 2);
                });
                chips.Add(chip);
            }
            parent.Add(chips);
        }

        private int State(string id) => Settings.required.Contains(id) ? 1 : Settings.excluded.Contains(id) ? 2 : 0;
        private void RefreshFields() { foreach (var update in refresh) update(); }
        private void Changed() { Error(""); changed(); }
        private void Apply(ResidentFilterSettings settings) { Settings = settings; RefreshFields(); Changed(); }
        private void Error(string message)
        {
            error.text = message;
            error.EnableInClassList("filter-page-hidden", string.IsNullOrEmpty(message));
        }

        private void RefreshPresets(string selected)
        {
            presetChoice.choices = presets.entries.Count == 0
                ? new List<string> { "저장된 프리셋 없음" }
                : presets.entries.Select(p => p.name).ToList();
            presetChoice.SetValueWithoutNotify(selected != null && presetChoice.choices.Contains(selected) ? selected : presetChoice.choices[0]);
            presetChoice.SetEnabled(presets.entries.Count > 0);
            UpdatePresetButtons();
        }

        private void UpdatePresetButtons()
        {
            loadPreset.SetEnabled(presets.entries.Any(p => p.name == presetChoice.value));
            deletePreset.SetEnabled(loadPreset.enabledSelf);
            string title = presetName.value.Trim();
            savePreset.SetEnabled(title.Length > 0);
            savePreset.text = presets.entries.Any(p => p.name == title) ? "덮어쓰기" : "저장";
        }

        private void SavePreset()
        {
            string title = presetName.value.Trim();
            if (title.Length == 0) return;
            var entry = new Preset
            {
                name = title,
                settings = JsonUtility.FromJson<ResidentFilterSettings>(JsonUtility.ToJson(Settings)),
                skillIds = options.skills.Select(s => s.id).ToArray()
            };
            var entries = new List<Preset>(presets.entries);
            int index = entries.FindIndex(p => p.name == title);
            if (index < 0) entries.Add(entry); else entries[index] = entry;
            Persist(entries, title);
        }

        private void DeletePreset()
        {
            var entries = presets.entries.Where(p => p.name != presetChoice.value).ToList();
            Persist(entries, null);
        }

        private void Persist(List<Preset> entries, string selected)
        {
            try
            {
                var next = new PresetCollection { entries = entries };
                PlayerPrefs.SetString(PresetKey, JsonUtility.ToJson(next));
                PlayerPrefs.Save();
                presets = next;
                RefreshPresets(selected);
                Error("");
            }
            catch (Exception e) { Error("프리셋을 저장하지 못했습니다: " + e.Message); }
        }

        private void LoadPreset()
        {
            var preset = presets.entries.FirstOrDefault(p => p.name == presetChoice.value);
            if (preset == null) return;
            try
            {
                var value = JsonUtility.FromJson<ResidentFilterSettings>(JsonUtility.ToJson(preset.settings));
                if (value == null || value.minAge < options.minAge || value.maxAge > options.maxAge || value.minAge > value.maxAge ||
                    !new[] { "", "Female", "Male", "Asexual" }.Contains(value.sex) ||
                    preset.skillIds == null || value.minLevels == null || value.maxLevels == null ||
                    preset.skillIds.Length != value.minLevels.Length || preset.skillIds.Length != value.maxLevels.Length ||
                    preset.skillIds.Distinct(StringComparer.Ordinal).Count() != preset.skillIds.Length)
                    throw new FormatException("나이·성별·기술 범위를 확인해 주세요.");
                CheckIds(value.avoidedIllnesses, options.illnesses.Select(o => o.id), "제외 상태");
                CheckIds(value.species, options.species.Select(o => o.id), "수인 종류");
                CheckIds(value.backgrounds, options.backgrounds.Select(o => o.id), "배경");
                var stateIds = options.aptitudes.Concat(options.personalities).Concat(options.traits).Select(o => o.id).ToArray();
                CheckIds(value.required, stateIds, "필수 조건");
                CheckIds(value.excluded, stateIds, "제외 조건");
                if (value.required.Intersect(value.excluded).Any()) throw new FormatException("같은 항목에 필수와 제외가 겹칩니다.");
                var min = new int[options.skills.Length];
                var max = Enumerable.Repeat(10, options.skills.Length).ToArray();
                for (int i = 0; i < preset.skillIds.Length; i++)
                {
                    if (value.minLevels[i] < 0 || value.maxLevels[i] > 10 || value.minLevels[i] > value.maxLevels[i])
                        throw new FormatException("기술 레벨은 0 ~ 10 범위여야 합니다.");
                    int index = Array.FindIndex(options.skills, s => s.id == preset.skillIds[i]);
                    if (index < 0)
                    {
                        if (value.minLevels[i] != 0 || value.maxLevels[i] != 10)
                            throw new FormatException("현재 콘텐츠에 없는 기술 조건이 있습니다: " + preset.skillIds[i]);
                        continue;
                    }
                    min[index] = value.minLevels[i];
                    max[index] = value.maxLevels[i];
                }
                value.minLevels = min;
                value.maxLevels = max;
                presetName.SetValueWithoutNotify(preset.name);
                UpdatePresetButtons();
                Apply(value);
            }
            catch (Exception e) { Error("프리셋을 불러오지 못했습니다: " + e.Message); }
        }

        private static void CheckIds(string[] ids, IEnumerable<string> known, string title)
        {
            if (ids == null || ids.Any(id => !known.Contains(id)))
                throw new FormatException(title + "에 현재 콘텐츠에 없는 항목이 있습니다.");
        }

        [Serializable]
        private sealed class PresetCollection
        {
            public int version = 1;
            public List<Preset> entries = new();
        }

        [Serializable]
        private sealed class Preset
        {
            public string name;
            public string[] skillIds;
            public ResidentFilterSettings settings;
        }
    }
}
