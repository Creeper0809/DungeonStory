#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(-10000)]
    public sealed class LateDungeonPlayer : MonoBehaviour
    {
        [SerializeField] private LateDungeonScenarioSO layout;
        [SerializeField] private DemoScenarioSO demo;
        private GridWorld world;
        private string output;
        private int meals, produced;
        private StreamWriter production;
        private void Awake()
        {
            output=Path.GetDirectoryName(Application.consoleLogPath);
            world=layout.Create(out var inputs);
            var args=System.Environment.GetCommandLineArgs();
            int resume=Array.IndexOf(args,"-lateDungeonResume");
            if(resume>=0)
            {
                if(resume+1>=args.Length)throw new ArgumentException("Missing operating save path.");
                var saved=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(args[resume+1]));
                if(!GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var reason))throw new InvalidOperationException(reason);
                world=loaded;
            }
            DemoLaunch.World=world;DemoLaunch.Inputs=inputs;DemoLaunch.Continue=false;DemoLaunch.SavePath=demo.SavePath;
            Application.runInBackground=true;QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
        }
        private IEnumerator Start()
        {
            yield return null;yield return null;
            if(Array.IndexOf(System.Environment.GetCommandLineArgs(),"-lateDungeonObserve")<0)yield break;
            var run=Observe(); bool failed=false;
            while(true)
            {
                object next;
                try { if(!run.MoveNext())break;next=run.Current; }
                catch(Exception error){Debug.LogException(error);failed=true;break;}
                yield return next;
            }
            (run as IDisposable)?.Dispose();
            Debug.Log("LATE_DUNGEON_OPERATION="+(failed?"FAIL":"OBSERVED"));
            Application.Quit(failed?1:0);
        }
        private IEnumerator Observe()
        {
            var host=FindFirstObjectByType<GridWorldBehaviour>();
            File.WriteAllText(Path.Combine(output,"access.txt"),layout.ValidateAccess(world));
            using var intake=new StreamWriter(Path.Combine(output,"meals.tsv")){AutoFlush=true};
            intake.WriteLine("game\tactor\titem\tunits");
            void Meal(string actor,string item,int units)
            {
                meals+=units;
                intake.WriteLine(FormattableString.Invariant($"{world.Facilities.SimulatedSeconds:F3}\t{actor}\t{item}\t{units}"));
            }
            production=new StreamWriter(Path.Combine(output,"production.tsv")){AutoFlush=true};
            production.WriteLine("game\tworker\tfacility\titem\tunits");
            world.Residents.MealConsumed+=Meal;world.FacilitySimulation.ProductionCompleted+=OnProduced;
            using var trace=new StreamWriter(Path.Combine(output,"operation.tsv")){AutoFlush=true};
            trace.WriteLine("wall\tgame\tresidents\tcustomers\tsales\tproduced\tmeals\tcarriedUnits\twalking\tassignedActivity\tnoAssignedActivity");
            using var captures=new StreamWriter(Path.Combine(output,"capture-times.tsv")){AutoFlush=true};
            captures.WriteLine("clip\tframe\twall\tgame");
            var camera=host.WorldCamera;
            var target=new RenderTexture(1280,720,24);target.Create();
            var pixels=new Texture2D(1280,720,TextureFormat.RGBA32,false);
            byte[] bitmap=new byte[54+1280*720*4];
            using(var writer=new BinaryWriter(new MemoryStream(bitmap)))
            {
                writer.Write((ushort)0x4d42);writer.Write(bitmap.Length);writer.Write(0);writer.Write(54);writer.Write(40);writer.Write(1280);writer.Write(720);
                writer.Write((ushort)1);writer.Write((ushort)32);writer.Write(0);writer.Write(1280*720*4);writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(0);
            }
            var panorama=new RenderTexture(3200,800,24);panorama.Create();
            var panoramaPixels=new Texture2D(3200,800,TextureFormat.RGB24,false);
            void Focus(float x,float y,float size)
            {camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y,-10));camera.orthographicSize=size;}
            void Render(string path,RenderTexture destination,Texture2D image)
            {
                RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=destination});
                var old=RenderTexture.active;RenderTexture.active=destination;image.ReadPixels(new Rect(0,0,destination.width,destination.height),0,0,false);RenderTexture.active=old;
                if(Path.GetExtension(path)==".bmp")
                {
                    var data=image.GetRawTextureData<byte>();
                    for(int i=0;i<data.Length;i+=4){bitmap[54+i]=data[i+2];bitmap[55+i]=data[i+1];bitmap[56+i]=data[i];bitmap[57+i]=255;}
                    File.WriteAllBytes(path,bitmap);
                }
                else File.WriteAllBytes(path,image.EncodeToPNG());
            }
            void Capture(string path)=>Render(path,target,pixels);
            try
            {
                host.SetSimulationSpeed(0);camera.aspect=4;Focus(180,55,48);yield return null;yield return null;
                Render(Path.Combine(output,"dungeon-overview.png"),panorama,panoramaPixels);
                camera.ResetAspect();
                Focus(80,64,19);host.SetSimulationSpeed(3);
                double firstGame=world.Facilities.SimulatedSeconds;
                double start=Time.realtimeSinceStartupAsDouble,nextSample=firstGame,nextGuest=firstGame+30;
                int admitted=0,attempt=0;
                int clip=0,frame=0;double nextFrame=0;
                string frames=null;
                string[] buffets=layout.Buffets.ToArray();
                while(world.Facilities.SimulatedSeconds<firstGame+600)
                {
                    double now=Time.realtimeSinceStartupAsDouble-start,game=world.Facilities.SimulatedSeconds;
                    if(now>900)throw new TimeoutException("Actual dungeon operation exceeded wall-clock observation window.");
                    if(game>=nextGuest && admitted<100)
                    {
                        string buffet=buffets[attempt++%buffets.Length];
                        if(world.Shops.TryAdmitDiner(layout.Entry,30,buffet,layout.MenuFor(buffet)))admitted++;
                        nextGuest=game+2;
                    }
                    if(game>=nextSample)
                    {
                        var workers=world.Construction.Workforce.WorkerSnapshots;
                        int walking=workers.Count(w=>w.NextCell.HasValue);
                        int assigned=workers.Count(w=>world.Residents.TryRead(w.Id,out var resident)&&!string.IsNullOrEmpty(resident.ActivityId));
                        trace.WriteLine(FormattableString.Invariant($"{now:F3}\t{game:F3}\t{workers.Count}\t{world.Shops.Customers.Count}\t{world.Shops.CompletedSales}\t{produced}\t{meals}\t{workers.Sum(w=>w.Bag.CountedTotal)}\t{walking}\t{assigned}\t{workers.Count-assigned}"));
                        nextSample=game+5;
                    }
                    if(clip<3 && game>=firstGame+85+clip*90 && frames==null)
                    {
                        frames=Path.Combine(output,"clip-"+clip);Directory.CreateDirectory(frames);
                        if(clip==0)Focus(46,64,13);else if(clip==1)Focus(201,61,14);else Focus(143,47,16);
                        frame=0;nextFrame=now;host.SetSimulationSpeed(1);
                    }
                    if(frames!=null && now>=nextFrame)
                    {
                        Capture(Path.Combine(frames,$"{frame:D5}.bmp"));
                        captures.WriteLine(FormattableString.Invariant($"{clip}\t{frame}\t{now:F4}\t{game:F4}"));
                        frame++;nextFrame=now+.05;
                        if(frame>=300){frames=null;clip++;host.SetSimulationSpeed(3);}
                    }
                    yield return null;
                }
                Capture(Path.Combine(output,"dining-operation.png"));
                var saved=GridWorldPersistence.CaptureForSceneReload(world);
                File.WriteAllText(Path.Combine(output,"operating.json"),JsonUtility.ToJson(saved));
                if(!GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var reason))throw new InvalidOperationException(reason);
                File.WriteAllText(Path.Combine(output,"restore-access.txt"),layout.ValidateAccess(restored));
                File.WriteAllText(Path.Combine(output,"observation.txt"),$"Established city observation. admitted={admitted}; sales={world.Shops.CompletedSales}; produced={produced}; residentMeals={meals}. This is not acceptance of unobserved chains or performance.\n");
            }
            finally
            {
                world.Residents.MealConsumed-=Meal;world.FacilitySimulation.ProductionCompleted-=OnProduced;
                production.Dispose();production=null;
                target.Release();Destroy(target);Destroy(pixels);
                panorama.Release();Destroy(panorama);Destroy(panoramaPixels);camera.ResetAspect();
            }
        }
        private void OnProduced(string actor,string facility,string item,int units)
        {produced+=units;production?.WriteLine(FormattableString.Invariant($"{world.Facilities.SimulatedSeconds:F3}\t{actor}\t{facility}\t{item}\t{units}"));}
    }
}
#endif
