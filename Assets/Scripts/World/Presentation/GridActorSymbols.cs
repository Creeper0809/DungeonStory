using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal interface IGridSymbolCanvas
    {
        void Box(Vector2 center, Vector2 across, Vector2 up, Color32 color, float depth);
    }
    internal interface ICharacterSymbolCanvas
    {
        bool UsesCharacterSprites { get; }
        bool TryDrawCharacter(Vector2 center, Vector2 right, Vector2 up, bool insideFixture = false, Vector2? visibleCorner = null, Vector2? coveredUpperRight = null);
    }

    internal static class GridActorSymbols
    {
        internal const float BodyScale = .6f;
        internal const float PivotHeight = .43f;
        internal const float StandingHeight = BodyScale * PivotHeight;
        private static readonly Color32 Mark = new(210, 231, 226, 255);
        internal static void Resident(IGridSymbolCanvas canvas, Vector2 c, Color32 color, int facing = 1, bool insideFixture = false)
        {
            if (canvas is ICharacterSymbolCanvas figures && figures.TryDrawCharacter(c, Vector2.right * facing, Vector2.up, insideFixture)) return;
            canvas.Box(c, Vector2.right * .085f, Vector2.up * .12f, color, .135f);
            canvas.Box(c + Vector2.up * .145f, Vector2.right * .065f, Vector2.up * .064f, Mark, .136f);
        }
        internal static void Guard(IGridSymbolCanvas canvas, Vector2 c, Color32 color, int facing = 1)
        {
            if (canvas is ICharacterSymbolCanvas figures && figures.TryDrawCharacter(c, Vector2.right * facing, Vector2.up)) return;
            canvas.Box(c, new Vector2(.11f, .06f), new Vector2(-.075f, .14f), color, .140f);
            canvas.Box(c + Vector2.up * .11f, Vector2.right * .075f, Vector2.up * .032f, Mark, .141f);
        }
        internal static void Prone(IGridSymbolCanvas canvas, Vector2 c, Color32 color)
        {
            if (canvas is ICharacterSymbolCanvas figures && figures.TryDrawCharacter(c, Vector2.down, Vector2.right)) return;
            canvas.Box(c, Vector2.right * .125f, Vector2.up * .062f, color, .141f);
            canvas.Box(c + Vector2.right * .16f, Vector2.right * .05f, Vector2.up * .05f, Mark, .142f);
        }
    }
}
