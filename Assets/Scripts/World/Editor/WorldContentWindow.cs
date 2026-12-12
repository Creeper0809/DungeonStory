using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    internal sealed class WorldContentWindow : EditorWindow
    {
        private readonly WorldContentLibrary library = new();
        private readonly List<WorldContentLibrary.Entry> filtered = new();
        private readonly Stack<ScriptableObject> history = new();
        [SerializeField] private ScriptableObject selected;
        [SerializeField] private List<ScriptableObject> edited = new();
        private ToolbarSearchField search;
        private DropdownField type;
        private ListView list;
        private Label count;
        private ScrollView detail;
        private Foldout links;
        private WorldContentLibrary.Reference[] shownReferences;
        private HelpBox message;
        private ToolbarButton refresh;
        private VisualElement auditPanel;
        private DropdownField auditCatalogDropdown;
        private Label auditBadge, auditSummary;
        private VisualElement auditProofGrid;
        private ScrollView auditIssueList;
        private List<WorldContentCatalogSO> availableCatalogs = new();
        private WorldContentInvariantAuditor.AuditReport lastAuditReport;
        private bool updatingList, linksPending;

        internal WorldContentInvariantAuditor.AuditReport LastAuditReport => lastAuditReport;

        [MenuItem("DungeonStory/콘텐츠 편집기")]
        private static void Open()
        {
            var window = GetWindow<WorldContentWindow>();
            window.titleContent = new GUIContent("월드 콘텐츠");
            window.minSize = new Vector2(850, 500);
        }

        private void OnEnable()
        { Undo.undoRedoPerformed += OnUndo; EditorApplication.projectChanged += MarkStale; }
        private void OnDisable()
        { Undo.undoRedoPerformed -= OnUndo; EditorApplication.projectChanged -= MarkStale; rootVisualElement.Unbind(); }
        private void MarkStale() { if (refresh != null) refresh.text = "목록 갱신 *"; }
        private void OnUndo() { if (selected && detail != null) Show(selected, false); MarkStale(); }

        public void CreateGUI()
        {
            var root = rootVisualElement; root.Clear();
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/Scripts/World/Editor/WorldContentWindow.uss");
            if (style) root.styleSheets.Add(style);
            var toolbar = new Toolbar();
            toolbar.Add(new ToolbarButton(() => { if (history.Count > 0) Show(history.Pop(), false); }) { text = "←" });
            search = new ToolbarSearchField { name = "content-search" }; search.style.flexGrow = 1;
            search.RegisterValueChangedCallback(_ => Filter()); toolbar.Add(search);
            toolbar.Add(new ToolbarButton(() => ChooseCreate()) { text = "새 콘텐츠" });
            toolbar.Add(new ToolbarButton(() => Run(() => RunCatalogAudit(ResolveAuditCatalog(), showPanel: true))) { name = "content-audit", text = "무결성 검사" });
            toolbar.Add(new ToolbarButton(() => Run(() => ExportHtmlQaFromToolbar("research"))) { name = "content-export-html", text = "연구 그래프" });
            refresh = new ToolbarButton(RefreshLibrary) { text = "목록 갱신" }; toolbar.Add(refresh); root.Add(toolbar);
            BuildAuditPanel(root);
            var panes = new TwoPaneSplitView(0, 280, TwoPaneSplitViewOrientation.Horizontal); panes.style.flexGrow = 1; root.Add(panes);
            var browser = new VisualElement { name = "content-library" }; panes.Add(browser);
            type = new DropdownField("종류", new List<string> { "전체" }, 0) { name = "content-type" };
            type.RegisterValueChangedCallback(_ => Filter()); browser.Add(type);
            count = new Label(); browser.Add(count);
            list = new ListView { name = "content-list", itemsSource = filtered, fixedItemHeight = 46, selectionType = SelectionType.Single };
            list.makeItem = () =>
            {
                var row = new VisualElement(); row.AddToClassList("content-row");
                var label = new Label { name = "entry-label" }; label.AddToClassList("content-entry-label"); row.Add(label);
                var kind = new Label { name = "entry-type" }; kind.AddToClassList("content-entry-type"); row.Add(kind); return row;
            };
            list.bindItem = (row, i) =>
            {
                var entry = filtered[i]; row.Q<Label>("entry-label").text = entry.Label;
                row.Q<Label>("entry-type").text = entry.Type.Name; row.tooltip = entry.Path + "\n" + entry.Key;
            };
            list.selectionChanged += values => { if (!updatingList && values.FirstOrDefault() is WorldContentLibrary.Entry entry) Show(entry.Asset); };
            browser.Add(list);
            detail = new ScrollView { name = "content-detail" }; panes.Add(detail);
            message = new HelpBox { name = "content-message" }; message.style.display = DisplayStyle.None; root.Add(message);
            RefreshLibrary();
            if (selected) Show(selected, false);
        }

        private void RefreshLibrary()
        {
            library.Refresh(); refresh.text = "목록 갱신";
            string previous = type.value;
            type.choices = new[] { "전체" }.Concat(library.Entries.Select(e => e.Type.Name).Distinct().OrderBy(n => n)).ToList();
            type.SetValueWithoutNotify(type.choices.Contains(previous) ? previous : "전체"); Filter();
        }

        private void Filter()
        {
            updatingList = true;
            try
            {
                list.ClearSelection(); filtered.Clear();
                filtered.AddRange(library.Entries.Where(e => (type.value == "전체" || e.Type.Name == type.value) && e.Matches(search.value)));
                list.Rebuild(); count.text = filtered.Count + "개";
            }
            finally { updatingList = false; }
        }

        internal void Show(ScriptableObject asset, bool remember = true)
        {
            if (!asset || !WorldContentLibrary.IsWorldType(asset.GetType())) return;
            if (remember && selected && selected != asset) history.Push(selected);
            detail.Unbind(); detail.Clear(); selected = asset;
            var heading = new Label(asset.name); heading.AddToClassList("content-title"); detail.Add(heading);
            var path = new Label(AssetDatabase.GetAssetPath(asset)); path.AddToClassList("content-path"); detail.Add(path);
            var actions = new VisualElement(); actions.AddToClassList("content-actions"); detail.Add(actions);
            actions.Add(new Button(() => EditorGUIUtility.PingObject(asset)) { text = "프로젝트 위치" });
            actions.Add(new Button(() => Run(() =>
            {
                RememberEdit(asset);
                foreach (var changed in edited) if (changed) AssetDatabase.SaveAssetIfDirty(changed);
                edited.Clear(); Tell("저장했습니다.");
            })) { name = "content-save", text = "변경 저장" });
            actions.Add(new Button(() => ChooseCreate(copy: asset)) { text = "복제" });
            actions.Add(new Button(() => Run(() =>
            {
                library.Refresh(); var errors = library.Validate(asset);
                Tell(errors.Count == 0 ? "같은 ID·끊어진 참조 없음" : string.Join("\n", errors), errors.Count > 0);
            })) { text = "ID·참조 검사", tooltip = "콘텐츠 ID와 끊어진 에셋 참조만 검사합니다. 게임 규칙 검증은 각 모듈의 검증을 사용합니다." });
            actions.Add(new Button(() => Run(() => ShowUsers(asset))) { text = "사용하는 곳" });
            var inspector = new InspectorElement(asset); detail.Add(inspector);
            inspector.RegisterCallback<SerializedPropertyChangeEvent>(evt =>
            {
                RememberEdit(asset); MarkStale();
                if (linksPending) return;
                linksPending = true;
                rootVisualElement.schedule.Execute(() => { linksPending = false; if (selected == asset) RefreshLinks(); });
            });
            links = new Foldout { name = "content-links", text = "연결된 콘텐츠", value = true }; detail.Add(links);
            shownReferences = null; RefreshLinks();
        }

        private void RefreshLinks()
        {
            if (links == null || !selected) return;
            var references = WorldContentLibrary.References(selected).ToArray();
            // Initial binding and ordinary numeric edits also send property notifications.
            // Preserve the active inline inspector unless the reference structure changed.
            if (shownReferences != null && references.Length == shownReferences.Length &&
                references.Select((r, i) => r.Path == shownReferences[i].Path && r.Type == shownReferences[i].Type && r.Value == shownReferences[i].Value).All(same => same)) return;
            shownReferences = references;
            links.Unbind(); links.Clear();
            foreach (var reference in references) AddReference(selected, reference);
            links.style.display = links.childCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void AddReference(ScriptableObject owner, WorldContentLibrary.Reference reference)
        {
            var card = new VisualElement(); card.AddToClassList("content-reference"); links.Add(card);
            var field = new ObjectField(reference.Path) { objectType = reference.Type, allowSceneObjects = false, value = reference.Value };
            card.Add(field);
            field.RegisterValueChangedCallback(evt => Run(() =>
            {
                WorldContentLibrary.Assign(owner, reference.Path, evt.newValue);
                RememberEdit(owner);
                rootVisualElement.schedule.Execute(RefreshLinks); MarkStale();
            }));
            var actions = new VisualElement(); actions.AddToClassList("content-actions"); card.Add(actions);
            var open = new Button(() => Show((ScriptableObject)reference.Value)) { text = "열기" };
            open.SetEnabled(reference.Value && WorldContentLibrary.IsWorldType(reference.Value.GetType())); actions.Add(open);
            actions.Add(new Button(() => ChooseCreate(reference.Type, owner: owner, property: reference.Path)) { text = "새로 만들어 연결" });
            if (reference.Value is ScriptableObject target && target != owner)
            {
                var inline = new Foldout { text = "여기서 편집", value = false }; card.Add(inline);
                inline.RegisterValueChangedCallback(evt =>
                {
                    if (evt.target != inline) return;
                    inline.Unbind(); inline.Clear();
                    if (evt.newValue)
                    {
                        var nested = new InspectorElement(target);
                        nested.RegisterCallback<SerializedPropertyChangeEvent>(_ => { RememberEdit(target); MarkStale(); });
                        inline.Add(nested);
                    }
                });
            }
        }

        private void ShowUsers(ScriptableObject asset)
        {
            library.Refresh(); detail.Q("content-users")?.RemoveFromHierarchy();
            var users = new Foldout { name = "content-users", text = "이 콘텐츠를 참조하는 에셋", value = true }; detail.Insert(3, users);
            foreach (var entry in library.Users(asset)) users.Add(new Button(() => Show(entry.Asset)) { text = entry.Label + " · " + entry.Type.Name, tooltip = entry.Path });
            if (users.childCount == 0) users.Add(new Label("없음"));
        }

        private void ChooseCreate(Type required = null, ScriptableObject copy = null, ScriptableObject owner = null, string property = null)
        {
            void Create(Type assetType) => Run(() =>
            {
                string folder = selected ? Path.GetDirectoryName(AssetDatabase.GetAssetPath(selected))?.Replace('\\', '/') : "Assets/Settings/World";
                string path = EditorUtility.SaveFilePanelInProject("콘텐츠 만들기", copy ? copy.name + " Copy" : assetType.Name, "asset", "", folder);
                if (path.Length == 0) return;
                var asset = WorldContentLibrary.Create(assetType, path, copy);
                if (owner)
                {
                    try { WorldContentLibrary.Assign(owner, property, asset); }
                    catch { AssetDatabase.DeleteAsset(path); throw; }
                    RememberEdit(owner);
                }
                RefreshLibrary(); Show(owner ? owner : asset);
                Tell("초안을 만들었습니다. 사용할 카탈로그나 정의에 연결하세요.");
            });
            if (copy) { Create(copy.GetType()); return; }
            var menu = new GenericMenu();
            foreach (Type candidate in WorldContentLibrary.CreatableTypes(required))
            {
                var typeToCreate = candidate;
                var label = ((CreateAssetMenuAttribute)Attribute.GetCustomAttribute(candidate, typeof(CreateAssetMenuAttribute))).menuName;
                menu.AddItem(new GUIContent(label), false, () => Create(typeToCreate));
            }
            if (menu.GetItemCount() == 0) { Tell("이 항목에서 만들 수 있는 콘텐츠 타입이 없습니다.", true); return; }
            menu.ShowAsContext();
        }

        private void Run(Action action) { try { action(); } catch (Exception error) { Tell(error.Message, true); } }
        private void RememberEdit(ScriptableObject asset) { if (!edited.Contains(asset)) edited.Add(asset); }
        private void Tell(string text, bool error = false)
        { message.text = text; message.messageType = error ? HelpBoxMessageType.Error : HelpBoxMessageType.Info; message.style.display = DisplayStyle.Flex; }

        private void BuildAuditPanel(VisualElement root)
        {
            auditPanel = new VisualElement { name = "content-audit-panel" };
            auditPanel.style.display = DisplayStyle.None;

            var header = new VisualElement(); header.AddToClassList("audit-header"); auditPanel.Add(header);
            var title = new Label("SO 수학적 무결성 검사"); title.AddToClassList("audit-title"); header.Add(title);
            auditBadge = new Label("대기") { name = "content-audit-badge" }; auditBadge.AddToClassList("audit-badge"); header.Add(auditBadge);
            auditCatalogDropdown = new DropdownField { name = "content-audit-catalog" };
            auditCatalogDropdown.AddToClassList("audit-catalog-dropdown");
            auditCatalogDropdown.RegisterValueChangedCallback(evt =>
            {
                int idx = auditCatalogDropdown.index;
                if (idx >= 0 && idx < availableCatalogs.Count)
                    RunCatalogAudit(availableCatalogs[idx], showPanel: true);
            });
            header.Add(auditCatalogDropdown);

            var spacer = new VisualElement(); spacer.style.flexGrow = 1; header.Add(spacer);
            header.Add(new Button(() => Run(() => ExportHtmlQaFromToolbar("research"))) { name = "content-audit-graph-btn", text = "연구 그래프 열기" });
            header.Add(new Button(() => Run(() => ExportHtmlQaFromToolbar())) { name = "content-audit-export-btn", text = "HTML QA 내보내기" });
            header.Add(new Button(CloseAuditPanel) { name = "content-audit-close-btn", text = "닫기" });

            auditSummary = new Label { name = "content-audit-summary" }; auditSummary.AddToClassList("audit-summary"); auditPanel.Add(auditSummary);
            auditProofGrid = new VisualElement { name = "content-audit-proofs" }; auditProofGrid.AddToClassList("audit-proof-grid"); auditPanel.Add(auditProofGrid);
            auditIssueList = new ScrollView { name = "content-audit-issues" }; auditIssueList.AddToClassList("audit-issue-list"); auditPanel.Add(auditIssueList);

            root.Add(auditPanel);
        }

        private WorldContentCatalogSO ResolveAuditCatalog()
        {
            if (selected is WorldContentCatalogSO selectedCatalog) return selectedCatalog;
            availableCatalogs = WorldContentInvariantAuditor.FindCatalogs();
            if (auditCatalogDropdown != null && auditCatalogDropdown.index >= 0 && auditCatalogDropdown.index < availableCatalogs.Count)
                return availableCatalogs[auditCatalogDropdown.index];
            return availableCatalogs.FirstOrDefault();
        }

        internal WorldContentInvariantAuditor.AuditReport RunCatalogAudit(WorldContentCatalogSO catalog = null, bool showPanel = true)
        {
            availableCatalogs = WorldContentInvariantAuditor.FindCatalogs();
            if (catalog && !availableCatalogs.Contains(catalog)) availableCatalogs.Insert(0, catalog);
            catalog ??= availableCatalogs.FirstOrDefault();
            if (!catalog)
            {
                Tell("검사할 WorldContentCatalogSO를 찾지 못했습니다.", true);
                return null;
            }

            lastAuditReport = WorldContentInvariantAuditor.Audit(catalog);
            if (showPanel && auditPanel != null) RenderAuditPanel(lastAuditReport);
            return lastAuditReport;
        }

        internal void CloseAuditPanel()
        {
            if (auditPanel != null) auditPanel.style.display = DisplayStyle.None;
        }

        internal void RefreshAuditIfVisible()
        {
            if (auditPanel != null && auditPanel.style.display == DisplayStyle.Flex)
                RunCatalogAudit(lastAuditReport?.Catalog, showPanel: true);
        }

        private void RenderAuditPanel(WorldContentInvariantAuditor.AuditReport report)
        {
            auditPanel.style.display = DisplayStyle.Flex;

            var names = availableCatalogs.Select(c => c ? $"{c.name} ({Path.GetFileName(Path.GetDirectoryName(AssetDatabase.GetAssetPath(c)))})" : "(null)").ToList();
            auditCatalogDropdown.choices = names;
            int selectedIdx = availableCatalogs.IndexOf(report.Catalog);
            if (selectedIdx >= 0) auditCatalogDropdown.SetValueWithoutNotify(names[selectedIdx]);

            auditBadge.text = report.Passed ? "ALL PASS" : $"FAIL ({report.ErrorCount})";
            auditBadge.RemoveFromClassList("audit-pass");
            auditBadge.RemoveFromClassList("audit-fail");
            auditBadge.AddToClassList(report.Passed ? "audit-pass" : "audit-fail");

            auditSummary.text = $"{report.CatalogPath}  |  아이템 {report.ItemCount} · 시설 {report.FacilityCount} · 레시피/재배 {report.RecipeCount} · 연구 {report.ResearchCount} · 퀘스트 {report.QuestCount}  |  오류 {report.ErrorCount} · 경고 {report.WarningCount}";

            auditProofGrid.Clear();
            VisualElement currentRow = null;
            for (int i = 0; i < report.Proofs.Count; i++)
            {
                if (i % 3 == 0)
                {
                    currentRow = new VisualElement();
                    currentRow.AddToClassList("audit-proof-row");
                    auditProofGrid.Add(currentRow);
                }
                var proof = report.Proofs[i];
                var card = new VisualElement();
                card.AddToClassList("audit-proof-card");
                card.AddToClassList(proof.Passed ? "audit-proof-pass" : "audit-proof-fail");

                var row = new VisualElement(); row.AddToClassList("audit-proof-head"); card.Add(row);
                var pill = new Label(proof.Passed ? "PASS" : "FAIL");
                pill.AddToClassList("audit-pill");
                pill.AddToClassList(proof.Passed ? "audit-pass" : "audit-fail");
                row.Add(pill);
                var label = new Label(proof.Title); label.AddToClassList("audit-proof-title"); row.Add(label);

                var desc = new Label(proof.Summary); desc.AddToClassList("audit-proof-desc"); card.Add(desc);
                currentRow.Add(card);
            }

            auditIssueList.Clear();
            var allIssues = report.Proofs.SelectMany(p => p.Issues)
                .OrderBy(i => i.Severity == WorldContentInvariantAuditor.AuditSeverity.Error ? 0 : 1)
                .ToList();
            if (allIssues.Count == 0)
            {
                var ok = new Label("모든 수학적 증명(DAG · 전수 연구 데드락 · 질량 보존 · 차익거래 순환 · 퀘스트)을 통과했습니다.");
                ok.AddToClassList("audit-ok-note");
                auditIssueList.Add(ok);
            }
            else
            {
                int shown = 0;
                foreach (var issue in allIssues)
                {
                    if (shown++ >= 24)
                    {
                        var more = new Label($"... 외 {allIssues.Count - 24}건 (전체 목록은 [HTML QA]에서 확인하세요)");
                        more.AddToClassList("audit-more");
                        auditIssueList.Add(more);
                        break;
                    }
                    var targetAsset = issue.Asset;
                    string prefix = issue.Severity == WorldContentInvariantAuditor.AuditSeverity.Error ? "[오류] " : "[경고] ";
                    var btn = new Button(() =>
                    {
                        if (targetAsset)
                        {
                            Show(targetAsset);
                            EditorGUIUtility.PingObject(targetAsset);
                        }
                    }) { text = prefix + issue.Message };
                    btn.AddToClassList("audit-issue-btn");
                    btn.AddToClassList(issue.Severity == WorldContentInvariantAuditor.AuditSeverity.Error ? "audit-issue-error" : "audit-issue-warn");
                    auditIssueList.Add(btn);
                }
            }
        }

        private void ExportHtmlQaFromToolbar(string hashTab = null)
        {
            var catalog = lastAuditReport?.Catalog ?? ResolveAuditCatalog();
            if (!catalog) { Tell("HTML QA를 내보낼 WorldContentCatalogSO가 없습니다.", true); return; }
            string defaultDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA"));
            Directory.CreateDirectory(defaultDir);
            string path = Path.Combine(defaultDir, $"{catalog.name}-qa.html");
            string saved = WorldContentInvariantAuditor.ExportHtmlQaReport(catalog, path);
            string url = new Uri(saved).AbsoluteUri + (string.IsNullOrEmpty(hashTab) ? "" : "#" + hashTab);
            Tell($"HTML QA 리포트를 생성했습니다: {saved}");
            if (!Application.isBatchMode) Application.OpenURL(url);
        }
    }
}
