#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

/// <summary>Focused UI callback verification. The batch owner controls Unity execution.</summary>
public static class UiRefreshOptimizationVerification
{
    public static string RunForBatch()
    {
        GameObject root = new GameObject("UiRefreshOptimizationVerification", typeof(RectTransform));
        root.SetActive(false);
        try
        {
            P0FeatureSurfacePanel panel = root.AddComponent<P0FeatureSurfacePanel>();
            SurfaceProbe probe = new SurfaceProbe();
            panel.SetTabId(TabId.Buildings);
            panel.Construct(TMPKoreanFontEditorResolver.CreateService(), probe);
            root.SetActive(true);
            panel.Refresh();

            int before = probe.PresentCount;
            int commands = 0;
            probe.Primary = view =>
            {
                commands++;
                probe.Value = "updated";
                view.ShowFeedback("command accepted");
                view.RequestRefresh();
                panel.Refresh();
                view.RequestRefresh();
                Require(probe.PresentCount == before, "Rebuild ran inside the command.");
            };
            FindButton(root, "Primary").onClick.Invoke();
            Require(commands == 1 && probe.PresentCount == before + 1,
                "One command did not produce exactly one rebuild.");
            Require(HasText(root, "updated") && HasText(root, "command accepted"),
                "Latest model or success feedback was lost.");

            before = probe.PresentCount;
            probe.Primary = view => view.ShowFeedback("command rejected");
            FindButton(root, "Primary").onClick.Invoke();
            Require(probe.PresentCount == before + 1 && HasText(root, "command rejected"),
                "A rejected command without its own refresh lost its feedback.");

            before = probe.PresentCount;
            probe.Secondary = view =>
            {
                commands++;
                probe.Value = "nested result";
                view.RequestRefresh();
            };
            probe.Primary = view =>
            {
                commands++;
                FindButton(root, "Secondary").onClick.Invoke();
                Require(probe.PresentCount == before, "Nested action rebuilt before the outer action ended.");
                view.ShowFeedback("outer completed");
            };
            FindButton(root, "Primary").onClick.Invoke();
            Require(commands == 3 && probe.PresentCount == before + 1,
                "Nested callbacks were dropped or rebuilt more than once.");
            Require(HasText(root, "nested result") && HasText(root, "outer completed"),
                "Nested state or final outer feedback was not rendered.");

            InvalidOperationException expected = new InvalidOperationException("Expected command failure");
            before = probe.PresentCount;
            probe.Primary = _ => throw expected;
            RequireSameException(() => FindButton(root, "Primary").onClick.Invoke(), expected);
            Require(probe.PresentCount == before, "A command throwing before a request rebuilt unexpectedly.");
            ((IFeatureSurfaceView)panel).RequestRefresh();
            Require(probe.PresentCount == before + 1, "Action depth was not restored after an exception.");

            before = probe.PresentCount;
            probe.Primary = view =>
            {
                probe.Value = "requested before failure";
                view.RequestRefresh();
                throw expected;
            };
            RequireSameException(() => FindButton(root, "Primary").onClick.Invoke(), expected);
            Require(probe.PresentCount == before + 1 && HasText(root, "requested before failure"),
                "An explicit refresh request was lost on command failure.");
            probe.Primary = view => view.ShowFeedback("recovered");
            FindButton(root, "Primary").onClick.Invoke();
            Require(probe.PresentCount == before + 2 && HasText(root, "recovered"),
                "The next click did not recover after command failure.");

            return "D01: real Button callbacks; one rebuild; feedback; nested actions; exception recovery";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Uses the initialized live view and two existing actors. Start with the popup closed.
    /// Exercises generated button callbacks and the same public refresh methods called by Update;
    /// this does not claim natural pointer input, frame timing, or GPU verification.
    /// </summary>
    public static string VerifySummary(
        CharacterSummaryInfo summary,
        CharacterActor firstActor,
        CharacterActor secondActor)
    {
        Require(summary != null && summary.UI != null, "An injected summary with its UI root is required.");
        Require(firstActor != null && secondActor != null && firstActor != secondActor,
            "Two distinct initialized actors are required.");
        Require(!summary.UI.activeSelf, "Run the live summary fixture with the popup initially closed.");
        TMP_Text[] oldTexts = summary.UI.GetComponentsInChildren<TMP_Text>(true);
        string[] oldValues = oldTexts.Select(text => text.text).ToArray();
        UnityEngine.UI.Slider[] oldSliders = summary.UI.GetComponentsInChildren<UnityEngine.UI.Slider>(true);
        float[] oldSliderValues = oldSliders.Select(slider => slider.value).ToArray();
        UnityEngine.UI.Selectable[] oldSelectables = summary.UI.GetComponentsInChildren<UnityEngine.UI.Selectable>(true);
        bool[] oldInteractable = oldSelectables.Select(selectable => selectable.interactable).ToArray();
        UnityEngine.UI.Graphic[] oldGraphics = summary.UI.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
        Color[] oldColors = oldGraphics.Select(graphic => graphic.color).ToArray();
        Transform oldContent = summary.UI.transform.Find("CharacterSummaryGeneratedView/Content");
        Dictionary<GameObject, bool> oldTabs = new Dictionary<GameObject, bool>();
        if (oldContent != null)
        {
            foreach (Transform child in oldContent)
                oldTabs.Add(child.gameObject, child.gameObject.activeSelf);
        }

        try
        {
            summary.OnTriggerEvent(new InfoFeedEvent(firstActor));
            VerifyTab(summary, "Health", "HealthContentViewport/HealthSummaryText", summary.RefreshHealthDetails);
            VerifyTab(summary, "Combat", "CombatContentViewport/CombatSummaryText", summary.RefreshCombatDetails);
            VerifyTab(summary, "Growth", "GrowthList/ProgressionSummaryText", summary.RefreshProgression);
            VerifyTab(summary, "Mood", "MoodFactorsViewport/MoodFactorsText", summary.RefreshMoodDetails);
            VerifyTab(summary, "Records", "RecordsContentViewport/CharacterLogText", summary.RefreshLogText);

            UnityEngine.UI.Button aiTab = SummaryTab(summary, "Ai");
            string aiResult;
            if (aiTab.gameObject.activeSelf)
            {
                VerifyTab(summary, "Ai", "AiContentViewport/AiSummaryText", summary.RefreshAiDetails);
                aiResult = "developer AI visible/hidden";
            }
            else
            {
                TMP_Text ai = SummaryText(summary, "Ai", "AiContentViewport/AiSummaryText");
                ai.text = "qa:hidden-ai";
                summary.RefreshAiDetails();
                aiTab.onClick.Invoke();
                Require(ai.text == "qa:hidden-ai" && SummaryContent(summary, "Status").activeSelf,
                    "Developer-disabled AI tab queried or bypassed the status fallback.");
                aiResult = "developer AI access denied";
            }

            // Rebinding to a different actor must leave hidden tab text untouched until entry.
            TMP_Text health = SummaryText(summary, "Health", "HealthContentViewport/HealthSummaryText");
            TMP_Text population = SummaryText(summary, "Population", "PopulationViewport/PopulationSummaryText");
            SummaryTab(summary, "Health").onClick.Invoke();
            health.text = "qa:previous-actor-hidden";
            population.text = "qa:hidden-population";
            summary.OnTriggerEvent(new InfoFeedEvent(secondActor));
            Require(SummaryContent(summary, "Status").activeSelf
                    && !SummaryContent(summary, "Health").activeSelf
                    && health.text == "qa:previous-actor-hidden",
                "Actor rebind eagerly rebuilt a hidden health tab or lost the initial status tab.");
            string secondName = secondActor.GetComponent<CharacterIdentity>()?.DisplayName;
            Require(summary.ObjectName.text == (string.IsNullOrWhiteSpace(secondName) ? secondActor.name : secondName),
                "Actor rebind did not update the common header.");
            SummaryTab(summary, "Health").onClick.Invoke();
            Require(health.text != "qa:previous-actor-hidden" && !string.IsNullOrWhiteSpace(health.text),
                "Tab entry after actor rebind retained the previous actor's text.");
            Require(population.text == "qa:hidden-population", "Actor rebind refreshed hidden population details.");
            SummaryTab(summary, "Population").onClick.Invoke();
            Require(population.text != "qa:hidden-population" && !string.IsNullOrWhiteSpace(population.text),
                "Population tab entry did not refresh the current actor.");

            summary.RequestClose();
            health.text = "qa:closed";
            summary.RefreshHealthDetails();
            summary.RefreshCombatDetails();
            summary.RefreshAiDetails();
            Require(health.text == "qa:closed", "A closed summary refreshed its bound text.");
            summary.OnTriggerEvent(new InfoFeedEvent(firstActor));
            SummaryTab(summary, "Health").onClick.Invoke();
            Require(health.text != "qa:closed", "Reopening did not refresh the selected actor.");

            return "D03: generated tab callbacks; hidden/visible/closed; actor rebind/reopen; " + aiResult;
        }
        finally
        {
            summary.RequestClose();
            foreach (KeyValuePair<GameObject, bool> tab in oldTabs)
                if (tab.Key != null) tab.Key.SetActive(tab.Value);
            GameObject previouslySelected = oldTabs.FirstOrDefault(tab => tab.Value).Key;
            if (previouslySelected != null)
            {
                string tabName = previouslySelected.name.Replace("Content", string.Empty);
                SummaryTab(summary, tabName).onClick.Invoke();
            }
            for (int i = 0; i < oldTexts.Length; i++)
                if (oldTexts[i] != null) oldTexts[i].text = oldValues[i];
            for (int i = 0; i < oldSliders.Length; i++)
                if (oldSliders[i] != null) oldSliders[i].SetValueWithoutNotify(oldSliderValues[i]);
            for (int i = 0; i < oldSelectables.Length; i++)
                if (oldSelectables[i] != null) oldSelectables[i].interactable = oldInteractable[i];
            for (int i = 0; i < oldGraphics.Length; i++)
                if (oldGraphics[i] != null) oldGraphics[i].color = oldColors[i];
        }
    }

    /// <summary>
    /// Compares full and selected projections in one synchronous call, then uses the generated
    /// detail buttons. Requires an initialized closed summary and no other open popup.
    /// Returned trace counts describe the supplied actors; this does not measure allocations or rendering.
    /// </summary>
    public static string VerifyDetailedStats(
        ICharacterDetailedStatsRuntime runtime,
        CharacterSummaryInfo summary,
        CharacterActor firstActor,
        CharacterActor secondActor)
    {
        Require(runtime != null, "An injected detailed stats runtime is required.");
        Require(summary != null && summary.UI != null && !summary.UI.activeSelf,
            "An initialized summary with its popup closed is required.");
        Require(firstActor != null && secondActor != null && firstActor != secondActor,
            "Two distinct initialized actors are required.");
        Transform overlay = summary.UI.transform.Find("DetailedOverlay");
        Require(overlay != null && !overlay.gameObject.activeSelf,
            "The generated detailed overlay must already exist and be closed.");

        CharacterDetailedStatsSnapshot first = VerifyDetailedProjection(runtime, firstActor,
            out int firstRows, out int firstTraces);
        CharacterDetailedStatsSnapshot second = VerifyDetailedProjection(runtime, secondActor,
            out int secondRows, out int secondTraces);
        CharacterDetailedStatsSnapshot empty = runtime.GetSnapshot(null);
        foreach (CharacterDetailedStatsTab tab in Enum.GetValues(typeof(CharacterDetailedStatsTab)))
        {
            CharacterDetailedStatsSnapshot selectedEmpty = runtime.GetSnapshot(null, tab);
            RequireSameDetailedHeader(empty, selectedEmpty);
            Require(selectedEmpty.GetRows(tab).Count == 0, "A null actor produced detailed rows.");
        }
        foreach (int invalid in new[] { -1, 7 })
        {
            bool rejected = false;
            try { runtime.GetSnapshot(firstActor, (CharacterDetailedStatsTab)invalid); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Require(rejected, "An unknown detailed tab was accepted.");
        }

        Action restore = CaptureClosedSummaryView(summary);
        try
        {
            summary.OnTriggerEvent(new InfoFeedEvent(firstActor));
            FindButton(summary.UI, "DetailedStatsButton").onClick.Invoke();
            Require(overlay.gameObject.activeInHierarchy, "The detailed entry callback did not open the overlay.");
            RequireDetailedView(overlay, first, CharacterDetailedStatsTab.Summary);
            foreach (CharacterDetailedStatsTab tab in Enum.GetValues(typeof(CharacterDetailedStatsTab)))
            {
                FindButton(overlay.gameObject, "DetailedTab_" + tab).onClick.Invoke();
                RequireDetailedView(overlay, first, tab);
            }

            TMP_Text content = overlay.Find("DetailedViewport/DetailedStatsText").GetComponent<TMP_Text>();
            FindButton(overlay.gameObject, "DetailedClose").onClick.Invoke();
            Require(!overlay.gameObject.activeSelf, "The detailed close callback left the overlay open.");
            content.text = "qa:closed-detailed";
            summary.ShowDetailedStatsTab(CharacterDetailedStatsTab.Modifiers);
            Require(content.text == "qa:closed-detailed", "A closed detailed overlay refreshed its text.");
            FindButton(summary.UI, "DetailedStatsButton").onClick.Invoke();
            RequireDetailedView(overlay, first, CharacterDetailedStatsTab.Summary);

            content.text = "qa:previous-detailed-actor";
            summary.OnTriggerEvent(new InfoFeedEvent(secondActor));
            Require(!overlay.gameObject.activeSelf && content.text == "qa:previous-detailed-actor",
                "Actor rebind rebuilt or left open the previous detailed view.");
            FindButton(summary.UI, "DetailedStatsButton").onClick.Invoke();
            RequireDetailedView(overlay, second, CharacterDetailedStatsTab.Summary);
            FindButton(overlay.gameObject, "DetailedTab_Modifiers").onClick.Invoke();
            RequireDetailedView(overlay, second, CharacterDetailedStatsTab.Modifiers);

            summary.RequestClose();
            Require(!summary.UI.activeSelf && !overlay.gameObject.activeSelf,
                "Closing the summary left its detailed overlay active.");
            summary.OnTriggerEvent(new InfoFeedEvent(firstActor));
            FindButton(summary.UI, "DetailedStatsButton").onClick.Invoke();
            RequireDetailedView(overlay, first, CharacterDetailedStatsTab.Summary);
            return $"D04: 2 actors; 7 tabs; {firstRows + secondRows} compared rows; "
                + $"{firstTraces + secondTraces} effect trace rows; independent snapshots; "
                + "generated tab/close/reopen callbacks; actor rebind; null/invalid input";
        }
        finally
        {
            try { summary.RequestClose(); }
            finally { restore(); }
        }
    }

    private static CharacterDetailedStatsSnapshot VerifyDetailedProjection(
        ICharacterDetailedStatsRuntime runtime,
        CharacterActor actor,
        out int comparedRows,
        out int effectTraceRows)
    {
        CharacterDetailedStatsTab[] tabs =
            (CharacterDetailedStatsTab[])Enum.GetValues(typeof(CharacterDetailedStatsTab));
        Dictionary<CharacterDetailedStatsTab, CharacterDetailedStatsSnapshot> selectedByTab = new();
        // Do not warm every builder through the full API before exercising the selected API.
        // Reverse order also catches a dependency on the full snapshot's cross-tab build order.
        for (int i = tabs.Length - 1; i >= 0; i--)
            selectedByTab.Add(tabs[i], runtime.GetSnapshot(actor, tabs[i]));
        CharacterDetailedStatsSnapshot full = runtime.GetSnapshot(actor);
        comparedRows = 0;
        effectTraceRows = 0;
        foreach (CharacterDetailedStatsTab tab in tabs)
        {
            CharacterDetailedStatsSnapshot selected = selectedByTab[tab];
            RequireSameDetailedHeader(full, selected);
            IReadOnlyList<CharacterDetailedStatRow> expected = full.GetRows(tab);
            IReadOnlyList<CharacterDetailedStatRow> actual = selected.GetRows(tab);
            RequireSameDetailedRows(expected, actual, tab);
            comparedRows += actual.Count;
            effectTraceRows += actual.Count(row => row.Id.StartsWith("gameplay-effect:", StringComparison.Ordinal));
            foreach (CharacterDetailedStatsTab hidden in Enum.GetValues(typeof(CharacterDetailedStatsTab)))
                if (hidden != tab)
                    Require(selected.GetRows(hidden).Count == 0, "A selected snapshot contains hidden tab rows.");
            for (int i = 0; i < actual.Count; i++)
                Require(!ReferenceEquals(expected[i], actual[i]), "Separate detailed snapshots share a mutable row.");
            if (actual.Count > 0)
            {
                string original = expected[0].Detail;
                actual[0].Detail = "qa:owned-detailed-row";
                Require(expected[0].Detail == original, "Mutating a selected snapshot changed the full snapshot.");
                RequireSameDetailedRows(expected, runtime.GetSnapshot(actor, tab).GetRows(tab), tab);
            }
        }
        return full;
    }

    private static void RequireSameDetailedHeader(
        CharacterDetailedStatsSnapshot expected,
        CharacterDetailedStatsSnapshot actual) =>
        Require(expected.CharacterId == actual.CharacterId && expected.DisplayName == actual.DisplayName
                && expected.Species == actual.Species && expected.OwnsDetails == actual.OwnsDetails,
            "Selected and full detailed snapshot metadata differ.");

    private static void RequireSameDetailedRows(
        IReadOnlyList<CharacterDetailedStatRow> expected,
        IReadOnlyList<CharacterDetailedStatRow> actual,
        CharacterDetailedStatsTab tab)
    {
        Require(expected.Count == actual.Count, tab + " row count differs from the full snapshot.");
        for (int i = 0; i < expected.Count; i++)
        {
            CharacterDetailedStatRow left = expected[i];
            CharacterDetailedStatRow right = actual[i];
            Require(left.Id == right.Id && left.Label == right.Label && left.Value == right.Value
                    && left.Detail == right.Detail && left.Severity == right.Severity
                    && left.IsRedacted == right.IsRedacted,
                $"{tab} row {i} differs in value, order, trace, severity, or redaction.");
        }
    }

    private static void RequireDetailedView(
        Transform overlay,
        CharacterDetailedStatsSnapshot snapshot,
        CharacterDetailedStatsTab tab)
    {
        TMP_Text title = overlay.Find("DetailedHeader/DetailedTitle").GetComponent<TMP_Text>();
        TMP_Text content = overlay.Find("DetailedViewport/DetailedStatsText").GetComponent<TMP_Text>();
        Require(title.text == $"{snapshot.DisplayName} · {CharacterDetailedStatsRuntime.TabLabel(tab)}",
            "The detailed callback used the wrong actor or tab.");
        Require(!string.IsNullOrWhiteSpace(content.text), "The detailed view lost its rows or empty-state text.");
        foreach (CharacterDetailedStatRow row in snapshot.GetRows(tab))
        {
            Require(content.text.Contains("<b>" + row.Label + "</b>  " + row.Value),
                "The detailed view lost a projected label/value.");
            if (!string.IsNullOrWhiteSpace(row.Detail))
                Require(content.text.Contains(row.Detail), "The detailed view lost a projected explanation/trace.");
        }
    }

    private static Action CaptureClosedSummaryView(CharacterSummaryInfo summary)
    {
        Transform[] objects = summary.UI.GetComponentsInChildren<Transform>(true);
        bool[] active = objects.Select(value => value.gameObject.activeSelf).ToArray();
        int[] siblingIndices = objects.Select(value => value.GetSiblingIndex()).ToArray();
        TMP_Text[] texts = summary.UI.GetComponentsInChildren<TMP_Text>(true);
        string[] values = texts.Select(value => value.text).ToArray();
        UnityEngine.UI.Slider[] sliders = summary.UI.GetComponentsInChildren<UnityEngine.UI.Slider>(true);
        float[] sliderValues = sliders.Select(value => value.value).ToArray();
        UnityEngine.UI.Selectable[] selectables = summary.UI.GetComponentsInChildren<UnityEngine.UI.Selectable>(true);
        bool[] interactable = selectables.Select(value => value.interactable).ToArray();
        UnityEngine.UI.Graphic[] graphics = summary.UI.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
        Color[] colors = graphics.Select(value => value.color).ToArray();
        bool[] raycasts = graphics.Select(value => value.raycastTarget).ToArray();
        return () =>
        {
            for (int i = 0; i < objects.Length; i++)
                if (objects[i] != null)
                {
                    objects[i].gameObject.SetActive(active[i]);
                    objects[i].SetSiblingIndex(siblingIndices[i]);
                }
            for (int i = 0; i < texts.Length; i++)
                if (texts[i] != null) texts[i].text = values[i];
            for (int i = 0; i < sliders.Length; i++)
                if (sliders[i] != null) sliders[i].SetValueWithoutNotify(sliderValues[i]);
            for (int i = 0; i < selectables.Length; i++)
                if (selectables[i] != null) selectables[i].interactable = interactable[i];
            for (int i = 0; i < graphics.Length; i++)
                if (graphics[i] != null)
                {
                    graphics[i].color = colors[i];
                    graphics[i].raycastTarget = raycasts[i];
                }
        };
    }

    private static void VerifyTab(CharacterSummaryInfo summary, string tab, string textPath, Action refresh)
    {
        SummaryTab(summary, "Status").onClick.Invoke();
        TMP_Text text = SummaryText(summary, tab, textPath);
        string sentinel = "qa:hidden:" + tab;
        text.text = sentinel;
        refresh();
        Require(text.text == sentinel, tab + " refreshed while hidden.");
        SummaryTab(summary, tab).onClick.Invoke();
        Require(text.gameObject.activeInHierarchy && text.text != sentinel
                && !string.IsNullOrWhiteSpace(text.text),
            tab + " did not refresh on the generated tab callback.");
        text.text = sentinel;
        refresh();
        Require(text.text != sentinel && !string.IsNullOrWhiteSpace(text.text),
            tab + " did not refresh the visible current state.");
    }

    private static UnityEngine.UI.Button SummaryTab(CharacterSummaryInfo summary, string tab) =>
        summary.UI.transform.Find("CharacterSummaryGeneratedView/TabBar/" + tab + "Tab")
            .GetComponent<UnityEngine.UI.Button>();

    private static GameObject SummaryContent(CharacterSummaryInfo summary, string tab) =>
        summary.UI.transform.Find("CharacterSummaryGeneratedView/Content/" + tab + "Content").gameObject;

    private static TMP_Text SummaryText(CharacterSummaryInfo summary, string tab, string relativePath) =>
        SummaryContent(summary, tab).transform.Find(relativePath).GetComponent<TMP_Text>();

    private static UnityEngine.UI.Button FindButton(GameObject root, string name) =>
        root.GetComponentsInChildren<UnityEngine.UI.Button>(true)
            .Single(button => button.name == name && button.gameObject.activeInHierarchy);

    private static bool HasText(GameObject root, string value) =>
        root.GetComponentsInChildren<TMP_Text>(true)
            .Any(text => text.gameObject.activeInHierarchy && text.text == value);

    private static void RequireSameException(Action action, Exception expected)
    {
        try { action(); }
        catch (Exception actual)
        {
            Require(ReferenceEquals(actual, expected), "The command exception was replaced.");
            return;
        }
        throw new InvalidOperationException("The command exception was swallowed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class SurfaceProbe : IFeatureSurfaceTabPresenterRegistry, IFeatureSurfaceTabPresenter
    {
        public int PresentCount;
        public string Value = "initial";
        public Action<IFeatureSurfaceView> Primary;
        public Action<IFeatureSurfaceView> Secondary;
        public TabId Id => TabId.Buildings;

        public bool TryGet(TabId id, out IFeatureSurfaceTabPresenter presenter)
        {
            presenter = this;
            return id == Id;
        }

        public void Present(IFeatureSurfaceView view)
        {
            PresentCount++;
            view.AddLabel(Value, 16f, 40f);
            view.AddDataCard("Primary", "Primary", "", "Execute", () => Primary?.Invoke(view), 86f);
            view.AddDataCard("Secondary", "Secondary", "", "Execute", () => Secondary?.Invoke(view), 86f);
        }
    }
}
#endif
