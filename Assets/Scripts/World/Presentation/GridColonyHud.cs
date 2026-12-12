using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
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
        private readonly VisualElement root, roster, resources;
        private readonly Label alert, population, calendarLabel;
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
        private readonly Dictionary<string, Label> stockRows = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> shownStock = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> totals = new(StringComparer.Ordinal);
        private readonly HashSet<string> present = new(StringComparer.Ordinal);
        private readonly List<string> removed = new();
        private DungeonStory.World.Runtime.GridWorld shownWorld;
        private float nextRefresh;
        private string shownSelection;
        private int shownPopulation = -1, shownEnemies = -1;

        internal bool IsEventOpen => events.IsOpen;
        internal GridColonyHud(GridWorldBehaviour host, VisualElement document, Action<string> select, Action<string> follow, Action prepareEventPopup, Action<string> inspectHealth)
        {
            this.host = host; this.select = select; this.follow = follow; hasPart = HasPart;
            root = document.Q("colony-hud"); roster = root.Q("colonist-cards"); resources = root.Q("resource-rows");
            alert = root.Q<Label>("colony-alert"); population = root.Q<Label>("population-count");
            calendarLabel = document.Q<Label>("calendar-clock");
            events = new GridEventNotifications(host, document, root.Q<ScrollView>("event-notifications"), prepareEventPopup, inspectHealth);
            explorationNotifications=new GridExplorationNotifications(host,root.Q<ScrollView>("event-notifications"));
            firstRaidNotification = new GridFirstRaidNotification(host, root.Q<ScrollView>("event-notifications"));
            dungeonAccessNotification=new GridDungeonAccessNotification(host,root.Q<ScrollView>("event-notifications"));
            appearance = new CharacterAppearanceComposer(host.Definition.CharacterAppearance);
        }

        internal void Refresh(string selected)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var hudTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.ColonyHud);
#endif
            bool playHud = root.parent.ClassListContains("play-hud");
            var time = host.World == null ? default : host.World.Calendar;
            calendarLabel.style.display = playHud && time.Enabled ? DisplayStyle.Flex : DisplayStyle.None;
            if (time.Enabled && (shownMinute != time.Minute || calendarWorld != host.World))
            {
                calendarWorld = host.World; shownMinute = time.Minute;
                string weather = host.World.Weather.DisplayName;
                calendarLabel.text = $"{time.Year}년 {time.SeasonName} {time.Day}일   {time.Hour:00}:{time.MinuteOfHour:00}\n{weather}  {time.OutdoorTemperature:0.#}°C";
            }
            bool visible = host.HomePresentationVisible && playHud;
            root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible || host.World == null) return;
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
                shownWorld = host.World; cards.Clear(); stockRows.Clear(); shownStock.Clear(); roster.Clear(); resources.Clear();
                shownPopulation = shownEnemies = -1;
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
            if (shownPopulation != cards.Count) { shownPopulation = cards.Count; population.text = "주민 " + shownPopulation; }
            totals.Clear();
            foreach (var facility in host.World.Facilities.Snapshots) Include(facility.Inventory);
            // Facility warehouses already appear above; only standalone ground stockpiles are additional.
            foreach (var supply in host.World.Construction.SupplySnapshots) if (supply.IsStockpile) Include(supply.Inventory);
            foreach (var pair in totals)
            {
                if (!stockRows.TryGetValue(pair.Key, out var line))
                {
                    var row = new VisualElement(); row.AddToClassList("stock-row");
                    var dot = new VisualElement(); dot.AddToClassList("stock-dot");
                    var symbol = host.Definition.Content.FindItemAppearance(pair.Key);
                    if (symbol != null) dot.style.backgroundColor = (Color)symbol.Color;
                    var label = new Label(host.Definition.ItemDisplayName(pair.Key)); label.AddToClassList("stock-name");
                    line = new Label(); line.AddToClassList("stock-count");
                    row.Add(dot); row.Add(label); row.Add(line); resources.Add(row); stockRows.Add(pair.Key, line);
                }
                if (!shownStock.TryGetValue(pair.Key, out int previous) || previous != pair.Value)
                { shownStock[pair.Key] = pair.Value; line.text = pair.Value.ToString("N0"); }
                line.parent.style.display = DisplayStyle.Flex;
            }
            foreach (var pair in stockRows) if (!totals.ContainsKey(pair.Key)) pair.Value.parent.style.display = DisplayStyle.None;
            int enemies = host.World.Defense.ActiveCount;
            if (shownEnemies != enemies)
            {
                shownEnemies = enemies;
                alert.text = enemies > 0 ? "침입자 " + enemies + "명" : string.Empty;
                alert.style.display = enemies > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }
        public void Dispose() { dungeonAccessNotification.Dispose(); firstRaidNotification.Dispose(); explorationNotifications.Dispose(); events.Dispose(); appearance.Dispose(); }
        private bool HasPart(string actor, string slot) => host.World.Bodies.TryReadPart(actor, slot, out var part) && !part.Missing;
        private void Include(InventorySnapshot stock)
        {
            for (int i = 0; i < stock.StackCount; i++)
            { var item = stock.GetStack(i); if (item.Count > 0) { totals.TryGetValue(item.Item, out int total); totals[item.Item] = total + item.Count; } }
        }
    }
}
