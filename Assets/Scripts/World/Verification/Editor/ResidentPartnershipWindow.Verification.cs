using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    internal sealed partial class ResidentPartnershipWindow
    {
        internal static string[] VerifyControls()
        {
            var preview = CreateInstance<ResidentPartnershipWindow>();
            try
            {
                preview.CreateGUI();
                preview.speed.value = 60;
                preview.run.value = true;
                preview.Advance();
                Assert.That(preview.steps, Is.EqualTo(60), "One update at 60× must advance six game seconds.");
                preview.ResetWorld();
                Assert.That(preview.steps, Is.Zero);
                foreach (var phase in new[] { "호감", "연애", "결혼", "가정" })
                {
                    preview.SeekNext();
                    for (int i = 0; i <= 30 && preview.seeking; i++) preview.Advance();
                    Assert.That(preview.previousPhase, Is.EqualTo(phase));
                    Assert.That(preview.seeking, Is.False);
                }
                Assert.That(preview.history.childCount, Is.EqualTo(5));
                return preview.history.Children().Cast<Label>().Select(label => label.text).ToArray();
            }
            finally { DestroyImmediate(preview); }
        }
    }
}
