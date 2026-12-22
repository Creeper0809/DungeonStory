using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections;
using DungeonStory.World.Persistence;
using DungeonStory.World.Environment;
using DungeonStory.World.GameStart;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.WorldMap;
using DungeonStory.World.TerrainGeneration;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Only the scene handoff lives here; the running world owns all character state afterward.
    internal static class DemoLaunch
    {
        internal static GridWorld World;
        internal static EnvironmentStepInputs Inputs;
        internal static bool Continue;
        internal static string SavePath, SelectedSave;
        internal static bool NewStory;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { World = null; Inputs = null; Continue = NewStory = false; SavePath = SelectedSave = null; }
        internal static void Clear() => Reset();
    }

    public sealed class DemoStartFlow : MonoBehaviour
    {
        [SerializeField] private DemoScenarioSO scenario;
        [SerializeField] private UIDocument document;
        private VisualElement root;
        private GridCampaignChart chart, backdrop;
        private NewGameDraft draft;
        private GridWorld preview;
        private EnvironmentStepInputs previewInputs;
        private int selectedResident;
        private bool busy;
        private LocalGenerationSettings generationDefaults;
        private readonly Dictionary<string, DropdownField> resourceFields = new(StringComparer.Ordinal);
        private VisualElement resourceContainer;
        private Button[] cards;
        private CharacterAppearanceComposer appearance;
        private readonly System.Collections.Generic.List<(Button button, Action action)> handlers = new();

        //////////////////////////////
        // 화면 수명과 입력 영역
        //////////////////////////////
        private void Awake()
        {
            if (scenario) generationDefaults = scenario.GenerationDefaults;
        }

        private void Start()
        {
            if (!scenario || !document) throw new InvalidOperationException("The title scene is missing its starting scenario or document.");
            bool newStory = DemoLaunch.NewStory;
            DemoLaunch.Clear();
            root = document.rootVisualElement;
            InitializeGenerationControls();
            appearance = new CharacterAppearanceComposer(scenario.Grid.CharacterAppearance);
            chart = new GridCampaignChart(root.Q("map-chart"));
            backdrop = new GridCampaignChart(root.Q("demo-backdrop"));
            root.Q("map-chart").RegisterCallback<PointerDownEvent>(MapPressed);
            root.Q<Toggle>("lock-resident").RegisterValueChangedCallback(LockChanged);
            Bind("new-game", () => { root.Q<Label>("seed-error").text = ""; Show("seed"); });
            Bind("generate-map", GenerateMap);
            Bind("choose-residents", OpenRoster);
            Bind("back-map", () => Show("map"));
            Bind("back-seed", () => Show("seed"));
            Bind("back-title", () => { Show("title"); preview = null; });
            var funnel = HudIcons.Image("filter-idle", 20);
            funnel.name = "resident-funnel";
            root.Q<Button>("resident-filter").Add(funnel);
            Bind("resident-filter", () => ToggleFilter(!editingFilter));
            Bind("cancel-search", () => abortSearch = true);
            Bind("reroll-one", () => Reroll(false));
            Bind("reroll-all", () => Reroll(true));
            Bind("begin-game", () => StartCoroutine(Launch(false)));
            Bind("continue-game", ChooseSave);
            Bind("quit-game", Application.Quit);
            root.Q<Button>("continue-game").SetEnabled(DemoDialog.HasSave(new DemoSaveFile(scenario.SavePath)));
            root.Q<TextField>("seed-field").value = new System.Random().Next(1, int.MaxValue).ToString();
            try { backdrop.SetPreview(scenario.Grid.Content.CreateRegion(61429)); }
            catch (Exception e) { Debug.LogError("Title map configuration: " + e.Message); }
            Show(newStory ? "seed" : "title");
        }

        private void Bind(string name, Action action)
        {
            var button = root.Q<Button>(name) ?? throw new InvalidOperationException("Missing title control: " + name);
            Action safe = () => { if (!busy) action(); };
            button.clicked += safe; handlers.Add((button, safe));
        }
        private void OnDestroy()
        {
            foreach (var handler in handlers) handler.button.clicked -= handler.action;
            handlers.Clear(); chart?.Unbind(); backdrop?.Unbind();
            root?.Q("map-chart")?.UnregisterCallback<PointerDownEvent>(MapPressed);
            root?.Q<Toggle>("lock-resident")?.UnregisterValueChangedCallback(LockChanged);
            appearance?.Dispose(); preview = null; draft = null;
            resourceFields.Clear(); resourceContainer = null;
        }
        private void Show(string stage)
        {
            Display("title-screen", stage == "title"); Display("setup-screen", stage != "title");
            Display("seed-screen", stage == "seed");
            Display("map-screen", stage == "map"); Display("roster-screen", stage == "roster");
            root.Q("setup-screen").EnableInClassList("map-active", stage == "map");
        }
        private void Display(string name, bool visible) => root.Q(name).style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private void GenerateMap()
        {
            try
            {
                if (!int.TryParse(root.Q<TextField>("seed-field").value, out int seed)) throw new ArgumentException("시드는 정수로 입력해주세요.");
                draft = scenario.CreateDraft(seed, ReadSettings());
                root.Q<TextField>("seed-field").SetValueWithoutNotify(seed.ToString());
                selectedResident = 0; preview = null;
                filter?.RemoveFromHierarchy(); filter = null; options = null;
                root.Q<Label>("map-selection").text = "";
                root.Q<Label>("map-detail").text = "";
                root.Q<Label>("map-error").text = "";
                root.Q<Label>("seed-error").text = "";
                Display("map-selection-panel", false);
                root.Q<Button>("choose-residents").SetEnabled(false);
                chart.SetPreview(draft.Region); Show("map");
            }
            catch (Exception e) { root.Q<Label>("seed-error").text = e.Message; }
        }
        private void InitializeGenerationControls()
        {
            void Dimension(string name, ReadOnlySpan<int> values, int selected)
            {
                var field = root.Q<DropdownField>(name);
                var choices = new List<string>();
                foreach (int value in values)
                {
                    string label = value + "칸";
                    if (value < 1 || choices.Contains(label)) throw new InvalidOperationException("Invalid map size options: " + name);
                    choices.Add(label);
                }
                if (!choices.Contains(selected + "칸")) throw new InvalidOperationException("Map size options must include the scenario default: " + name);
                field.choices = choices; field.SetValueWithoutNotify(selected + "칸");
            }
            Dimension("generation-map-width", scenario.MapWidths, generationDefaults.MapSize.Width);
            Dimension("generation-map-depth", scenario.UndergroundDepths, generationDefaults.MapSize.UndergroundDepth);
            root.Q<SliderInt>("generation-relief").SetValueWithoutNotify(generationDefaults.Relief);
            void Frequency(string name,GenerationFrequency value)
            {
                var field=root.Q<DropdownField>(name);
                field.choices=new List<string>{"없음","드묾","보통","흔함"};
                field.SetValueWithoutNotify(field.choices[(int)value]);
            }
            Frequency("generation-surface-lakes",generationDefaults.SurfaceLakeFrequency);
            Frequency("generation-underground-lakes",generationDefaults.UndergroundLakeFrequency);
            Frequency("generation-caves",generationDefaults.CaveFrequency);
            if (scenario.GuaranteeStartingLandmarks)
            {
                root.Q<DropdownField>("generation-surface-lakes").label = "추가 지상 호수";
                root.Q<DropdownField>("generation-caves").label = "추가 동굴";
            }
            InitializeResourceControls();
            var size=root.Q<DropdownField>("generation-lake-width");
            size.choices=new List<string>{"작게","보통","크게"};size.SetValueWithoutNotify(size.choices[(int)generationDefaults.LakeSize]);
            root.Q<SliderInt>("generation-trees").SetValueWithoutNotify(generationDefaults.TreePercent);
            root.Q<SliderInt>("generation-resources").SetValueWithoutNotify(generationDefaults.ResourcePercent);
        }
        private void InitializeResourceControls()
        {
            var containers = root.Query<VisualElement>("generation-resource-options").ToList();
            if (containers.Count != 1) throw new InvalidOperationException("Expected one resource generation container.");
            resourceContainer = containers[0];
            resourceContainer.Clear(); resourceFields.Clear();
            var defaults = new Dictionary<string, GenerationFrequency>(StringComparer.Ordinal);
            foreach (var setting in generationDefaults.ResourceFrequencies)
                if (string.IsNullOrWhiteSpace(setting.Key) || !defaults.TryAdd(setting.Key, setting.Frequency))
                    throw new InvalidOperationException("Missing or duplicate resource generation setting.");
            foreach (var option in scenario.ResourceOptions)
            {
                if (string.IsNullOrWhiteSpace(option.Key) || string.IsNullOrWhiteSpace(option.Label) ||
                    (uint)option.Frequency > (uint)GenerationFrequency.Frequent || !defaults.Remove(option.Key, out var selected) ||
                    (uint)selected > (uint)GenerationFrequency.Frequent || resourceFields.ContainsKey(option.Key))
                    throw new InvalidOperationException("Missing or duplicate resource generation option.");
                var field = new DropdownField(option.Label, new List<string> { "없음", "드묾", "보통", "흔함" }, (int)selected);
                field.userData = option.Key;
                field.AddToClassList("generation-control");
                resourceFields.Add(option.Key, field); resourceContainer.Add(field);
            }
            if (defaults.Count != 0) throw new InvalidOperationException("Resource settings have no matching generation option.");
        }
        private IReadOnlyList<ResourceSiteFrequency> ReadResourceSettings()
        {
            var options = scenario.ResourceOptions;
            if (resourceContainer == null || resourceFields.Count != options.Count || resourceContainer.childCount != options.Count)
                throw new InvalidOperationException("Resource generation controls are incomplete.");
            var selected = new ResourceSiteFrequency[options.Count];
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < options.Count; i++)
            {
                var option = options[i];
                if (!keys.Add(option.Key) || !resourceFields.TryGetValue(option.Key, out var field) || field.parent != resourceContainer)
                    throw new InvalidOperationException("Missing or duplicate resource generation binding.");
                int frequency = field.choices.IndexOf(field.value);
                if ((uint)frequency > (uint)GenerationFrequency.Frequent)
                    throw new InvalidOperationException("Select a resource generation frequency.");
                selected[i] = new ResourceSiteFrequency(option.Key, (GenerationFrequency)frequency);
            }
            return selected;
        }
        private int Choice(string name)
        { var field=root.Q<DropdownField>(name);return field.choices.IndexOf(field.value); }
        private LocalGenerationSettings ReadSettings() => new LocalGenerationSettings(
            root.Q<SliderInt>("generation-relief").value,
            Choice("generation-surface-lakes"),Choice("generation-underground-lakes"),Choice("generation-lake-width"),
            Choice("generation-caves"),
            root.Q<SliderInt>("generation-trees").value,root.Q<SliderInt>("generation-resources").value,
            new LocalMapSize(scenario.MapWidths[Choice("generation-map-width")], scenario.UndergroundDepths[Choice("generation-map-depth")]), ReadResourceSettings());

        private void MapPressed(PointerDownEvent e)
        {
            if (e.button != 0 || busy || draft == null) return;
            var map = root.Q("map-chart");
            var projection = new CampaignMapProjection(draft.Region, new Rect(0, 0, map.contentRect.width, map.contentRect.height));
            if (!projection.TryCell(e.localPosition, out var cell)) return;
            SelectSettlement(cell); e.StopPropagation();
        }
        private void SelectSettlement(HexCoord cell)
        {
            Display("map-selection-panel", true);
            bool accepted = draft.TryChooseSettlement(cell, out var reason);
            chart.SetPreview(draft.Region, cell);
            root.Q<Label>("map-error").text = accepted ? "" : reason;
            root.Q<Button>("choose-residents").SetEnabled(accepted);
            if (draft.Region.TryGetCell(cell, out var tile))
            {
                root.Q<Label>("map-selection").text = tile.Terrain.Label + "  " + cell;
                string details = "이동 비용  ×" + tile.Terrain.MoveCost.ToString("0.0") + "\n\n거점 거리\n";
                foreach (var site in draft.Region.Sites) details += "\n" + site.Label + "   " + cell.DistanceTo(site.Cell) + "칸";
                root.Q<Label>("map-detail").text = details;
            }
            else root.Q<Label>("map-selection").text = "지역 밖";
        }
        private ResidentFilterPanel filter;
        private ResidentFilterOptions options;
        private bool searching, abortSearch, editingFilter;
        private const int SearchLimit = 1000;

        private void SetupFilter()
        {
            if (filter != null || draft.Budget == null) return;
            options = new ResidentFilterOptions(scenario, preview, draft);
            filter = new ResidentFilterPanel(options, OnFilterChanged);
            var details = root.Q("resident-details");
            details.parent.Insert(details.parent.IndexOf(details), filter);
            ToggleFilter(false);
        }

        private void ToggleFilter(bool open)
        {
            editingFilter = open && filter != null;
            Display("resident-details", !editingFilter);
            if (filter != null) filter.style.display = editingFilter ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("resident-filter").EnableInClassList("selected", editingFilter);
            OnFilterChanged();
        }

        private void OnFilterChanged()
        {
            bool active = filter != null && filter.Settings.Active(draft.Budget);
            HudIcons.SetImage(root.Q<Image>("resident-funnel"), active ? "filter" : "filter-idle");
            root.Q<Button>("resident-filter").text = editingFilter ? "주민 보기" : active ? "조건 편집" : "조건";
            root.Q<Button>("reroll-one").text = active ? "조건으로 뽑기" : "다시 뽑기";
            root.Q<Button>("reroll-all").text = active ? "고정 제외 조건으로 뽑기" : "고정 제외 다시 뽑기";
            root.Q<Label>("start-error").text = "";
        }

        private void SetSearch(bool active)
        {
            searching = active;
            filter?.SetEnabled(!active);
            foreach (var key in new[] { "resident-list", "lock-resident", "back-map", "begin-game", "reroll-all", "resident-filter" })
                root.Q(key).SetEnabled(!active);
            Display("reroll-one", !active);
            Display("cancel-search", active);
            Display("search-progress", active);
        }

        private void Reroll(bool all)
        {
            if (searching || preview == null) return;
            var slots = Enumerable.Range(0, draft.Residents.Count)
                .Where(i => (all || i == selectedResident) && !draft.Residents[i].Locked).ToArray();
            var error = root.Q<Label>("start-error");
            if (slots.Length == 0) { error.text = "다시 뽑을 주민이 모두 고정돼 있어요."; return; }
            var staged = draft.StageReroll();
            if (filter == null || !filter.Settings.Active(draft.Budget))
            {
                foreach (int index in slots) staged.TryReroll(index);
                RebuildPreview(staged);
                return;
            }
            var settings = filter.Settings;
            string reason = settings.Validate(draft, options, out bool singleStory);
            if (reason != null) { error.text = reason; return; }
            foreach (int index in slots)
            {
                var actor = draft.Residents[index].Name;
                if (settings.species.Length > 0 && (!preview.Appearance.TryRead(actor, out var look) ||
                    Array.IndexOf(settings.species, look.Species) < 0))
                { error.text = draft.Residents[index].DisplayName + "의 수인 종류는 고정돼 있어요."; return; }
            }
            error.text = "";
            StartCoroutine(FindMatches(staged, slots, settings, singleStory));
        }

        private IEnumerator FindMatches(NewGameDraft staged, int[] slots, ResidentFilterSettings settings, bool singleStory)
        {
            abortSearch = false;
            SetSearch(true);
            var progress = root.Q<Label>("search-progress");
            progress.text = $"검색 중   0 / {SearchLimit}";
            try
            {
                yield return null;
                Predicate<StartingResident> matches = candidate => settings.Matches(candidate, preview);
                int count = 0;
                var timer = System.Diagnostics.Stopwatch.StartNew();
                foreach (int index in slots)
                {
                    bool found = false;
                    while (count < SearchLimit && !abortSearch)
                    {
                        count++;
                        if (staged.TryReroll(index, matches, singleStory)) { found = true; break; }
                        if (count % 32 == 0 || timer.ElapsedMilliseconds >= 4)
                        {
                            progress.text = $"검색 중   {count} / {SearchLimit}";
                            yield return null;
                            timer.Restart();
                        }
                    }
                    if (abortSearch || !found)
                    {
                        root.Q<Label>("start-error").text = abortSearch ? "검색을 취소했어요." :
                            $"{SearchLimit:N0}회 안에 조건에 맞는 주민을 찾지 못했어요. 기존 주민을 유지합니다.";
                        yield break;
                    }
                }
            }
            finally { SetSearch(false); }
            RebuildPreview(staged);
        }

        private void OpenRoster()
        {
            if (draft?.HasSettlement != true) return;
            Show("roster"); RebuildPreview();
        }
        private void RebuildPreview(NewGameDraft staged = null)
        {
            try
            {
                var candidate = scenario.CreateWorld(staged ?? draft, out var inputs);
                if (staged != null) draft = staged;
                appearance.Reset(); preview = candidate; previewInputs = inputs;
                root.Q<Label>("start-error").text = "";
                SetupFilter();
                Display("resident-filter", filter != null);
                ToggleFilter(false);
                root.Q<Button>("begin-game").SetEnabled(true);
                RenderRoster();
            }
            catch (Exception e)
            {
                if (staged == null) preview = null;
                root.Q<Label>("start-error").text = "시작 준비 실패: " + e.Message;
                root.Q<Button>("begin-game").SetEnabled(preview != null);
                Debug.LogException(e);
            }
        }
        //////////////////////////////
        // 주민 명부와 불변 조회 표시 영역
        //////////////////////////////
        private void RenderRoster()
        {
            var list = root.Q("resident-list"); list.Clear();
            cards = new Button[draft.Residents.Count];
            for (int i = 0; i < cards.Length; i++)
            {
                int index = i; var person = draft.Residents[i];
                preview.Bodies.TryReadSex(person.Name, out var sex);
                var card = new Button(() => { selectedResident = index; ToggleFilter(false); RenderDetails(); }) { name = "resident-card-" + i };
                card.AddToClassList("resident-card");
                card.Add(Portrait(person.Name, 42));
                var copy = Element("candidate-copy");
                copy.Add(Text(person.DisplayName, "candidate-name", "candidate-name-" + i));
                var age = person.Origin.StartingAge is double years ? $" {years:0}세" : "";
                copy.Add(Text(SexLabel(sex) + age + "   " + BestSkill(person.Name), "candidate-note"));
                card.Add(copy);
                if (person.Locked) card.Add(Text("고정", "lock-mark"));
                list.Add(card); cards[i] = card;
            }
            RenderComparison(); RenderDetails();
        }
        private string BestSkill(string actor)
        {
            string label = "시작 숙련 없음";
            double best = -1;
            foreach (var (skill, title, _) in scenario.InspectorSkills())
            {
                double value = ReadSkill(actor, skill.Id);
                if (value <= best) continue;
                best = value;
                label = $"{title} Lv.{new ProficiencyProgress(value).Level}";
            }
            return label;
        }
        private double ReadSkill(string actor, string id)
        {
            if (!preview.TryReadProficiency(actor, id, out double value))
                throw new InvalidOperationException("Missing starting proficiency: " + id);
            return value;
        }
        private void RenderDetails()
        {
            var person = draft.Residents[selectedResident];
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i].EnableInClassList("selected", i == selectedResident);
                root.Q("team-row-" + i).EnableInClassList("selected", i == selectedResident);
            }
            var details = root.Q<ScrollView>("resident-details"); details.Clear(); details.scrollOffset = Vector2.zero;
            var sheet = new GridResidentInfo(scenario);
            sheet.RefreshStarter(preview, person.Name);
            details.Add(sheet);
            var profile = sheet.Q("resident-background");
            var header = Element("profile-header");
            profile.Insert(0, header);
            header.Add(Portrait(person.Name, 80));
            var identity = Element("identity-copy"); header.Add(identity);
            var title = Text(person.DisplayName, "detail-title", "resident-name");
            title.userData = person.Name;
            identity.Add(title);
            preview.Bodies.TryReadSex(person.Name, out var sex);
            if (person.Origin.StartingAge is double years)
            {
                var rate = BodyAgingRule.LearningMultiplier(years);
                var age = Text($"{SexLabel(sex)}   {years:0}세   경험치 획득률 {rate * 100:0}%", "section-note", "resident-age");
                age.AddToClassList("hud-hint");
                age.tooltip = $"나이에 따라 기술 경험치가 달라집니다.\n기본 경험치가 100인 작업에서 약 {rate * 100:0} 획득\n적성 보너스는 별도로 적용됩니다.";
                identity.Add(age);
            }
            else identity.Add(Text(SexLabel(sex), "section-note"));
            var residentTip = new Label { name = "resident-preview-tip", pickingMode = PickingMode.Ignore, enableRichText = false };
            profile.Add(residentTip);
            sheet.Query(className: "hud-hint").ForEach(hint =>
            {
                hint.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    if (string.IsNullOrEmpty(hint.tooltip)) return;
                    residentTip.text = hint.tooltip;
                    residentTip.style.display = DisplayStyle.Flex;
                });
                hint.RegisterCallback<PointerLeaveEvent>(_ => residentTip.style.display = DisplayStyle.None);
            });
            root.Q<Toggle>("lock-resident").SetValueWithoutNotify(person.Locked);
            root.Q<Button>("reroll-one").SetEnabled(!person.Locked);
        }
        private void RenderComparison()
        {
            var table = root.Q("team-comparison"); table.Clear();
            var header = Element("team-row"); header.AddToClassList("team-heading"); table.Add(header);
            header.Add(Text("주민", "team-name"));
            var skills = scenario.InspectorSkills().ToArray();
            var levels = new int[draft.Residents.Count, skills.Length];
            var best = new int[skills.Length];
            for (int s = 0; s < skills.Length; s++)
            {
                var (skill, title, _) = skills[s];
                header.Add(Text(title, "team-cell"));
                for (int i = 0; i < draft.Residents.Count; i++)
                {
                    var xp = ReadSkill(draft.Residents[i].Name, skill.Id);
                    levels[i, s] = new ProficiencyProgress(xp).Level;
                    best[s] = Math.Max(best[s], levels[i, s]);
                }
            }
            for (int i = 0; i < draft.Residents.Count; i++)
            {
                var person = draft.Residents[i];
                var row = Element("team-row"); row.name = "team-row-" + i; table.Add(row);
                row.Add(Text(person.DisplayName, "team-name"));
                for (int s = 0; s < skills.Length; s++)
                {
                    int level = levels[i, s];
                    var cell = Text(level.ToString(), "team-cell", skills[s].skill.Id);
                    row.Add(cell);
                    cell.EnableInClassList("best", level > 0 && level == best[s]);
                }
            }
        }
        private VisualElement Portrait(string actor, int size)
        {
            preview.Appearance.TryRead(actor, out var visual);
            var plan = appearance.GetPlan(actor, preview.Bodies.ReadBodyPlan(actor), preview.EquipmentQuery.ReadLoadout(actor),
                (id, slot) => preview.Bodies.TryReadPart(id, slot, out var part) && !part.Missing, preview.Bodies.AttachmentRevision(actor), visual);
            return CharacterPortraitView.Create(plan, size);
        }
        private static VisualElement Element(string style)
        { var element = new VisualElement(); element.AddToClassList(style); return element; }
        private static Label Text(string text, string style, string name = null)
        { var label = new Label(text) { name = name }; label.AddToClassList(style); return label; }
        private static string SexLabel(CharacterSex sex) => sex switch
        {
            CharacterSex.Female => "여성", CharacterSex.Male => "남성", CharacterSex.Asexual => "무성", _ => "미정"
        };
        private void LockChanged(ChangeEvent<bool> e)
        {
            if (draft == null || preview == null) return;
            draft.TryLock(selectedResident, e.newValue); RenderRoster();
        }
        private void ChooseSave()
        {
            var dialog = new DemoDialog(root, "이어서 하기", "불러올 저장을 선택하세요. 기존 저장은 그대로 남습니다.");
            dialog.ListFiles(new DemoSaveFile(scenario.SavePath), path => { dialog.Close(); StartCoroutine(Launch(true, path)); });
            dialog.Add("demo-cancel", "취소", dialog.Close);
        }

        private IEnumerator Launch(bool continueSaved, string selectedSave = null)
        {
            if (busy || !continueSaved && preview == null) yield break;
            busy = true; Display("busy-overlay", true);
            yield return null;
            DemoLaunch.World = continueSaved ? null : preview;
            DemoLaunch.Inputs = continueSaved ? null : previewInputs;
            DemoLaunch.Continue = continueSaved;
            DemoLaunch.SavePath = scenario.SavePath;
            DemoLaunch.SelectedSave = selectedSave;
            AsyncOperation loading = null;
            try { loading = SceneManager.LoadSceneAsync(scenario.GameScene); }
            catch (Exception e)
            {
                DemoLaunch.Clear(); busy = false; Display("busy-overlay", false);
                root.Q<Label>("start-error").text = "씬을 열지 못했습니다: " + e.Message;
                Debug.LogException(e);
            }
            if (loading != null) yield return loading;
        }
    }
}
