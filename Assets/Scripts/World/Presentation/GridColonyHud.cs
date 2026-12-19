using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Displays existing world queries; selection is delegated to the shared map selection path.
    internal sealed class GridColonyHud : IDisposable
    {
        private sealed class ResidentCard
        {
            internal Button Button;
            internal VisualElement Portrait, Mood;
            internal CharacterDrawPlan Plan;
            internal int Percent = -1;
        }
        private readonly GridWorldBehaviour host;
        private readonly VisualElement root, roster;
        internal ColonyStockPanel Stock { get; }
        private readonly Label calendarDate, calendarTime, weatherLabel, temperature;
        private readonly VisualElement calendarPanel, weatherIcon;
        private readonly DemoObjectiveHud objective;
        private long shownMinute = -1;
        private DungeonStory.World.Runtime.GridWorld calendarWorld;
        private readonly Action<string> select, follow;
        private readonly Func<string, string, bool> hasPart;
        private readonly CharacterAppearanceComposer appearance;
        private readonly GridEventNotifications events;
        private readonly GridExplorationNotifications explorationNotifications;
        private readonly GridFirstRaidNotification firstRaidNotification;
        private readonly GridDungeonAccessNotification dungeonAccessNotification;
        private readonly Dictionary<string, ResidentCard> cards = new(StringComparer.Ordinal);
        private readonly HashSet<string> present = new(StringComparer.Ordinal);
        private readonly List<string> removed = new();
        private DungeonStory.World.Runtime.GridWorld shownWorld;
        private float nextRefresh;
        private string shownSelection;

        internal bool IsEventOpen => events.IsOpen;
        internal GridColonyHud(GridWorldBehaviour host, VisualElement document, Action<string> select, Action<string> follow, Action prepareEventPopup, Action<string> inspectHealth, Action inspectCore, Func<bool> canOpenStock)
        {
            this.host = host; this.select = select; this.follow = follow; hasPart = HasPart;
            root = document.Q("colony-hud"); roster = root.Q("colonist-cards");
            Stock = new ColonyStockPanel(host, document, canOpenStock);
            calendarPanel = document.Q("calendar-clock-row");
            calendarDate = calendarPanel.Q<Label>("calendar-date");
            calendarTime = calendarPanel.Q<Label>("calendar-clock");
            weatherLabel = calendarPanel.Q<Label>("calendar-weather");
            temperature = calendarPanel.Q<Label>("calendar-temperature");
            weatherIcon = WithIcon(weatherLabel, "sun", 16);
            WithIcon(temperature, "temperature", 16);
            objective = new DemoObjectiveHud(root, inspectCore);
            events = new GridEventNotifications(host, document, root.Q<ScrollView>("event-notifications"), prepareEventPopup, inspectHealth);
            explorationNotifications=new GridExplorationNotifications(host,root.Q<ScrollView>("event-notifications"));
            firstRaidNotification = new GridFirstRaidNotification(host, root.Q<ScrollView>("event-notifications"));
            dungeonAccessNotification=new GridDungeonAccessNotification(host,root.Q<ScrollView>("event-notifications"));
            appearance = new CharacterAppearanceComposer(host.Definition.CharacterAppearance);
        }

        private static VisualElement Wrap(Label label)
        {
            var parent = label.parent;
            var row = new VisualElement { name = label.name + "-row", pickingMode = PickingMode.Ignore };
            parent.Insert(parent.IndexOf(label), row);
            row.Add(label);
            return row;
        }

        internal static VisualElement WithIcon(Label label, string key, int size)
        {
            var row = Wrap(label);
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            var icon = HudIcons.Image(key, size);
            icon.style.marginRight = 4;
            row.Insert(0, icon);
            return icon;
        }

        internal static void Unwrap(Label label)
        {
            var row = label.parent;
            if (row?.parent == null || row.name != label.name + "-row") return;
            row.parent.Insert(row.parent.IndexOf(row), label);
            row.RemoveFromHierarchy();
        }

        internal void Refresh(string selected, DemoScenarioSO scenario)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var hudTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.ColonyHud);
