#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(2000)]
    internal sealed class GridPlayAffinityCapture : MonoBehaviour
    {
        private const string A = "resident", B = "resident-b", C = "resident-c", Site = "table-site";
        private const int Columns = 10, Width = 920, Height = 245;
        private const double Step = .1;
        private enum Take { Neutral, Friend, Wall, Working }
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private readonly List<string> rows = new() {
            "frame\ttake\tseconds\tstage\ta\tb\tc\taAction\tbAction\tcAction\taX\tbX\tcX\tpartner\tab\tac\taSessions\tbSessions\tcSessions\taEvents\tbEvents\tcEvents\twork"
        };
        private GridWorldBehaviour host;
        private GridFacilityView view;
        private GridWorldSaveData baseline;
        private GridWorld template;
        private Func<string> readError;
        private Action<string> finish;
        private RenderTexture target;
        private Texture2D pixels;
        private RenderPipeline.StandardRequest request;
        private string folder, marker;
        private Take take;
        private int frame, steps;
        private bool started, completed, met, chased, moved, resumed, verifiedReload;
        private double firstWork;
        private string Expected => take == Take.Friend ? C : B;

        internal void Initialize(GridWorldBehaviour host, string output, Func<string> readError, Action<string> finish)
        {
            this.host = host;
            this.readError = readError;
            this.finish = finish;
            view = host.GetComponent<GridFacilityView>();
            folder = Path.Combine(output, "play-affinity-frames");
            Directory.CreateDirectory(folder);
            Require(Directory.GetFileSystemEntries(folder).Length == 0, "Play capture requires a fresh output directory.");
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            Require(target.Create(), "Could not allocate play capture texture.");
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            request = new RenderPipeline.StandardRequest { destination = target };
            Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, request), "Camera cannot capture play.");

            template = host.Definition.CreateWorld(Columns, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floor = new BoundaryEdit[Columns];
            for (int x = 0; x < Columns; x++)
                floor[x] = new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            Require(template.TryChangeBoundaries(floor, out _, out var failure), failure.ToString());
            Add(A, 1); Add(B, 3); Add(C, 4);
            baseline = GridWorldPersistence.CaptureForSceneReload(template);
            baseline.residents.clock = 18; // Start of free time in the sandbox's daily routine.
            foreach (var actor in baseline.residents.actors)
                foreach (var need in actor.needs) need.value = need.id == "need:fun" ? .55 : 1;
            Begin();
            var camera = host.WorldCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = (float)Width / Height;
            var basis = host.Coordinates.CellToWorld;
            camera.transform.position = basis.MultiplyPoint3x4(new Vector3(Columns * .5f, 1.55f, 0)) - host.Coordinates.Normal * 10;
            camera.orthographicSize = (Columns + .5f) * basis.MultiplyVector(Vector3.right).magnitude / (2 * camera.aspect);

            void Add(string id, int x) => Require(template.Construction.Workforce.TryAdd(id, At(x), 4) &&
                template.Residents.TryEnroll(id), "Could not enroll " + id);
        }

        private static CellCoord At(int x) => new(x, 1);

        private void Begin()
        {
            baseline.residents.relationships = take == Take.Neutral ? Array.Empty<SavedResidentAffinity>() :
                new[] { new SavedResidentAffinity { first = A, second = C, affinity = 3 } };
            Require(GridWorldPersistence.TryRestoreForSceneReload(baseline, template, out var world, out var error), error);
            if (take == Take.Wall)
            {
                var wall = new BoundaryEdit[3];
                for (int y = 0; y < wall.Length; y++)
                    wall[y] = new BoundaryEdit(new BoundaryCoord(4, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
                Require(world.TryChangeBoundaries(wall, out _, out var failure), failure.ToString());
            }
            if (take == Take.Working) world = StartWork(world);
            host.ReplaceWorld(world, host.Coordinates, Ambient);
            host.SetSimulationSpeed(0);
            started = completed = met = chased = moved = resumed = verifiedReload = false;
            steps = 0;
            marker = "start";
        }

        private GridWorld StartWork(GridWorld world)
        {
            var build = new BuildSpecification(new[] { new ConstructionStage("assembly", 40, Array.Empty<ConstructionMaterial>()) });
            Require(world.Facilities.TryDefineTable("film-table", 1, 1, build), "Could not define table.");
            Require(world.Construction.TryStart(Site, "film-table", At(5), 0, out var error), error);
            foreach (string id in new[] { A, B })
                Require(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Construction, 0), "Could not set construction priority.");
            var start = GridWorldPersistence.CaptureForSceneReload(world);
            start.residents.clock = 0;
            Require(GridWorldPersistence.TryRestoreForSceneReload(start, world, out var working, out error), error);
            for (int i = 0; i < 100 && working.Construction.SiteSnapshots[0].WorkDone == 0; i++) working.Tick(Step, Ambient);
            firstWork = working.Construction.SiteSnapshots[0].WorkDone;
            Require(firstWork > 0 && working.Construction.Workforce.TryReadWorker(C, out var worker) && worker.SiteId == Site,
                "C did not start building the table.");
            start = GridWorldPersistence.CaptureForSceneReload(working);
            start.residents.clock = 18;
            Require(GridWorldPersistence.TryRestoreForSceneReload(start, working, out var result, out error), error);
            return result;
        }

        private void Update()
        {
            if (host == null) return;
            try
            {
                if (readError() is string error) throw new InvalidOperationException(error);
                if (!started) return;
                marker = "";
                if (take == Take.Friend && completed && !verifiedReload)
                {
                    Reload("completed");
                    marker = "completed-reload";
                    verifiedReload = true;
                    return;
                }
                if (completed)
                {
                    if (take == Take.Working) { End(null); return; }
                    take++;
                    Begin();
                    return;
                }
                if (take == Take.Friend && met && !resumed)
                {
                    Reload("meeting");
                    marker = "meeting-reload";
                    resumed = true;
                    met = false;
                    return;
                }
                host.World.Tick(Step, Ambient);
                Require(++steps < 140, "Timed out in play take " + take);
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private void Reload(string name)
        {
            var sandbox = host.GetComponent<GridSandboxTools>();
            var before = host.World;
            var previous = sandbox.SavePath;
            try
            {
                sandbox.SavePath = Path.Combine(folder, name + ".grid.gz");
                Require(sandbox.SaveCheckpoint(), sandbox.LastPersistenceError);
                Require(sandbox.LoadCheckpoint(), sandbox.LastPersistenceError);
            }
            finally { sandbox.SavePath = previous; }
            Require(!ReferenceEquals(before, host.World), "Checkpoint retained the original world.");
        }

        private void LateUpdate()
        {
            if (host == null) return;
            try
            {
                var world = host.World;
                var a = Read(A); var b = Read(B); var c = Read(C);
                var workers = world.Construction.Workforce.WorkerSnapshots;
                Require(workers.Count == 3 && workers[0].Id == A && workers[1].Id == B && workers[2].Id == C, "Worker order changed.");
                int ab = world.Residents.AffinityBetween(A, B), ac = world.Residents.AffinityBetween(A, C);
                int logsA = Events(A), logsB = Events(B), logsC = Events(C);
                string partner = a.PartnerId;
                if (partner != null)
                {
                    Require(partner == Expected && (partner == B ? b : c).PartnerId == A, "Unexpected partner in " + take + ": " + partner);
                    met = true;
                    chased |= a.Action == "Running" || a.Action == "Chasing";
                    moved |= chased && workers[Expected == B ? 1 : 2].Cell.X != (Expected == B ? 3 : 4);
                }
                int credit = a.PlaySessions;
                Require(credit >= 0 && credit <= 1 && credit == logsA && logsB == b.PlaySessions && logsC == c.PlaySessions &&
                    b.PlaySessions == (Expected == B ? credit : 0) && c.PlaySessions == (Expected == C ? credit : 0) &&
                    ab == b.PlaySessions && ac == (take == Take.Neutral ? 0 : 3) + c.PlaySessions, "Play ledger mismatch in " + take);
                double work = take == Take.Working ? world.Construction.SiteSnapshots[0].WorkDone : 0;
                if (take == Take.Working)
                    Require(workers[2].SiteId == Site && workers[2].Stage == ConstructionWorkerStage.Building, "C abandoned the table.");
                if (marker == "meeting-reload") Require(credit == 0 && partner == null, "Unfinished play retained a reward or partner.");
                if (marker == "completed-reload") Require(credit == 1, "Completed play was lost on reload.");
                if (credit == 1)
                {
                    Require(met && chased && moved && (take != Take.Working || work > firstWork), "Play credited before observed movement.");
                    completed = true;
                }
                CaptureFrame();
                rows.Add(string.Join("\t", frame++, take, Format(steps * Step), marker, A, B, C, a.Action, b.Action, c.Action,
                    Pixel(0), Pixel(1), Pixel(2), partner, ab, ac, credit, b.PlaySessions, c.PlaySessions, logsA, logsB, logsC, Format(work)));
                started = true;

                ResidentSnapshot Read(string id)
                {
                    Require(world.Residents.TryRead(id, out var resident), "Missing " + id);
                    return resident;
                }
                int Events(string id)
                {
                    int n = 0;
                    foreach (var entry in world.Residents.GetRecentActivity(id))
                        if (entry.KindId == "journal:paired-play") n += entry.Count;
                    return n;
                }
                int Pixel(int i)
                {
                    Vector2 position = view.GetDisplayedWorkerPosition(workers[i], i);
                    return Mathf.RoundToInt(Width * host.WorldCamera.WorldToViewportPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(position)).x);
                }
            }
            catch (Exception ex) { End(ex.ToString()); }
        }

        private static string Format(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
        private static void Require(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }

        private void CaptureFrame()
        {
            host.WorldCamera.rect = new Rect(0, 0, 1, 1);
            RenderPipeline.SubmitRenderRequest(host.WorldCamera, request);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(folder, $"{frame:D4}.png"), pixels.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; }
        }

        private void End(string error)
        {
            enabled = false;
            File.WriteAllLines(Path.Combine(folder, error == null ? "frames.tsv" : "incomplete.tsv"), rows);
            finish(error);
        }

        private void OnDestroy()
        {
            if (target != null) { target.Release(); Destroy(target); }
            if (pixels != null) Destroy(pixels);
        }
    }
}
#endif
