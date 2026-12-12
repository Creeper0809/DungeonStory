using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public enum CharacterRoleKind { Resident, Customer, Guard, Invader }
    public enum CharacterActionKind { Duty, Eat, Rest, VisitShop, Patrol, RaidObjective }

    public static class CharacterActionKeys
    {
        public const string Duty = "character:duty", Eat = "character:eat", Rest = "character:rest",
            VisitShop = "character:visit-shop", Patrol = "character:patrol", RaidObjective = "character:raid-objective";
        private static readonly string[] legacy = { Duty, Eat, Rest, VisitShop, Patrol, RaidObjective };
        public static string FromLegacy(CharacterActionKind action) => (uint)action < (uint)legacy.Length
            ? legacy[(int)action] : throw new ArgumentOutOfRangeException(nameof(action));

    }

    // A location offers only actions it can actually execute for this character.
    public readonly struct CharacterActionOffer
    {
        public string Key { get; }
        private readonly Action execute;
        public CharacterActionOffer(string key, Action execute)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("An action needs a stable key.", nameof(key));
            Key = key; this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
        }
        internal void Execute() => execute();
    }

    // Reused by a character's execution context; selecting from this set allocates no key array.
    public sealed class CharacterActionSet : IReadOnlyList<CharacterActionOffer>, IReadOnlyList<string>
    {
        private readonly CharacterActionOffer[] entries;
        public int Count { get; private set; }
        public CharacterActionSet(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            entries = new CharacterActionOffer[capacity];
        }
        public CharacterActionOffer this[int index] => (uint)index < (uint)Count ? entries[index] : throw new ArgumentOutOfRangeException(nameof(index));
        string IReadOnlyList<string>.this[int index] => this[index].Key;
        public void Clear() { Array.Clear(entries, 0, Count); Count = 0; }
        public void Add(CharacterActionOffer offer)
        {
            if (offer.Key == null) throw new ArgumentException("Missing offered action.");
            for (int i = 0; i < Count; i++) if (entries[i].Key == offer.Key) throw new ArgumentException("Repeated offered action: " + offer.Key);
            if (Count == entries.Length) throw new InvalidOperationException("Action offer capacity exceeded.");
            entries[Count++] = offer;
        }
        public IEnumerator<CharacterActionOffer> GetEnumerator() { for (int i = 0; i < Count; i++) yield return entries[i]; }
        IEnumerator<string> IEnumerable<string>.GetEnumerator() { for (int i = 0; i < Count; i++) yield return entries[i].Key; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public abstract class CharacterRoleBehavior
    {
        public abstract string Select(IReadOnlyList<string> executable);
    }

    public sealed class CharacterRoleAction : CharacterRoleBehavior
    {
        public string Key { get; }
        public CharacterRoleAction(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("An action needs a stable key.", nameof(key));
            Key = key;
        }
        public override string Select(IReadOnlyList<string> executable)
        {
            for (int i = 0; i < executable.Count; i++) if (executable[i] == Key) return Key;
            return null;
        }
    }

    public sealed class CharacterRoleTree
    {
        private readonly CharacterRoleBehavior[] children;
        private static readonly CharacterRoleTree[] standalone =
        {
            Single(CharacterActionKind.Duty), Single(CharacterActionKind.VisitShop),
            Single(CharacterActionKind.Patrol), Single(CharacterActionKind.RaidObjective)
        };
        public static CharacterRoleTree WithoutNeeds(CharacterRoleKind role) => standalone[(int)role];
        private static CharacterRoleTree Single(CharacterActionKind action) => new(new[] { action });

        public CharacterRoleTree(CharacterActionKind[] actions)
        {
            if (actions == null || actions.Length == 0) throw new ArgumentException("A role needs at least one action.");
            children = new CharacterRoleBehavior[actions.Length];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < actions.Length; i++)
            {
                string key = CharacterActionKeys.FromLegacy(actions[i]);
                if (!seen.Add(key)) throw new ArgumentException("Repeated role action: " + actions[i]);
                children[i] = new CharacterRoleAction(key);
            }
        }
        public CharacterRoleTree(CharacterRoleBehavior[] behaviors)
        {
            if (behaviors == null || behaviors.Length == 0) throw new ArgumentException("A role needs at least one behavior.");
            children = (CharacterRoleBehavior[])behaviors.Clone();
            foreach (var behavior in children) if (behavior == null) throw new ArgumentException("Missing role behavior.");
        }
        public string Select(IReadOnlyList<string> executable)
        {
            if (executable == null) throw new ArgumentNullException(nameof(executable));
            foreach (var child in children)
            {
                string selected = child.Select(executable);
                if (selected == null) continue;
                for (int i = 0; i < executable.Count; i++) if (executable[i] == selected) return selected;
                throw new InvalidOperationException("Role behavior selected an action not offered here: " + selected);
            }
            return null;
        }
        public bool TryExecute(IReadOnlyList<CharacterActionOffer> offers)
        {
            if (offers == null) throw new ArgumentNullException(nameof(offers));
            IReadOnlyList<string> keys = offers as IReadOnlyList<string>;
            if (keys == null)
            {
                var snapshot = new string[offers.Count];
                for (int i = 0; i < offers.Count; i++) snapshot[i] = offers[i].Key;
                keys = snapshot;
            }
            string selected = Select(keys);
            if (selected == null) return false;
            for (int i = 0; i < offers.Count; i++) if (offers[i].Key == selected) { offers[i].Execute(); return true; }
            return false;
        }

    }
}
