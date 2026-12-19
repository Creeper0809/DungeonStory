using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Persistence;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class DemoDialog
    {
        private readonly VisualElement overlay = new() { name = "demo-dialog" };
        private readonly VisualElement card = new() { name = "demo-card", focusable = true };
        private readonly List<VisualElement> blocked = new();

        internal DemoDialog(VisualElement root, string title, string message)
        {
            foreach (var child in root.Children())
                if (child.enabledSelf) { child.SetEnabled(false); blocked.Add(child); }
            overlay.styleSheets.Add(Resources.Load<StyleSheet>("DemoRun"));
            overlay.Add(card);
            card.Add(new Label(title) { name = "demo-heading" });
            card.Add(new Label(message) { name = "demo-description", enableRichText = false });
            root.Add(overlay);
            card.Focus();
        }

        internal Button Add(string name, string label, Action command)
        {
            var button = new Button(() => { if (overlay.parent != null) command(); })
                { name = name, text = label };
            card.Add(button);
            return button;
        }

        internal static bool HasSave(DemoSaveFile files) =>
            File.Exists(files.Current) || File.Exists(files.Original) || File.Exists(files.Backup);

        internal void ListFiles(DemoSaveFile files, Action<string> select)
        {
            void Slot(string path, string name, string label)
            {
                if (File.Exists(path))
                    Add(name, label + "     " + File.GetLastWriteTime(path).ToString("yyyy.MM.dd  HH:mm"), () => select(path));
            }
            Slot(files.Current, "demo-load-current", "데모 저장");
            Slot(files.Backup, "demo-load-backup", "이전 백업");
            Slot(files.Original, "demo-load-original", "기존 저장  ·  읽기 전용");
        }

        internal void Close()
        {
            overlay.RemoveFromHierarchy();
            foreach (var child in blocked) child.SetEnabled(true);
            blocked.Clear();
        }
    }
}
