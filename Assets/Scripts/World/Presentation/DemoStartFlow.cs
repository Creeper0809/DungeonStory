using System;
using System.Collections.Generic;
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
            Bind("reroll-one", () => { if (draft.TryReroll(selectedResident)) RebuildPreview(); });
            Bind("reroll-all", () => { if (draft.RerollUnlocked() > 0) RebuildPreview(); });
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
        private void OpenRoster()
        {
            if (draft?.HasSettlement != true) return;
            Show("roster"); RebuildPreview();
        }
        private void RebuildPreview()
        {
            try
            {
                var candidate = scenario.CreateWorld(draft, out var inputs);
                appearance.Reset(); preview = candidate; previewInputs = inputs;
                root.Q<Label>("start-error").text = "";
                root.Q<Button>("begin-game").SetEnabled(true);
                RenderRoster();
            }
            catch (Exception e)
            {
                preview = null;
                root.Q<Label>("start-error").text = "시작 준비 실패: " + e.Message;
                root.Q<Button>("begin-game").SetEnabled(false);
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
            int locked = 0;
            for (int i = 0; i < cards.Length; i++)
            {
                int index = i; var person = draft.Residents[i];
                if (person.Locked) locked++;
                preview.Bodies.TryReadSex(person.Name, out var sex);
                var card = new Button(() => { selectedResident = index; RenderDetails(); }) { name = "resident-card-" + i };
                card.AddToClassList("resident-card");
                card.Add(Portrait(person.Name, 42));
                var copy = Element("candidate-copy");
                copy.Add(Text(person.Name, "candidate-name", "candidate-name-" + i));
                copy.Add(Text(SexLabel(sex) + " · " + BestSkill(person.Name), "candidate-note"));
                card.Add(copy);
                if (person.Locked) card.Add(Text("고정", "lock-mark"));
                list.Add(card); cards[i] = card;
            }
            root.Q<Label>("roster-hint").text = $"{cards.Length}명 · 고정 {locked}";
            RenderComparison(); RenderDetails();
        }
        private string BestSkill(string actor)
        {
            string label = "시작 숙련 없음"; double best = -1;
            foreach (var skill in draft.Skills)
            {
                double value = ReadSkill(actor, skill.Id);
                if (value > best) { best = value; label = skill.Label; }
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
            var layout = Element("profile-layout"); details.Add(layout);
            var profile = Element("profile-column"); layout.Add(profile);
            var header = Element("profile-header"); profile.Add(header);
            header.Add(Portrait(person.Name, 84));
            var identity = Element("identity-copy"); header.Add(identity);
            identity.Add(Text(person.Name, "detail-title", "resident-name"));
            preview.Bodies.TryReadSex(person.Name, out var sex);
            identity.Add(Text(SexLabel(sex), "section-note"));
            var heading = Text("특성", "section-heading"); heading.AddToClassList("traits-heading"); profile.Add(heading);
            var traits = preview.Residents.GetTraits(person.Name);
            if (traits.Count == 0) profile.Add(Text("없음", "section-note"));
            foreach (var trait in traits)
            {
                var label = Text(trait.Label, "trait-label"); label.tooltip = trait.Description; profile.Add(label);
            }
            var skills = Element("skills-column"); layout.Add(skills);
            var caption = Element("skill-caption"); skills.Add(caption);
            caption.Add(Text("숙련 (XP)", "section-heading"));
            foreach (var skill in draft.Skills)
            {
                double value = ReadSkill(person.Name, skill.Id);
                var row = Element("stat-row"); skills.Add(row);
                row.Add(Text(skill.Label, "stat-name"));
                var track = Element("stat-track"); row.Add(track);
                var fill = Element("stat-fill"); track.Add(fill);
                // Scale against this scenario's authored starting range, not a gameplay level cap.
                fill.style.width = Length.Percent((float)(100 * value / Math.Max(1, skill.Maximum)));
                track.tooltip = "시작 추첨 범위: " + skill.Minimum + "–" + skill.Maximum + " XP";
                row.Add(Text(value.ToString("0"), "stat-value", "skill-" + skill.Id));
            }
            root.Q<Toggle>("lock-resident").SetValueWithoutNotify(person.Locked);
            root.Q<Button>("reroll-one").SetEnabled(!person.Locked);
        }
        private void RenderComparison()
        {
            var table = root.Q("team-comparison"); table.Clear();
            var header = Element("team-row"); header.AddToClassList("team-heading"); table.Add(header);
            header.Add(Text("주민", "team-name"));
            var best = new double[draft.Skills.Count];
            for (int s = 0; s < draft.Skills.Count; s++)
            {
                header.Add(Text(draft.Skills[s].Label, "team-cell"));
                foreach (var person in draft.Residents) best[s] = Math.Max(best[s], ReadSkill(person.Name, draft.Skills[s].Id));
            }
            for (int i = 0; i < draft.Residents.Count; i++)
            {
                var person = draft.Residents[i];
                var row = Element("team-row"); row.name = "team-row-" + i; table.Add(row);
                row.Add(Text(person.Name, "team-name"));
                for (int s = 0; s < draft.Skills.Count; s++)
                {
                    double value = ReadSkill(person.Name, draft.Skills[s].Id);
                    var cell = Text(value.ToString("0"), "team-cell"); row.Add(cell);
                    cell.EnableInClassList("best", value == best[s]);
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
