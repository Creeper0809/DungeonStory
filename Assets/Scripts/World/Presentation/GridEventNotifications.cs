using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Offers and urgent pregnancy letters are derived from current domain queries.
    internal sealed class GridEventNotifications : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly ScrollView list;
        private readonly Action preparePopup;
        private readonly Action<string> inspectHealth;
        private readonly VisualElement overlay;
        private readonly Label title, popupName, description, details, failure;
        private readonly Button accept, decline;
        private string selectedOffer, selectedPregnancy;
        private GridWorld offerWorld;
        private float previousSpeed;
        internal bool IsOpen => selectedOffer != null;
        private readonly Dictionary<string, Button> offers = new(StringComparer.Ordinal);
        private readonly HashSet<string> present = new(StringComparer.Ordinal);
        private readonly List<string> removed = new();
        private readonly Dictionary<(string Actor, string Pregnancy), Button> pregnancies = new();
        private readonly HashSet<(string Actor, string Pregnancy)> presentPregnancies = new();
        private readonly List<(string Actor, string Pregnancy)> removedPregnancies = new();
        private readonly HashSet<string> checkedActors = new(StringComparer.Ordinal);
        private GridWorld world;
        private AudioSource sound;
        private AudioClip chime;
        private sealed class DiscoveryToast
        {
            internal Button Row;
            internal double Remaining = 12;
        }
        private readonly List<DiscoveryToast> discoveries = new();
        private readonly IVisualElementScheduledItem discoveryTimer;
        private GridWorld discoveryWorld;
        private double lastDiscoveryUpdate;
        private int discoverySequence;

        internal GridEventNotifications(GridWorldBehaviour host, VisualElement document, ScrollView list, Action preparePopup, Action<string> inspectHealth)
        {
            this.host = host; this.list = list; this.preparePopup = preparePopup; this.inspectHealth = inspectHealth;
            overlay = new VisualElement { name = "event-popup-overlay" };
            var dialog = new VisualElement { name = "event-popup", focusable = true };
            var heading = new VisualElement(); heading.AddToClassList("event-popup-heading");
            title = new Label("합류 제안"); title.AddToClassList("event-popup-title"); heading.Add(title);
            heading.Add(new Button(Close) { name = "event-popup-close", text = "×", tooltip = "닫기" });
            popupName = new Label { name = "event-popup-name", enableRichText = false };
            popupName.AddToClassList("character-name-visitor");
            description = new Label("이곳에 남아 함께 살고 싶어 합니다.") { name = "event-popup-description" };
            details = new Label { name = "event-popup-details", enableRichText = false };
            failure = new Label { name = "event-popup-error", enableRichText = false };
            var actions = new VisualElement(); actions.AddToClassList("event-popup-actions");
            decline = new Button(() => Respond(false)) { name = "event-popup-decline", text = "거절" };
            accept = new Button(() => Respond(true)) { name = "event-popup-accept", text = "수락" };
            actions.Add(decline); actions.Add(accept);
            dialog.Add(heading); dialog.Add(popupName); dialog.Add(description); dialog.Add(details); dialog.Add(failure); dialog.Add(actions);
            overlay.Add(dialog); overlay.style.display = DisplayStyle.None; document.Add(overlay);
            overlay.RegisterCallback<KeyDownEvent>(OnKey);
            discoveryWorld = host.World;
            if (discoveryWorld != null) discoveryWorld.Construction.Ground.DiscoveryCompleted += OnDiscoveryCompleted;
            lastDiscoveryUpdate = Time.unscaledTimeAsDouble;
            discoveryTimer = list.schedule.Execute(UpdateDiscoveries).Every(100);
            discoveryTimer.Pause();
        }

        private void OnDiscoveryCompleted(string workerId, string text, string itemId, int actualUnits, CellCoord cell)
        {
            if (!ReferenceEquals(discoveryWorld, host.World)) return;
            // Age existing letters before adding a fresh one.
            UpdateDiscoveries();
            var sourceWorld = discoveryWorld;
            var row = new Button(() =>
            {
                if (!ReferenceEquals(sourceWorld, host.World) || !host.HomePresentationVisible ||
                    !LocalExplorationVisibility.CanInspect(sourceWorld, cell) || host.WorldCamera == null) return;
                var target = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X + .5f, cell.Y + .5f, 0));
                target.z = host.WorldCamera.transform.position.z;
                host.WorldCamera.transform.position = target;
            }) { name = "harvest-discovery-" + ++discoverySequence, tooltip = "현장 보기" };
            row.AddToClassList("event-letter");
            var icon = HudIcons.Image(HudIcons.Item(itemId), 20); icon.AddToClassList("event-letter-icon");
            var copy = new VisualElement { pickingMode = PickingMode.Ignore }; copy.AddToClassList("event-letter-copy");
            copy.Add(new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore });
            copy.Add(new Label(host.Definition.ItemDisplayName(itemId) + " " + actualUnits + "개 획득")
                { enableRichText = false, pickingMode = PickingMode.Ignore });
            row.Add(icon); row.Add(copy); list.Insert(0, row);
            discoveries.Add(new DiscoveryToast { Row = row });
            discoveryTimer.Resume();
            list.style.display = DisplayStyle.Flex;
        }

        private void UpdateDiscoveries()
        {
            double now = Time.unscaledTimeAsDouble;
            double elapsed = Math.Max(0, now - lastDiscoveryUpdate) * host.SimulationSpeed;
            lastDiscoveryUpdate = now;
            if (!ReferenceEquals(discoveryWorld, host.World)) return;
            for (int i = discoveries.Count - 1; i >= 0; i--)
            {
                var toast = discoveries[i]; toast.Remaining -= elapsed;
                if (toast.Remaining > 0) continue;
                toast.Row.RemoveFromHierarchy(); discoveries.RemoveAt(i);
            }
            if (discoveries.Count == 0) discoveryTimer.Pause();
        }

        private void ClearDiscoveries()
        {
            discoveryTimer.Pause();
            foreach (var toast in discoveries) toast.Row.RemoveFromHierarchy();
            discoveries.Clear(); lastDiscoveryUpdate = Time.unscaledTimeAsDouble;
        }

        private void Open(string id)
        {
            if (!host.World.Patrons.TryRead(id, out var guest) || !guest.HasOffer) return;
            preparePopup();
            if (!IsOpen) { previousSpeed = host.SimulationSpeed; offerWorld = host.World; }
            selectedOffer = id; selectedPregnancy = null;
            title.text = "합류 제안"; description.text = "이곳에 남아 함께 살고 싶어 합니다.";
            accept.text = "수락"; decline.text = "거절";
            SetNameStyle(popupName, id);
            host.SetSimulationSpeed(0);
            popupName.text = host.World.CharacterDisplayName(id);
            string origin = host.Definition.Content.DungeonDisplayName(guest.OriginId);
            if (guest.HomeSite != null && host.World.Campaign?.Region != null &&
                host.World.Campaign.Region.TryGetSite(guest.HomeSite, out var home)) origin = home.Label;
            details.text = $"{origin} · 방문 {guest.Visits}회 · 호감 {guest.Favor:0.##}";
            if (!string.IsNullOrEmpty(guest.FavoriteItemId)) details.text += "\n선호 품목 · " + host.Definition.ItemDisplayName(guest.FavoriteItemId);
            failure.text = string.Empty; failure.style.display = DisplayStyle.None;
            accept.SetEnabled(true); decline.SetEnabled(true);
            overlay.style.display = DisplayStyle.Flex; overlay.BringToFront();
            overlay.Q("event-popup").Focus();
        }

        private bool IsUrgent(string actor, string pregnancy) => host.World.TryReadActorCell(actor, out _) &&
            host.World.Bodies.TryReadPregnancy(actor, out var state) && state.Id == pregnancy && state.UrgentDelivery;

        private void OpenPregnancy(string actor, string pregnancy)
        {
            if (!IsUrgent(actor, pregnancy)) return;
            preparePopup();
            if (!IsOpen) { previousSpeed = host.SimulationSpeed; offerWorld = host.World; }
            selectedOffer = actor; selectedPregnancy = pregnancy;
            host.SetSimulationSpeed(0);
            title.text = "임신 합병증"; description.text = "응급 분만이 필요합니다.";
            popupName.text = host.World.CharacterDisplayName(actor); SetNameStyle(popupName, actor);
            RefreshPregnancyDetails();
            accept.text = "건강 확인"; decline.text = "닫기";
            failure.text = string.Empty; failure.style.display = DisplayStyle.None;
            accept.SetEnabled(true); decline.SetEnabled(true);
            overlay.style.display = DisplayStyle.Flex; overlay.BringToFront(); overlay.Q("event-popup").Focus();
        }
        private void RefreshPregnancyDetails()
        {
            if (host.World.Bodies.TryReadPregnancy(selectedOffer, out var state))
            {
                string text = $"{state.Stage} · 태아 건강 {state.FetalHealth:P0}";
                if (details.text != text) details.text = text;
            }
        }
        private void SetNameStyle(Label label, string actor)
        {
            bool known = host.World.Residents.TryReadAllegiance(actor, out var side);
            bool hostile = known && side == CharacterAllegiance.Hostile;
            bool resident = known && !hostile && host.World.Residents.TryRead(actor, out _);
            label.EnableInClassList("character-name-hostile", hostile);
            label.EnableInClassList("character-name-resident", resident);
            label.EnableInClassList("character-name-visitor", known && !hostile && !resident);
        }

        private void Respond(bool join)
        {
            if (!IsOpen) return;
            if (!ReferenceEquals(offerWorld, host.World)) { Close(); return; }
            if (selectedPregnancy != null)
            {
                string actor = selectedOffer; bool urgent = IsUrgent(actor, selectedPregnancy);
                Close();
                if (join && urgent) inspectHealth(actor);
                return;
            }
            string reason;
            bool success = join ? offerWorld.TryRecruitCharacter(selectedOffer, out reason)
                : offerWorld.TryDeclinePatronOffer(selectedOffer, out reason);
            if (!success)
            {
                failure.text = reason; failure.style.display = DisplayStyle.Flex;
                return;
            }
            Close(); Refresh();
        }

        private void Close()
        {
            if (!IsOpen) return;
            string id = selectedOffer, pregnancy = selectedPregnancy;
            selectedOffer = selectedPregnancy = null;
            overlay.style.display = DisplayStyle.None;
            if (ReferenceEquals(offerWorld, host.World) && host.SimulationSpeed == 0) host.SetSimulationSpeed(previousSpeed);
            offerWorld = null;
            if (pregnancy != null)
            { if (pregnancies.TryGetValue((id, pregnancy), out var healthLetter)) healthLetter.Focus(); }
            else if (offers.TryGetValue(id, out var letter)) letter.Focus();
        }

        private void OnKey(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.Escape) { Close(); evt.StopPropagation(); }
        }

        internal void Refresh()
        {
            bool restored = !ReferenceEquals(world, host.World);
            if (restored)
            {
                Close();
                if (!ReferenceEquals(discoveryWorld, host.World))
                {
                    if (discoveryWorld != null) discoveryWorld.Construction.Ground.DiscoveryCompleted -= OnDiscoveryCompleted;
                    ClearDiscoveries(); discoveryWorld = host.World;
                    if (discoveryWorld != null) discoveryWorld.Construction.Ground.DiscoveryCompleted += OnDiscoveryCompleted;
                }
                world = host.World; offers.Clear(); pregnancies.Clear(); list.Clear();
                foreach (var toast in discoveries) list.Add(toast.Row);
            }
            if (IsOpen)
            {
                if (selectedPregnancy != null)
                { if (!IsUrgent(selectedOffer, selectedPregnancy)) Close(); else RefreshPregnancyDetails(); }
                else if (!world.Patrons.TryRead(selectedOffer, out var selected) || !selected.HasOffer) Close();
            }
            present.Clear();
            bool added = false;
            foreach (string id in world.Patrons.AvailableOffers)
            {
                present.Add(id);
                if (offers.ContainsKey(id)) continue;
                string actor = id;
                var button = new Button(() => Open(actor)) { name = "patron-offer-" + id };
                button.AddToClassList("event-letter");
                var icon = HudIcons.Image("join", 20); icon.AddToClassList("event-letter-icon");
                var copy = new VisualElement(); copy.AddToClassList("event-letter-copy");
                copy.Add(new Label("합류 제안") { pickingMode = PickingMode.Ignore });
                var name = new Label(world.CharacterDisplayName(id)) { enableRichText = false, pickingMode = PickingMode.Ignore };
                name.AddToClassList("character-name-visitor"); copy.Add(name);
                button.Add(icon); button.Add(copy);
                offers.Add(id, button); list.Add(button); added = true;
                if (!restored)
                {
                    button.AddToClassList("event-letter-new");
                    button.schedule.Execute(() => button.RemoveFromClassList("event-letter-new")).StartingIn(1400);
                }
            }
            removed.Clear();
            foreach (var pair in offers) if (!present.Contains(pair.Key)) removed.Add(pair.Key);
            foreach (string id in removed) { offers[id].RemoveFromHierarchy(); offers.Remove(id); }
            added |= RefreshPregnancies(restored);
            list.style.display = offers.Count + pregnancies.Count + discoveries.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            // Loading outstanding offers is silent; a live arrival gives one cue per refresh batch.
            if (added && !restored) PlayChime();
        }

        private bool RefreshPregnancies(bool restored)
        {
            checkedActors.Clear(); presentPregnancies.Clear(); bool added = false;
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots) added |= ObservePregnancy(worker.Id, restored);
            foreach (var prisoner in world.Captivity.Prisoners) added |= ObservePregnancy(prisoner.CharacterId, restored);
            foreach (var customer in world.Shops.Customers) added |= ObservePregnancy(customer.CharacterId, restored);
            for (int i = 0; i < world.Defense.ActiveCount; i++) added |= ObservePregnancy(world.Defense.ReadInvader(i).CharacterId, restored);
            removedPregnancies.Clear();
            foreach (var entry in pregnancies) if (!presentPregnancies.Contains(entry.Key)) removedPregnancies.Add(entry.Key);
            foreach (var key in removedPregnancies) { pregnancies[key].RemoveFromHierarchy(); pregnancies.Remove(key); }
            return added;
        }
        private bool ObservePregnancy(string actor, bool restored)
        {
            if (!checkedActors.Add(actor) || !world.TryReadActorCell(actor, out _) ||
                !world.Bodies.TryReadPregnancy(actor, out var state) || !state.UrgentDelivery) return false;
            var key = (actor, state.Id); presentPregnancies.Add(key);
            if (pregnancies.TryGetValue(key, out var existing))
            {
                var nameLabel = existing.Q<Label>("urgent-pregnancy-name");
                string displayName = world.CharacterDisplayName(actor);
                if (nameLabel.text != displayName) nameLabel.text = displayName;
                SetNameStyle(nameLabel, actor);
                return false;
            }
            string pregnancy = state.Id;
            var button = new Button(() => OpenPregnancy(actor, pregnancy)) { name = "urgent-pregnancy-" + actor };
            button.AddToClassList("event-letter");
            var icon = HudIcons.Image("medical", 20); icon.AddToClassList("event-letter-icon");
            var copy = new VisualElement(); copy.AddToClassList("event-letter-copy");
            copy.Add(new Label("응급 분만") { pickingMode = PickingMode.Ignore });
            var name = new Label(world.CharacterDisplayName(actor)) { name = "urgent-pregnancy-name", enableRichText = false, pickingMode = PickingMode.Ignore };
            SetNameStyle(name, actor); copy.Add(name); button.Add(icon); button.Add(copy);
            pregnancies.Add(key, button); list.Add(button);
            if (!restored)
            { button.AddToClassList("event-letter-new"); button.schedule.Execute(() => button.RemoveFromClassList("event-letter-new")).StartingIn(1400); }
            return true;
        }

        internal void PlayChime()
        {
            if (sound == null)
            {
                var speaker = new GameObject("HUD event audio"); speaker.transform.SetParent(host.transform, false);
                sound = speaker.AddComponent<AudioSource>(); sound.playOnAwake = false; sound.spatialBlend = 0;
                // The sandbox-derived gameplay scene has no audio listener yet. Reuse one when present.
                if (UnityEngine.Object.FindFirstObjectByType<AudioListener>() == null)
                    speaker.AddComponent<AudioListener>();
                const int rate = 22050;
                var samples = new float[(int)(rate * .32f)];
                for (int i = 0; i < samples.Length; i++)
                {
                    double t = (double)i / rate;
                    double first = Math.Sin(2 * Math.PI * 660 * t) * Math.Exp(-18 * t);
                    double second = t < .095 ? 0 : Math.Sin(2 * Math.PI * 880 * (t - .095)) * Math.Exp(-20 * (t - .095));
                    samples[i] = (float)((first + second) * .12 * Math.Min(1, t * 250));
                }
                chime = AudioClip.Create("Event chime", samples.Length, 1, rate, false); chime.SetData(samples, 0);
            }
            sound.PlayOneShot(chime);
        }

        public void Dispose()
        {
            discoveryTimer.Pause();
            if (discoveryWorld != null) discoveryWorld.Construction.Ground.DiscoveryCompleted -= OnDiscoveryCompleted;
            ClearDiscoveries(); discoveryWorld = null;
            Close(); overlay.UnregisterCallback<KeyDownEvent>(OnKey); overlay.RemoveFromHierarchy();
            list.Clear(); offers.Clear(); pregnancies.Clear(); checkedActors.Clear(); presentPregnancies.Clear(); removedPregnancies.Clear();
            if (sound != null) UnityEngine.Object.Destroy(sound.gameObject);
            if (chime != null) UnityEngine.Object.Destroy(chime);
        }
    }
}
