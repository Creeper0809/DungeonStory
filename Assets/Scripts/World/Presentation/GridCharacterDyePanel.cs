using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCharacterDyePanel : VisualElement
    {
        private readonly DropdownField material = new() { choices = new List<string> { "머리·꼬리", "천", "금속", "가죽" }, index = 0 };
        private readonly Label species = new(), error = new();
        private readonly Button[] swatches;
        private readonly Button original;
        private readonly Action changed;
        private ICharacterAppearance source;
        private CharacterAppearanceView shown;
        private string actor;

        internal GridCharacterDyePanel(CharacterPaletteSO palette, Action changed)
        {
            name = "character-dyes"; this.changed = changed;
            Add(species); Add(material);
            var colors = new VisualElement(); colors.AddToClassList("campaign-command-row");
            colors.style.flexWrap = Wrap.Wrap;
            swatches = new Button[palette == null ? 0 : palette.RowCount];
            for (int i = 0; i < swatches.Length; i++)
            {
                int row = i;
                var button = new Button(() => Apply(row)) { name = "dye-color-" + i, tooltip = palette.DyeName(i) };
                button.style.width = 24; button.style.height = 24;
                button.style.backgroundColor = palette.DyeColor(i);
                colors.Add(button); swatches[i] = button;
            }
            original = new Button(() => Apply(-1)) { text = "원색" }; colors.Add(original);
            Add(colors); Add(error);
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
            if (actor == id && ReferenceEquals(source, owner) && shown.Revision == current.Revision &&
                shown.Species == current.Species && shown.Form == current.Form) return;
            actor = id; source = owner; shown = current;
            if (material.choices[0] != current.AppearanceDyeLabel)
            {
                int selection = material.index;
                material.choices = new List<string> { current.AppearanceDyeLabel, "천", "금속", "가죽" };
                material.SetValueWithoutNotify(material.choices[Math.Max(0, selection)]);
            }
            species.text = current.SpeciesLabel; error.text = ""; UpdateSelection();
        }

        private int SelectedColor => material.index switch
        { 0 => shown.Dyes.Hair, 1 => shown.Dyes.Cloth, 2 => shown.Dyes.Metal, _ => shown.Dyes.Leather };
        private void UpdateSelection()
        {
            int selected = SelectedColor;
            original.SetEnabled(selected != -1);
            for (int i = 0; i < swatches.Length; i++) swatches[i].SetEnabled(i != selected);
        }
        private void Apply(int color)
        {
            changed();
            if (source == null || actor == null || !source.TryRead(actor, out var current)) return;
            var d = current.Dyes;
            var next = new CharacterDyes(material.index == 1 ? color : d.Cloth, material.index == 2 ? color : d.Metal,
                material.index == 3 ? color : d.Leather, material.index == 0 ? color : d.Hair);
            if (!source.TryDye(actor, next, out var reason)) { error.text = reason; return; }
            error.text = ""; Refresh(actor, source); changed();
        }
    }
}