#endif
            bool playHud = root.parent.ClassListContains("play-hud");
            var time = host.World == null ? default : host.World.Calendar;
            calendarPanel.style.display = playHud && time.Enabled ? DisplayStyle.Flex : DisplayStyle.None;
            if (time.Enabled && (shownMinute != time.Minute || calendarWorld != host.World))
            {
                calendarWorld = host.World; shownMinute = time.Minute;
                var weather = host.World.Weather;
                HudIcons.SetImage(weatherIcon, weather.Kind == WeatherKind.Snow ? "snow" : weather.Kind == WeatherKind.Rain ? "rain" : "sun");
                calendarDate.text = $"{time.Year}년 {time.SeasonName} {time.Day}일";
                calendarTime.text = $"{time.Hour:00}:{time.MinuteOfHour:00}";
                weatherLabel.text = weather.DisplayName;
                temperature.text = $"{time.OutdoorTemperature:0.#}°C";
            }
            bool visible = host.HomePresentationVisible && playHud;
            root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible || host.World == null) { Stock.Close(); return; }
            if (shownSelection != selected)
            {
                if (shownSelection != null && cards.TryGetValue(shownSelection, out var oldCard)) oldCard.Button.RemoveFromClassList("resident-selected");
                if (selected != null && cards.TryGetValue(selected, out var newCard)) newCard.Button.AddToClassList("resident-selected");
                shownSelection = selected;
            }
            if (Time.unscaledTime < nextRefresh && ReferenceEquals(shownWorld, host.World)) return;
            nextRefresh = Time.unscaledTime + .5f;
            if (!ReferenceEquals(shownWorld, host.World))
            {
                appearance.Reset();
                shownWorld = host.World; cards.Clear(); roster.Clear();
            }
            events.Refresh();
            explorationNotifications.Refresh();
            if (firstRaidNotification.Refresh()) events.PlayChime();
            if (dungeonAccessNotification.Refresh()) events.PlayChime();
            present.Clear();
            foreach (var person in host.World.Construction.Workforce.WorkerSnapshots)
            {
                if (!host.World.Residents.TryRead(person.Id, out var state)) continue;
                string id = person.Id; present.Add(id);
                string displayName = host.World.CharacterDisplayName(id);
                if (!cards.TryGetValue(id, out var card))
                {
                    card = new ResidentCard { Button = new Button(() => select(id)) { name = "colonist-" + id, tooltip = displayName } };
                    card.Button.AddToClassList("colonist-card");
                    card.Button.RegisterCallback<ClickEvent>(evt => { if (evt.button == 0 && evt.clickCount == 2) follow(id); });
                    card.Portrait = new VisualElement(); card.Portrait.AddToClassList("colonist-portrait"); card.Button.Add(card.Portrait);
                    var caption = new Label(displayName) { enableRichText = false }; caption.AddToClassList("colonist-name"); caption.AddToClassList("character-name-resident"); card.Button.Add(caption);
                    var track = new VisualElement(); track.AddToClassList("colonist-mood-track");
                    card.Mood = new VisualElement(); card.Mood.AddToClassList("colonist-mood"); track.Add(card.Mood); card.Button.Add(track);
                    cards.Add(id, card); roster.Add(card.Button);
                    card.Button.EnableInClassList("resident-selected", selected == id);
                }
                host.World.Appearance.TryRead(id, out var visual);
                var plan = appearance.GetPlan(id, host.World.Bodies.ReadBodyPlan(id), host.World.EquipmentQuery.ReadLoadout(id),
                    hasPart, host.World.Bodies.AttachmentRevision(id), visual);
                if (!ReferenceEquals(card.Plan, plan))
                { card.Plan = plan; card.Portrait.Clear(); card.Portrait.Add(CharacterPortraitView.Create(plan, 44)); }
                int percent = Mathf.RoundToInt((float)state.Mood * 100);
                if (card.Percent != percent)
                { card.Percent = percent; card.Mood.style.width = Length.Percent(percent); card.Button.tooltip = displayName + " · 기분 " + percent + "%"; }
            }
            removed.Clear(); foreach (var id in cards.Keys) if (!present.Contains(id)) removed.Add(id);
            foreach (var id in removed) { cards[id].Button.RemoveFromHierarchy(); cards.Remove(id); appearance.Release(id); }
            Stock.Refresh(host.World);
            if (objective.Refresh(host.World, scenario)) events.PlayChime();
        }
        public void Dispose()
        {
            Unwrap(weatherLabel);
            Unwrap(temperature);
            calendarPanel.style.display = StyleKeyword.Null;
            Stock.Dispose(); objective.Dispose(); dungeonAccessNotification.Dispose(); firstRaidNotification.Dispose();
            explorationNotifications.Dispose(); events.Dispose(); appearance.Dispose();
        }
        private bool HasPart(string actor, string slot) => host.World.Bodies.TryReadPart(actor, slot, out var part) && !part.Missing;
    }
}
