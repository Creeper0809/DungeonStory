#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Film the same admission trial in a separate run after the normal world meshes are updated.
    [DefaultExecutionOrder(2000)]
    internal sealed class GridArrivalCapture : MonoBehaviour
    {
        private const int Width = 880, Height = 480;
        private const double FrameStep = .4;
        private GridWorldBehaviour host;
        private Action<string> finish;
        private RenderTexture target;
        private Texture2D pixels;
        private RenderPipeline.StandardRequest request;
        private string root, clip;
        private readonly List<string> rows = new();
        private double next, clockOrigin;
        private bool filmedFullShop, filmedEvacuationStart, filmedLastExit;

        internal void Initialize(GridWorldBehaviour owner, Action<string> onFinish)
        {
            host = owner;
            finish = onFinish;
            root = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "arrival-frames");
            if (Directory.Exists(root)) throw new IOException("Arrival capture requires a fresh directory.");
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            if (!target.Create()) throw new InvalidOperationException("Cannot allocate the arrival camera target.");
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            request = new RenderPipeline.StandardRequest { destination = target };
        }

        private void LateUpdate()
        {
            if (host == null || host.World == null) return;
            try { CaptureArrivals(); }
            catch (Exception ex) { enabled = false; finish(ex.ToString()); }
        }

        private void CaptureArrivals()
        {
            var world = host.World;
            var shop = world.Shops;
            int raid = world.Defense.Entered;
            if (shop.TotalAdmitted == 0) return;
            bool invasion = raid > 0;
            if (invasion && (shop.Customers.Count != 0 || !filmedLastExit))
                throw new InvalidOperationException("Raid began before the filmed evacuation ended.");
            if (!invasion && (filmedLastExit || filmedFullShop && !shop.IsEvacuating)) return;
            string name = invasion ? "raid" : "customers";
            double game = world.Facilities.SimulatedSeconds;
            bool final = invasion ? raid == 200 : shop.IsEvacuating && shop.TotalExited == 200;
            bool milestone = final || (!invasion && !filmedFullShop && shop.TotalAdmitted == 200) ||
                (!invasion && !filmedEvacuationStart && shop.IsEvacuating);
            if (clip != name)
            {
                if (clip == null) clockOrigin = game;
                clip = name;
                Directory.CreateDirectory(Path.Combine(root, clip));
                rows.Clear();
                rows.Add("frame\tgameSeconds\tadmitted\tcustomers\texited\tinvaders\traidEntered");
                next = game;
            }
            if (!milestone && game < next) return;
            next = game + FrameStep;
            var camera = host.WorldCamera;
            var coords = host.Coordinates;
            var oldPosition = camera.transform.position;
            float oldSize = camera.orthographicSize;
            var oldRect = camera.rect;
            var oldTarget = RenderTexture.active;
            try
            {
                float x, y, size;
                if (invasion)
                {
                    var entry = GridAreaDefenseTrial.GetEntry(raid - 1, out _);
                    x = entry.X - 4f; y = 19; size = 3.9f;
                }
                else
                {
                    x = 11; y = 18; size = Mathf.Max(6.5f, 12.5f * coords.CellWidth / coords.CellHeight * Height / Width);
                }
                var focus = coords.CellToWorld.MultiplyPoint3x4(new Vector3(x + .5f, y + .5f, 0));
                camera.transform.position = focus - coords.Normal * 10;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.orthographicSize = size * coords.CellHeight;
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                pixels.Apply();
                int frame = rows.Count - 1;
                File.WriteAllBytes(Path.Combine(root, clip, $"{frame:D4}.png"), pixels.EncodeToPNG());
                rows.Add(FormattableString.Invariant($"{frame}\t{game-clockOrigin:F2}\t{shop.TotalAdmitted}\t{shop.Customers.Count}\t{shop.TotalExited}\t{world.Defense.ActiveCount}\t{raid}"));
            }
            finally
            {
                RenderTexture.active = oldTarget;
                camera.rect = oldRect;
                camera.orthographicSize = oldSize;
                camera.transform.position = oldPosition;
            }
            if (!invasion && shop.TotalAdmitted == 200) filmedFullShop = true;
            if (!invasion && shop.IsEvacuating) filmedEvacuationStart = true;
            if (!final) return;
            File.WriteAllLines(Path.Combine(root, clip, "frames.tsv"), rows);
            if (!invasion) { filmedLastExit = true; return; }
            enabled = false;
            finish(null);
        }

        private void OnDestroy()
        {
            if (pixels != null) Destroy(pixels);
            if (target != null) { target.Release(); Destroy(target); }
        }
    }
}
#endif
