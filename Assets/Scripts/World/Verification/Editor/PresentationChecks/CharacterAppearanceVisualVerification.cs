#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Equipment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEditor;

namespace DungeonStory.World.Presentation
{
    // Editor-only observation of the actual compositor; never compiled into a Player API.
    public static class CharacterAppearanceVisualVerification
    {
        public static void VerifySilhouette(string output)
        {
            var log = new List<string>();
            var catalogue = Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog");
            Require(catalogue != null,"authored appearance catalogue");
            using var serialized = new SerializedObject(catalogue);
            var styles = serialized.FindProperty("styles");
            Require(styles.arraySize > 0,"authored native styles");
            using var atlas = new CharacterPaletteAtlas();
            var equipment = Array.Empty<DungeonStory.World.Equipment.EquippedItemView>();
            for (int i=0;i<styles.arraySize;i++)
            {
                var asset = styles.GetArrayElementAtIndex(i).objectReferenceValue as CharacterVisualStyleSO;
                Require(asset != null,"authored style reference");
                var style = asset.Compile();
                using var first = atlas.Acquire(style,equipment,new CharacterDyes(0,0,0,0),0);
                using var second = atlas.Acquire(style,equipment,new CharacterDyes(0,0,0,0),0);
                Require(ReferenceEquals(first.Silhouette,second.Silhouette) && first.Sprite==second.Sprite,"same atlas entry shares immutable silhouette");
                CompareSilhouette(first.Sprite,first.Silhouette);
                var shared = first.Silhouette;
                var beforeFloor = shared.Floor; var beforeHeight = shared.BodyHeight;
                first.Release();
                Require(first.Silhouette==null && second.Silhouette==shared,"one lease release preserves the other lease");
                using (var third = atlas.Acquire(style,equipment,new CharacterDyes(0,0,0,0),0))
                    Require(ReferenceEquals(third.Silhouette,shared),"reacquire while leased shares the original metadata");
                second.Release();
                using var replacement = atlas.Acquire(style,equipment,new CharacterDyes(1,0,0,0),0);
                using var reacquired = atlas.Acquire(style,equipment,new CharacterDyes(0,0,0,0),0);
                Require(!ReferenceEquals(reacquired.Silhouette,shared),"a recycled atlas slot creates metadata for its new entry");
                Require(shared.Floor==beforeFloor && shared.BodyHeight==beforeHeight,"retired entry metadata stays immutable");
                CompareSilhouette(replacement.Sprite,replacement.Silhouette);
                CompareSilhouette(reacquired.Sprite,reacquired.Silhouette);
                log.Add("PASS authored silhouette, shared lease, release, recycled slot and reacquire: "+asset.name);
            }
            const int width=32,height=32;
            var pixels=new Color32[width*height];
            CheckPixels(pixels,new Vector2(.5f,.5f),"empty");
            // Both sides of the old float alpha .5 boundary, plus enough edges to exercise the twelve-point selection.
            for(int y=1;y<height;y+=2) for(int x=1;x<width-1;x++)
                pixels[y*width+x]=new Color32(20,40,60,(byte)(x%3==0?127:128));
            pixels[width+1]=new Color32(255,255,255,255);
            CheckPixels(pixels,new Vector2(.5f,.5f),"alpha127/128 and more than twelve candidates");
            CheckPixels(pixels,new Vector2(.17f,.83f),"different pivot");
            log.Add("PASS empty image, alpha threshold, edge selection and different pivot match original sprite.GetPixels algorithm.");
            File.WriteAllLines(output,log);

            void CheckPixels(Color32[] source,Vector2 pivot,string label)
            {
                var texture=new Texture2D(width,height,TextureFormat.RGBA32,false,false);
                Sprite sprite=null;
                try
                {
                    texture.SetPixels32(source); texture.Apply(false,false);
                    sprite=Sprite.Create(texture,new Rect(0,0,width,height),pivot,64,0,SpriteMeshType.FullRect);
                    CompareSilhouette(sprite,CharacterSilhouette.Compile(source,width,height,sprite.pivot,sprite.pixelsPerUnit));
                }
                finally
                {
                    if(sprite) UnityEngine.Object.DestroyImmediate(sprite);
                    UnityEngine.Object.DestroyImmediate(texture);
                }
                log.Add("PASS synthetic silhouette: "+label);
            }
        }
        private static void CompareSilhouette(Sprite sprite,CharacterSilhouette actual)
        {
            var expected=CharacterWaterDrops.FindEdges(sprite,out float floor,out float bodyHeight);
            Require(actual!=null && actual.Floor==floor && actual.BodyHeight==bodyHeight && actual.EdgeCount==expected.Length,
                "silhouette dimensions match original algorithm");
            for(int i=0;i<expected.Length;i++) Require(actual.EdgeAt(i)==expected[i],"silhouette selected edge "+i);
        }

        public static Vector2 ReadRenderedWorker(GridFacilityView view,string actor,out double seconds)
        {
            Require(view.TryReadRenderedWorker(actor,out var point,out seconds) && double.IsFinite(seconds),
                "actual submitted worker pose and its render clock");
            return point;
        }
        public static float NativeMotionPixelSize(GridWorld world,string actor,GridWorldBehaviour host)
        {
            var catalog=host.Definition.CharacterAppearance;
            using var composer=new CharacterAppearanceComposer(catalog);
            world.Appearance.TryRead(actor,out var look);
            var plan=composer.GetPlan(actor,world.Bodies.ReadBodyPlan(actor),world.EquipmentQuery.ReadLoadout(actor),
                (id,part)=>world.Bodies.TryReadPart(id,part,out var value)&&!value.Missing,world.Bodies.AttachmentRevision(actor),look,world.Bodies);
            return plan.NativePixelScale && plan.Pieces.Count>0 ? plan.WorldScale/plan.Pieces[0].Sprite.pixelsPerUnit : 0;
        }

