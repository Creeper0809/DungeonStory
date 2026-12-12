using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Automatically validates modified World SOs on import/save and exposes menu shortcuts.
    internal sealed class WorldContentAutoAuditProcessor : AssetPostprocessor
    {
        private const string AutoAuditPrefKey = "DungeonStory.World.Editor.AutoAuditOnSave";
        private const string MenuTogglePath = "DungeonStory/콘텐츠 저장 시 자동 검사";
        private static readonly HashSet<string> PendingPaths = new(StringComparer.OrdinalIgnoreCase);
        private static bool Scheduled;

        internal static bool AutoAuditEnabled
        {
            get => EditorPrefs.GetBool(AutoAuditPrefKey, true);
            set => EditorPrefs.SetBool(AutoAuditPrefKey, value);
        }

        [MenuItem(MenuTogglePath, priority = 120)]
        private static void ToggleAutoAudit()
        {
            AutoAuditEnabled = !AutoAuditEnabled;
            Menu.SetChecked(MenuTogglePath, AutoAuditEnabled);
            Debug.Log($"[WorldContentAudit] SO 저장 시 자동 검사: {(AutoAuditEnabled ? "켜짐" : "꺼짐")}");
        }

        [MenuItem(MenuTogglePath, true)]
        private static bool ValidateToggleAutoAudit()
        {
            Menu.SetChecked(MenuTogglePath, AutoAuditEnabled);
            return true;
        }

        [MenuItem("DungeonStory/콘텐츠 무결성 검사 (전체 카탈로그)", priority = 121)]
        private static void AuditAllCatalogsMenu()
        {
            var catalogs = WorldContentInvariantAuditor.FindCatalogs();
            if (catalogs.Count == 0)
            {
                Debug.LogWarning("[WorldContentAudit] 프로젝트에서 WorldContentCatalogSO를 찾지 못했습니다.");
                return;
            }
            foreach (var catalog in catalogs)
            {
                var report = WorldContentInvariantAuditor.Audit(catalog);
                LogReport(report, logWhenPassed: true);
            }
            if (EditorWindow.HasOpenInstances<WorldContentWindow>())
                EditorWindow.GetWindow<WorldContentWindow>().RunCatalogAudit(catalogs[0], showPanel: true);
        }

        [MenuItem("DungeonStory/콘텐츠 HTML QA 리포트 내보내기", priority = 122)]
        private static void ExportHtmlQaMenu()
        {
            var catalogs = WorldContentInvariantAuditor.FindCatalogs();
            if (catalogs.Count == 0)
            {
                Debug.LogWarning("[WorldContentAudit] 내보낼 WorldContentCatalogSO가 없습니다.");
                return;
            }
            var target = Selection.activeObject as WorldContentCatalogSO ?? catalogs[0];
            string defaultDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts", "QA"));
            Directory.CreateDirectory(defaultDir);
            string path = EditorUtility.SaveFilePanel("HTML QA 리포트 저장", defaultDir, $"{target.name}-qa", "html");
            if (string.IsNullOrEmpty(path)) return;
            string saved = WorldContentInvariantAuditor.ExportHtmlQaReport(target, path);
            Debug.Log($"[WorldContentAudit] HTML QA 리포트를 내보냈습니다: {saved}", target);
            Application.OpenURL(new Uri(saved).AbsoluteUri);
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if (!AutoAuditEnabled || Application.isBatchMode) return;

            bool any = false;
            foreach (string path in importedAssets)
            {
                if (IsWatchedWorldAsset(path)) { PendingPaths.Add(path); any = true; }
            }
            foreach (string path in movedAssets)
            {
                if (IsWatchedWorldAsset(path)) { PendingPaths.Add(path); any = true; }
            }
            if (!any || Scheduled) return;

            Scheduled = true;
            EditorApplication.delayCall += RunDeferredAudit;
        }

        private static bool IsWatchedWorldAsset(string path) =>
            !string.IsNullOrEmpty(path) &&
            path.StartsWith("Assets/Settings/World/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) &&
            path.IndexOf("_ContentEditorProof", StringComparison.OrdinalIgnoreCase) < 0;

        private static void RunDeferredAudit()
        {
            Scheduled = false;
            if (PendingPaths.Count == 0) return;

            var paths = new List<string>(PendingPaths);
            PendingPaths.Clear();

            bool needsCatalogAudit = false;
            int directErrorCount = 0;

            foreach (string path in paths)
            {
                var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (!asset || !WorldContentLibrary.IsWorldType(asset.GetType())) continue;

                var issues = WorldContentInvariantAuditor.AuditSingleAsset(asset);
                foreach (var issue in issues)
                {
                    if (issue.Severity == WorldContentInvariantAuditor.AuditSeverity.Error)
                    {
                        directErrorCount++;
                        Debug.LogError($"[WorldContentAudit] {issue.Message}", issue.Asset ? issue.Asset : asset);
                    }
                }

                if (asset is WorldContentCatalogSO or FacilityBlueprintSO or FacilityRecipeSO or ResearchProjectSO or ResearchCatalogSO or WorldItemSO or CropDefinitionSO or TradeCaravanSO)
                    needsCatalogAudit = true;
            }

            if (needsCatalogAudit)
            {
                foreach (var catalog in WorldContentInvariantAuditor.FindCatalogs())
                {
                    var report = WorldContentInvariantAuditor.Audit(catalog);
                    LogReport(report, logWhenPassed: false);
                }
            }

            if (directErrorCount == 0 && EditorWindow.HasOpenInstances<WorldContentWindow>())
                EditorWindow.GetWindow<WorldContentWindow>().RefreshAuditIfVisible();
        }

        internal static void LogReport(WorldContentInvariantAuditor.AuditReport report, bool logWhenPassed)
        {
            if (report == null) return;
            if (report.Passed)
            {
                if (logWhenPassed)
                    Debug.Log($"[WorldContentAudit] PASS — {report.Catalog.name} (아이템 {report.ItemCount} · 시설 {report.FacilityCount} · 레시피 {report.RecipeCount} · 연구 {report.ResearchCount} · 경고 {report.WarningCount})", report.Catalog);
                return;
            }

            Debug.LogError($"[WorldContentAudit] FAIL — {report.Catalog.name}: 오류 {report.ErrorCount}건 / 경고 {report.WarningCount}건", report.Catalog);
            foreach (var proof in report.Proofs)
            {
                if (proof.Passed) continue;
                foreach (var issue in proof.Issues)
                {
                    if (issue.Severity == WorldContentInvariantAuditor.AuditSeverity.Error)
                        Debug.LogError($"[WorldContentAudit] {proof.Title} — {issue.Message}", issue.Asset ? issue.Asset : report.Catalog);
                }
            }
        }
    }
}
