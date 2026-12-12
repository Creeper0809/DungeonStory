using System;
using UnityEngine;

namespace DungeonStory.World.Industry
{
    public enum FacilityInteractionKind { Bed, Tap, Shelf, Checkout }

    public sealed class FacilityInteraction
    {
        public string Key { get; }
        public FacilityInteractionKind Kind { get; }
        public Vector2 Anchor { get; }
        public float AngleDegrees { get; }
        internal string Item { get; }
        internal int UnitPrice { get; }
        internal double ServiceSeconds { get; }

        internal FacilityInteraction(FacilityInteractionKind kind, Vector2 anchor, float angleDegrees,
            string item, int unitPrice, double serviceSeconds, string key = null)
        {
            if (!Enum.IsDefined(typeof(FacilityInteractionKind), kind) || !float.IsFinite(anchor.x) ||
                !float.IsFinite(anchor.y) || !float.IsFinite(angleDegrees))
                throw new ArgumentException("Invalid facility interaction or anchor.");
            if (kind == FacilityInteractionKind.Shelf && (string.IsNullOrWhiteSpace(item) || unitPrice < 1))
                throw new ArgumentException("A merchandise shelf needs a counted item and a positive unit price.");
            if ((kind == FacilityInteractionKind.Shelf || kind == FacilityInteractionKind.Checkout) &&
                (!double.IsFinite(serviceSeconds) || serviceSeconds <= 0))
                throw new ArgumentException("A shopping interaction needs a positive duration.");
            string identity = key ?? kind.ToString();
            if (identity.Length == 0)
                throw new ArgumentException("A facility interaction needs a nonempty local key.", nameof(key));
            foreach (char character in identity)
                if (character == ':' || char.IsWhiteSpace(character))
                    throw new ArgumentException("A facility interaction key cannot contain whitespace or ':': " + identity, nameof(key));
            Key = identity;
            Kind = kind;
            Anchor = anchor;
            AngleDegrees = angleDegrees;
            Item = item;
            UnitPrice = unitPrice;
            ServiceSeconds = serviceSeconds;
        }
    }
}
