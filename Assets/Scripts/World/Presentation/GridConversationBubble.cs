using System;
using TMPro;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridConversationBubble : VisualElement
    {
        private readonly Image face = new() { name = "conversation-emote", pickingMode = PickingMode.Ignore };
        private static TMP_SpriteAsset atlas;
        private uint current;

        internal GridConversationBubble()
        {
            if (atlas == null) atlas = Resources.Load<TMP_SpriteAsset>("Sprite Assets/EmojiOne");
            if (atlas == null || atlas.spriteSheet == null) throw new InvalidOperationException("Missing EmojiOne conversation atlas.");
            pickingMode = PickingMode.Ignore;
            AddToClassList("conversation-bubble");
            face.AddToClassList("conversation-emote");
            face.image = atlas.spriteSheet;
            Add(face);
            var tail = new VisualElement { pickingMode = PickingMode.Ignore };
            tail.AddToClassList("conversation-bubble-tail");
            Add(tail);
        }

        internal void ShowEmoticon(uint symbol)
        {
            if (current == symbol) return;
            if (!atlas.spriteCharacterLookupTable.TryGetValue(symbol, out var character))
                throw new InvalidOperationException($"Conversation emoji U+{symbol:X} is missing from {atlas.name}.");
            var r = character.glyph.glyphRect;
            float w = atlas.spriteSheet.width, h = atlas.spriteSheet.height;
            face.uv = new Rect(r.x / w, r.y / h, r.width / w, r.height / h);
            current = symbol;
        }
    }
}
