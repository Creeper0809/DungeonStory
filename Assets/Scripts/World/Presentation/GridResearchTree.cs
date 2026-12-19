using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Research;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Only the diagram elides transitive edges. Detail text and commands use the full authored prerequisites.
    internal sealed class GridResearchTree
    {
        private const int Width = 144, Height = 64, Gap = 28, Row = 78;
        private sealed class Node
        {
            internal ResearchDefinition Project;
            internal Button Tile;
            internal Label State;
            internal Image Symbol;
            internal string Group;
            internal int Column = -1, X, Y;
            internal readonly List<Node> Parents = new();
            internal readonly HashSet<Node> Ancestors = new();
        }

        private readonly Dictionary<string, Node> nodes = new();
        private readonly Dictionary<string, Button> tabs = new();
        private readonly VisualElement canvas, levels;
        private readonly ScrollView view;
        private readonly ResearchLedger ledger;
        private readonly Func<string, bool> canQueue;
        private List<Node> shown;
        private string group;
        private int width, height;

        internal GridResearchTree(VisualElement panel, ResearchLedger ledger, Action<string> select, Func<string, bool> canQueue)
        {
            this.ledger = ledger;
            this.canQueue = canQueue;
            levels = panel.Q<ScrollView>("research-levels").contentContainer;
            view = panel.Q<ScrollView>("research-view");
            canvas = view.Q("research-tree");
            foreach (var project in ledger.Projects)
            {
                if (ledger.IsUpgrade(project.Id)) continue;
                var tile = new Button(() => select(project.Id)) { name = "study-" + project.Id, userData = project.Id };
                tile.AddToClassList("study-node");
                tile.style.width = Width;
                tile.style.height = Height;
                var caption = new Label(Caption(project.Label)) { pickingMode = PickingMode.Ignore, enableRichText = false };
                caption.AddToClassList("study-caption");
                tile.Add(caption);
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("study-state");
                var symbol = HudIcons.Image("research", 16);
                var state = new Label { pickingMode = PickingMode.Ignore };
                row.Add(symbol);
                row.Add(state);
                tile.Add(row);
                canvas.Add(tile);
                nodes.Add(project.Id, new Node { Project = project, Group = project.RequiredStageProject ?? "",
                    Tile = tile, State = state, Symbol = symbol });
            }

            var first = ledger.CurrentStage;
            while (first?.Previous != null) first = ledger.FindStage(first.Previous);
            foreach (var page in nodes.Values.GroupBy(n => n.Group).OrderBy(g => Depth(g.Key)))
            {
                string key = page.Key;
                string title = key.Length == 0 ? first?.Label ?? "연구" : ledger.FindUpgradeStage(key)?.Label ?? ledger.Projects.First(p => p.Id == key).Label;
                var tab = new Button(() => select(Preferred(page).Project.Id)) { text = title, name = "study-level-" + tabs.Count };
                tab.AddToClassList("study-level");
                tabs.Add(key, tab);
                levels.Add(tab);
            }
            canvas.generateVisualContent += Draw;
            view.contentViewport.RegisterCallback<GeometryChangedEvent>(Resize);
        }

        private static string Caption(string label)
        {
            if (label.Length <= 13) return label;
            int split = label.IndexOf(' ', label.Length / 3);
            return split < 0 ? label : label.Substring(0, split) + "\n" + label.Substring(split + 1);
        }

        private int Depth(string gate)
        {
            int depth = 0;
            for (var stage = ledger.FindUpgradeStage(gate); stage?.Previous != null; stage = ledger.FindStage(stage.Previous)) depth++;
            return depth;
        }

        internal void Unbind()
        {
            canvas.generateVisualContent -= Draw;
            view.contentViewport.UnregisterCallback<GeometryChangedEvent>(Resize);
            canvas.Clear();
            levels.Clear();
        }

        private Node Preferred(IEnumerable<Node> choices)
        {
            var list = choices.ToList();
            foreach (var id in ledger.Queue)
            {
                if (nodes.TryGetValue(id, out var waiting) && list.Contains(waiting)) return waiting;
            }
            return list.FirstOrDefault(n => canQueue(n.Project.Id))
                ?? list.FirstOrDefault(n => ledger.TryRead(n.Project.Id, out var state) && !state.IsCompleted) ?? list.First();
        }

        internal string InitialSelection() => nodes.Count == 0 ? null : Preferred(nodes.Values).Project.Id;

        private int Column(Node node)
        {
            if (node.Column >= 0) return node.Column;
            int depth = 0;
            foreach (var id in node.Project.Prerequisites)
            {
                if (!nodes.TryGetValue(id, out var parent) || parent.Group != node.Group) continue;
                depth = Math.Max(depth, Column(parent) + 1);
                node.Parents.Add(parent);
                node.Ancestors.Add(parent);
                node.Ancestors.UnionWith(parent.Ancestors);
            }
            node.Parents.RemoveAll(parent => node.Parents.Any(other => other.Ancestors.Contains(parent)));
            return node.Column = depth;
        }

        internal void Focus(string id)
        {
            if (id == null) return;
            var target = nodes[id];
            if (group != target.Group)
            {
                group = target.Group;
                view.scrollOffset = Vector2.zero;
                shown = new List<Node>();
                foreach (var entry in tabs) entry.Value.EnableInClassList("current", entry.Key == group);
                foreach (var n in nodes.Values)
                {
                    n.Tile.style.display = n.Group == group ? DisplayStyle.Flex : DisplayStyle.None;
                    if (n.Group == group) shown.Add(n);
                }
                var columns = shown.GroupBy(Column).OrderBy(c => c.Key).ToList();
                width = columns.Count * (Width + Gap) - Gap;
                height = columns.Max(c => c.Count()) * Row - (Row - Height);
                canvas.style.width = width;
                canvas.style.height = height;
                foreach (var col in columns)
                {
                    int y = (height - (col.Count() * Row - (Row - Height))) / 2;
                    foreach (var node in col)
                    {
                        node.X = col.Key * (Width + Gap);
                        node.Y = y;
                        node.Tile.style.left = node.X;
                        node.Tile.style.top = node.Y;
                        y += Row;
                    }
                }
                Center();
            }
            foreach (var node in shown) node.Tile.EnableInClassList("current", node == target);
            canvas.MarkDirtyRepaint();
            target.Tile.schedule.Execute(() => { if (target.Tile.panel != null && target.Group == group) view.ScrollTo(target.Tile); });
        }

        private void Resize(GeometryChangedEvent evt) => Center();
        private void Center()
        {
            var bounds = view.contentViewport.contentRect;
            if (float.IsNaN(bounds.width) || float.IsNaN(bounds.height)) return;
            canvas.style.marginLeft = Mathf.Max(8, Mathf.Floor((bounds.width - width) / 2));
            canvas.style.marginTop = Mathf.Max(8, Mathf.Floor((bounds.height - height) / 2));
        }

        internal void Refresh(bool knowledgeChanged)
        {
            if (knowledgeChanged)
            {
                foreach (var entry in tabs)
                {
                    bool locked = entry.Key != "" && ledger.TryRead(entry.Key, out var gate) && !gate.IsCompleted;
                    entry.Value.EnableInClassList("locked", locked);
                    HudIcons.Decorate(entry.Value, locked ? "lock" : "core", 18);
                }
            }
            if (shown == null) return;
            foreach (var node in shown)
            {
                string id = node.Project.Id;
                if (!ledger.TryRead(id, out var state)) continue;
                bool done = state.IsCompleted, queued = state.IsQueued;
                bool open = !done && !queued && canQueue(id);
                node.Tile.EnableInClassList("finished", done);
                node.Tile.EnableInClassList("queued", queued);
                node.Tile.EnableInClassList("locked", !done && !queued && !open);
                HudIcons.SetImage(node.Symbol, done ? "check" : queued ? "clock" : open ? "research" : "lock");
                node.State.text = done ? "완료" : queued ? state.IsActive ? "연구 중" : "예약" : open ? "연구 가능" : "잠김";
            }
            if (knowledgeChanged) canvas.MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            if (shown == null) return;
            var brush = context.painter2D;
            brush.lineWidth = 2;
            foreach (var node in shown)
            foreach (var parent in node.Parents)
            {
                float x = parent.X + Width, y = parent.Y + Height / 2, end = node.Y + Height / 2;
                float middle = node.X - Gap / 2;
                brush.strokeColor = ledger.TryRead(parent.Project.Id, out var state) && state.IsCompleted
                    ? new Color32(122, 189, 150, 255) : new Color32(92, 115, 118, 255);
                brush.BeginPath();
                brush.MoveTo(new Vector2(x, y));
                brush.LineTo(new Vector2(middle, y));
                brush.LineTo(new Vector2(middle, end));
                brush.LineTo(new Vector2(node.X, end));
                brush.Stroke();
            }
        }
    }
}
