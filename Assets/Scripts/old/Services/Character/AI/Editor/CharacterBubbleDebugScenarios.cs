using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

public static class CharacterBubbleDebugScenarios
{
    public static void SynchronizeAndVerifyForBatch()
    {
        CharacterNarrativeLocalizationAssetBuilder.Synchronize();
        LocalizationSettings.InitializationOperation.WaitForCompletion();
        var previous = LocalizationSettings.SelectedLocale;
        var text = new CharacterNarrativeTextQuery();
        var output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
        if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("Owned output required.");
        Directory.CreateDirectory(output);
        var checks = new List<string>();
        try
        {
            var collection = LocalizationEditorSettings.GetStringTableCollection(CharacterNarrativeTextQuery.TableName);
            var keys = collection.SharedData.Entries.Where(e => e.Key.StartsWith("Bubble.", StringComparison.Ordinal)).Select(e => e.Key).ToArray();
            foreach (string locale in new[] { "ko", "en" })
            {
                LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.Locales.Single(l => l.Identifier.Code == locale);
                foreach (string key in keys)
                {
                    var variants = text.GetVariants(key);
                    Require(variants.Count(v => !v.Contains("{target}")) >= 4, key + " needs four independent variants");
                    foreach (string variant in variants)
                    {
                        string rendered = variant.Replace("{target}", locale == "ko" ? "제분소" : "Mill");
                        Require(rendered.Length <= CharacterBubbleTemplateBank.MaxCharacters
                            && !rendered.Contains("{") && !rendered.Contains("<"), key + " length/placeholder");
                    }
                }
                var activity = Event(CharacterActivityKinds.Work, CharacterActivityOutcomes.Completed, "work:craft", "제분소");
                var bank = new CharacterBubbleTemplateBank(text);
                var recent = new Queue<string>();
                for (int i = 0; i < 30; i++)
                {
                    Require(bank.TryBuildLine(activity, 50, 1, CharacterBreakdownKind.None, out string line), "selection exhausted");
                    Require(!recent.Contains(line), "recent repetition");
                    recent.Enqueue(line); if (recent.Count > 3) recent.Dequeue();
                }
                checks.Add(locale + ": authored catalog, bounds, names and last-three repetition");
            }
            LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.Locales.Single(l => l.Identifier.Code == "ko");
            var completed = Event(CharacterActivityKinds.Work, CharacterActivityOutcomes.Completed, "work:craft", "제분소");
            string original = JsonUtility.ToJson(completed);
            var named = new CharacterBubbleTemplateBank(text, 4);
            Require(named.TryBuildLine(completed, 50, 1, CharacterBreakdownKind.None, out string namedLine)
                && namedLine.Contains("제분소"), "authored target insertion");
            foreach (string invalidName in new[] { new string('가', 80), "<size=99>이름</size>", "{target}", "\n줄바꿈" })
            {
                var a = Event(CharacterActivityKinds.Work, CharacterActivityOutcomes.Completed, "work:craft", invalidName);
                Require(new CharacterBubbleTemplateBank(text, 4).TryBuildLine(a, 50, 1, CharacterBreakdownKind.None, out string line)
                    && line.Length <= 24 && !line.Contains(invalidName), "unsafe target rejected");
            }
            Require(CharacterBubbleTemplateBank.ResolveKey(completed, 20, 1, CharacterBreakdownKind.None) == "WorkDone.Low", "low mood");
            Require(CharacterBubbleTemplateBank.ResolveKey(completed, 90, 1, CharacterBreakdownKind.None) == "WorkDone.High", "high mood");
            var failed = Event(CharacterActivityKinds.Work, CharacterActivityOutcomes.Failed, "work:craft");
            Require(CharacterBubbleTemplateBank.ResolveKey(failed, 90, .7f, CharacterBreakdownKind.None) == "Blocked.Impatient", "failure/personality precedes mood");
            Require(CharacterBubbleTemplateBank.ResolveKey(failed, 90, 1, CharacterBreakdownKind.None) == "Blocked", "patient failure");
            var care = Event(CharacterActivityKinds.Health, CharacterActivityOutcomes.Started, "survival:self-care");
            Require(CharacterBubbleTemplateBank.ResolveKey(care, 70, 1, CharacterBreakdownKind.None) == "SelfCare", "controlled care");
            Require(CharacterBubbleTemplateBank.ResolveKey(care, 70, 1, CharacterBreakdownKind.DesperateEat) == "Breakdown.Eat", "loss of control");
            var meal = Event(CharacterActivityKinds.Health, CharacterActivityOutcomes.Completed, "survival:field-meal");
            Require(CharacterBubbleTemplateBank.ResolveKey(meal, 50, 1, CharacterBreakdownKind.None) == "Ate", "real primitive meal");
            var dead = Event(CharacterActivityKinds.Health, CharacterActivityOutcomes.Defeated, "health:death");
            Require(!named.TryBuildLine(dead, 50, 1, CharacterBreakdownKind.None, out _), "no speech after death");
            Require(!named.TryBuildLine(CharacterActivityEvent.FreeText("hidden from bubbles"), 50, 1, CharacterBreakdownKind.None, out _), "eligibility");
            Require(JsonUtility.ToJson(completed) == original, "activity immutable");
            checks.Add("outcome, mood, patience, emergency care/breakdown, death, eligibility and immutable fact");
            var timer = Stopwatch.StartNew();
            var measured = new CharacterBubbleTemplateBank(text);
            for (int i = 0; i < 1000; i++)
                Require(measured.TryBuildLine(completed, 50, 1, CharacterBreakdownKind.None, out _), "measured selection");
            timer.Stop();
            File.WriteAllText(Path.Combine(output, "authored-bubble-regression.json"), JsonConvert.SerializeObject(new {
                passed = true, keys = keys.Length, checks, selections = 1000,
                totalSelectionMs = timer.Elapsed.TotalMilliseconds,
                scope = "Localized authored selection regression; rendered gameplay and zero native bubble requests require Player evidence."
            }, Formatting.Indented));
            UnityEngine.Debug.Log("AUTHORED_BUBBLE_REGRESSION=PASS");
        }
        finally { LocalizationSettings.SelectedLocale = previous; }
    }
    private static CharacterActivityEvent Event(string kind, string outcome, string action, string target = "") =>
        CharacterActivityEvent.Create(kind, outcome, "original committed event", actionId: action, targetName: target, bubbleEligible: true);
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
