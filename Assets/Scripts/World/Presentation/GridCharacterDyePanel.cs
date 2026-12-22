using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCharacterDyePanel : VisualElement
    {
        private enum Channel { Hair, Cloth, Trousers, Accent, Metal, Leather }
        private readonly DropdownField material = new() { name = "dye-material" };
        private readonly List<Channel> channels = new(6);
        private readonly Label error = new();
        private readonly Button[] swatches;
        private readonly Button original;
        private readonly Action changed;
        private ICharacterAppearance source;
        private CharacterAppearanceView shown;
        private string actor;

        internal GridCharacterDyePanel(CharacterPaletteSO palette, Action changed)
        {
            name = "character-dyes"; this.changed = changed;
            material.label = "부위";
            Add(material);
            var paletteRow = new VisualElement { name = "dye-palette" };
            var colors = new VisualElement(); colors.AddToClassList("campaign-command-row");
            colors.style.flexWrap = Wrap.Wrap;
            swatches = new Button[palette == null ? 0 : palette.RowCount];
            for (int i = 0; i < swatches.Length; i++)
            {
                int row = i;
                var button = new Button(() => Apply(row)) { name = "dye-color-" + i, tooltip = palette.DyeName(i) };
                button.AddToClassList("dye-swatch");
                button.style.width = 28; button.style.height = 28;
                button.style.backgroundColor = palette.DyeColor(i);
                colors.Add(button); swatches[i] = button;
            }
            original = new Button(() => Apply(-1)) { name = "dye-original", text = "원색" };
            paletteRow.Add(colors); paletteRow.Add(original);
            Add(paletteRow); Add(error);
            material.RegisterValueChangedCallback(_ => UpdateSelection());
            style.display = DisplayStyle.None;
        }

        internal void Refresh(string id, ICharacterAppearance owner)
        {
            CharacterAppearanceView current = default;
            bool found = id != null && owner != null && owner.TryRead(id, out current);
            bool visible = found && current.Species != null && swatches.Length > 0;
            style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) { actor = null; source = owner; return; }
            bool channelsChanged = shown.AppearanceDyeLabel != current.AppearanceDyeLabel ||
                shown.SeparateClothDyes != current.SeparateClothDyes;
            if (!channelsChanged && actor == id && ReferenceEquals(source, owner) && shown.Revision == current.Revision &&
                shown.Species == current.Species && shown.Form == current.Form) return;
            actor = id; source = owner; shown = current;
            if (channelsChanged) SetChannels();
            error.text = ""; UpdateSelection();
        }

        private void SetChannels()
        {
            var selected = channels.Count == 0 ? Channel.Hair : channels[material.index];
            var labels = new List<string>(6);
            channels.Clear();
            AddChannel(Channel.Hair, shown.AppearanceDyeLabel);
            AddChannel(Channel.Cloth, shown.SeparateClothDyes ? "상의" : "천");
            if (shown.SeparateClothDyes)
            {
                AddChannel(Channel.Trousers, "하의");
                AddChannel(Channel.Accent, "보조색");
            }
            else if (selected is Channel.Trousers or Channel.Accent) selected = Channel.Cloth;
            AddChannel(Channel.Metal, "금속");
            AddChannel(Channel.Leather, "가죽");
            material.choices = labels;
            material.SetValueWithoutNotify(labels[channels.IndexOf(selected)]);

            void AddChannel(Channel channel, string label) { channels.Add(channel); labels.Add(label); }
        }

        private void UpdateSelection()
        {
            int selected = channels[material.index] switch
            {
                Channel.Hair => shown.Dyes.Hair,
                Channel.Cloth => shown.Dyes.Cloth,
                Channel.Trousers => shown.Dyes.Trousers,
                Channel.Accent => shown.Dyes.Accent,
                Channel.Metal => shown.Dyes.Metal,
                Channel.Leather => shown.Dyes.Leather,
                _ => throw new InvalidOperationException()
            };
            original.SetEnabled(selected != -1);
            for (int i = 0; i < swatches.Length; i++) swatches[i].SetEnabled(i != selected);
        }
        private void Apply(int color)
        {
            changed();
            if (source == null || actor == null || !source.TryRead(actor, out var current)) return;
            var d = current.Dyes;
            var channel = channels[material.index];
            int cloth = channel == Channel.Cloth ? color : d.Cloth;
            int metal = channel == Channel.Metal ? color : d.Metal;
            int leather = channel == Channel.Leather ? color : d.Leather;
            int hair = channel == Channel.Hair ? color : d.Hair;
            var next = current.SeparateClothDyes
                ? new CharacterDyes(cloth, metal, leather, hair, channel == Channel.Trousers ? color : d.Trousers,
                    channel == Channel.Accent ? color : d.Accent)
                : new CharacterDyes(cloth, metal, leather, hair);
            if (!source.TryDye(actor, next, out var reason)) { error.text = reason; return; }
            error.text = ""; Refresh(actor, source); changed();
        }
    }
}
