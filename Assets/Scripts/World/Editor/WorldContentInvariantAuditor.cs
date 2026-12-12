using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.World.Content;
using DungeonStory.World.Quests.Integration;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Trade;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Editor-only mathematical & structural auditor for WorldContentCatalogSO assets.
    // Reads authored SO data via SerializedObject without adding runtime APIs or mutating assets.
    internal static class WorldContentInvariantAuditor
    {
        private const string StartResearchId = "res_start";
        private const string HtmlTemplateRelativePath = "docs/game-design/world-demo-validator.html";

        internal enum AuditSeverity { Error, Warning }

        internal sealed class AuditIssue
        {
            internal readonly string ProofId;
            internal readonly AuditSeverity Severity;
            internal readonly string Message;
            internal readonly ScriptableObject Asset;

            internal AuditIssue(string proofId, AuditSeverity severity, string message, ScriptableObject asset = null)
            {
                ProofId = proofId;
                Severity = severity;
                Message = message;
                Asset = asset;
            }
        }

        internal sealed class ProofResult
        {
            internal readonly string Id;
            internal readonly string Title;
            internal readonly bool Passed;
            internal readonly string Summary;
            internal readonly IReadOnlyList<AuditIssue> Issues;
            internal readonly IReadOnlyList<string> Notes;

            internal ProofResult(string id, string title, bool passed, string summary, List<AuditIssue> issues, List<string> notes)
            {
                Id = id;
                Title = title;
                Passed = passed;
                Summary = summary;
                Issues = issues;
                Notes = notes;
            }
        }

        internal sealed class AuditReport
        {
            internal readonly WorldContentCatalogSO Catalog;
            internal readonly string CatalogPath;
            internal readonly DateTime GeneratedAtLocal;
            internal readonly int ItemCount;
            internal readonly int FacilityCount;
            internal readonly int RecipeCount;
            internal readonly int ResearchCount;
            internal readonly int QuestCount;
            internal readonly IReadOnlyList<ProofResult> Proofs;
            internal readonly int ErrorCount;
            internal readonly int WarningCount;
            internal readonly bool Passed;

            internal AuditReport(
                WorldContentCatalogSO catalog,
                string catalogPath,
                int itemCount,
                int facilityCount,
                int recipeCount,
                int researchCount,
                int questCount,
                List<ProofResult> proofs)
            {
                Catalog = catalog;
                CatalogPath = catalogPath;
                GeneratedAtLocal = DateTime.Now;
                ItemCount = itemCount;
                FacilityCount = facilityCount;
                RecipeCount = recipeCount;
                ResearchCount = researchCount;
                QuestCount = questCount;
                Proofs = proofs;
                int errors = 0, warnings = 0;
                foreach (var proof in proofs)
                {
                    foreach (var issue in proof.Issues)
                    {
                        if (issue.Severity == AuditSeverity.Error) errors++;
                        else warnings++;
                    }
                }
                ErrorCount = errors;
                WarningCount = warnings;
                Passed = proofs.All(p => p.Passed);
            }

            internal string BuildTextSummary()
            {
                var sb = new StringBuilder();
                sb.AppendLine($"[WorldContentInvariantAuditor] {(Passed ? "PASS" : "FAIL")} — {Catalog?.name ?? "(null)"} ({CatalogPath})");
                sb.AppendLine($"Items={ItemCount}, Facilities={FacilityCount}, Recipes={RecipeCount}, Research={ResearchCount}, Quests={QuestCount}, Errors={ErrorCount}, Warnings={WarningCount}");
                foreach (var proof in Proofs)
                {
                    sb.AppendLine($"  {(proof.Passed ? "[PASS]" : "[FAIL]")} {proof.Title}: {proof.Summary}");
                    foreach (var issue in proof.Issues)
                        sb.AppendLine($"    - ({issue.Severity}) {issue.Message}" + (issue.Asset ? $" [{AssetDatabase.GetAssetPath(issue.Asset)}]" : ""));
                }
                return sb.ToString();
            }
        }

        private sealed class ItemRecord
        {
            public string Id;
            public string Name;
            public int UnitMassGrams;
            public WorldItemSO Asset;
            public readonly HashSet<string> Sources = new(StringComparer.Ordinal);
            public readonly HashSet<string> Uses = new(StringComparer.Ordinal);
        }

        private sealed class FacilityRecord
        {
            public string Id;
            public string Name;
            public FacilityBlueprintSO Asset;
            public string UnlockResearchId = StartResearchId;
            public readonly Dictionary<string, int> BuildCost = new(StringComparer.Ordinal);
        }

        private sealed class RecipeRecord
        {
            public string Id;
            public string Name;
            public string Kind; // "convert" | "harvest"
            public string FacilityId;
            public string UnlockResearchId = StartResearchId;
            public ScriptableObject Asset;
            public readonly Dictionary<string, int> Inputs = new(StringComparer.Ordinal);
            public readonly Dictionary<string, int> Outputs = new(StringComparer.Ordinal);
        }

        private sealed class ResearchRecord
        {
            public string Id;
            public string Name;
            public ResearchProjectSO Asset;
            public readonly List<string> Prerequisites = new();
            public readonly Dictionary<string, int> SampleCost = new(StringComparer.Ordinal);
        }

        private sealed class QuestRecord
        {
            public string Id;
            public string Name;
            public QuestDefinitionSO Asset;
            public readonly List<string> RequiredFacilities = new();
            public readonly List<string> RequiredItems = new();
        }

        private sealed class CatalogSnapshot
        {
            public WorldContentCatalogSO Catalog;
            public string CatalogPath;
            public readonly List<ItemRecord> Items = new();
            public readonly Dictionary<string, ItemRecord> ItemById = new(StringComparer.Ordinal);
            public readonly Dictionary<WorldItemSO, ItemRecord> ItemByAsset = new();
            public readonly List<FacilityRecord> Facilities = new();
            public readonly Dictionary<string, FacilityRecord> FacilityById = new(StringComparer.Ordinal);
            public readonly Dictionary<FacilityBlueprintSO, FacilityRecord> FacilityByAsset = new();
            public readonly List<RecipeRecord> Recipes = new();
            public readonly List<ResearchRecord> Research = new();
            public readonly Dictionary<string, ResearchRecord> ResearchById = new(StringComparer.Ordinal);
            public readonly Dictionary<ResearchProjectSO, ResearchRecord> ResearchByAsset = new();
            public readonly List<QuestRecord> Quests = new();
            public readonly List<AuditIssue> RefErrors = new();
        }

        internal static List<WorldContentCatalogSO> FindCatalogs(bool includeTemporaryProof = false)
        {
            var result = new List<WorldContentCatalogSO>();
            foreach (string guid in AssetDatabase.FindAssets("t:WorldContentCatalogSO", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!includeTemporaryProof && path.IndexOf("_ContentEditorProof", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                if (catalog) result.Add(catalog);
            }
            result.Sort((a, b) =>
            {
                string pa = AssetDatabase.GetAssetPath(a);
                string pb = AssetDatabase.GetAssetPath(b);
                bool da = pa.IndexOf("DemoCatalog", StringComparison.OrdinalIgnoreCase) >= 0;
                bool db = pb.IndexOf("DemoCatalog", StringComparison.OrdinalIgnoreCase) >= 0;
                if (da != db) return da ? -1 : 1;
                return string.Compare(pa, pb, StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        internal static AuditReport Audit(WorldContentCatalogSO catalog)
        {
            if (!catalog) throw new ArgumentNullException(nameof(catalog));
            var snap = BuildSnapshot(catalog);
            var proofs = new List<ProofResult>
            {
                RunProof1DagAndRefs(snap, out bool dagOk, out var topoOrder),
                RunProof2ResearchDeadlocks(snap, dagOk, topoOrder),
                RunProof3MassConservation(snap),
                RunProof4ArbitrageCycles(snap, out _),
                RunProof5OrphansAndReachability(snap),
                RunProof6QuestSolvability(snap)
            };
            return new AuditReport(
                catalog,
                snap.CatalogPath,
                snap.Items.Count,
                snap.Facilities.Count,
                snap.Recipes.Count,
                snap.Research.Count,
                snap.Quests.Count,
                proofs);
        }

        // Fast targeted check for a single modified SO (used when a recipe/item/research asset is saved).
        internal static List<AuditIssue> AuditSingleAsset(ScriptableObject asset)
        {
            var issues = new List<AuditIssue>();
            if (!asset) return issues;

            if (asset is FacilityRecipeSO recipe)
            {
                CheckSingleRecipeMass(recipe, issues);
            }
            else if (asset is WorldItemSO item)
            {
                using var so = new SerializedObject(item);
                int mass = so.FindProperty("unitMassGrams")?.intValue ?? 0;
                if (mass <= 0)
                    issues.Add(new AuditIssue("mass", AuditSeverity.Error, $"[질량 오류] 아이템 '{item.DisplayName}'의 단위 질량(unitMassGrams)이 {mass}g입니다.", item));
            }
            else if (asset is WorldContentCatalogSO catalog)
            {
                var report = Audit(catalog);
                foreach (var proof in report.Proofs)
                    foreach (var issue in proof.Issues)
                        if (issue.Severity == AuditSeverity.Error) issues.Add(issue);
            }

            return issues;
        }

        internal static string ExportHtmlQaReport(WorldContentCatalogSO catalog, string outputPath)
        {
            if (!catalog) throw new ArgumentNullException(nameof(catalog));
            if (string.IsNullOrWhiteSpace(outputPath)) throw new ArgumentException("Missing HTML output path.", nameof(outputPath));

            var snap = BuildSnapshot(catalog);
            string json = BuildValidatorJson(snap);

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string templatePath = Path.Combine(projectRoot, HtmlTemplateRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(templatePath))
                throw new FileNotFoundException("HTML QA 템플릿을 찾을 수 없습니다: " + templatePath, templatePath);

            string html = File.ReadAllText(templatePath, Encoding.UTF8);
            const string startMarker = "/*DB_START*/";
            const string endMarker = "/*DB_END*/";
            int startIdx = html.IndexOf(startMarker, StringComparison.Ordinal);
            int endIdx = html.IndexOf(endMarker, StringComparison.Ordinal);
            if (startIdx < 0 || endIdx < 0 || endIdx <= startIdx)
                throw new InvalidOperationException("HTML QA 템플릿에 /*DB_START*/ ... /*DB_END*/ 마커가 없습니다.");

            string patched = html.Substring(0, startIdx + startMarker.Length) + json + html.Substring(endIdx);
            string catalogLabel = EscapeHtml(catalog.name);
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            patched = ReplaceTagInner(patched, "<title>", "</title>", $"DungeonStory Unity SO QA — {catalogLabel}");
            patched = ReplaceTagInner(patched, "<h1>", "</h1>", $"DungeonStory Unity SO 무결성 QA — {catalogLabel}");
            patched = patched.Replace(
                "<p>시설 63종 · 아이템 62종 · 레시피 57종 · 연구/던전석 10단계 · 퀘스트 6종의 질량 보존 · 전수 연구 순서 데드락 · 순환 복사 · 고아 아이템을 실시간 검증합니다.</p>",
                $"<p>Unity 에셋 <code>{EscapeHtml(snap.CatalogPath)}</code> 실시간 추출 ({timestamp}) — 아이템 {snap.Items.Count} · 시설 {snap.Facilities.Count} · 레시피/재배 {snap.Recipes.Count} · 연구 {snap.Research.Count} · 퀘스트 {snap.Quests.Count}</p>");
            patched = patched.Replace(
                "let simUnlocked = new Set([\"res_start\", \"res_shelter\"]);",
                "let simUnlocked = new Set([\"res_start\"]);");

            string directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(outputPath, patched, new UTF8Encoding(false));
            return Path.GetFullPath(outputPath);
        }

        private static CatalogSnapshot BuildSnapshot(WorldContentCatalogSO catalog)
        {
            var snap = new CatalogSnapshot
            {
                Catalog = catalog,
                CatalogPath = AssetDatabase.GetAssetPath(catalog)
            };

            using var catalogSo = new SerializedObject(catalog);

            // 1. Items
            foreach (var obj in ReadObjectArray(catalogSo.FindProperty("items")))
            {
                if (obj == null)
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] 카탈로그 '{catalog.name}'의 items 배열에 빈 슬롯이 있습니다.", catalog));
                    continue;
                }
                if (obj is not WorldItemSO item) continue;
                string id = SafeItemId(item);
                if (string.IsNullOrWhiteSpace(id))
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[빈 ID] 아이템 '{item.name}'의 ID가 비어 있습니다.", item));
                    continue;
                }
                if (snap.ItemById.ContainsKey(id))
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[중복 ID] 아이템 ID '{id}'가 중복 등록되었습니다 ({item.name}).", item));
                    continue;
                }

                using var itemSo = new SerializedObject(item);
                int massGrams = itemSo.FindProperty("unitMassGrams")?.intValue ?? 0;
                if (massGrams <= 0)
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[잘못된 질량] 아이템 '{item.DisplayName}({id})'의 unitMassGrams가 {massGrams}g입니다.", item));

                var rec = new ItemRecord
                {
                    Id = id,
                    Name = item.DisplayName,
                    UnitMassGrams = massGrams,
                    Asset = item
                };
                foreach (var tagObj in ReadObjectArray(itemSo.FindProperty("tags")))
                {
                    if (tagObj is WorldTagSO tag)
                    {
                        string key = SafeTagKey(tag);
                        if (!string.IsNullOrWhiteSpace(key)) rec.Uses.Add("tag:" + key);
                    }
                }
                snap.Items.Add(rec);
                snap.ItemById[id] = rec;
                snap.ItemByAsset[item] = rec;
            }

            // 2. Natural drinking water & precipitation & harvest sources
            MarkItemSource(snap, catalogSo.FindProperty("naturalDrinkingWater")?.objectReferenceValue as WorldItemSO, "map_water", catalog, "naturalDrinkingWater");
            MarkItemSource(snap, catalogSo.FindProperty("naturalDrinkingFluid")?.objectReferenceValue as WorldItemSO, "map_water", catalog, "naturalDrinkingFluid");
            var precipitation = catalogSo.FindProperty("surfacePrecipitation")?.objectReferenceValue as ScriptableObject;
            if (precipitation)
            {
                foreach (var item in FindReferencedAssets<WorldItemSO>(precipitation))
                    MarkItemSource(snap, item, "map_weather", precipitation, "surfacePrecipitation");
            }
            foreach (var obj in ReadObjectArray(catalogSo.FindProperty("harvestSources")))
            {
                if (obj == null)
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] '{catalog.name}'의 harvestSources에 빈 슬롯이 있습니다.", catalog));
                    continue;
                }
                if (obj is not WorldHarvestSourceSO source) continue;
                using var srcSo = new SerializedObject(source);
                var item = srcSo.FindProperty("item")?.objectReferenceValue as WorldItemSO;
                MarkItemSource(snap, item, "map_harvest", source, "harvestSource.item");
            }

            // 3. Research catalog
            var startNode = new ResearchRecord { Id = StartResearchId, Name = "기본 해금 (0티어)", Asset = null };
            snap.Research.Add(startNode);
            snap.ResearchById[StartResearchId] = startNode;

            var researchCatalog = catalogSo.FindProperty("research")?.objectReferenceValue as ResearchCatalogSO;
            var facilityUnlockMap = new Dictionary<FacilityBlueprintSO, string>();
            var recipeUnlockMap = new Dictionary<(FacilityBlueprintSO, FacilityRecipeSO), string>();

            if (researchCatalog)
            {
                using var resCatSo = new SerializedObject(researchCatalog);
                var projects = new List<ResearchProjectSO>();
                foreach (var obj in ReadObjectArray(resCatSo.FindProperty("projects")))
                {
                    if (obj == null)
                    {
                        snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] 연구 카탈로그 '{researchCatalog.name}'에 빈 프로젝트가 있습니다.", researchCatalog));
                        continue;
                    }
                    if (obj is ResearchProjectSO proj) projects.Add(proj);
                }

                // Register nodes first
                foreach (var proj in projects)
                {
                    string id = SafeResearchId(proj);
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[빈 ID] 연구 프로젝트 '{proj.name}'의 ID가 비어 있습니다.", proj));
                        continue;
                    }
                    if (snap.ResearchById.ContainsKey(id))
                    {
                        snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[중복 ID] 연구 ID '{id}'가 중복되었습니다 ({proj.name}).", proj));
                        continue;
                    }
                    var rec = new ResearchRecord
                    {
                        Id = id,
                        Name = string.IsNullOrWhiteSpace(proj.Label) ? proj.name : proj.Label,
                        Asset = proj
                    };
                    snap.Research.Add(rec);
                    snap.ResearchById[id] = rec;
                    snap.ResearchByAsset[proj] = rec;
                }

                // Populate prerequisites, samples, unlocked facilities/recipes
                foreach (var proj in projects)
                {
                    if (!snap.ResearchByAsset.TryGetValue(proj, out var rec)) continue;
                    using var projSo = new SerializedObject(proj);
                    var prereqsProp = projSo.FindProperty("prerequisites");
                    bool anyPrereq = false;
                    foreach (var obj in ReadObjectArray(prereqsProp))
                    {
                        if (obj == null)
                        {
                            snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] 연구 '{rec.Name}'의 선행 연구 목록에 빈 슬롯이 있습니다.", proj));
                            continue;
                        }
                        if (obj is ResearchProjectSO pre)
                        {
                            if (!snap.ResearchByAsset.TryGetValue(pre, out var preRec))
                                snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 연구] 연구 '{rec.Name}'의 선행 연구 '{pre.name}'가 카탈로그에 등록되지 않았습니다.", proj));
                            else
                            {
                                rec.Prerequisites.Add(preRec.Id);
                                anyPrereq = true;
                            }
                        }
                    }
                    if (!anyPrereq) rec.Prerequisites.Add(StartResearchId);

                    var samplesProp = projSo.FindProperty("samples");
                    if (samplesProp != null && samplesProp.isArray)
                    {
                        for (int i = 0; i < samplesProp.arraySize; i++)
                        {
                            var elem = samplesProp.GetArrayElementAtIndex(i);
                            var item = elem.FindPropertyRelative("item")?.objectReferenceValue as WorldItemSO;
                            int units = elem.FindPropertyRelative("units")?.intValue ?? 0;
                            if (!item || !snap.ItemByAsset.TryGetValue(item, out var itemRec))
                                snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 표본] 연구 '{rec.Name}'의 표본 아이템 '{item?.name ?? "(null)"}'이 카탈로그에 없습니다.", proj));
                            else if (units > 0)
                            {
                                AddAmount(rec.SampleCost, itemRec.Id, units);
                                itemRec.Uses.Add("research");
                            }
                        }
                    }

                    foreach (var obj in ReadObjectArray(projSo.FindProperty("unlockedFacilities")))
                    {
                        if (obj is FacilityBlueprintSO fac) facilityUnlockMap[fac] = rec.Id;
                        else if (obj == null)
                            snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] 연구 '{rec.Name}'의 해금 시설에 빈 슬롯이 있습니다.", proj));
                    }

                    var unlockedRecipesProp = projSo.FindProperty("unlockedRecipes");
                    if (unlockedRecipesProp != null && unlockedRecipesProp.isArray)
                    {
                        for (int i = 0; i < unlockedRecipesProp.arraySize; i++)
                        {
                            var elem = unlockedRecipesProp.GetArrayElementAtIndex(i);
                            var fac = elem.FindPropertyRelative("facility")?.objectReferenceValue as FacilityBlueprintSO;
                            var recipe = elem.FindPropertyRelative("recipe")?.objectReferenceValue as FacilityRecipeSO;
                            if (!fac || !recipe)
                                snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] 연구 '{rec.Name}'의 해금 레시피 항목 {i}에 시설 또는 레시피가 비어 있습니다.", proj));
                            else
                                recipeUnlockMap[(fac, recipe)] = rec.Id;
                        }
                    }
                }
            }

            // 4. Facilities & embedded recipes
            int recipeCounter = 0;
            foreach (var obj in ReadObjectArray(catalogSo.FindProperty("facilities")))
            {
                if (obj == null)
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] 카탈로그 '{catalog.name}'의 facilities 배열에 빈 슬롯이 있습니다.", catalog));
                    continue;
                }
                if (obj is not FacilityBlueprintSO fac) continue;
                string facId = SafeFacilityId(fac);
                if (string.IsNullOrWhiteSpace(facId))
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[빈 ID] 시설 '{fac.name}'의 ID가 비어 있습니다.", fac));
                    continue;
                }
                if (snap.FacilityById.ContainsKey(facId))
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[중복 ID] 시설 ID '{facId}'가 중복 등록되었습니다 ({fac.name}).", fac));
                    continue;
                }

                var facRec = new FacilityRecord
                {
                    Id = facId,
                    Name = fac.DisplayName,
                    Asset = fac,
                    UnlockResearchId = facilityUnlockMap.TryGetValue(fac, out var unlockId) ? unlockId : StartResearchId
                };

                using var facSo = new SerializedObject(fac);
                ReadItemAmounts(snap, facSo.FindProperty("materials"), facRec.BuildCost, fac, "건설 재료", "build");
                foreach (var stageObj in ReadObjectArray(facSo.FindProperty("stages")))
                {
                    if (stageObj is ConstructionStageSO stage)
                    {
                        using var stageSo = new SerializedObject(stage);
                        ReadItemAmounts(snap, stageSo.FindProperty("materials"), facRec.BuildCost, stage, "건설 단계 재료", "build");
                    }
                }

                snap.Facilities.Add(facRec);
                snap.FacilityById[facId] = facRec;
                snap.FacilityByAsset[fac] = facRec;

                // Inspect features
                var seenRecipesOnFacility = new HashSet<FacilityRecipeSO>();
                foreach (var featObj in ReadObjectArray(facSo.FindProperty("features")))
                {
                    if (featObj == null)
                    {
                        snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] 시설 '{fac.DisplayName}'의 features에 빈 슬롯이 있습니다.", fac));
                        continue;
                    }
                    if (featObj is FacilityRecipeSO directRecipe)
                    {
                        if (seenRecipesOnFacility.Add(directRecipe))
                            AddFacilityRecipe(snap, facRec, directRecipe, isExtraction: false, recipeUnlockMap, ref recipeCounter);
                    }
                    else if (featObj is FacilityKitchenSO kitchen)
                    {
                        using var kitchenSo = new SerializedObject(kitchen);
                        foreach (var menuObj in ReadObjectArray(kitchenSo.FindProperty("menus")))
                            AddDiningMenuRecipe(snap, facRec, menuObj as DiningMenuSO, seenRecipesOnFacility, recipeUnlockMap, ref recipeCounter);
                        var targetsProp = kitchenSo.FindProperty("servingTargets");
                        if (targetsProp != null && targetsProp.isArray)
                        {
                            for (int i = 0; i < targetsProp.arraySize; i++)
                            {
                                var menu = targetsProp.GetArrayElementAtIndex(i).FindPropertyRelative("menu")?.objectReferenceValue as DiningMenuSO;
                                AddDiningMenuRecipe(snap, facRec, menu, seenRecipesOnFacility, recipeUnlockMap, ref recipeCounter);
                            }
                        }
                    }
                    else if (featObj is FacilityExtractionSO extraction)
                    {
                        using var extSo = new SerializedObject(extraction);
                        var extRecipe = extSo.FindProperty("recipe")?.objectReferenceValue as FacilityRecipeSO;
                        if (extRecipe && seenRecipesOnFacility.Add(extRecipe))
                            AddFacilityRecipe(snap, facRec, extRecipe, isExtraction: true, recipeUnlockMap, ref recipeCounter);
                        var site = extSo.FindProperty("site")?.objectReferenceValue as ResourceSiteDefinitionSO;
                        if (site)
                        {
                            using var siteSo = new SerializedObject(site);
                            MarkItemSource(snap, siteSo.FindProperty("resource")?.objectReferenceValue as WorldItemSO, "map_extraction", site, "resourceSite.resource");
                        }
                    }
                    else if (featObj is FacilityServiceDischargeSO discharge)
                    {
                        using var disSo = new SerializedObject(discharge);
                        MarkItemSource(snap, disSo.FindProperty("fluid")?.objectReferenceValue as WorldItemSO, "map_service", discharge, "serviceDischarge.fluid");
                    }
                    else if (featObj is FacilityPowerSO power)
                    {
                        using var pwrSo = new SerializedObject(power);
                        MarkItemUse(snap, pwrSo.FindProperty("fuel")?.objectReferenceValue as WorldItemSO, "fuel");
                    }
                    else if (featObj is ScriptableObject otherFeature)
                    {
                        // Any WorldItemSO referenced by turret ammo, trap payload, inventory filter, furnishing, disposal, etc.
                        foreach (var refItem in FindReferencedAssets<WorldItemSO>(otherFeature))
                            MarkItemUse(snap, refItem, "facility_feature");
                    }
                }
            }

            // Validate research unlockedFacilities/unlockedRecipes point to registered facilities
            foreach (var kv in facilityUnlockMap)
            {
                if (!snap.FacilityByAsset.ContainsKey(kv.Key))
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 시설] 연구 '{kv.Value}'가 카탈로그에 없는 시설 '{kv.Key.name}'을 해금합니다.", kv.Key));
            }

            // 5. Cultivation catalog -> harvest recipes
            var cultivation = catalogSo.FindProperty("cultivation")?.objectReferenceValue as CultivationCatalogSO;
            if (cultivation)
            {
                using var cultSo = new SerializedObject(cultivation);
                foreach (var siteObj in ReadObjectArray(cultSo.FindProperty("sites")))
                {
                    if (siteObj is not CultivationSiteSO site) continue;
                    using var siteSo = new SerializedObject(site);
                    var siteFac = siteSo.FindProperty("facility")?.objectReferenceValue as FacilityBlueprintSO;
                    bool autoWater = siteSo.FindProperty("autoWater")?.boolValue ?? false;
                    if (!siteFac || !snap.FacilityByAsset.TryGetValue(siteFac, out var facRec)) continue;

                    var seenCrops = new HashSet<CropDefinitionSO>();
                    var slotsProp = siteSo.FindProperty("slots");
                    if (slotsProp == null || !slotsProp.isArray) continue;
                    for (int i = 0; i < slotsProp.arraySize; i++)
                    {
                        var cropsProp = slotsProp.GetArrayElementAtIndex(i).FindPropertyRelative("crops");
                        foreach (var cropObj in ReadObjectArray(cropsProp))
                        {
                            if (cropObj is not CropDefinitionSO crop || !seenCrops.Add(crop)) continue;
                            using var cropSo = new SerializedObject(crop);
                            var reqRes = cropSo.FindProperty("requiredResearch")?.objectReferenceValue as ResearchProjectSO;
                            string unlockId = reqRes && snap.ResearchByAsset.TryGetValue(reqRes, out var rr) ? rr.Id : facRec.UnlockResearchId;
                            string cropName = cropSo.FindProperty("displayName")?.stringValue;
                            if (string.IsNullOrWhiteSpace(cropName)) cropName = crop.name;

                            var rec = new RecipeRecord
                            {
                                Id = $"crop:{facRec.Id}:{crop.Id}",
                                Name = $"{cropName} 재배",
                                Kind = "harvest",
                                FacilityId = facRec.Id,
                                UnlockResearchId = unlockId,
                                Asset = crop
                            };
                            ReadMaterialList(snap, cropSo.FindProperty("seeds"), rec.Inputs, crop, "작물 씨앗", "cultivation");
                            if (!autoWater)
                            {
                                var waterItem = cropSo.FindProperty("waterItem")?.objectReferenceValue as WorldItemSO;
                                int waterUnits = cropSo.FindProperty("waterUnits")?.intValue ?? 0;
                                if (waterItem && waterUnits > 0 && snap.ItemByAsset.TryGetValue(waterItem, out var waterRec))
                                {
                                    AddAmount(rec.Inputs, waterRec.Id, waterUnits);
                                    waterRec.Uses.Add("cultivation");
                                }
                            }
                            ReadMaterialList(snap, cropSo.FindProperty("harvest"), rec.Outputs, crop, "작물 수확물", null);
                            snap.Recipes.Add(rec);
                        }
                    }
                }
            }

            // 6. Trade caravans (Buy = source for settlement, Sell = consumer for settlement)
            bool hasResTrade = snap.ResearchById.ContainsKey("res_trade");
            foreach (var obj in ReadObjectArray(catalogSo.FindProperty("caravans")))
            {
                if (obj is not TradeCaravanSO caravan) continue;
                using var carSo = new SerializedObject(caravan);
                var offersProp = carSo.FindProperty("offers");
                if (offersProp == null || !offersProp.isArray) continue;
                for (int i = 0; i < offersProp.arraySize; i++)
                {
                    var elem = offersProp.GetArrayElementAtIndex(i);
                    var item = elem.FindPropertyRelative("item")?.objectReferenceValue as WorldItemSO;
                    int dir = elem.FindPropertyRelative("direction")?.enumValueIndex ?? 0;
                    if (!item) continue;
                    if (dir == (int)TradeDirection.Buy)
                        MarkItemSource(snap, item, hasResTrade ? "caravan" : "map_caravan", caravan, "caravan.buy");
                    else
                        MarkItemUse(snap, item, "caravan_sell");
                }
            }

            // 7. Other catalog consumers (boundaryConstruction, equipment, surgeries, fireResponse, patronage, diningCulture, residentRoutine)
            ScanCatalogConsumers(snap, catalogSo, "boundaryConstruction", "boundary_build");
            ScanCatalogConsumers(snap, catalogSo, "surgeries", "medical");
            ScanCatalogConsumers(snap, catalogSo, "equipment", "equipment");
            ScanCatalogConsumers(snap, catalogSo, "fireResponse", "fire_response");
            ScanCatalogConsumers(snap, catalogSo, "patronage", "patronage");
            ScanCatalogConsumers(snap, catalogSo, "diningCulture", "dining_culture");
            ScanCatalogConsumers(snap, catalogSo, "residentRoutine", "resident_routine");
            ScanCatalogConsumers(snap, catalogSo, "raidObjectives", "raid_objective");
            ScanCatalogConsumers(snap, catalogSo, "invaders", "invader_loadout");
            ScanCatalogConsumers(snap, catalogSo, "travelParties", "travel_supply");

            // 8. Quests
            var questCatalog = catalogSo.FindProperty("quests")?.objectReferenceValue as QuestCatalogSO;
            if (questCatalog)
            {
                using var qCatSo = new SerializedObject(questCatalog);
                foreach (var obj in ReadObjectArray(qCatSo.FindProperty("quests")))
                {
                    if (obj is not QuestDefinitionSO quest) continue;
                    var qRec = new QuestRecord
                    {
                        Id = quest.Id,
                        Name = string.IsNullOrWhiteSpace(quest.Title) ? quest.name : quest.Title,
                        Asset = quest
                    };
                    using var qSo = new SerializedObject(quest);
                    var stagesProp = qSo.FindProperty("stages");
                    if (stagesProp != null && stagesProp.isArray)
                    {
                        for (int s = 0; s < stagesProp.arraySize; s++)
                        {
                            var objsProp = stagesProp.GetArrayElementAtIndex(s).FindPropertyRelative("objectives");
                            foreach (var objectiveObj in ReadObjectArray(objsProp))
                            {
                                if (objectiveObj is not ScriptableObject objective) continue;
                                foreach (var refFac in FindReferencedAssets<FacilityBlueprintSO>(objective))
                                {
                                    if (snap.FacilityByAsset.TryGetValue(refFac, out var fr))
                                    {
                                        if (!qRec.RequiredFacilities.Contains(fr.Id)) qRec.RequiredFacilities.Add(fr.Id);
                                    }
                                    else
                                    {
                                        snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 퀘스트 시설] 퀘스트 '{qRec.Name}' 목표 '{objective.name}'가 미등록 시설 '{refFac.name}'을 참조합니다.", objective));
                                    }
                                }
                                foreach (var refItem in FindReferencedAssets<WorldItemSO>(objective))
                                {
                                    if (snap.ItemByAsset.TryGetValue(refItem, out var ir))
                                    {
                                        if (!qRec.RequiredItems.Contains(ir.Id)) qRec.RequiredItems.Add(ir.Id);
                                        ir.Uses.Add("quest");
                                    }
                                    else
                                    {
                                        snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 퀘스트 아이템] 퀘스트 '{qRec.Name}' 목표 '{objective.name}'가 미등록 아이템 '{refItem.name}'을 참조합니다.", objective));
                                    }
                                }
                            }
                        }
                    }
                    snap.Quests.Add(qRec);
                }
            }

            return snap;
        }

        private static void AddDiningMenuRecipe(
            CatalogSnapshot snap,
            FacilityRecord facRec,
            DiningMenuSO menu,
            HashSet<FacilityRecipeSO> seen,
            Dictionary<(FacilityBlueprintSO, FacilityRecipeSO), string> recipeUnlockMap,
            ref int recipeCounter)
        {
            if (!menu) return;
            using var menuSo = new SerializedObject(menu);
            var recipe = menuSo.FindProperty("recipe")?.objectReferenceValue as FacilityRecipeSO;
            if (recipe && seen.Add(recipe))
                AddFacilityRecipe(snap, facRec, recipe, isExtraction: false, recipeUnlockMap, ref recipeCounter);
        }

        private static void AddFacilityRecipe(
            CatalogSnapshot snap,
            FacilityRecord facRec,
            FacilityRecipeSO recipe,
            bool isExtraction,
            Dictionary<(FacilityBlueprintSO, FacilityRecipeSO), string> recipeUnlockMap,
            ref int recipeCounter)
        {
            using var recSo = new SerializedObject(recipe);
            string recipeKey = recSo.FindProperty("recipeKey")?.stringValue;
            double capturedPollution = recSo.FindProperty("capturedPollutionMass")?.doubleValue ?? 0;
            var fluidItem = recSo.FindProperty("fluid")?.objectReferenceValue as WorldItemSO;
            int fluidUnits = recSo.FindProperty("fluidUnits")?.intValue ?? 0;

            string unlockId = recipeUnlockMap.TryGetValue((facRec.Asset, recipe), out var explicitUnlock)
                ? explicitUnlock
                : facRec.UnlockResearchId;

            var rec = new RecipeRecord
            {
                Id = string.IsNullOrWhiteSpace(recipeKey) ? $"{facRec.Id}:{recipe.name}#{++recipeCounter}" : $"{facRec.Id}:{recipeKey}",
                Name = recipe.name,
                FacilityId = facRec.Id,
                UnlockResearchId = unlockId,
                Asset = recipe
            };

            ReadItemAmounts(snap, recSo.FindProperty("inputs"), rec.Inputs, recipe, "레시피 입력", "recipe_input");
            ReadItemAmounts(snap, recSo.FindProperty("outputs"), rec.Outputs, recipe, "레시피 출력", null);

            if (fluidItem && fluidUnits > 0 && capturedPollution <= 0)
            {
                if (snap.ItemByAsset.TryGetValue(fluidItem, out var fluidRec))
                {
                    AddAmount(rec.Inputs, fluidRec.Id, fluidUnits);
                    fluidRec.Uses.Add("recipe_fluid");
                }
                else
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 유체] 레시피 '{recipe.name}'의 유체 '{fluidItem.name}'가 카탈로그에 없습니다.", recipe));
                }
            }

            // Extraction, zero-input generators, or wastewater sludge capture are not closed-mass conversions.
            bool closedConversion = !isExtraction && capturedPollution <= 0 && rec.Inputs.Count > 0;
            rec.Kind = closedConversion ? "convert" : "harvest";
            snap.Recipes.Add(rec);
        }

        private static ProofResult RunProof1DagAndRefs(CatalogSnapshot snap, out bool dagOk, out List<string> topoOrder)
        {
            var issues = new List<AuditIssue>(snap.RefErrors);
            var indeg = new Dictionary<string, int>(StringComparer.Ordinal);
            var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var r in snap.Research)
            {
                indeg[r.Id] = 0;
                adj[r.Id] = new List<string>();
            }
            foreach (var r in snap.Research)
            {
                foreach (var pre in r.Prerequisites)
                {
                    if (!adj.ContainsKey(pre))
                    {
                        issues.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 선행 연구] '{r.Name}({r.Id})'의 선행 '{pre}'가 존재하지 않습니다.", r.Asset));
                        continue;
                    }
                    adj[pre].Add(r.Id);
                    indeg[r.Id]++;
                }
            }

            var queue = new Queue<string>();
            foreach (var kv in indeg)
                if (kv.Value == 0) queue.Enqueue(kv.Key);

            topoOrder = new List<string>();
            while (queue.Count > 0)
            {
                string u = queue.Dequeue();
                topoOrder.Add(u);
                foreach (string v in adj[u])
                {
                    indeg[v]--;
                    if (indeg[v] == 0) queue.Enqueue(v);
                }
            }

            dagOk = topoOrder.Count == snap.Research.Count;
            if (!dagOk)
            {
                foreach (var r in snap.Research)
                {
                    if (!topoOrder.Contains(r.Id))
                        issues.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[연구 순환 의존] 연구 '{r.Name}({r.Id})'이(가) 순환 사이클에 포함되어 영구 해금 불가입니다.", r.Asset));
                }
            }

            bool passed = issues.Count == 0;
            string summary = passed
                ? $"연구 {snap.Research.Count}개 DAG 정렬 완료 · 카탈로그 참조 오류 0건"
                : $"DAG/참조 오류 {issues.Count}건 적발";
            return new ProofResult("dag_refs", "1. 연구 트리 DAG · 참조 무결성", passed, summary, issues,
                new List<string> { "Kahn 위상 정렬 및 카탈로그 내 null/중복/미등록 에셋 참조를 검사했습니다." });
        }

        private static ProofResult RunProof2ResearchDeadlocks(CatalogSnapshot snap, bool dagOk, List<string> topoOrder)
        {
            var issues = new List<AuditIssue>();
            if (!dagOk)
            {
                issues.Add(new AuditIssue("deadlock", AuditSeverity.Error, "연구 트리에 순환 오류가 있어 전수 데드락 증명을 중단했습니다.", snap.Catalog));
                return new ProofResult("deadlock", "2. 전수 연구 순서 데드락 부재", false, "연구 DAG 오류로 검증 불가", issues, new List<string>());
            }

            var nonStart = snap.Research.Where(r => r.Id != StartResearchId).ToList();
            var states = EnumerateValidResearchStates(snap, nonStart, topoOrder, out bool exhaustive);
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var state in states)
            {
                ComputeClosure(snap, state, out var availItems, out var availFacs);

                // Check next unlockable research sample costs
                foreach (var proj in nonStart)
                {
                    if (state.Contains(proj.Id)) continue;
                    if (!proj.Prerequisites.All(state.Contains)) continue;
                    var missingSamples = proj.SampleCost.Keys.Where(id => !availItems.Contains(id)).ToList();
                    if (missingSamples.Count > 0)
                    {
                        string key = $"res:{proj.Id}:{string.Join(",", missingSamples)}";
                        if (seenKeys.Add(key))
                        {
                            string names = string.Join(", ", missingSamples.Select(id => snap.ItemById.TryGetValue(id, out var it) ? it.Name : id));
                            issues.Add(new AuditIssue("deadlock", AuditSeverity.Error,
                                $"[연구 표본 데드락] 연구 '{proj.Name}' 착수 불가 — 누락 표본: {names}", proj.Asset));
                        }
                    }
                }

                // Check every unlocked facility is buildable
                foreach (var fac in snap.Facilities)
                {
                    if (!state.Contains(fac.UnlockResearchId)) continue;
                    if (availFacs.Contains(fac.Id)) continue;
                    var missing = fac.BuildCost.Keys.Where(id => !availItems.Contains(id)).ToList();
                    string key = $"fac:{fac.Id}:{string.Join(",", missing)}";
                    if (seenKeys.Add(key))
                    {
                        string names = string.Join(", ", missing.Select(id => snap.ItemById.TryGetValue(id, out var it) ? it.Name : id));
                        issues.Add(new AuditIssue("deadlock", AuditSeverity.Error,
                            $"[시설 건설 데드락] 해금된 시설 '{fac.Name}({fac.Id})' 건설 불가 — 누락 재료: {names}", fac.Asset));
                    }
                }

                // Check every unlocked recipe is executable
                foreach (var rec in snap.Recipes)
                {
                    if (!state.Contains(rec.UnlockResearchId)) continue;
                    bool missingFac = !availFacs.Contains(rec.FacilityId);
                    var missingIn = rec.Inputs.Keys.Where(id => !availItems.Contains(id)).ToList();
                    if (missingFac || missingIn.Count > 0)
                    {
                        string key = $"rec:{rec.Id}:{(missingFac ? rec.FacilityId : "")}:{string.Join(",", missingIn)}";
                        if (seenKeys.Add(key))
                        {
                            var reasons = new List<string>();
                            string facName = snap.FacilityById.TryGetValue(rec.FacilityId, out var fr) ? fr.Name : rec.FacilityId;
                            if (missingFac)
                                reasons.Add($"시설 '{facName}' 건설 불가");
                            if (missingIn.Count > 0)
                                reasons.Add("누락 재료: " + string.Join(", ", missingIn.Select(id => snap.ItemById.TryGetValue(id, out var it) ? it.Name : id)));
                            issues.Add(new AuditIssue("deadlock", AuditSeverity.Error,
                                $"[레시피 데드락] {facName} · '{rec.Name}' 제작 불가 — {string.Join(" / ", reasons)}", rec.Asset));
                        }
                    }
                }
            }

            bool passed = issues.Count == 0;
            string scope = exhaustive ? $"합법적 연구 조합 {states.Count}개 전수 검사" : $"대표 연구 상태 {states.Count}개 검사";
            string summary = passed ? $"{scope} 통과 (데드락 0건)" : $"{scope} 중 데드락 {issues.Count}건 적발";
            return new ProofResult("deadlock", "2. 전수 연구 순서 데드락 부재", passed, summary, issues,
                new List<string> { "선행 연구를 만족하는 모든 해금 상태에서 시설 건설·레시피 제작·연구 표본 조달 가능성을 고정점 탐색으로 증명했습니다." });
        }

        private static ProofResult RunProof3MassConservation(CatalogSnapshot snap)
        {
            var issues = new List<AuditIssue>();
            int convertCount = 0;
            foreach (var rec in snap.Recipes)
            {
                if (rec.Outputs.Count == 0)
                {
                    issues.Add(new AuditIssue("mass", AuditSeverity.Error, $"[출력 누락] 레시피 '{rec.Name}'의 출력 아이템이 비어 있습니다.", rec.Asset));
                    continue;
                }
                if (rec.Kind != "convert") continue;
                convertCount++;

                long inGrams = 0, outGrams = 0;
                foreach (var kv in rec.Inputs)
                    if (snap.ItemById.TryGetValue(kv.Key, out var it)) inGrams += (long)it.UnitMassGrams * kv.Value;
                foreach (var kv in rec.Outputs)
                    if (snap.ItemById.TryGetValue(kv.Key, out var it)) outGrams += (long)it.UnitMassGrams * kv.Value;

                if (inGrams <= 0)
                {
                    issues.Add(new AuditIssue("mass", AuditSeverity.Error,
                        $"[질량 오류] 변환 레시피 '{rec.Name}'의 입력 질량이 0g입니다.", rec.Asset));
                }
                else if (outGrams > inGrams)
                {
                    issues.Add(new AuditIssue("mass", AuditSeverity.Error,
                        $"[질량 초과/복사] '{rec.Name}': 입력 {inGrams}g < 출력 {outGrams}g (+{outGrams - inGrams}g 복사!)", rec.Asset));
                }
            }

            bool passed = issues.Count == 0;
            string summary = passed
                ? $"변환 레시피 {convertCount}종 전원 통과 (정수 그램 질량 복사 0건)"
                : $"변환 레시피 {convertCount}종 중 질량 위반 {issues.Count}건 적발";
            return new ProofResult("mass", "3. 질량 보존 법칙 (출력 g ≤ 입력 g)", passed, summary, issues,
                new List<string> { "WorldItemSO.unitMassGrams 기준으로 모든 폐쇄 변환 레시피의 Σ(출력 질량) ≤ Σ(입력 질량)을 검증했습니다." });
        }

        private static ProofResult RunProof4ArbitrageCycles(CatalogSnapshot snap, out bool cycleFree)
        {
            var issues = new List<AuditIssue>();
            var edges = new List<(string u, string v, double w, RecipeRecord rec)>();
            foreach (var rec in snap.Recipes)
            {
                if (rec.Kind != "convert") continue;
                foreach (var inp in rec.Inputs)
                {
                    foreach (var outp in rec.Outputs)
                    {
                        if (inp.Value > 0 && outp.Value > 0)
                            edges.Add((inp.Key, outp.Key, -Math.Log((double)outp.Value / inp.Value), rec));
                    }
                }
            }

            var dist = new Dictionary<string, double>(StringComparer.Ordinal);
            var parent = new Dictionary<string, (string u, RecipeRecord rec)>(StringComparer.Ordinal);
            foreach (var it in snap.Items) dist[it.Id] = 0.0;

            string badNode = null;
            for (int i = 0; i < snap.Items.Count; i++)
            {
                badNode = null;
                foreach (var e in edges)
                {
                    if (!dist.ContainsKey(e.u) || !dist.ContainsKey(e.v)) continue;
                    if (dist[e.u] + e.w < dist[e.v] - 1e-7)
                    {
                        dist[e.v] = dist[e.u] + e.w;
                        parent[e.v] = (e.u, e.rec);
                        badNode = e.v;
                    }
                }
            }

            if (badNode != null)
            {
                string cur = badNode;
                for (int i = 0; i < snap.Items.Count; i++)
                    if (parent.TryGetValue(cur, out var p)) cur = p.u;

                var cycleSteps = new List<string>();
                ScriptableObject firstAsset = null;
                var visited = new HashSet<string>(StringComparer.Ordinal);
                string node = cur;
                while (node != null && visited.Add(node) && parent.TryGetValue(node, out var step))
                {
                    firstAsset ??= step.rec.Asset;
                    cycleSteps.Add($"{step.rec.Name}({step.u}→{node})");
                    node = step.u;
                }
                cycleSteps.Reverse();
                issues.Add(new AuditIssue("arbitrage", AuditSeverity.Error,
                    $"[무한 증식 순환 감지] {string.Join(" → ", cycleSteps)}", firstAsset));
            }

            cycleFree = issues.Count == 0;
            string summary = cycleFree
                ? "Bellman-Ford 음수 순환 0건 · 무한 복사 순환 없음"
                : $"무한 증식 순환 {issues.Count}건 적발";
            return new ProofResult("arbitrage", "4. 무한 자원 복사 순환 부재", cycleFree, summary, issues,
                new List<string> { "변환 레시피 방향 그래프에서 수량 증식 순환(∏ 출력/입력 > 1)이 없음을 검증했습니다." });
        }

        private static ProofResult RunProof5OrphansAndReachability(CatalogSnapshot snap)
        {
            var issues = new List<AuditIssue>();
            var allRes = new HashSet<string>(snap.Research.Select(r => r.Id), StringComparer.Ordinal);
            ComputeClosure(snap, allRes, out var availItems, out _);

            int unobtainable = 0, orphans = 0;
            foreach (var item in snap.Items)
            {
                bool obtainable = availItems.Contains(item.Id);
                bool hasConsumer = item.Uses.Count > 0;
                if (!obtainable)
                {
                    unobtainable++;
                    issues.Add(new AuditIssue("orphans", AuditSeverity.Warning,
                        $"[획득 경로 미연결] '{item.Name}({item.Id})': 채집·재배·상단·레시피 생산 경로 없음 (초기 보급/외부 전리품 여부 확인)", item.Asset));
                }
                if (!hasConsumer)
                {
                    orphans++;
                    issues.Add(new AuditIssue("orphans", AuditSeverity.Warning,
                        $"[소비처 미연결] '{item.Name}({item.Id})': 건설·레시피·연구·교역·장비·태그 소비처 없음", item.Asset));
                }
            }

            // Informational warnings do not mark the whole catalog hard-failed unless there are hard errors;
            // Proof 2 already fails with Error if any facility/recipe/research actually depends on an unobtainable item.
            string summary = (unobtainable == 0 && orphans == 0)
                ? $"아이템 {snap.Items.Count}종 전원 획득·소비 경로 연결 완료"
                : $"미연결 검토 후보: 획득경로 없음 {unobtainable}종 · 소비처 없음 {orphans}종";
            return new ProofResult("orphans", "5. 아이템 획득·소비 연결망 점검", true, summary, issues,
                new List<string> { "초기 지급 장비나 외부 전리품처럼 카탈로그 외 공급이 의도된 품목은 경고로 분류합니다. 시설·레시피가 실제로 요구하는 재료 누락은 2번 증명에서 오류로 차단합니다." });
        }

        private static ProofResult RunProof6QuestSolvability(CatalogSnapshot snap)
        {
            var issues = new List<AuditIssue>();
            var allRes = new HashSet<string>(snap.Research.Select(r => r.Id), StringComparer.Ordinal);
            ComputeClosure(snap, allRes, out var availItems, out var availFacs);

            foreach (var q in snap.Quests)
            {
                foreach (var facId in q.RequiredFacilities)
                {
                    if (!availFacs.Contains(facId))
                    {
                        string facName = snap.FacilityById.TryGetValue(facId, out var fr) ? fr.Name : facId;
                        issues.Add(new AuditIssue("quests", AuditSeverity.Error,
                            $"[퀘스트 달성 불가] '{q.Name}': 요구 시설 '{facName}({facId})' 건설 불가", q.Asset));
                    }
                }
                foreach (var itemId in q.RequiredItems)
                {
                    if (!availItems.Contains(itemId))
                    {
                        string itemName = snap.ItemById.TryGetValue(itemId, out var ir) ? ir.Name : itemId;
                        issues.Add(new AuditIssue("quests", AuditSeverity.Error,
                            $"[퀘스트 달성 불가] '{q.Name}': 요구 아이템 '{itemName}({itemId})' 획득 불가", q.Asset));
                    }
                }
            }

            bool passed = issues.Count == 0;
            string summary = passed
                ? $"퀘스트 {snap.Quests.Count}종 요구 시설·아이템 도달 가능"
                : $"달성 불가 퀘스트 목표 {issues.Count}건 적발";
            return new ProofResult("quests", "6. 퀘스트 목표 달성 가능성", passed, summary, issues,
                new List<string> { "모든 등록 퀘스트 목표가 참조하는 시설·아이템이 전체 연구 완료 상태에서 건설·획득 가능한지 검증했습니다." });
        }

        private static List<HashSet<string>> EnumerateValidResearchStates(
            CatalogSnapshot snap,
            List<ResearchRecord> nonStart,
            List<string> topoOrder,
            out bool exhaustive)
        {
            var states = new List<HashSet<string>>();
            const int maxExactNodes = 12;
            const int maxStates = 4096;

            if (nonStart.Count <= maxExactNodes)
            {
                exhaustive = true;
                int limit = 1 << nonStart.Count;
                for (int mask = 0; mask < limit && states.Count < maxStates; mask++)
                {
                    var set = new HashSet<string>(StringComparer.Ordinal) { StartResearchId };
                    for (int i = 0; i < nonStart.Count; i++)
                        if ((mask & (1 << i)) != 0) set.Add(nonStart[i].Id);

                    bool valid = true;
                    foreach (var r in nonStart)
                    {
                        if (!set.Contains(r.Id)) continue;
                        if (!r.Prerequisites.All(set.Contains)) { valid = false; break; }
                    }
                    if (valid) states.Add(set);
                }
                return states;
            }

            exhaustive = false;
            // Start state + every topological prefix + every individual project's minimal prerequisite closure
            var prefix = new HashSet<string>(StringComparer.Ordinal) { StartResearchId };
            states.Add(new HashSet<string>(prefix, StringComparer.Ordinal));
            foreach (var id in topoOrder)
            {
                if (id == StartResearchId) continue;
                prefix.Add(id);
                states.Add(new HashSet<string>(prefix, StringComparer.Ordinal));
            }
            foreach (var r in nonStart)
            {
                var closure = new HashSet<string>(StringComparer.Ordinal) { StartResearchId };
                CollectPrereqs(snap, r.Id, closure);
                states.Add(closure);
            }
            return states;
        }

        private static void CollectPrereqs(CatalogSnapshot snap, string id, HashSet<string> closure)
        {
            if (!closure.Add(id)) return;
            if (snap.ResearchById.TryGetValue(id, out var rec))
                foreach (var pre in rec.Prerequisites) CollectPrereqs(snap, pre, closure);
        }

        private static void ComputeClosure(CatalogSnapshot snap, HashSet<string> unlockedResearch, out HashSet<string> availItems, out HashSet<string> availFacs)
        {
            availItems = new HashSet<string>(StringComparer.Ordinal);
            availFacs = new HashSet<string>(StringComparer.Ordinal);

            foreach (var item in snap.Items)
            {
                foreach (var src in item.Sources)
                {
                    if (src.StartsWith("map_", StringComparison.Ordinal) || src == "wild_hunt" || src == "raid_loot")
                        availItems.Add(item.Id);
                    else if (src == "caravan" && (!snap.ResearchById.ContainsKey("res_trade") || unlockedResearch.Contains("res_trade")))
                        availItems.Add(item.Id);
                }
            }

            bool changed = true;
            for (int guard = 0; changed && guard < 64; guard++)
            {
                changed = false;
                foreach (var fac in snap.Facilities)
                {
                    if (availFacs.Contains(fac.Id)) continue;
                    if (!unlockedResearch.Contains(fac.UnlockResearchId)) continue;
                    if (fac.BuildCost.Keys.All(availItems.Contains))
                    {
                        availFacs.Add(fac.Id);
                        changed = true;
                    }
                }
                foreach (var rec in snap.Recipes)
                {
                    if (!unlockedResearch.Contains(rec.UnlockResearchId)) continue;
                    if (!availFacs.Contains(rec.FacilityId)) continue;
                    if (rec.Inputs.Keys.All(availItems.Contains))
                    {
                        foreach (var outId in rec.Outputs.Keys)
                            if (availItems.Add(outId)) changed = true;
                    }
                }
            }
        }

        private static void CheckSingleRecipeMass(FacilityRecipeSO recipe, List<AuditIssue> issues)
        {
            using var recSo = new SerializedObject(recipe);
            double capturedPollution = recSo.FindProperty("capturedPollutionMass")?.doubleValue ?? 0;
            if (capturedPollution > 0) return;

            var inputsProp = recSo.FindProperty("inputs");
            var outputsProp = recSo.FindProperty("outputs");
            var fluidItem = recSo.FindProperty("fluid")?.objectReferenceValue as WorldItemSO;
            int fluidUnits = recSo.FindProperty("fluidUnits")?.intValue ?? 0;

            long inGrams = SumItemAmountsGrams(inputsProp, out int inCount);
            if (fluidItem && fluidUnits > 0)
            {
                inGrams += (long)ReadItemMassGrams(fluidItem) * fluidUnits;
                inCount++;
            }
            long outGrams = SumItemAmountsGrams(outputsProp, out int outCount);
            if (outCount == 0)
            {
                issues.Add(new AuditIssue("mass", AuditSeverity.Error, $"[출력 누락] 레시피 '{recipe.name}'에 출력 아이템이 없습니다.", recipe));
                return;
            }
            // Zero-input extraction recipes are exempt from closed-mass check.
            if (inCount == 0) return;
            if (outGrams > inGrams)
            {
                issues.Add(new AuditIssue("mass", AuditSeverity.Error,
                    $"[질량 초과/복사] 레시피 '{recipe.name}': 입력 {inGrams}g < 출력 {outGrams}g (+{outGrams - inGrams}g 복사!)", recipe));
            }
        }

        private static long SumItemAmountsGrams(SerializedProperty prop, out int count)
        {
            count = 0;
            if (prop == null || !prop.isArray) return 0;
            long sum = 0;
            for (int i = 0; i < prop.arraySize; i++)
            {
                var elem = prop.GetArrayElementAtIndex(i);
                var item = elem.FindPropertyRelative("item")?.objectReferenceValue as WorldItemSO;
                int units = elem.FindPropertyRelative("units")?.intValue ?? 0;
                if (item && units > 0)
                {
                    sum += (long)ReadItemMassGrams(item) * units;
                    count++;
                }
            }
            return sum;
        }

        private static int ReadItemMassGrams(WorldItemSO item)
        {
            using var so = new SerializedObject(item);
            return so.FindProperty("unitMassGrams")?.intValue ?? 0;
        }

        private static string BuildValidatorJson(CatalogSnapshot snap)
        {
            var sb = new StringBuilder(16384);
            sb.Append("{\n  \"research\": [\n");
            for (int i = 0; i < snap.Research.Count; i++)
            {
                var r = snap.Research[i];
                sb.Append("    { \"id\": ").Append(JsonStr(r.Id))
                  .Append(", \"name\": ").Append(JsonStr(r.Name))
                  .Append(", \"tier\": ").Append(r.Id == StartResearchId ? 0 : 1)
                  .Append(", \"prereqs\": [").Append(string.Join(", ", r.Prerequisites.Select(JsonStr))).Append("]")
                  .Append(", \"cost\": ").Append(JsonIntMap(r.SampleCost))
                  .Append(" }").Append(i + 1 < snap.Research.Count ? ",\n" : "\n");
            }

            sb.Append("  ],\n  \"items\": [\n");
            for (int i = 0; i < snap.Items.Count; i++)
            {
                var it = snap.Items[i];
                double massKg = it.UnitMassGrams / 1000.0;
                sb.Append("    { \"id\": ").Append(JsonStr(it.Id))
                  .Append(", \"name\": ").Append(JsonStr(it.Name))
                  .Append(", \"tier\": 1")
                  .Append(", \"mass\": ").Append(massKg.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(", \"sources\": [").Append(string.Join(", ", it.Sources.OrderBy(s => s, StringComparer.Ordinal).Select(JsonStr))).Append("]")
                  .Append(", \"uses\": [").Append(string.Join(", ", it.Uses.OrderBy(s => s, StringComparer.Ordinal).Select(JsonStr))).Append("]")
                  .Append(" }").Append(i + 1 < snap.Items.Count ? ",\n" : "\n");
            }

            sb.Append("  ],\n  \"facilities\": [\n");
            for (int i = 0; i < snap.Facilities.Count; i++)
            {
                var f = snap.Facilities[i];
                sb.Append("    { \"id\": ").Append(JsonStr(f.Id))
                  .Append(", \"name\": ").Append(JsonStr(f.Name))
                  .Append(", \"tier\": 1")
                  .Append(", \"unlock\": ").Append(JsonStr(f.UnlockResearchId))
                  .Append(", \"cost\": ").Append(JsonIntMap(f.BuildCost))
                  .Append(" }").Append(i + 1 < snap.Facilities.Count ? ",\n" : "\n");
            }

            sb.Append("  ],\n  \"recipes\": [\n");
            for (int i = 0; i < snap.Recipes.Count; i++)
            {
                var r = snap.Recipes[i];
                sb.Append("    { \"id\": ").Append(JsonStr(r.Id))
                  .Append(", \"name\": ").Append(JsonStr(r.Name))
                  .Append(", \"kind\": ").Append(JsonStr(r.Kind))
                  .Append(", \"facility\": ").Append(JsonStr(r.FacilityId))
                  .Append(", \"unlock\": ").Append(JsonStr(r.UnlockResearchId))
                  .Append(", \"tier\": 1")
                  .Append(", \"inputs\": ").Append(JsonIntMap(r.Inputs))
                  .Append(", \"outputs\": ").Append(JsonIntMap(r.Outputs))
                  .Append(" }").Append(i + 1 < snap.Recipes.Count ? ",\n" : "\n");
            }

            sb.Append("  ],\n  \"quests\": [\n");
            for (int i = 0; i < snap.Quests.Count; i++)
            {
                var q = snap.Quests[i];
                sb.Append("    { \"id\": ").Append(JsonStr(q.Id))
                  .Append(", \"name\": ").Append(JsonStr(q.Name))
                  .Append(", \"tier\": 1")
                  .Append(", \"requiresFacilities\": [").Append(string.Join(", ", q.RequiredFacilities.Select(JsonStr))).Append("]")
                  .Append(", \"requiresItems\": [").Append(string.Join(", ", q.RequiredItems.Select(JsonStr))).Append("]")
                  .Append(" }").Append(i + 1 < snap.Quests.Count ? ",\n" : "\n");
            }
            sb.Append("  ]\n}");
            return sb.ToString();
        }

        private static string JsonIntMap(Dictionary<string, int> map)
        {
            if (map.Count == 0) return "{}";
            return "{ " + string.Join(", ", map.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{JsonStr(kv.Key)}: {kv.Value}")) + " }";
        }

        private static string JsonStr(string value)
        {
            if (value == null) return "\"\"";
            var sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '<': sb.Append("\\u003C"); break;
                    default: sb.Append(c); break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string EscapeHtml(string s) => (s ?? "")
            .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        private static string ReplaceTagInner(string html, string openTag, string closeTag, string newInner)
        {
            int start = html.IndexOf(openTag, StringComparison.Ordinal);
            if (start < 0) return html;
            int contentStart = start + openTag.Length;
            int end = html.IndexOf(closeTag, contentStart, StringComparison.Ordinal);
            if (end < 0) return html;
            return html.Substring(0, contentStart) + newInner + html.Substring(end);
        }

        private static IEnumerable<Object> ReadObjectArray(SerializedProperty prop)
        {
            if (prop == null || !prop.isArray) yield break;
            for (int i = 0; i < prop.arraySize; i++)
                yield return prop.GetArrayElementAtIndex(i).objectReferenceValue;
        }

        private static void ReadItemAmounts(
            CatalogSnapshot snap,
            SerializedProperty prop,
            Dictionary<string, int> target,
            ScriptableObject owner,
            string context,
            string useTag)
        {
            if (prop == null || !prop.isArray) return;
            for (int i = 0; i < prop.arraySize; i++)
            {
                var elem = prop.GetArrayElementAtIndex(i);
                var item = elem.FindPropertyRelative("item")?.objectReferenceValue as WorldItemSO;
                int units = elem.FindPropertyRelative("units")?.intValue ?? 0;
                if (!item)
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[누락 참조] '{owner.name}'의 {context} 항목 {i}에 아이템이 비어 있습니다.", owner));
                    continue;
                }
                if (!snap.ItemByAsset.TryGetValue(item, out var itemRec))
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 아이템] '{owner.name}'의 {context} '{item.name}'이 카탈로그에 등록되지 않았습니다.", owner));
                    continue;
                }
                if (units <= 0)
                {
                    snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[잘못된 수량] '{owner.name}'의 {context} '{itemRec.Name}' 수량이 {units}입니다.", owner));
                    continue;
                }
                AddAmount(target, itemRec.Id, units);
                if (!string.IsNullOrEmpty(useTag)) itemRec.Uses.Add(useTag);
            }
        }

        private static void ReadMaterialList(
            CatalogSnapshot snap,
            SerializedProperty prop,
            Dictionary<string, int> target,
            ScriptableObject owner,
            string context,
            string useTag)
        {
            ReadItemAmounts(snap, prop, target, owner, context, useTag);
        }

        private static void MarkItemSource(CatalogSnapshot snap, WorldItemSO item, string sourceTag, ScriptableObject owner, string fieldName)
        {
            if (!item) return;
            if (snap.ItemByAsset.TryGetValue(item, out var rec))
                rec.Sources.Add(sourceTag);
            else
                snap.RefErrors.Add(new AuditIssue("dag_refs", AuditSeverity.Error, $"[미등록 공급 아이템] '{owner.name}.{fieldName}'의 '{item.name}'이 카탈로그 items에 없습니다.", owner));
        }

        private static void MarkItemUse(CatalogSnapshot snap, WorldItemSO item, string useTag)
        {
            if (item && snap.ItemByAsset.TryGetValue(item, out var rec))
                rec.Uses.Add(useTag);
        }

        private static void ScanCatalogConsumers(CatalogSnapshot snap, SerializedObject catalogSo, string propertyName, string useTag)
        {
            var prop = catalogSo.FindProperty(propertyName);
            if (prop == null) return;
            var roots = new List<ScriptableObject>();
            if (prop.isArray)
            {
                foreach (var obj in ReadObjectArray(prop))
                    if (obj is ScriptableObject so) roots.Add(so);
            }
            else if (prop.objectReferenceValue is ScriptableObject single)
            {
                roots.Add(single);
            }

            var visited = new HashSet<ScriptableObject>();
            foreach (var root in roots)
                ScanItemsRecursive(snap, root, useTag, visited, depth: 0);
        }

        private static void ScanItemsRecursive(CatalogSnapshot snap, ScriptableObject asset, string useTag, HashSet<ScriptableObject> visited, int depth)
        {
            if (!asset || depth > 3 || !visited.Add(asset)) return;
            using var so = new SerializedObject(asset);
            var it = so.GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference || it.propertyPath == "m_Script") continue;
                var val = it.objectReferenceValue;
                if (val is WorldItemSO item)
                    MarkItemUse(snap, item, useTag);
                else if (val is ScriptableObject nested && WorldContentLibrary.IsWorldType(nested.GetType()) && nested is not WorldContentCatalogSO)
                    ScanItemsRecursive(snap, nested, useTag, visited, depth + 1);
            }
        }

        private static IEnumerable<T> FindReferencedAssets<T>(ScriptableObject asset) where T : ScriptableObject
        {
            var seen = new HashSet<T>();
            using var so = new SerializedObject(asset);
            var it = so.GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is T target && seen.Add(target))
                    yield return target;
            }
        }

        private static void AddAmount(Dictionary<string, int> dict, string id, int units)
        {
            dict[id] = dict.TryGetValue(id, out int existing) ? existing + units : units;
        }

        private static string SafeItemId(WorldItemSO item) { try { return item.Id; } catch { return ""; } }
        private static string SafeFacilityId(FacilityBlueprintSO fac) { try { return fac.Id; } catch { return ""; } }
        private static string SafeResearchId(ResearchProjectSO proj) { try { return proj.Id; } catch { return ""; } }
        private static string SafeTagKey(WorldTagSO tag) { try { return tag.Key; } catch { return ""; } }
    }
}