        public static void VerifyMotion(GridWorld world,string actor,string output)
        {
            double step=world.WorkStepDurationSeconds;
            var motion=new CharacterMotion();
            motion.Observe(Vector2.zero,0,step,false);
            motion.Observe(Vector2.right*.1f,step,step,true);
            Require(Mathf.Abs(motion.Read(step*1.5).x-.05f)<.00001f,"intermediate position");
            Require(motion.Read(step*3)==Vector2.right*.1f,"no overshoot after stop");
            var frozen=motion.Read(step*1.5);
            Require(motion.Read(step*1.5)==frozen,"paused clock preserves position");
            motion.Observe(Vector2.zero,step*1.5,step,true);
            Require(motion.Read(step*1.5)==frozen,"turn starts at the current position");
            motion.Observe(Vector2.up,step*2,step,false);
            Require(motion.Read(step*2)==Vector2.up,"furniture pose resets");
            motion.Observe(Vector2.one*10,step*3,step,true);
            Require(motion.Read(step*3)==Vector2.up,"distance alone does not identify a map transfer");
            motion.Reset(); motion.Observe(Vector2.one*10,step*3,step,true);
            Require(motion.Read(step*3)==Vector2.one*10,"explicit relocation resets");
            var bedEntry = new CharacterBedEntry();
            var bed = new Vector2(1, -.2f);
            var bedPoint = bedEntry.Read(Vector2.zero, Vector2.right * .4f, bed, 0, 0, 2, false, 1, out var bedBlend);
            Require(bedPoint == Vector2.zero && bedBlend == 0, "bed entry preserves the last displayed standing position");
            bedPoint = bedEntry.Read(Vector2.zero, Vector2.right * .4f, bed, .3, .3, 2, true, 1, out bedBlend);
            Require(Mathf.Abs(bedPoint.x - .6f) < .00001f && bedPoint.y == 0 && bedBlend == 0,
                "bed approach finishes the stride and remains standing at actual walking speed");
            bedPoint = bedEntry.Read(Vector2.zero, Vector2.right * .4f, bed, .5, .5, 2, true, 1, out bedBlend);
            Require(bedPoint == Vector2.right && bedBlend == 0, "reclining starts only after reaching the bed");
            bedPoint = bedEntry.Read(Vector2.zero, Vector2.right * .4f, bed, .775, .775, 2, true, 1, out bedBlend);
            Require(Mathf.Abs(bedBlend - .5f) < .00001f && Vector2.Distance(bedPoint, new Vector2(1, -.1f)) < .00001f,
                "bed position and reclining axes share one transition clock");
            bedPoint = bedEntry.Read(bed, Vector2.right, bed, 5, 3, 2, false, 1, out bedBlend);
            Require(bedPoint == bed && bedBlend == 1, "already occupied bed resumes its pose after a visibility reset");
            bedPoint = bedEntry.Read(bed, Vector2.right, bed, 5.1, 3.1, 2, true, 0, out bedBlend);
            Require(bedPoint == Vector2.right && bedBlend == 0, "bed exit position and axes use the same standing blend");
            var poseMotion=new CharacterPoseOffset();
            poseMotion.Observe(Vector2.zero,0,2,false);
            poseMotion.Observe(Vector2.right*.4f,0,2,true);
            Require(poseMotion.Read(.1)==Vector2.right*.2f,"seat approach uses actual walking speed");
            poseMotion.Observe(Vector2.zero,.1,2,true);
            Require(poseMotion.Read(.1)==Vector2.right*.2f,"seat exit preserves its displayed position");
            Require(poseMotion.Read(.2)==Vector2.zero,"seat exit returns at actual walking speed");
            poseMotion.Observe(Vector2.right*.4f,.2,2,true,.4);
            Require(poseMotion.Read(.3)==Vector2.zero,"local alignment waits for the logical stride");
            Require(Mathf.Abs(poseMotion.Read(.5).x-.2f)<.00001f,"alignment starts after locomotion without adding speed");
            motion.Reset();motion.Observe(Vector2.zero,0,step,true);
            Require(motion.Read(0)==Vector2.zero,"world/visibility reset");
            motion.Reset(); motion.Observe(Vector2.zero,0,step,false,1);
            var previous=Vector2.zero; double previousTime=0;
            foreach(double now in new[]{.18,.31,.49,.65,.82,1.04,1.19,1.37})
            {
                // Integer work ticks observed by irregular rendering frames.
                float logical=(float)(Math.Floor(now/step)*step);
                motion.Observe(Vector2.right*logical,now,step,true,1);
                var displayed=motion.Read(now);
                Require(Vector2.Distance(previous,displayed)<=now-previousTime+.00001,
                    "batched work ticks retain the actual walking speed");
                previous=displayed;previousTime=now;
            }
            motion.Observe(Vector2.right*2,1.5,step,true,1);
            var last=motion.Read(1.5);
            Require(Vector2.Distance(last,motion.Read(1.55))<=.05001,
                "long observation cannot compress into one tick");
            var combined=motion.Read(1.55)+Vector2.right*.25f;
            motion.Rebase(Vector2.right*.25f);
            motion.Observe(Vector2.right*3,1.55,step,true,1);
            Require((motion.Read(1.55)-combined).sqrMagnitude<.000001f,
                "changing locomotion anchor preserves the combined pose");

            foreach (float direction in new[] { -1f, 1f })
            {
                motion.Reset(); motion.Observe(Vector2.zero,0,.1,false,2.5f);
                var arc = new Vector2(.25f,.8f*direction);
                motion.Observe(arc,.1,.1,true,2.5f,true);
                Require(Vector2.Distance(motion.Read(.2),arc)<.00001f,"jump/fall is not delayed by walking speed");
                var contact = new Vector2(.5f,direction);
                motion.Observe(new Vector2(.7f,1.7f*direction),.2,.1,true,2.5f,true,contact);
                double contactAt=motion.WaypointAt;
                Require(Vector2.Distance(motion.Read(contactAt),contact)<.00001f,"consecutive ledges retain exact landing");
                double midway=(.2+contactAt)*.5;
                var before=motion.Read(midway);
                motion.Observe(new Vector2(.8f,1.8f*direction),midway,.1,true,2.5f,true);
                Require(Vector2.Distance(motion.Read(midway),before)<.00001f,"retarget does not teleport");
                Require(Math.Abs(motion.WaypointAt-contactAt)<.00001 && Vector2.Distance(motion.Read(contactAt),contact)<.00001f,
                    "next observation cannot cut across an unfinished landing");
                motion.Observe(Vector2.one,contactAt,.1,false);
                Require(motion.Read(contactAt)==Vector2.one,"rebind discards old landing");
            }

            var root=new GameObject("Motion contract");
            var catalog=Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog");
            using var composer=new CharacterAppearanceComposer(catalog);
            using var batch=new CharacterSpriteBatch(root.transform,"Motion body",catalog);
            world.Appearance.TryRead(actor,out var appearance);
            var plan=composer.GetPlan(actor,world.Bodies.ReadBodyPlan(actor),world.EquipmentQuery.ReadLoadout(actor),
                (id,part)=>world.Bodies.TryReadPart(id,part,out var value)&&!value.Missing,world.Bodies.AttachmentRevision(actor),appearance,world.Bodies);
            var sprite=plan.Pieces[0].Sprite;
            Require(sprite.texture.filterMode==FilterMode.Point,"point-filtered source pixels");
            try
            {
                Draw(new Vector2(2,2));
                world.Tick(step,new DungeonStory.World.Environment.EnvironmentStepInputs(20,80));
                Draw(new Vector2(2.1f,2));
                var filters=root.GetComponentsInChildren<MeshFilter>();
                var before=new Vector3[filters.Length][];
                var uv=new Vector2[filters.Length][];
                for(int i=0;i<filters.Length;i++){before[i]=filters[i].sharedMesh.vertices;uv[i]=filters[i].sharedMesh.uv;}
                world.Tick(step*.5,new DungeonStory.World.Environment.EnvironmentStepInputs(20,80));
                batch.End(); // Same retained-pose upload used by Animate, within this synchronous check.
                Vector3? translation=null;int movingMeshes=0;
                for(int i=0;i<filters.Length;i++)
                {
                    var mesh=filters[i].sharedMesh;var after=mesh.vertices;
                    if(after.Length==0||before[i].Length==0)continue;
                    var delta=after[0]-before[i][0];
                    if(delta.sqrMagnitude<.000001f)continue;
                    movingMeshes++;
                    if(translation.HasValue)Require((delta-translation.Value).sqrMagnitude<.000001f,"body/cargo/shadow shared translation");
                    translation=delta;
                    // Only active indices count; reserved buffer capacity has unused vertices.
                    foreach(int index in mesh.triangles)
                        Require(((after[index]-before[i][index])-delta).sqrMagnitude<.000001f,"rigid pixel geometry");
                    var nextUv=mesh.uv;
                    for(int v=0;v<uv[i].Length;v++)Require(uv[i][v]==nextUv[v],"source UV unchanged");
                }
                Require(movingMeshes==4,"body, sprite/geometry cargo and contact shadow all move between ticks");
                // Reproduce an interrupted shoreline hop. Its logical cell never reached the far bank.
                batch.Begin(world,Matrix4x4.identity);
                batch.Draw(actor,new Vector2(2,2),Vector2.right,Vector2.up,Color.white,locomotionAnchor:new Vector2(2,2),poseSpeed:1,flightLanding:new Vector2(3,1));batch.End();
                world.Tick(.1,new DungeonStory.World.Environment.EnvironmentStepInputs(20,80));
                batch.Begin(world,Matrix4x4.identity);
                batch.Draw(actor,new Vector2(2.2f,2.4f),Vector2.right,Vector2.up,Color.white,locomotionAnchor:new Vector2(2.2f,2.4f),poseSpeed:1,flightLanding:new Vector2(3,1));batch.End();
                world.Tick(.1,new DungeonStory.World.Environment.EnvironmentStepInputs(20,80));
                batch.Begin(world,Matrix4x4.identity);
                batch.Draw(actor,new Vector2(2,2),Vector2.right,Vector2.up,Color.white,locomotionAnchor:new Vector2(2,2),poseSpeed:1);batch.End();
                for(int i=0;i<8;i++)
                {
                    world.Tick(.05,new DungeonStory.World.Environment.EnvironmentStepInputs(20,80));batch.End();
                    Require(batch.TryReadDisplayPosition(world,actor,out var returned),"interrupted hop retains displayed actor");
                    Require(returned.x<=2.22f,"cancelled hop must not visit unreached landing before returning");
                }
                File.WriteAllText(output,"PASS interrupted shoreline hop never visits unreached landing; midpoint/stop/turn/pause/pose/explicit relocation/reset/seat approach and exit speed; real body-clothing mesh, carried item and shadow use identical translation; active vertex geometry and UV preserved; source Point filter. Controlled rendering-component inputs; supplied world clock advanced through ordinary ticks.\n");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            void Draw(Vector2 center)
            {
                batch.Begin(world,Matrix4x4.identity);batch.Draw(actor,center,Vector2.right,Vector2.up,Color.white);
                Require(batch.TryReadCarriedItemPosition(actor,out var hand),"native cargo anchor");
                batch.DrawCarriedItem(actor,sprite,hand,.145f,.25f,Color.white);
                batch.DrawCarriedQuad(actor,hand,Vector2.right*.1f,Vector2.up*.1f,.146f,Color.white);batch.End();
            }
        }

        public static void VerifyDigestionProfiles(GridWorld world,string actor,string ordinary,string output)
        {
            using var composer=new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            world.Appearance.TryRead(actor,out var look);world.Appearance.TryRead(ordinary,out var normal);
            var profile=composer.Style(look).Digestion;
            Require(profile.TryFood("survival:preserved_food",out var solid)&&profile.TryFood("stew",out _),"two real food definitions");
            profile.TryFood("stew",out var stew);
            Require(solid.Seconds>stew.Seconds&&solid.Fragments!=stew.Fragments&&solid.Primary!=stew.Primary,"food parameters differ");
            using var view=new CharacterDigestionView(composer);
            view.Bind(world);
            // Component inputs only: the separate capture verifies the actual public meal event.
            view.ObserveMeal(actor,"survival:preserved_food",1,100,profile);view.Prepare(100);
            view.ObserveMeal(actor,"stew",1,105,profile);view.Prepare(105);
            Require(view.Read(actor,out _).y==2,"second meal preserves the first");
            Require(view.Texture.GetPixel(0,0).r==100&&view.Texture.GetPixel(0,1).r==105,"independent start times");
            view.Prepare(105+stew.Seconds+.01);
            Require(view.Read(actor,out _).y==1&&view.Texture.GetPixel(0,0).r==100,"only the earlier expiry is removed");
            view.Prepare(100+solid.Seconds+.01);Require(view.Read(actor,out _).y==0,"all contents expire");
            for(int i=0;i<5;i++)view.ObserveMeal(actor,"stew",1,200+i,profile);
            view.ObserveMeal("second-actor","stew",2,204,profile);view.Prepare(204);
            Require(view.Read(actor,out _).y==5&&view.Read("second-actor",out _).y==1,"independent actors and repeated servings");
            view.ObserveMeal(actor,"unmapped-item",1,204,profile);
            view.ObserveMeal(ordinary,"stew",1,204,composer.Style(normal)?.Digestion);
            view.Prepare(204);Require(view.Read(actor,out _).y==5&&view.Read(ordinary,out _).y==0,"explicitly disabled appearance");
            view.Bind(null);Require(view.Read(actor,out _).y==0,"world unbind clears transient state");
            File.WriteAllText(output,"PASS component observations using real SO definitions: distinct food colors/counts/durations, overlapping meals, independent expiry, five servings, separate actors, unmapped food, ordinary body, unbind. Actual gameplay/event proof is digestion.txt.\n");
        }
        public static int CountVisibleStomach(GridWorld world,string actor)
        {
            using var composer=new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            Require(world.Appearance.TryRead(actor,out var look),"digestion appearance");
            var region=composer.Style(look).Digestion.Region;
            var sprite=composer.GetPlan(actor,world.Bodies.ReadBodyPlan(actor),world.EquipmentQuery.ReadLoadout(actor),
                (a,s)=>world.Bodies.TryReadPart(a,s,out var part)&&!part.Missing,world.Bodies.AttachmentRevision(actor),look).Pieces[0].Sprite;
            Require(composer.TryLiquid(sprite.texture,out var liquid),"digestion mask");
            int count=0;
            for(int y=0;y<128;y++)for(int x=0;x<128;x++)
                if(new Vector2((x-region.x)/region.z,(y-region.y)/region.w).sqrMagnitude<1 &&
                    liquid.GetPixel((int)sprite.rect.x+x,(int)sprite.rect.y+y).r>.01f)count++;
            return count;
        }
        public static void VerifySharedBatchAtlas(GridWorld world,string actor,string output)
        {
            var catalog = Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog");
            using var atlas = new CharacterPaletteAtlas();
            using var first = new CharacterAppearanceComposer(catalog, true, atlas);
            using var second = new CharacterAppearanceComposer(catalog, true, atlas);
            using var standalone = new CharacterAppearanceComposer(catalog);
            world.Appearance.TryRead(actor, out var look);
            var equipment = world.EquipmentQuery.ReadLoadout(actor);
            CharacterDrawPlan Read(CharacterAppearanceComposer composer) => composer.GetPlan(actor,
                world.Bodies.ReadBodyPlan(actor), equipment,
                (id,part)=>world.Bodies.TryReadPart(id,part,out var value)&&!value.Missing,
                world.Bodies.AttachmentRevision(actor), look, world.Bodies);
            var a = Read(first); var b = Read(second); var expected = Read(standalone);
            Require(a.Pieces.Count == 1 && a.Pieces[0].Sprite == b.Pieces[0].Sprite, "role batches share the same leased atlas tile");
            first.Publish(); second.Publish();
            var actualPixels = Pixels(b.Pieces[0].Sprite); var expectedPixels = Pixels(expected.Pieces[0].Sprite);
            Require(actualPixels.Length == expectedPixels.Length, "shared atlas pixel count");
            for (int i=0;i<actualPixels.Length;i++) Require(actualPixels[i].Equals(expectedPixels[i]), "shared atlas pixel "+i);
            first.Dispose();
            Require(b.Pieces[0].Sprite && ReferenceEquals(Read(second),b), "disposing one batch preserves the other plan and texture");
            using var third = new CharacterAppearanceComposer(catalog, true, atlas);
            Require(Read(third).Pieces[0].Sprite == b.Pieces[0].Sprite, "new role reacquires the live shared tile");
            File.WriteAllText(output,"PASS shared role atlas matches standalone pixels; disposing one composer preserves other leases; new composer reuses the live tile.\n");
        }

        public static void VerifyRainExposureReuse(GridWorld world,string actor,string output)
        {
            using var composer = new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            Require(world.Appearance.TryRead(actor,out var appearance),"first authored appearance");
            var style = composer.Style(appearance);
            Require(style != null,"authored style");
            var first = world.EquipmentQuery.ReadLoadout(actor);
            Require(first.Count > 0,"authored clothing set");
            var second = new DungeonStory.World.Equipment.EquippedItemView[first.Count];
            for (int i = 0; i < first.Count; i++) second[i] = first[i];
            using var water = new CharacterClothingWetness();
            var row = water.Allocate(); var other = water.Allocate();
            water.Observe(row,first,style,0,0,0,Vector3.zero);
            water.Observe(other,second,style,0,0,0,Vector3.zero);
            Require(ReferenceEquals(row.Exposure,other.Exposure),"matching definitions share immutable exposure");
            Compare(first,row);
            var shared = row.Exposure;
            var reversed = new DungeonStory.World.Equipment.EquippedItemView[first.Count];
            for (int i = 0; i < first.Count; i++) reversed[i] = first[first.Count-1-i];
            water.Observe(row,reversed,style,0,0,0,Vector3.zero);
            Compare(reversed,row);
            bool distinctOrder = false;
            for (int i = 0; i < first.Count; i++) distinctOrder |= !ReferenceEquals(first[i].Definition,reversed[i].Definition);
            if (distinctOrder) Require(!ReferenceEquals(shared,row.Exposure),"ordered layers have separate exposure entries");
            water.Observe(row,Array.Empty<DungeonStory.World.Equipment.EquippedItemView>(),style,0,0,0,Vector3.zero);
            Require(row.Exposure.Count == 0,"removal clears exposed clothing");
            water.Observe(row,first,style,0,0,0,Vector3.zero);
            Require(ReferenceEquals(shared,row.Exposure),"rewear reuses coverage without sharing garment water");
            water.Clear();
            row = water.Allocate();
            water.Observe(row,first,style,0,0,0,Vector3.zero);
            Compare(first,row);
            Require(!ReferenceEquals(shared,row.Exposure),"world clear releases old exposure entries");
            Require(style.Wetness && style.Wetness.RefreshSeconds>0,"bounded wetness sampling profile");
            using var continuous = new CharacterClothingWetness();
            using var sampled = new CharacterClothingWetness();
            var fastRow=continuous.Allocate();var slowRow=sampled.Allocate();
            continuous.Observe(fastRow,first,style,0,0,0,Vector3.zero);
            sampled.Observe(slowRow,first,style,0,0,0,Vector3.zero);
            double last=0;
            float held=0,maxError=0;
            for(int step=1;step<=8000;step++)
            {
                double now=step*.001;
                float rain=step<=4000?1:0;
                float actual=continuous.Observe(fastRow,first,style,now,.001f,rain,Vector3.zero);
                if(now-last>=style.Wetness.RefreshSeconds || step==4000 || step==8000)
                {
                    held=sampled.Observe(slowRow,first,style,now,(float)(now-last),rain,Vector3.zero);
                    last=now;
                }
                // Rendering between samples must not discard a worn, low-water item.
                sampled.Publish(now);
                maxError=Mathf.Max(maxError,Mathf.Abs(held-actual));
            }
            Require(maxError<=1f/255+.0001f,"wetness sample delay is bounded to one R8 step: "+maxError);
            sampled.Observe(slowRow,Array.Empty<DungeonStory.World.Equipment.EquippedItemView>(),style,8,0,0,Vector3.zero);
            sampled.Publish(100);
            Require(sampled.Observe(slowRow,first,style,100,0,0,Vector3.zero)==0,"expired detached film stays dry on rewear");
            File.WriteAllText(output,"PASS actual authored coverage matches uncached calculation; copied loadout snapshots share immutable results; order, removal, rewear and Clear retain exact results. Rain/shelter sampling and rendering between samples stay within one R8 step; detached film expires.\nmaxWetnessError="+maxError+"\n");

            void Compare(IReadOnlyList<DungeonStory.World.Equipment.EquippedItemView> equipment,CharacterClothingWetness.Row observed)
            {
                var expected = new List<float>();
                style.RainExposure(equipment,expected);
                Require(expected.Count == observed.Exposure.Count,"exposure count");
                for (int i = 0; i < expected.Count; i++) Require(expected[i] == observed.Exposure[i],"exact authored rain exposure "+i);
            }
        }

        public static void VerifyContactWetness(GridWorld world,string actor,string ordinary,string output)
        {
            using var composer=new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            using var water=new CharacterClothingWetness();
            world.Appearance.TryRead(actor,out var look);world.Appearance.TryRead(ordinary,out var other);
            var style=composer.Style(look);var ordinaryStyle=composer.Style(other);
            var gear=world.EquipmentQuery.ReadLoadout(actor);var normalGear=world.EquipmentQuery.ReadLoadout(ordinary);
            var row=water.Allocate();var normal=water.Allocate();
            water.Observe(row,gear,style,0,0,0,Vector3.zero);
            float wet=water.Observe(row,gear,style,15,15,0,Vector3.zero);
            Require(wet>.5f,"contact wets garments indoors without rain");
            water.Observe(normal,normalGear,ordinaryStyle,0,0,0,Vector3.zero);
            Require(water.Observe(normal,normalGear,ordinaryStyle,15,15,0,Vector3.zero)==0,"ordinary clothes stay dry indoors");
            water.Observe(row,Array.Empty<DungeonStory.World.Equipment.EquippedItemView>(),style,15,0,0,Vector3.zero);
            Require(water.Observe(row,gear,style,60,0,0,Vector3.zero)==0,"detached garment dries without contact");
            Require(water.Observe(row,gear,style,75,15,0,Vector3.zero)>.5f,"contact resumes on rewear");
            Require(water.Observe(normal,normalGear,ordinaryStyle,30,15,1,Vector3.zero)>0,"rain still wets ordinary garments");
            Require(water.Observe(normal,normalGear,ordinaryStyle,90,60,0,Vector3.zero)==0,"shelter still dries ordinary garments");
            File.WriteAllText(output,"PASS contact indoors, detached drying, rewear, ordinary dry/rain/shelter. Presentation component observations using actual styles and equipment.\n");
        }
        public static void VerifyLiquidMask(GridWorld world,string actor,string ordinary,string output)
        {
            using var composer=new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            int Inspect(string id)
            {
                Require(world.Appearance.TryRead(id,out var look),"liquid appearance");
                var sprite=composer.GetPlan(id,world.Bodies.ReadBodyPlan(id),world.EquipmentQuery.ReadLoadout(id),
                    (a,s)=>world.Bodies.TryReadPart(a,s,out var part)&&!part.Missing,world.Bodies.AttachmentRevision(id),look).Pieces[0].Sprite;
                Require(composer.TryLiquid(sprite.texture,out var liquid),"liquid atlas");
                Require(composer.TryWetSurface(sprite.texture,out var wet),"clothing ownership atlas");
                int count=0;var rect=sprite.rect;
                for(int y=0;y<128;y++)for(int x=0;x<128;x++)
                {
                    var value=liquid.GetPixel((int)rect.x+x,(int)rect.y+y);
                    int owner=Mathf.RoundToInt(wet.GetPixel((int)rect.x+x,(int)rect.y+y).a*255);
                    if(owner>=3)Require(value.r==0,"garment excluded from liquid");
                    if(value.r>0)count++;
                }
                return count;
            }
            int body=Inspect(actor);Require(body>0,"slime body responds");Require(Inspect(ordinary)==0,"ordinary actor remains unchanged");
            File.WriteAllText(output,"PASS liquid pixels="+body+"; clothes excluded; ordinary actor mask empty; cache-only composition.\n");
        }
        public static void VerifyUndressing(GridWorld world, string actor, string output)
        {
            using var composer = new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            Color32[] Read()
            {
                Require(world.Appearance.TryRead(actor, out var look), "appearance");
                return Pixels(composer.GetPlan(actor, world.Bodies.ReadBodyPlan(actor), world.EquipmentQuery.ReadLoadout(actor),
                    (id, slot) => world.Bodies.TryReadPart(id, slot, out var part) && !part.Missing,
                    world.Bodies.AttachmentRevision(actor), look).Pieces[0].Sprite);
            }
            var previous = Read();
            foreach (string gear in new[] { "gear:shirt", "gear:shoes", "gear:trousers", "gear:underwear" })
            {
                string instance = null;
                foreach (var worn in world.EquipmentQuery.ReadLoadout(actor)) if (worn.Definition.Id == gear) instance = worn.Instance;
                Require(instance != null && world.Equipment.TryUnequip(actor, instance, out _), "unequip " + gear);
                var next = Read(); int changed = 0;
                for (int i=0;i<next.Length;i++) if (!next[i].Equals(previous[i])) changed++;
                Require(changed > 0, "unequipping changes actual garment pixels: " + gear);
                previous = next;
            }
            Require(world.EquipmentQuery.ReadLoadout(actor).Count == 0, "no hidden worn garments");
            var saved = JsonUtility.FromJson<DungeonStory.World.Persistence.GridWorldSaveData>(JsonUtility.ToJson(DungeonStory.World.Persistence.GridWorldPersistence.Capture(world)));
            Require(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out _), "undressed restore");
            Require(restored.EquipmentQuery.ReadLoadout(actor).Count == 0, "restore must not reissue clothes");
            File.WriteAllText(Path.Combine(output,"starting-clothing.txt"), "PASS physical underwear + shirt + trousers + shoes; each unequip changes pixels; zero garments remains zero after restore.\n");
        }
        public static void Verify(GridWorld world, string[] actors, string output)
        {
            var catalog = Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog");
            using var composer = new CharacterAppearanceComposer(catalog);
            var log = new List<string>();
            Func<string, string, bool> present = (actor, slot) => world.Bodies.TryReadPart(actor, slot, out var part) && !part.Missing;
            CharacterDrawPlan Plan(string actor)
            {
                Require(world.Appearance.TryRead(actor, out var view), "appearance identity");
                return composer.GetPlan(actor, world.Bodies.ReadBodyPlan(actor), world.EquipmentQuery.ReadLoadout(actor), present,
                    world.Bodies.AttachmentRevision(actor), view);
            }
            foreach (string actor in actors)
            {
                var plan = Plan(actor); var sprite = plan.Pieces[0].Sprite;
                Require(plan.Pieces.Count == 1 && sprite.pixelsPerUnit == 128 && sprite.rect.width == 128, "PPU/canvas");
                Require(plan.WorldScale == 2 && plan.Pieces[0].Scale == Vector2.one && plan.Pieces[0].Position == Vector2.zero,
                    "Imported world scale is 2; portrait and foot-pivot coordinates stay unchanged");
                Require(world.Appearance.TryRead(actor, out var before), "read");
                var original = Pixels(sprite);
                Require(world.Appearance.TryDye(actor, new CharacterDyes(3, 7, 2, 10), out _), "dye");
                var colored = Plan(actor); var after = Pixels(colored.Pieces[0].Sprite);
                int different = 0;
                for (int i = 0; i < after.Length; i++) { Require(after[i].a == original[i].a, "dye preserves alpha"); if (!after[i].Equals(original[i])) different++; }
                Require(different > 0, "dye changes visible pixels");
                Require(ReferenceEquals(colored, Plan(actor)), "unchanged plan reused");
                Require(world.Appearance.TryDye(actor, before.Dyes, out _), "original");
                var restored = Pixels(Plan(actor).Pieces[0].Sprite);
                for (int i = 0; i < original.Length; i++) Require(original[i].Equals(restored[i]), "original palette restored");
                log.Add("PASS " + before.Form + " PPU128, material dye, alpha and original pixels restored");
            }
            string subject = actors[0];
            var healthy = Plan(subject); var healthyPixels = Pixels(healthy.Pieces[0].Sprite);
            Require(world.Bodies.TryInjure(subject, "leg:left", 1), "ordinary injury");
            Require(ReferenceEquals(healthy, Plan(subject)), "ordinary injury must not hide a limb");
            Require(world.Bodies.TrySever(subject, "leg:left"), "missing limb");
            var missing = Plan(subject); var cut = Pixels(missing.Pieces[0].Sprite); int removed = 0, revealed = 0;
            for (int i = 0; i < cut.Length; i++)
            {
                if (cut[i].Equals(healthyPixels[i])) continue;
                int x = i % 128, y = 127 - i / 128;
                // Bounds of this fixture's authored left-leg polygon. Behind a removed
                // leg, the retained tail must become visible instead of being erased.
                Require(x >= 53 && x < 69 && y >= 78, "pixels outside missing limb unchanged");
                if (healthyPixels[i].a > 0 && cut[i].a == 0) removed++;
                else if (cut[i].a > 0) revealed++;
            }
            Require(removed > 40, "limb and covering clothes removed");
            Require(revealed > 0, "tail remains visible behind removed leg");
            log.Add("PASS ordinary injury keeps limb; severed limb removes body and covering clothes: " + removed + " pixels, reveals retained tail: " + revealed + " pixels");
            for (int i = 0; i < 200; i++) Plan(subject);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            long watchBytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) Require(ReferenceEquals(missing, Plan(subject)), "stable cached appearance");
            long bytes = GC.GetAllocatedBytesForCurrentThread() - watchBytes;
            watch.Stop();
            Require(bytes == 0, "stable appearance lookup allocated " + bytes);
            log.Add("PASS stable appearance 10000 lookups: " + watch.Elapsed.TotalMilliseconds.ToString("F3") + " ms, " + bytes + " B. Editor component measurement only.");
            File.WriteAllLines(Path.Combine(output, "appearance-visual-contracts.txt"), log);
        }

