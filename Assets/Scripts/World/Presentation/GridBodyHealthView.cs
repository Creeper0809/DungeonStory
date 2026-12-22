using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridBodyHealthView : VisualElement
    {
        private static readonly Vector2 FigureSize = new(166, 240);
        private static readonly Color Healthy = new(.055f, .065f, .07f);
        private static readonly Color Outline = new(.78f, .82f, .80f);
        private static readonly Color Eligible = new(.39f, .91f, .78f);
        private static readonly Color Selected = new(1f, .83f, .47f);
        private static readonly Color Yellow = new(1f, .88f, .24f);
        private static readonly Color Orange = new(1f, .48f, .12f);
        private static readonly Color Red = new(1f, .18f, .16f);
        private readonly CharacterAppearanceCatalogSO.CompiledCatalog catalog;
        private readonly Action<string> select;
        private readonly Button showOrgans;
        private bool organsVisible;
        private string species;
        private readonly VisualElement figure = new() { name = "health-figure" };
        private readonly VisualElement selection = new() { name = "health-selection", pickingMode = PickingMode.Ignore };
        private readonly ScrollView list = new(ScrollViewMode.Vertical) { name = "health-parts",
            horizontalScrollerVisibility = ScrollerVisibility.Hidden };
        private readonly VisualElement systemicRow = new() { name = "health-systemic-row", pickingMode = PickingMode.Ignore };
        private readonly Label systemic = new() { name = "health-systemic" };
        private readonly Dictionary<string, PartRow> parts = new(StringComparer.Ordinal);
        private readonly List<Region> regions = new();
        private readonly List<BodyGraftSnapshot> grafts = new();
        private readonly List<CombatStatusSnapshot> combatStates = new();
        private readonly HashSet<string> installedProfiles = new(StringComparer.Ordinal);
        private ResidentBodySystem bodies;
        private string actor, bodyId, selected, medicalStatusSlot;
        private Vector2[] bodyOutline = Array.Empty<Vector2>();

        private sealed class PartRow
        {
            internal BodyPartSnapshot State;
            internal readonly Button Button;
            internal readonly Label Value;
            internal readonly Label Procedure;
            internal readonly VisualElement Swatch;
            internal Region Region;
            internal float Loss = -1;
            internal bool Ill, ActiveIll, Missing, Visible, HasProcedure;
            internal BodyPartSnapshot ShownState;
            internal string Symptoms, ShownSymptoms;
            internal PartRow(Button button, Label value, Label procedure, VisualElement swatch)
            { Button = button; Value = value; Procedure = procedure; Swatch = swatch; }
        }

        private sealed class Region
        {
            internal readonly string Slot;
            internal readonly VisualElement Visual;
            internal readonly Vector2[] Contour;
            internal readonly Vector2 Origin;
            internal readonly bool InternalOverlay;
            internal float Loss, ShownLoss = -1;
            internal bool Missing, ShownMissing, Chosen, Affected, Visible, Symptomatic, ShownSymptomatic;
            internal string Worst, Target, Candidate;
            internal Region(string slot, Vector2[] contour, Vector2 origin, VisualElement visual, bool internalOverlay)
            { Slot = Worst = slot; Contour = contour; Origin = origin; Visual = visual; InternalOverlay = internalOverlay; }
        }

        internal GridBodyHealthView(CharacterAppearanceCatalogSO source, Action<string> select, VisualElement summary, Action refresh)
        {
            name = "body-health-view";
            figure.style.width = FigureSize.x;
            figure.style.height = FigureSize.y;
            catalog = source.Compile(); this.select = select;
            showOrgans = new Button(() =>
            {
                organsVisible = !organsVisible;
                showOrgans.EnableInClassList("selected", organsVisible);
                refresh();
            }) { name = "health-show-organs", text = "장기", tooltip = "내부 장기 표시 전환" };
            var row = new VisualElement { name = "health-body-row" };
            var details = new VisualElement { name = "health-details" };
            details.Add(summary);
            details.Add(list);
            row.Add(figure); row.Add(details); Add(row);
            var marker = new VisualElement { pickingMode = PickingMode.Ignore };
            marker.AddToClassList("health-swatch");
            marker.style.backgroundColor = Yellow;
            var copy = new VisualElement { pickingMode = PickingMode.Ignore };
            copy.AddToClassList("health-part-copy");
            var title = new Label("전신") { pickingMode = PickingMode.Ignore };
            title.AddToClassList("health-part-name");
            systemic.AddToClassList("health-part-procedure");
            systemicRow.AddToClassList("health-part-row");
            copy.Add(title); copy.Add(systemic);
            systemicRow.Add(marker); systemicRow.Add(copy);
            figure.RegisterCallback<PointerDownEvent>(PickRegion);
            selection.generateVisualContent += DrawSelection;
        }

        internal void Reset()
        {
            actor = bodyId = selected = medicalStatusSlot = species = null; bodies = null;
            organsVisible = false;
            showOrgans.RemoveFromClassList("selected");
            parts.Clear(); regions.Clear(); grafts.Clear(); installedProfiles.Clear(); figure.Clear(); list.Clear(); bodyOutline = Array.Empty<Vector2>();
            systemic.text = string.Empty; systemicRow.style.display = DisplayStyle.None;
            selection.MarkDirtyRepaint();
        }

        internal void Refresh(ResidentBodySystem current, string id, string speciesId, string selectedSlot, GridMedicalPanel medical)
        {
            string planId = current.ReadBodyPlan(id);
            if (planId == null) { Reset(); return; }
            if (bodies != current || actor != id || bodyId != planId || species != speciesId)
            {
                Reset(); bodies = current; actor = id; bodyId = planId;
                species = speciesId;
                if (!current.TryReadSex(id, out var sex)) throw new InvalidOperationException("Missing sex on " + id);
                Build(catalog.RequireRig(planId), sex);
            }
            foreach (var region in regions) { region.Loss = 0; region.Missing = region.Affected = region.Symptomatic = false; region.Worst = region.Slot; region.Candidate = null; }
            foreach (var pair in parts) { current.TryReadPart(id, pair.Key, out pair.Value.State); pair.Value.Ill = pair.Value.ActiveIll = false; pair.Value.Symptoms = string.Empty; }
            string symptoms = string.Empty;
            installedProfiles.Clear();
            foreach (var pair in parts)
                if (current.TryReadImplantActivation(id, pair.Key, out var activation))
                {
                    installedProfiles.Add(activation.ProfileId);
                    pair.Value.Symptoms = ActivationText(activation);
                }
            for (int i = 0; i < current.ImplantExposureCount(id); i++)
            {
                if (!current.TryReadImplantExposure(id, i, out var exposure) || installedProfiles.Contains(exposure.ProfileId)) continue;
                symptoms += (symptoms.Length == 0 ? "" : " · ") + $"{exposure.Label} R {exposure.Burden:0.##}" +
                    (exposure.Locked ? " · 잠김" : "");
            }
            for (int i = 0; i < current.GetIllnessCount(id); i++)
            {
                if (!current.TryReadIllness(id, i, out var illness)) continue;
                string symptom = illness.Active ? illness.Label : illness.Label + " (관찰)";
                if (illness.SymptomSlots.IsEmpty)
                    symptoms += (symptoms.Length == 0 ? "" : " · ") + symptom;
                foreach (string site in illness.SymptomSlots)
                {
                    var row = parts[site];
                    row.Ill = true; row.ActiveIll |= illness.Active;
                    row.Symptoms += (row.Symptoms.Length == 0 ? "" : " · ") + symptom;
                }
            }
            grafts.Clear();
            if (GetFirstAncestorOfType<Foldout>()?.value != false) current.CollectGrafts(id, grafts);
            foreach (var graft in grafts)
            {
                if (graft.Rejection <= 0 || !parts.TryGetValue(graft.Slot, out var row)) continue;
                row.Symptoms += (row.Symptoms.Length == 0 ? "" : " · ") + $"거부반응 {graft.Rejection:P0}";
            }
            current.CollectCombatStatuses(id, combatStates);
            foreach (var state in combatStates)
                symptoms += (symptoms.Length == 0 ? "" : " · ") + $"{state.Label} {Math.Ceiling(state.Remaining):0}초";
            if (systemic.text != symptoms)
            { systemic.text = symptoms; systemicRow.style.display = symptoms.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None; }
            bool contracepted = current.IsContracepted(id);
            if (contracepted && (medicalStatusSlot == null || !parts.ContainsKey(medicalStatusSlot)))
                throw new InvalidOperationException($"Missing medical status body region on render rig {bodyId}.");
            foreach (var pair in parts)
            {
                var row = pair.Value; var state = row.State;
                string procedure = contracepted && pair.Key == medicalStatusSlot ? "피임 수술" : string.Empty;
                bool visible = state.Missing || state.Health < state.MaxHealth || row.Ill || row.Symptoms.Length > 0 || procedure.Length > 0 ||
                    state.ImplantId != null || state.Closed || state.Dressed || state.Splinted || state.AcuteLoss > 0 || state.LastingLoss > 0 || state.PermanentLoss > 0;
                if (row.Visible != visible)
                { row.Visible = visible; row.Button.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None; }
                float loss = state.Missing ? 1 : Mathf.Clamp01(1 - (float)(state.Health / state.MaxHealth));
                var before = row.ShownState;
                if (row.Loss != loss || row.Missing != state.Missing || row.ShownSymptoms != row.Symptoms ||
                    before.Health != state.Health || before.MaxHealth != state.MaxHealth || before.ImplantId != state.ImplantId ||
                    before.ImplantLabel != state.ImplantLabel || before.Closed != state.Closed || before.Dressed != state.Dressed || before.Splinted != state.Splinted ||
                    before.AcuteLoss != state.AcuteLoss || before.LastingLoss != state.LastingLoss || before.PermanentLoss != state.PermanentLoss ||
                    row.HasProcedure != (procedure.Length > 0))
                {
                    row.ShownState = state; row.HasProcedure = procedure.Length > 0;
                    row.Loss = loss; row.Missing = state.Missing; row.ShownSymptoms = row.Symptoms;
                    row.Swatch.style.backgroundColor = loss > 0 ? DamageColor(loss) : row.ActiveIll ? Yellow : Outline;
                    row.Value.text = state.Missing ? "소실" : state.Health < state.MaxHealth ? $"{state.Health / state.MaxHealth:P0}" : "";
                    var details = new List<string>();
                    if (procedure.Length > 0) details.Add(procedure);
                    if (state.ImplantId != null && !current.TryReadImplantActivation(id, pair.Key, out _)) details.Add(state.ImplantLabel);
                    if (state.Closed) details.Add("봉합");
                    if (state.Dressed) details.Add("붕대");
                    if (state.Splinted) details.Add("부목");
                    if (state.PermanentLoss > 0) details.Add("영구 손상");
                    else if (state.LastingLoss > 0) details.Add("누적 손상");
                    if (row.Symptoms.Length > 0) details.Add(row.Symptoms);
                    string detail = string.Join(" · ", details);
                    if (row.Procedure.text != detail)
                    {
                        row.Procedure.text = detail;
                        row.Procedure.style.display = detail.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    }
                    row.Button.tooltip = state.Missing ? state.Label + " · 소실" : $"{state.Label} · 건강 {state.Health:0.#}/{state.MaxHealth:0.#}";
                    if (row.Symptoms.Length > 0) row.Button.tooltip += "\n" + row.Symptoms;
                    if (current.TryReadImplantActivation(id, pair.Key, out var shownActivation))
                        row.Button.tooltip += $"\nR 경고 {shownActivation.Warning:0.##} · 한계 {shownActivation.Limit:0.##}";
                }
                var region = row.Region;
                if (region == null) continue;
                region.Affected |= visible || medical.IsOpen && selectedSlot == pair.Key;
                // Several fine-grained body parts may share one authored contour.
                if (medical.IsTarget(pair.Key) && (region.Candidate == null || pair.Key == selectedSlot ||
                    pair.Key == region.Slot && region.Candidate != selectedSlot))
                    region.Candidate = pair.Key;
                if (pair.Key == region.Slot) region.Missing = state.Missing;
                if (loss > region.Loss || row.ActiveIll && region.Loss == 0 && !region.Symptomatic)
                { region.Loss = loss; region.Worst = pair.Key; }
                region.Symptomatic |= row.ActiveIll;
            }
            foreach (var region in regions)
            {
                bool show = !region.InternalOverlay || region.Affected || region.Candidate != null || organsVisible && !medical.IsOpen;
                if (region.Loss != region.ShownLoss || region.Missing != region.ShownMissing || region.Visible != show ||
                    region.Symptomatic != region.ShownSymptomatic || region.Target != region.Candidate)
                {
                    region.Target = region.Candidate;
                    region.Visual.EnableInClassList("medical-eligible", region.Target != null);
                    region.Visible = show;
                    region.Visual.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                    region.ShownLoss = region.Loss; region.ShownMissing = region.Missing;
                    region.ShownSymptomatic = region.Symptomatic;
                    var tint = DamageColor(region.Loss);
                    if (region.Loss == 0 && region.Symptomatic)
                        tint = region.InternalOverlay ? Yellow : Color.Lerp(Healthy, Yellow, .35f);
                    else if (region.Loss == 0 && region.Target != null) tint = new Color(.13f, .54f, .47f);
                    region.Visual.style.unityBackgroundImageTintColor = tint;
                    region.Visual.style.opacity = region.Missing && region.Target == null ? .3f : 1;
                    region.Visual.MarkDirtyRepaint(); selection.MarkDirtyRepaint();
                }
            }
            Select(selectedSlot);
        }

        internal static string ActivationText(ImplantActivationSnapshot activation) =>
            $"{activation.ImplantLabel} · {(activation.Active ? "개방" : "억제")} · R {activation.Burden:0.##}" +
            (activation.Locked ? " · 잠김" : "") +
            (activation.Active || activation.CanOpen || activation.Reason == ImplantSuppressionReason.Manual ? "" : " · " + SuppressionText(activation.Reason));

        internal static string SuppressionText(ImplantSuppressionReason reason) => reason switch
        {
            ImplantSuppressionReason.HostCondition => "신체 상태로 개방 불가",
            ImplantSuppressionReason.BurdenLimit => "부담 한계로 개방 불가",
            ImplantSuppressionReason.Manual => "수동 억제",
            _ => string.Empty
        };

        internal string SelectedCapacity(string slot)
        {
            foreach (var shape in catalog.RequireRig(bodyId).HealthRegions)
                if (shape.Slot == slot && shape.Capacity != null && bodies.TryReadCapacity(actor, shape.Capacity, out double value))
                    return $"{shape.CapacityLabel} {value * 100:0.#}%";
            return null;
        }

        private void Build(CharacterRenderRigSO.CompiledRig rig, CharacterSex sex)
        {
            medicalStatusSlot = rig.MedicalStatusSlot;
            if (rig.HealthRegions.Count == 0) throw new InvalidOperationException("Missing health silhouette on " + rig.Source.name);
            float scale = Mathf.Min((FigureSize.x - 8) / rig.HealthCanvas.x, (FigureSize.y - 8) / rig.HealthCanvas.y);
            var offset = (FigureSize - rig.HealthCanvas * scale) * .5f;
            Vector2[] Project(IReadOnlyList<Vector2> points)
            {
                var projected = new Vector2[points.Count];
                for (int i = 0; i < points.Count; i++) projected[i] = offset + points[i] * scale;
                return projected;
            }
            bodyOutline = Project(rig.HealthPoints(species, sex, null, rig.HealthOutline));
            var bySlot = new Dictionary<string, Region>(StringComparer.Ordinal);
            foreach (var shape in rig.HealthRegions)
            {
                if (!bodies.TryReadPart(actor, shape.Slot, out _)) continue;
                var contour = Project(rig.HealthPoints(species, sex, shape.Slot, shape.Outline));
                var min = contour[0]; var max = min;
                foreach (var point in contour) { min = Vector2.Min(min, point); max = Vector2.Max(max, point); }
                var visual = new VisualElement { name = "health-region-" + shape.Slot, pickingMode = PickingMode.Ignore };
                visual.style.position = Position.Absolute; visual.style.left = min.x; visual.style.top = min.y;
                visual.style.width = max.x - min.x; visual.style.height = max.y - min.y;
                var region = new Region(shape.Slot, contour, min, visual, shape.InternalOverlay);
                visual.generateVisualContent += ctx =>
                {
                    var pen = ctx.painter2D; Trace(pen, region.Contour, region.Origin);
                    pen.fillColor = region.Visual.resolvedStyle.unityBackgroundImageTintColor; pen.Fill();
                    // Some parts sit outside the shared silhouette.
                    if (region.InternalOverlay || shape.SeparateOutline)
                    {
                        pen.strokeColor = region.Missing ? new Color(.35f, .38f, .38f) : Outline;
                        pen.lineWidth = region.InternalOverlay ? .65f : 1f;
                        pen.Stroke();
                    }
                };
                bySlot.Add(shape.Slot, region); regions.Add(region); figure.Add(visual);
            }
            // Overlay order is independent of the order authored in the region list.
            foreach (var region in regions) if (region.InternalOverlay) region.Visual.BringToFront();
            figure.Add(selection);
            if (regions.Exists(region => region.InternalOverlay)) figure.Add(showOrgans);
            list.Add(systemicRow);
            for (int i = 0; i < bodies.GetPartCount(actor); i++)
            {
                if (!bodies.TryReadPart(actor, i, out var state)) continue;
                string slot = state.Id;
                var button = new Button(() => select(slot)) { name = "health-part-" + slot };
                button.style.display = DisplayStyle.None;
                button.AddToClassList("health-part-row");
                var swatch = new VisualElement { pickingMode = PickingMode.Ignore }; swatch.AddToClassList("health-swatch");
                var label = new Label(state.Label) { pickingMode = PickingMode.Ignore }; label.AddToClassList("health-part-name");
                var copy = new VisualElement { pickingMode = PickingMode.Ignore }; copy.AddToClassList("health-part-copy");
                var procedure = new Label { name = "health-procedure-" + slot, pickingMode = PickingMode.Ignore };
                procedure.AddToClassList("health-part-procedure"); procedure.style.display = DisplayStyle.None;
                copy.Add(label); copy.Add(procedure);
                var value = new Label { pickingMode = PickingMode.Ignore }; value.AddToClassList("health-part-value");
                button.Add(swatch); button.Add(copy); button.Add(value); list.Add(button);
                parts.Add(slot, new PartRow(button, value, procedure, swatch) { State = state });
            }
            foreach (var pair in parts)
            {
                string slot = pair.Key;
                while (slot != null && !bySlot.ContainsKey(slot)) slot = parts.TryGetValue(slot, out var parent) ? parent.State.ParentId : null;
                if (slot != null) pair.Value.Region = bySlot[slot];
            }
        }

        private void Select(string slot)
        {
            if (selected == slot) return;
            if (selected != null && parts.TryGetValue(selected, out var old)) old.Button.RemoveFromClassList("health-selected");
            selected = slot;
            Region chosen = null;
            if (slot != null && parts.TryGetValue(slot, out var row))
            { row.Button.AddToClassList("health-selected"); chosen = row.Region; if (row.Visible) list.ScrollTo(row.Button); }
            foreach (var region in regions) region.Chosen = region == chosen;
            foreach (var region in regions) if (region.InternalOverlay) region.Visual.BringToFront();
            if (chosen != null && chosen.InternalOverlay) chosen.Visual.BringToFront();
            selection.BringToFront();
            selection.MarkDirtyRepaint();
        }

        private void PickRegion(PointerDownEvent evt)
        {
            if (evt.button != 0 || evt.target == showOrgans) return;
            // Hit-test in the same order as the visual stack, including the selected organ.
            foreach (var region in regions)
                if (region.Chosen && region.InternalOverlay && Hit(region, evt)) return;
            for (int i = regions.Count - 1; i >= 0; i--)
                if (regions[i].InternalOverlay && Hit(regions[i], evt)) return;
            for (int i = regions.Count - 1; i >= 0; i--)
                if (!regions[i].InternalOverlay && Hit(regions[i], evt)) return;
        }

        private bool Hit(Region region, PointerDownEvent evt)
        {
            if (!region.Visible || !Contains(region.Contour, evt.localPosition)) return false;
            string slot = region.Target ?? region.Worst;
            select(slot);
            if (parts.TryGetValue(slot, out var row) && row.Visible) list.ScrollTo(row.Button);
            evt.StopPropagation(); return true;
        }

        private void DrawSelection(MeshGenerationContext context)
        {
            if (bodyOutline.Length == 0) return;
            var pen = context.painter2D; pen.lineWidth = 1; pen.lineJoin = LineJoin.Round;
            // Keep the body outline continuous; do not draw a seam around every healthy part.
            pen.BeginPath(); pen.MoveTo(bodyOutline[0]);
            for (int i = 0; i < bodyOutline.Length; i++)
            {
                var from = bodyOutline[i]; var to = bodyOutline[(i + 1) % bodyOutline.Length];
                bool missing = false;
                foreach (var region in regions)
                    if (!region.InternalOverlay && region.Missing && Contains(region.Contour, (from + to) * .5f)) { missing = true; break; }
                pen.strokeColor = missing ? new Color(.35f, .38f, .38f) : Outline;
                pen.BeginPath(); pen.MoveTo(from); pen.LineTo(to); pen.Stroke();
            }
            foreach (var region in regions)
            {
                if (!region.Visible || region.Target == null && !region.Chosen) continue;
                pen.strokeColor = region.Target == null ? Outline : region.Chosen ? Selected : Eligible;
                pen.lineWidth = region.Target == null ? 1.2f : region.Chosen ? 2f : 1.5f;
                Trace(pen, region.Contour, Vector2.zero);
                pen.Stroke();
            }
        }

        private static void Trace(Painter2D pen, Vector2[] points, Vector2 offset)
        { pen.BeginPath(); pen.MoveTo(points[0] - offset); for (int i = 1; i < points.Length; i++) pen.LineTo(points[i] - offset); pen.ClosePath(); }

        private static bool Contains(Vector2[] polygon, Vector2 point)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                var a = polygon[j]; var b = polygon[i]; var edge = b - a;
                float along = Mathf.Clamp01(Vector2.Dot(point - a, edge) / Mathf.Max(edge.sqrMagnitude, .0001f));
                if ((point - (a + edge * along)).sqrMagnitude < .04f) return true;
                if ((a.y > point.y) != (b.y > point.y) && point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        private static Color DamageColor(float loss) => loss <= 0 ? Healthy : loss < .5f
            ? Color.Lerp(Yellow, Orange, loss * 2) : Color.Lerp(Orange, Red, (loss - .5f) * 2);
    }
}
