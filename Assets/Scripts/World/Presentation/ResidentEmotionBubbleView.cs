using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Pure presentation-layer overhead pixel emotion/status bubbles driven by live resident & world states.
    // Bounded zero-GC SpriteRenderer pool, frustum culled, never mutates simulation.
    internal sealed class ResidentEmotionBubbleView : IDisposable
    {
        private const int MaxSlots = 24;
        private const double ScanIntervalSeconds = 0.35;
        private const double DefaultDurationSeconds = 2.6;
        private const double SameIconCooldownSeconds = 5.5;
        private const double AnyIconCooldownSeconds = 1.6;
        private const float HeadHeightCells = 1.92f;
        private const float DepthOffset = 0.34f;

        private sealed class Slot
        {
            public GameObject Root;
            public SpriteRenderer Bubble;
            public SpriteRenderer Icon;
            public string ActorId;
            public string IconKey;
            public int Priority;
            public double BornAt;
            public double ExpiresAt;
            public bool Active;
            public Vector2 SmoothCell;
            public bool HasSmooth;
        }

        private struct ActorMemory
        {
            public string LastIcon;
            public double LastShownAt;
            public double SameCooldownUntil;
            public bool SawRaidAlert;
        }

        private readonly GridWorld world;
        private readonly GridCoordinates coordinates;
        private readonly Transform parent;
        private readonly GameObject container;
        private readonly Dictionary<string, Sprite> icons = new(24, StringComparer.Ordinal);
        private readonly Sprite normalBubble;
        private readonly Sprite alertBubble;
        private readonly Slot[] slots;
        private readonly Dictionary<string, ActorMemory> memory = new(64, StringComparer.Ordinal);
        private readonly Dictionary<string, Vector2> actorCells = new(64, StringComparer.Ordinal);
        private readonly float walkSurfaceOffset;
        private readonly float cellW;
        private readonly float cellH;
        private readonly bool ready;
        private double nextScanAt;
        private bool disposed;

        internal ResidentEmotionBubbleView(GridWorld world, Transform parent, GridCoordinates coordinates, WorldSiteArtSO palette)
        {
            this.world = world;
            this.parent = parent;
            this.coordinates = coordinates;

            cellW = coordinates.CellToWorld.MultiplyVector(Vector3.right).magnitude;
            cellH = coordinates.CellToWorld.MultiplyVector(Vector3.up).magnitude;
            walkSurfaceOffset = palette != null ? palette.FloorWalkOffset * (cellW / Mathf.Max(0.0001f, cellH)) : -0.25f;

            var loadedIcons = Resources.LoadAll<Sprite>("EmotionIcons/emotion-icons");
            normalBubble = Resources.Load<Sprite>("EmotionIcons/emotion-bubble-normal");
            alertBubble = Resources.Load<Sprite>("EmotionIcons/emotion-bubble-alert");

            if (loadedIcons != null)
            {
                for (int i = 0; i < loadedIcons.Length; i++)
                {
                    var s = loadedIcons[i];
                    if (s != null && !string.IsNullOrEmpty(s.name))
                        icons[s.name] = s;
                }
            }

            if (icons.Count == 0 || normalBubble == null || alertBubble == null)
            {
                ready = false;
                slots = Array.Empty<Slot>();
                return;
            }

            ready = true;
            container = new GameObject("Resident emotion bubbles") { layer = parent.gameObject.layer };
            container.transform.SetParent(parent, false);

            slots = new Slot[MaxSlots];
            for (int i = 0; i < MaxSlots; i++)
            {
                var root = new GameObject($"Bubble_{i}") { layer = container.layer };
                root.transform.SetParent(container.transform, false);
                root.SetActive(false);

                var bGo = new GameObject("Frame") { layer = container.layer };
                bGo.transform.SetParent(root.transform, false);
                var bSr = bGo.AddComponent<SpriteRenderer>();
                bSr.sprite = normalBubble;
                bSr.sortingOrder = 40;

                var iGo = new GameObject("Icon") { layer = container.layer };
                iGo.transform.SetParent(root.transform, false);
                // Center 20x20 icon inside 28x30 bubble (pivot at bottom-center: icon center at y = 17px / 64 PPU)
                iGo.transform.localPosition = new Vector3(0f, (17f / 64f) * cellH, 0f);
                var iSr = iGo.AddComponent<SpriteRenderer>();
                iSr.sortingOrder = 41;

                slots[i] = new Slot { Root = root, Bubble = bSr, Icon = iSr };
            }
        }

        internal void NotifyIcon(string actorId, string iconKey, bool isAlert, double now, int priority = 3, double duration = DefaultDurationSeconds)
        {
            if (!ready || disposed || string.IsNullOrEmpty(actorId) || string.IsNullOrEmpty(iconKey)) return;
            if (!icons.TryGetValue(iconKey, out var sprite)) return;

            memory.TryGetValue(actorId, out var mem);
            if (mem.LastIcon == iconKey && now < mem.SameCooldownUntil && priority < 5) return;
            if (now < mem.LastShownAt + AnyIconCooldownSeconds && priority <= 2) return;

            // Reuse existing active slot for this actor, or pick an inactive / lowest-priority slot
            Slot target = null;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Active && string.Equals(slots[i].ActorId, actorId, StringComparison.Ordinal))
                {
                    if (priority < slots[i].Priority && now < slots[i].ExpiresAt - 0.5) return;
                    target = slots[i];
                    break;
                }
            }
            if (target == null)
            {
                for (int i = 0; i < slots.Length; i++)
                {
                    if (!slots[i].Active) { target = slots[i]; break; }
                }
            }
            if (target == null)
            {
                double oldest = double.MaxValue;
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i].Priority <= priority && slots[i].BornAt < oldest)
                    {
                        oldest = slots[i].BornAt;
                        target = slots[i];
                    }
                }
            }
            if (target == null) return;

            target.ActorId = actorId;
            target.IconKey = iconKey;
            target.Priority = priority;
            target.BornAt = now;
            target.ExpiresAt = now + duration;
            target.Active = true;
            target.Bubble.sprite = isAlert ? alertBubble : normalBubble;
            target.Icon.sprite = sprite;
            target.Root.SetActive(true);

            if (actorCells.TryGetValue(actorId, out var pos))
            {
                target.SmoothCell = pos;
                target.HasSmooth = true;
            }

            mem.LastIcon = iconKey;
            mem.LastShownAt = now;
            mem.SameCooldownUntil = now + SameIconCooldownSeconds;
            memory[actorId] = mem;
        }

        internal void NotifyConstructionCompleted(in ConstructionCompletion completion, double now)
        {
            if (!ready || disposed) return;
            // Find nearest worker to the completed site cell to celebrate with a golden sparkle!
            var workers = world.Construction.Workforce.WorkerSnapshots;
            string bestId = null;
            int bestDist = int.MaxValue;
            for (int i = 0; i < workers.Count; i++)
            {
                var w = workers[i];
                int d = Math.Abs(w.Cell.X - completion.Cell.X) + Math.Abs(w.Cell.Y - completion.Cell.Y);
                if (d < bestDist && d <= 4) { bestDist = d; bestId = w.Id; }
            }
            if (bestId != null) NotifyIcon(bestId, "complete", false, now, priority: 4, duration: 2.4);
        }

        internal void Tick(Camera cam, bool visible)
        {
            if (!ready || disposed) return;
            if (!visible)
            {
                if (container.activeSelf) container.SetActive(false);
                return;
            }
            if (!container.activeSelf) container.SetActive(true);

            double now = world.Facilities.SimulatedSeconds;
            var workers = world.Construction.Workforce.WorkerSnapshots;

            // Update lightweight actor position lookup using actual interpolated visual position when available (zero GC)
            actorCells.Clear();
            for (int i = 0; i < workers.Count; i++)
            {
                var w = workers[i];
                if (CharacterSpriteBatch.TryReadVisualCell(w.Id, out var visCell))
                    actorCells[w.Id] = visCell;
                else
                    actorCells[w.Id] = new Vector2(w.Cell.X + 0.5f, w.Cell.Y + walkSurfaceOffset);
            }

            // Periodic state scan for needs, activities, combat, hot springs, romance, breakdown
            if (now >= nextScanAt)
            {
                nextScanAt = now + ScanIntervalSeconds;
                ScanResidentStates(now);
            }

            // Animate & position active bubbles
            Vector3 normal = coordinates.Normal;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.1f);
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                if (!slot.Active) continue;

                if (now >= slot.ExpiresAt || !actorCells.TryGetValue(slot.ActorId, out var targetCell))
                {
                    slot.Active = false;
                    slot.HasSmooth = false;
                    slot.Root.SetActive(false);
                    continue;
                }

                // CharacterSpriteBatch visual position already includes walk surface & smooth motion; snap directly above head!
                if (!slot.HasSmooth || Vector2.SqrMagnitude(targetCell - slot.SmoothCell) > 9f)
                {
                    slot.SmoothCell = targetCell;
                    slot.HasSmooth = true;
                }
                else
                {
                    slot.SmoothCell = Vector2.Lerp(slot.SmoothCell, targetCell, 1f - Mathf.Exp(-24f * dt));
                }

                float age = (float)(now - slot.BornAt);
                float remain = (float)(slot.ExpiresAt - now);

                // Elastic pop-in -> gentle float -> smooth pop-out
                float scale;
                float alpha = 1f;
                if (age < 0.18f)
                {
                    float u = age / 0.18f;
                    // Overshoot to 1.16 then settle cleanly to 1.0
                    scale = u < 0.65f
                        ? Mathf.Lerp(0.25f, 1.16f, u / 0.65f)
                        : Mathf.Lerp(1.16f, 1.0f, (u - 0.65f) / 0.35f);
                }
                else if (remain < 0.32f)
                {
                    float u = Mathf.Clamp01(remain / 0.32f);
                    scale = Mathf.Lerp(0.65f, 1.0f, u);
                    alpha = u;
                }
                else
                {
                    scale = 1f;
                }

                float hoverPx = Mathf.Round(Mathf.Sin(age * 4.5f) * 1.5f);
                // targetCell is the character's exact visual foot position (ShadowFoot + DisplayOffset)
                float worldCellY = slot.SmoothCell.y + HeadHeightCells + (hoverPx / 64f);
                Vector3 pos = coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(slot.SmoothCell.x, worldCellY, 0f))
                    - normal * (DepthOffset + i * 0.002f);

                slot.Root.transform.position = pos;
                slot.Root.transform.localScale = new Vector3(cellW * scale, cellH * scale, 1f);
                // Icon stays crisp inside parent scale
                slot.Icon.transform.localPosition = new Vector3(0f, 17f / 64f, -0.001f);

                Color c = new Color(1f, 1f, 1f, alpha);
                slot.Bubble.color = c;
                slot.Icon.color = c;
            }
        }

        private void ScanResidentStates(double now)
        {
            var workers = world.Construction.Workforce.WorkerSnapshots;
            bool raidActive = world.Defense.ActiveCount > 0;
            var residents = world.Residents;

            for (int i = 0; i < workers.Count; i++)
            {
                string id = workers[i].Id;
                if (!residents.TryRead(id, out var res)) continue;

                // 1. Raid / Alert / Evacuation / Combat (highest priority)
                if (raidActive)
                {
                    if (res.Evacuating)
                    {
                        NotifyIcon(id, "fear", true, now, priority: 5, duration: 2.8);
                        continue;
                    }
                    if (ContainsAny(res.Action, "combat", "attack", "defend", "guard", "fight") ||
                        ContainsAny(res.ActivityId, "combat", "defend", "guard"))
                    {
                        NotifyIcon(id, "combat", true, now, priority: 5, duration: 2.8);
                        continue;
                    }
                    memory.TryGetValue(id, out var mem);
                    if (!mem.SawRaidAlert)
                    {
                        mem.SawRaidAlert = true;
                        memory[id] = mem;
                        NotifyIcon(id, "alert", true, now, priority: 5, duration: 2.5);
                        continue;
                    }
                }
                else
                {
                    if (memory.TryGetValue(id, out var mem) && mem.SawRaidAlert)
                    {
                        mem.SawRaidAlert = false;
                        memory[id] = mem;
                    }
                }

                // 2. Mental breakdown
                if (res.BreakdownKind != ResidentBreakdownKind.None)
                {
                    NotifyIcon(id, "angry", true, now, priority: 4, duration: 3.0);
                    continue;
                }

                // 3. Medical care
                if (ContainsAny(res.ActivityId, "medical", "wound", "heal", "dress") ||
                    ContainsAny(res.ActivityLabel, "치료", "의무", "붕대"))
                {
                    NotifyIcon(id, "medical", true, now, priority: 4, duration: 2.8);
                    continue;
                }

                // 4. Hot spring / bathing / washing bliss
                if (res.UsingFacility &&
                    (ContainsAny(res.ActivityId, "spring", "bath", "onsen", "shower", "wash") ||
                     ContainsAny(res.ActivityLabel, "온천", "목욕", "샤워", "세면")))
                {
                    NotifyIcon(id, "hotspring", false, now, priority: 3, duration: 3.0);
                    continue;
                }

                // 5. Romance / paired play / shared bedroom rest
                if (res.PlayRole != ResidentPlayRole.None || res.SharedRestMoodBonus > 0.01)
                {
                    NotifyIcon(id, "love", false, now, priority: 3, duration: 2.8);
                    continue;
                }

                // 6. Active eating / sleeping / trade
                if (res.RestaurantMeal || res.EatingStockedMeal)
                {
                    NotifyIcon(id, "hungry", false, now, priority: 2, duration: 2.4);
                    continue;
                }
                if (res.GroundRest || (res.UsingFacility && (ContainsAny(res.ActivityId, "sleep", "bed") || ContainsAny(res.ActivityLabel, "수면", "잠"))))
                {
                    NotifyIcon(id, "sleepy", false, now, priority: 2, duration: 3.0);
                    continue;
                }
                if (ContainsAny(res.ActivityId, "shop", "checkout", "trade") || ContainsAny(res.ActivityLabel, "상점", "교역", "계산"))
                {
                    NotifyIcon(id, "trade", false, now, priority: 2, duration: 2.4);
                    continue;
                }

                // 7. Urgent physiological needs
                if (residents.TryReadSatisfaction(id, "need:hunger", out double hunger) && hunger < 0.25)
                {
                    NotifyIcon(id, "hungry", false, now, priority: 2, duration: 2.5);
                    continue;
                }
                if (residents.TryReadSatisfaction(id, "need:thirst", out double thirst) && thirst < 0.25)
                {
                    NotifyIcon(id, "thirsty", false, now, priority: 2, duration: 2.5);
                    continue;
                }
                if (residents.TryReadSatisfaction(id, "need:sleep", out double sleep) && sleep < 0.22)
                {
                    NotifyIcon(id, "sleepy", false, now, priority: 2, duration: 2.5);
                    continue;
                }
                if (residents.TryReadSatisfaction(id, "need:hygiene", out double hygiene) && hygiene < 0.25)
                {
                    NotifyIcon(id, "filthy", false, now, priority: 2, duration: 2.5);
                    continue;
                }

                // 8. Mood extremes
                if (res.Mood <= 0.25)
                {
                    NotifyIcon(id, "sad", false, now, priority: 1, duration: 2.6);
                }
                else if (res.Mood >= 0.86)
                {
                    NotifyIcon(id, "happy", false, now, priority: 1, duration: 2.4);
                }
            }
        }

        private static bool ContainsAny(string text, string a, string b = null, string c = null, string d = null, string e = null)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (b != null && text.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (c != null && text.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (d != null && text.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (e != null && text.IndexOf(e, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (container != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(container);
                else UnityEngine.Object.DestroyImmediate(container);
            }
        }
    }
}