        public static void CaptureRow(GridWorld world, string[] actors, string path)
        {
            var root = new GameObject("Appearance capture");
            var cameraObject = new GameObject("Appearance camera");
            var target = new RenderTexture(1536, 512, 24);
            var image = new Texture2D(1536, 512, TextureFormat.RGB24, false);
            using var batch = new CharacterSpriteBatch(root.transform, "Actual character batch", Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            var camera = cameraObject.AddComponent<Camera>();
            var old = RenderTexture.active;
            try
            {
                root.layer = 30; foreach (Transform child in root.transform) child.gameObject.layer = 30;
                camera.cullingMask = 1 << 30; camera.orthographic = true; camera.orthographicSize = 1.05f;
                camera.backgroundColor = new Color(.09f,.12f,.14f); camera.clearFlags = CameraClearFlags.SolidColor;
                camera.transform.position = new Vector3((actors.Length - 1) * .5f, .95f, -10); camera.targetTexture = target; camera.aspect = 3;
                target.Create();
                batch.Begin(world, Matrix4x4.identity);
                for (int i = 0; i < actors.Length; i++) batch.Draw(actors[i], new Vector2(i, .04f), Vector2.right, Vector2.up, Color.white);
                batch.End();
                var renderers = root.GetComponentsInChildren<Renderer>();
                bool hasBounds = false; var bounds = new Bounds();
                foreach (var renderer in renderers)
                    if (renderer.enabled)
                    { if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; } else bounds.Encapsulate(renderer.bounds); }
                if (hasBounds)
                {
                    camera.transform.position = new Vector3(bounds.center.x, bounds.center.y, -10);
                    camera.orthographicSize = Mathf.Max(bounds.extents.y, bounds.extents.x / camera.aspect) + .12f;
                }
                camera.Render();
                RenderTexture.active = target; image.ReadPixels(new Rect(0,0,1536,512), 0,0); image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = old; camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(cameraObject); UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(image); target.Release(); UnityEngine.Object.DestroyImmediate(target);
            }
        }
        private static Color32[] Pixels(Sprite sprite) => sprite.texture.GetPixels32Region(sprite.rect);
        private static Color32[] GetPixels32Region(this Texture2D texture, Rect rect)
        {
            var colors = texture.GetPixels((int)rect.x,(int)rect.y,(int)rect.width,(int)rect.height);
            var result = new Color32[colors.Length]; for (int i=0;i<result.Length;i++) result[i]=colors[i]; return result;
        }
        public static void VerifyLayerMetadata(GridWorld world, string actor, string output)
        {
            var owned = new List<UnityEngine.Object>();
            try
            {
                var gear = world.EquipmentQuery.ReadLoadout(actor);
                Require(gear.Count > 0, "metadata verification needs an actual equipped actor");
                var worn = new[] { gear[0] };
                var equipment = AssetDatabase.FindAssets("t:EquipmentDefinitionSO", new[] { "Assets/Settings/World" })
                    .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<EquipmentDefinitionSO>)
                    .First(value => value && value.Id == worn[0].Definition.Id);
                var catalogue = Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog");
                using var entries = new SerializedObject(catalogue);
                var source = (CharacterVisualStyleSO)entries.FindProperty("styles").GetArrayElementAtIndex(0).objectReferenceValue;
                using var sourceData = new SerializedObject(source);
                var species = (CharacterSpeciesSO)sourceData.FindProperty("species").objectReferenceValue;
                using var anatomy = new SerializedObject(species.Body);
                var slot = anatomy.FindProperty("slots").GetArrayElementAtIndex(0).objectReferenceValue;
                var rgba = Texture(new Color32(190, 180, 170, 255));
                var invisible = Texture(default);
                var hairData = Texture(new Color32(255, 4, 1, 255));
                var plainData = Texture(new Color32(255, 0, 0, 255));
                var protectedHair = Texture(new Color32(0, 255, 0, 255));
                protectedHair.SetPixel(0, 0, new Color32(255, 255, 0, 255)); protectedHair.Apply(false, false);
                var liquidFur = Texture(new Color32(255, 0, 255, 255));
                var mask = Texture(new Color32(255, 255, 255, 255));
                var group = New<CharacterOcclusionGroupSO>(); var other = New<CharacterOcclusionGroupSO>();
                var wetness = New<CharacterWetnessSO>();
                var dyes = new CharacterDyes(0, 0, 0, 0);
                var empty = Array.Empty<EquippedItemView>();

                var hair = Style(hairData, protectedHair, 12, null, null);
                var hairStyle = hair.Compile();
                var before = hairStyle.Compose(empty, dyes, 0, out _, out var hairLiquid);
                var treatedHair = hairStyle.Compose(empty, dyes, 0, out _, out _, bandaged: 1, splinted: 1);
                Require(before.SequenceEqual(treatedHair), "effects G excludes treatment even on dye group four");
                Require(hairLiquid[64 * 128 + 64].r == 0 && hairLiquid[0].r > 0,
                    "with liquid response enabled only explicit effects R pixels respond, independently of dye group four");
                hairStyle.Compose(empty, dyes, 0, out var skinSurface, out _, wetVariant: true);
                Require(skinSurface[64 * 128 + 64].a == 1, "dye group four without fur metadata uses skin wet response");
                var dyeOnly = Style(hairData, null, 12, null, null).Compile();
                var dyeBefore = dyeOnly.Compose(empty, dyes, 0, out _, out _);
                var dyeTreatment = dyeOnly.Compose(empty, dyes, 0, out _, out _, bandaged: 1, splinted: 1);
                Require(!dyeBefore.SequenceEqual(dyeTreatment), "treatment exclusion comes only from effects G");

                var liquid = Style(plainData, liquidFur, 19, null, null).Compile();
                var liquidColors = liquid.Compose(empty, dyes, 0, out _, out var liquidMask);
                Require(liquidColors[64 * 128 + 64].a > 0 && liquidMask[64 * 128 + 64].r > 0, "stage above seven and dye zero support explicit liquid");
                liquid.Compose(empty, dyes, 0, out var furSurface, out _, wetVariant: true);
                Require(furSurface[64 * 128 + 64].a == 2, "effects B enables fur wet response independently of dye group");
                foreach (int stage in new[] { 1, 12, 31 })
                {
                    var hidden = Style(plainData, null, stage, group, group).Compile().Compose(worn, dyes, 0, out _, out _);
                    Require(hidden.All(pixel => pixel.a == 0), "matching occlusion group hides body at stage " + stage);
                    var visible = Style(plainData, null, stage, group, other).Compile().Compose(worn, dyes, 0, out _, out _);
                    Require(visible[64 * 128 + 64].a == 255, "unrelated group preserves body at stage " + stage);
                }
                Reject(data => data.FindProperty("liquidStrength").floatValue = 1, "positive liquid strength without effects");
                var noLiquidEffects = Texture(new Color32(0, 255, 255, 255));
                Reject(data =>
                {
                    data.FindProperty("liquidStrength").floatValue = 1;
                    data.FindProperty("body").GetArrayElementAtIndex(0).FindPropertyRelative("effects").objectReferenceValue = noLiquidEffects;
                }, "positive liquid strength without effects R");
                Reject(data => data.FindProperty("body").GetArrayElementAtIndex(0).FindPropertyRelative("stage").intValue = -1, "negative stage");
                Reject(data => data.FindProperty("outfits").GetArrayElementAtIndex(0).FindPropertyRelative("occlusionMasks").GetArrayElementAtIndex(0).FindPropertyRelative("texture").objectReferenceValue = null, "missing group mask");
                Reject(data =>
                {
                    var masks = data.FindProperty("outfits").GetArrayElementAtIndex(0).FindPropertyRelative("occlusionMasks");
                    masks.arraySize = 2;
                    masks.GetArrayElementAtIndex(1).FindPropertyRelative("group").objectReferenceValue = group;
                    masks.GetArrayElementAtIndex(1).FindPropertyRelative("texture").objectReferenceValue = mask;
                }, "duplicate group");
                Reject(data => data.FindProperty("outfits").GetArrayElementAtIndex(0).FindPropertyRelative("headMask").objectReferenceValue = mask, "unmigrated legacy mask");
                Reject(data => data.FindProperty("outfits").GetArrayElementAtIndex(0).FindPropertyRelative("layers").GetArrayElementAtIndex(0).FindPropertyRelative("occlusionGroup").objectReferenceValue = group, "outfit body-occlusion group");
                File.WriteAllText(output, "PASS dye-independent liquid/treatment/fur metadata; arbitrary stage; typed occlusion groups; invalid authoring rejection.\n");

                T New<T>() where T : ScriptableObject
                { var value = ScriptableObject.CreateInstance<T>(); owned.Add(value); return value; }
                Texture2D Texture(Color32 color)
                {
                    var value = new Texture2D(128, 128, TextureFormat.RGBA32, false, false); owned.Add(value);
                    var pixels = new Color32[128 * 128]; Array.Fill(pixels, color); value.SetPixels32(pixels); value.Apply(false, false); return value;
                }
                CharacterVisualStyleSO Style(Texture2D dataMap, Texture2D effects, int stage, CharacterOcclusionGroupSO bodyGroup, CharacterOcclusionGroupSO coverGroup)
                {
                    // Every case gets a fresh definition; no runtime-cache reset or shared asset mutation.
                    var value = UnityEngine.Object.Instantiate(source); owned.Add(value);
                    using var edit = new SerializedObject(value);
                    edit.FindProperty("bodyOpacity").floatValue = 1; edit.FindProperty("liquidStrength").floatValue = effects == liquidFur || effects == protectedHair ? 1 : 0;
                    edit.FindProperty("wetness").objectReferenceValue = wetness;
                    var body = edit.FindProperty("body"); body.arraySize = coverGroup && coverGroup != bodyGroup ? 2 : 1;
                    Layer(body.GetArrayElementAtIndex(0), rgba, dataMap, effects, stage, bodyGroup);
                    if (body.arraySize == 2) Layer(body.GetArrayElementAtIndex(1), invisible, plainData, null, stage, coverGroup);
                    var regions = edit.FindProperty("missingRegions"); regions.arraySize = 1;
                    var region = regions.GetArrayElementAtIndex(0); region.FindPropertyRelative("slot").objectReferenceValue = slot;
                    var contour = region.FindPropertyRelative("outline"); contour.arraySize = 4;
                    var points = new[] { Vector2.zero, new Vector2(127, 0), new Vector2(127, 127), new Vector2(0, 127) };
                    for (int i = 0; i < points.Length; i++) contour.GetArrayElementAtIndex(i).vector2Value = points[i];
                    var outfits = edit.FindProperty("outfits"); outfits.arraySize = 1; var outfit = outfits.GetArrayElementAtIndex(0);
                    outfit.FindPropertyRelative("equipment").objectReferenceValue = equipment;
                    foreach (string legacy in new[] { "headMask", "backMask", "bodyMask" }) outfit.FindPropertyRelative(legacy).objectReferenceValue = null;
                    foreach (string legacy in new[] { "headAlpha", "backAlpha", "bodyAlpha" }) outfit.FindPropertyRelative(legacy).boolValue = false;
                    outfit.FindPropertyRelative("wetTransmission").floatValue = 0;
                    var layers = outfit.FindPropertyRelative("layers"); layers.arraySize = 1;
                    Layer(layers.GetArrayElementAtIndex(0), invisible, plainData, null, 0, null);
                    var masks = outfit.FindPropertyRelative("occlusionMasks"); masks.arraySize = coverGroup ? 1 : 0;
                    if (coverGroup)
                    {
                        masks.GetArrayElementAtIndex(0).FindPropertyRelative("group").objectReferenceValue = coverGroup;
                        masks.GetArrayElementAtIndex(0).FindPropertyRelative("texture").objectReferenceValue = mask;
                        masks.GetArrayElementAtIndex(0).FindPropertyRelative("alpha").boolValue = false;
                    }
                    edit.ApplyModifiedPropertiesWithoutUndo(); return value;
                }
                void Layer(SerializedProperty layer, Texture2D color, Texture2D data, Texture2D effects, int stage, CharacterOcclusionGroupSO group)
                {
                    layer.FindPropertyRelative("rgba").objectReferenceValue = color; layer.FindPropertyRelative("data").objectReferenceValue = data;
                    layer.FindPropertyRelative("effects").objectReferenceValue = effects; layer.FindPropertyRelative("stage").intValue = stage;
                    layer.FindPropertyRelative("occlusion").objectReferenceValue = null; layer.FindPropertyRelative("requiredSlot").objectReferenceValue = null;
                    layer.FindPropertyRelative("occlusionGroup").objectReferenceValue = group;
                }
                void Reject(Action<SerializedObject> change, string label)
                {
                    var value = Style(plainData, null, 12, group, group);
                    using (var edit = new SerializedObject(value)) { change(edit); edit.ApplyModifiedPropertiesWithoutUndo(); }
                    bool rejected = false;
                    try { value.Compile(); } catch (ArgumentException) { rejected = true; }
                    Require(rejected, "reject " + label);
                }
            }
            finally { for (int i = owned.Count - 1; i >= 0; i--) if (owned[i]) UnityEngine.Object.DestroyImmediate(owned[i]); }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
#endif
