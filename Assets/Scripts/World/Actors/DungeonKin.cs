using System;
using System.Collections.Generic;
using DungeonStory.World.Persistence;
using UnityEngine;

namespace DungeonStory.World.Runtime
{
    public readonly struct KinShape
    {
        public Vector2 Start { get; }
        public Vector2 End { get; }
        public float Width { get; }
        public Color32 Color { get; }
        internal KinShape(Vector2 start, Vector2 end, float width, Color32 color)
        { Start = start; End = end; Width = width; Color = color; }
    }

    public readonly struct KinAppearance
    {
        public string FormId { get; }
        public IReadOnlyList<KinShape> Parts { get; }
        internal KinAppearance(string formId, List<KinShape> parts)
        {
            FormId = formId; Parts = new List<KinShape>(parts).AsReadOnly();
        }
    }

    // Only settlement members have an entry. Skills stay on the worker, injuries on the body.
    public sealed class DungeonKin
    {
        private readonly Dictionary<string, (string origin, string favorite, string form)> members = new(StringComparer.Ordinal);
        private readonly Dictionary<string, KinAppearance> forms = new(StringComparer.Ordinal);
        public void RegisterForm(KinAppearance form) => forms.Add(form.FormId, form);
        public void CopyDefinitionsTo(DungeonKin other)
        {
            foreach (var form in forms.Values) other.RegisterForm(form);
        }
        public bool KnowsForm(string id) => id != null && forms.ContainsKey(id);
        public bool TryReadAppearance(string id, out KinAppearance appearance)
        {
            appearance = default;
            return id != null && members.TryGetValue(id, out var entry) && entry.form != null &&
                forms.TryGetValue(entry.form, out appearance);
        }
        public bool TryReadOrigin(string id, out string origin, out string favorite)
        {
            members.TryGetValue(id ?? string.Empty, out var entry);
            origin = entry.origin; favorite = entry.favorite;
            return origin != null;
        }
        public void AdmitPatron(string id, string origin, string favorite) => members.Add(id, (origin, favorite, null));
        public void AdmitConverted(string id, string form) => members.Add(id, (null, null, form));
        public SavedKin[] Capture()
        {
            var result = new SavedKin[members.Count];
            int i = 0;
            foreach (var entry in members)
                result[i++] = new SavedKin { id = entry.Key, origin = entry.Value.origin, favoriteItem = entry.Value.favorite, form = entry.Value.form };
            return result;
        }
        public void Restore(SavedKin[] records, Predicate<string> isSettled, Func<string,string,bool> validBackground)
        {
            if (records == null) throw new ArgumentException("Missing kin roster.");
            foreach (var r in records)
            {
                if (r == null || string.IsNullOrWhiteSpace(r.id) || !isSettled(r.id) ||
                    string.IsNullOrWhiteSpace(r.origin) == string.IsNullOrWhiteSpace(r.form))
                    throw new ArgumentException("Invalid settled kin record.");
                if (!string.IsNullOrWhiteSpace(r.form))
                {
                    if (!string.IsNullOrEmpty(r.favoriteItem) || !KnowsForm(r.form)) throw new ArgumentException("Unknown monster form: " + r.form);
                    AdmitConverted(r.id, r.form);
                }
                else
                {
                    string favorite = string.IsNullOrEmpty(r.favoriteItem) ? null : r.favoriteItem;
                    if (!validBackground(r.origin, favorite)) throw new ArgumentException("Unknown origin or favorite on " + r.id);
                    AdmitPatron(r.id, r.origin, favorite);
                }
            }
        }
    }
}

namespace DungeonStory.World.Persistence
{
    [Serializable] public sealed class SavedKin
    {
        public string id, origin, favoriteItem, form;
    }
}
