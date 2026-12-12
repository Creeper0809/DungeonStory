using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static DungeonStory.World.Presentation.LateDungeonScenarioSO;

namespace DungeonStory.World.Editor
{
    public static class LateDungeonAuthoring
    {
        private const string AssetPath="Assets/Settings/World/QA/LateDungeon.asset";
        [MenuItem("DungeonStory/Verification/Create late dungeon layout")]
        public static void CreateLayout()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play before authoring.");
            GroundwaterGenerationAuthoring.ConnectCollectedWater();
            PrimitiveCareAuthoring.ConnectStoredDrinkPickup();
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var waterJunction=LateDungeonPipeAuthoring.EnsureJunction(catalog);
            var waterFork=LateDungeonPipeAuthoring.EnsureJunction(catalog,"-supply-fork",2,5);
            var westWaterJunction=LateDungeonPipeAuthoring.EnsureJunction(catalog,"-west",1,6);
            var lowerWaterJunction=LateDungeonPipeAuthoring.EnsureJunction(catalog,"-lower",1,12);
            var pipedPurification=LateDungeonPipeAuthoring.EnsurePipedPurification();
            var familyPot=LateDungeonPipeAuthoring.EnsureFamilyPot();
            var pipedPot=LateDungeonPipeAuthoring.EnsurePipedPot(familyPot);
            var northFork=LateDungeonPipeAuthoring.EnsureJunction(catalog,"-north",8,3);
            var catalogData=new SerializedObject(catalog);
            T[] References<T>(string key) where T:UnityEngine.Object
            {
                var list=catalogData.FindProperty(key);
                return Enumerable.Range(0,list.arraySize).Select(i=>(T)list.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
            }
            var blueprints=References<FacilityBlueprintSO>("facilities").ToDictionary(f=>f.Id);
            var items=References<WorldItemSO>("items").ToDictionary(i=>i.Id);
            var species=References<CharacterSpeciesSO>("species").ToDictionary(s=>s.Id);
            var grain=AssetDatabase.LoadAssetAtPath<CropDefinitionSO>("Assets/Settings/World/SandboxContent/Cultivation/Sun grain crop.asset");
            var rooms=new List<Room>();var stairs=new List<Stair>();var placements=new List<Placement>();
            void Room(string name,int x,int y,int w,int h=6,bool enclosed=true)=>rooms.Add(new Room{name=name,bounds=new RectInt(x,y,w,h),enclose=enclosed,underground=y<64});
            void Suites(string wing,int y,params int[] edges)
            { for(int i=1;i<edges.Length;i++) Room(wing+" "+i,edges[i-1],y,edges[i]-edges[i-1]); }
            Placement Put(string name,string id,int x,int y)
            { var p=new Placement{name=name,blueprint=blueprints[id],cell=new Vector2Int(x,y)};placements.Add(p);return p; }
            Stock Stock(string item,int initial,int target)=>new(){item=items[item],initial=initial,target=target};
            Plan Plan(string product,int low,int high)=>new(){product=items[product],low=low,high=high};
            // These local buffers produce for their own serving line. A full
            // restaurant across the map must not put a remote kitchen on hold.
            Plan LocalPlan(string product,int low,int high,FacilityRecipeSO recipe)
            {
                var plan=Plan(product,low,high);
                plan.scope=DungeonStory.World.Production.ProductionStockScope.Facility;
                plan.recipe=recipe;
                return plan;
            }
            void Light(string name,int x,int y)=>Put(name,"cave-torch",x,y);

            // Shaft envelopes precede rooms: room doors replace their side walls at each landing.
            rooms.Add(new Room{name="서쪽 계단실",bounds=new RectInt(22,40,4,38),floor=false,underground=true});
            rooms.Add(new Room{name="주방 생활 계단실",bounds=new RectInt(59,40,4,38),floor=false,underground=true});
            rooms.Add(new Room{name="중앙 계단실",bounds=new RectInt(98,34,6,44),floor=false,underground=true});
            rooms.Add(new Room{name="동쪽 계단실",bounds=new RectInt(172,34,4,36),floor=false,underground=true});
            rooms.Add(new Room{name="농업 계단실",bounds=new RectInt(256,52,4,18),floor=false,underground=true});
            rooms.Add(new Room{name="농공업 중앙 계단실",bounds=new RectInt(213,40,6,30),floor=false,underground=true});
            rooms.Add(new Room{name="생활 공방 계단실",bounds=new RectInt(131,40,4,30),floor=false,underground=true});
            Room("서쪽 성문 진입로",0,64,22,5,false);
            Room("서쪽 성문 감시 발코니",10,72,12,5,false);
            Room("접객 식당",26,64,60,8);rooms[^1].connectServices=true;
            Room("시장과 계산소",86,64,44,8);rooms[^1].connectServices=true;
            Room("던전석 중앙홀",130,64,42,8);
            Room("동쪽 밭길",176,64,80,5,false);
            Room("농장 취수 둑",256,64,40,5,false);rooms[^1].floor=false;
            Room("벌목장 교량 식당",264,64,16,5);rooms[^1].connectServices=true;
            Room("동문 급수 단",260,64,4,4,false);
            Room("벌목장 발전실",280,64,25);
            Light("발전실 등",288,64);
            Suites("여관 객실",72,26,35,41,47,53,59,65,71,86);
            Room("상층 주민실",86,72,46);
            Room("서쪽 옥상 경작지",22,78,65,5,false);
            Room("옥상 수확 식당",87,78,13,5);rooms[^1].connectServices=true;
            Room("동쪽 옥상 종묘장",100,78,11,5,false);
            Room("의무실",26,58,36);
            Room("중앙 주방",62,58,36);
            Room("식량 저장고",104,58,32);
            Room("공동 목욕실",136,58,36);
            Room("농업 연결 복도",176,58,6,4,false);rooms[^1].underground=true;
            Room("농업 생활관 서",182,58,31);
            rooms[^1].connectServices=true;
            Room("농업 생활관 동",219,58,37);
            rooms[^1].connectServices=true;
            Suites("농업 숙소 서",52,184,199,213);
            Suites("농업 숙소 동",52,219,231,247,256);
            Suites("서쪽 주거동",52,26,41,57,73,89,98);
            Suites("동쪽 주거동",52,104,123,139,155,172);
            Room("하층 주거동",26,46,72);rooms[^1].connectServices=true;
            Room("대장간과 재봉실",104,46,68);rooms[^1].connectServices=true;
            Room("제련과 연료 창고",176,46,64,6);
            Room("회복실과 연구실",26,40,72);
            Room("정비 창고",104,40,68);
            Room("하수 처리실",176,40,56);
            Room("지하 채굴 회랑",104,34,128,5);
            Room("처리수 정비실",232,40,10);
            Room("처리수 저류조",234,36,18,4);rooms[^1].lighting=false;
            rooms.Add(new Room{name="설비 수직 통로",bounds=new RectInt(176,40,5,24),enclose=false,underground=true,floor=false});
            rooms.Add(new Room{name="급수 주관 통로",bounds=new RectInt(84,56,157,2),enclose=false,underground=true,floor=false});
            foreach(var shaft in new[]{(24,new[]{40,46,52,58,64,72,78}),(61,new[]{40,46,52,58,64,72,78}),(101,new[]{34,40,46,52,58,64,72,78}),(133,new[]{40,46,52,58,64}),(174,new[]{34,40,46,52,58,64}),(258,new[]{52,58,64}),(216,new[]{40,46,52,58,64})})
                for(int i=1;i<shaft.Item2.Length;i++) stairs.Add(new Stair{name=$"연결 계단 {shaft.Item1}-{shaft.Item2[i]}",
                    from=new Vector2Int(shaft.Item1,shaft.Item2[i-1]),to=new Vector2Int(shaft.Item1,shaft.Item2[i]),landingLeft=shaft.Item1==101 || shaft.Item1==216?3:2,landingRight=shaft.Item1==101 || shaft.Item1==216?3:2});
            // Landings join the actual 3-cell stair footprints to both adjacent room doors.
            foreach(var stair in stairs) foreach(var p in new[]{stair.from,stair.to})
                if(!rooms.Any(r=>r.name=="계단참 "+p)) {Room("계단참 "+p,p.x-stair.landingLeft,p.y,stair.landingLeft+stair.landingRight+1,4,false);rooms[^1].underground=true;}

            for(int i=0;i<10;i++)
            {
                var table=Put("접객 식탁 "+(i+1),"commons-table",new[]{38,50,56,75,78,89,96,105,114,123}[i],64);
                table.stock=new[]{Stock("drinking-water",4,8)};table.serviceGroup="접객 식당";
            }
            for(int i=0;i<3;i++)
            {
                var buffet=Put("중앙 배식대 "+(i+1),i==2?"unattended-buffet":"buffet-counter",i==2?65:30+i*15,64);
                buffet.menu="buffet-cultivation-grain-ration";buffet.price=3;buffet.displayLow=16;buffet.displayHigh=24;
                buffet.serviceGroup="접객 식당";
                buffet.stock=new[]{Stock("food:grain-ration",24,0)};
            }
            Put("주 계산대","shop-checkout",35,64).serviceGroup="접객 식당";
            Put("보조 계산대","shop-checkout",70,64).serviceGroup="접객 식당";
            Put("던전석","dungeon-stone",148,64);
            Put("성문 감시 포탑","watch-turret",15,72);
            Put("성문 진입 함정","burst-entry-trap",12,64);
            Light("감시 발코니 등",20,72);
            Put("접객 무구함","equipment-rack",135,64);Put("접객 진열장","shop-shelf",161,64);
            Light("식당 서등",33,64);Light("식당 동등",82,64);Light("시장등",109,64);Light("중앙홀등",155,64);
            for(int i=0;i<8;i++)
            {
                if(i==6)continue; // The western farm room uses this bay for its own serving counter.
                bool water=i<2 || i==7;
                var kitchen=Put((water?"정수기 ":"조리대 ")+(i+1),water?"water-purifier":"restaurant-kitchen",i==1?125:i<5?65+i*4:194+(i-5)*4,58);
                kitchen.plans=new[]{water?LocalPlan("drinking-water",12,20,pipedPurification):
                    LocalPlan("food:grain-ration",4,12,pipedPot)};
                kitchen.fluid=items["water"];kitchen.fluidUnits=8;
                kitchen.stock=water?Array.Empty<Stock>():new[]{Stock("food:grain",16,16)};
            }
            // Local purification at the point of consumption avoids round trips to
            // the agriculture wing. Each unit still needs power and pipe water.
            foreach(var tap in new[]{("옥상 정수실",97,78),("식당 정수기",86,64),("생활동 정수기",80,46),("동문 정수기",261,64)})
            {
                var purifier=Put(tap.Item1,"water-purifier",tap.Item2,tap.Item3);
                purifier.plans=new[]{LocalPlan("drinking-water",12,20,pipedPurification)};
            }
            var pantry=Put("중앙 식량 창고","demo-start-storage",108,58);
            pantry.stock=new[]{Stock("food:grain",20,24)};
            Put("주방 원수 펌프","groundwater-pump",112,58).plans=new[]{new Plan{product=items["raw-water"],low=16,high=24,scope=DungeonStory.World.Production.ProductionStockScope.Facility}};
            Put("조리 음식 창고","demo-start-storage",116,58).stock=new[]{Stock("food:grain-ration",8,8)};
            Put("중앙 식수 창고","demo-start-storage",120,58).stock=new[]{Stock("drinking-water",20,0)};
            Put("벌목장 휴게 식수함","demo-start-storage",277,64).stock=new[]{Stock("drinking-water",20,12)};
            Put("주거 식수 보관함","demo-start-storage",73,46).stock=new[]{Stock("drinking-water",20,8),Stock("food:grain-ration",12,8),Stock("food:grain",12,24)};
            Put("접객 식수대","demo-start-storage",53,64).stock=new[]{Stock("drinking-water",20,12),Stock("food:grain-ration",12,8),Stock("food:grain",12,24)};
            Put("식품 폐기실","food-disposal",128,58);
            Light("주방등",63,58);Light("식량 창고등",124,58);
            for(int i=0;i<24;i++)
            {
                var field=Put("동쪽 곡물밭 "+(i+1),"irrigated-planter",177+i*3+(i>=12?5:0),64);field.crop=grain;field.fluid=items["water"];field.fluidUnits=2;
                field.initialCropProgress=(i%8+1)/8f;
            }
            for(int i=0;i<18;i++)
            {
                int x=i<9?30+i*3:i==16?26:i==17?104:i==15?107:66+(i-9)*3;
                var field=Put("옥상 곡물밭 "+(i+1),"irrigated-planter",x,78);
                field.crop=grain;field.fluid=items["water"];field.fluidUnits=1;
                field.initialCropProgress=(i%6+1)/6f;
            }
            var farmStore=Put("농장 급수 창고","demo-start-storage",249,58);
            farmStore.stock=new[]{Stock("raw-water",6,0),Stock("drinking-water",20,0)};
            Put("농업 식탁 서","commons-table",184,58).stock=new[]{Stock("drinking-water",8,12)};
            placements[^1].serviceGroup="농업 식당";
            Put("농업 식탁 동","commons-table",188,58).stock=new[]{Stock("drinking-water",8,12)};
            placements[^1].serviceGroup="농업 식당";
            foreach(var row in new[]{("주민 배식대",69,46),("농업 배식대",230,58),("농업 서 배식대",198,58),("공방 배식대",142,46)})
            {
                var counter=Put(row.Item1,"unattended-buffet",row.Item2,row.Item3);
                counter.menu="buffet-cultivation-grain-ration";counter.displayLow=20;counter.displayHigh=24;
                counter.serviceGroup=row.Item2==142?"공방 식당":row.Item3==46?"주민 식당":"농업 식당";
                counter.stock=new[]{Stock("food:grain-ration",24,0)};
            }
            for(int i=0;i<6;i++)
            {
                var table=Put("주민 식탁 "+(i+1),"commons-table",39+i*3,46);
                table.stock=new[]{Stock("drinking-water",8,12)};table.serviceGroup="주민 식당";
            }
            Put("농업 곡물 창고","demo-start-storage",207,58).stock=new[]{Stock("food:grain-ration",12,8),Stock("food:grain",20,24),Stock("drinking-water",20,0)};
            Put("농업 원수 펌프","groundwater-pump",210,58).plans=new[]{new Plan{product=items["raw-water"],low=16,high=24,scope=DungeonStory.World.Production.ProductionStockScope.Facility}};
            Put("농업 음식 창고","demo-start-storage",252,58).stock=new[]{Stock("food:grain-ration",12,8)};
            Put("농업 식수 창고","demo-start-storage",246,58).stock=new[]{Stock("drinking-water",20,6)};
            Put("공방 식수 창고","demo-start-storage",149,46).stock=new[]{Stock("drinking-water",20,6),Stock("food:grain-ration",12,8)};
            Put("농업 휴게 침상","medical-bed",221,58);
            int bed=0;
            foreach(var wing in new[]{(30,52,16),(108,52,15),(30,46,2),(108,72,3),(188,52,6),(220,52,8)})
                for(int i=0;i<wing.Item3;i++)
                {
                    int x=wing.Item1+i*4,y=wing.Item2;
                    if(y==52 && (x==58 || x==62)){x=x==58?120:124;y=72;}
                    if(y==52 && x==132){x=128;y=72;}
                    Put("주민 침실 "+(++bed),"double-bed",x,y).employeeDorm=true;
                }
            for(int i=0;i<8;i++) Put("여관 객실 "+(i+1),"bed",i==5?78:30+i*6,72);
            foreach(var p in new[]{(27,52),(96,52),(105,52),(169,52),(27,46),(96,46),(91,72),(27,72),(83,72)}) Light("주거등 "+p,p.Item1,p.Item2);
            for(int i=0;i<5;i++) Put("진료 병상 "+(i+1),"medical-bed",30+i*5,58);
            Put("약품 수령함","medicine-cabinet",57,58);Light("의무실등",27,58);
            for(int i=0;i<4;i++) Put("휴게 식탁 "+(i+1),"quest:dining-table",30+i*6,40).stock=new[]{Stock("drinking-water",4,8)};
            for(int i=0;i<3;i++) Put("연구대 "+(i+1),"research-bench",64+i*8,40);
            Light("휴게실등",27,40);Light("연구실등",94,40);
            var forge=Put("대장간","blacksmith-workbench",108,46);
            forge.stock=new[]{Stock("ingot",4,6),Stock("wood",2,4)};forge.plans=new[]{Plan("equipment-item:weapon:longsword",2,8)};
            var tailor=Put("재봉 작업실","tailoring-workbench",117,46);
            tailor.stock=new[]{Stock("material:cloth",4,8)};
            tailor.plans=new[]{Plan("equipment-item:clothing:shirt",1,6)};
            Put("무구 거치대","equipment-rack",126,46);Put("장식 작업대","quest:furnishing-bench",145,46);
            var materials=Put("공용 자재 창고","demo-start-storage",235,46);
            materials.stock=new[]{Stock("wood",0,0)};
            Put("공방 석재함","demo-start-storage",154,46).stock=new[]{Stock("stone",100,100),Stock("material:cloth",24,24)};
            Light("공방등",105,46);Light("공방 창고등",166,46);
            foreach(var furnace in new[]{Put("자동 제련소","smelting-kiln",180,46),Put("작업자 제련소","staffed-smelting-kiln",189,46)})
            {furnace.stock=new[]{Stock("ore",4,6),Stock("wood",2,4)};furnace.plans=new[]{Plan("ingot",8,24)};}
            Put("광석 입고장","demo-start-storage",200,46).stock=new[]{Stock("ore",120,120)};
            // Small fireboxes are fed by real warehouse/ejector/belt chains. Workers
            // replenish bulk stores instead of making a delivery every five seconds.
            // Established plant carries one operating day per firebox, plus
            // the fuel already in the burner. No stock is injected after startup.
            foreach(var feed in new[]{("목재 발전실",281,285),("급수 발전기",289,293),("생활 발전기",297,301)})
            {
                Put(feed.Item1+" 연료함","warehouse",feed.Item2,64).stock=new[]{Stock("wood",120,128)};
                Put(feed.Item1,"wood-generator",feed.Item3,64).stock=new[]{Stock("wood",6,6)};
                var ejector=Put(feed.Item1+" 투입기","ejector",feed.Item2+1,64);
                ejector.dispatchItem=items["wood"];ejector.dispatchDestination=feed.Item1;ejector.dispatchTarget=6;
                Put(feed.Item1+" 벨트 1","belt",feed.Item2+2,64);
                Put(feed.Item1+" 벨트 2","belt",feed.Item2+3,64);
            }
            Light("제련실등",198,46);
            var maintenance=Put("정비 자재함","demo-start-storage",108,40);maintenance.stock=new[]{Stock("wood",30,24),Stock("seed:mushroom-spores",1,0)};
            Put("정비 석재함","demo-start-storage",112,40).stock=new[]{Stock("stone",100,100)};
            Put("폐기물 보관소","sealed-waste-bin",119,40).stock=new[]{Stock("sewage-sludge",0,24)};Put("퇴비장","compost-bin",126,40);
            // The lower kitchen supplies the workshop dining hall. Ingredients are
            // redistributed from the existing finite pantry, not added during play.
            // Keep the original settlement totals. The two remote crews can eat
            // where they work instead of making a return trip across the map.
            foreach(var place in new[]{("옥상",87,78),("벌목장",265,64)})
            {
                var counter=Put(place.Item1+" 배식대","unattended-buffet",place.Item2+4,place.Item3);
                counter.menu="buffet-cultivation-grain-ration";counter.displayLow=8;counter.displayHigh=16;
                counter.stock=new[]{Stock("food:grain-ration",16,0)};
                counter.serviceGroup=place.Item1+" 식당";
                Put(place.Item1+" 식탁","commons-table",place.Item2+7,place.Item3).serviceGroup=counter.serviceGroup;
            }
            var servingLines=new[]{("하층 공동 주방",152,40),("농업 동 주방",226,58),
                ("옥상 조리실",87,78),("벌목장 조리실",265,64),
                ("주거동 조리실",65,46),("공방 구내식당",138,46),("성문 조리실",26,64),("식당 조리실",41,64)};
            foreach(var line in servingLines)
            {
                var kitchen=Put(line.Item1,"restaurant-kitchen",line.Item2,line.Item3);
                kitchen.stock=new[]{Stock("food:grain",16,16)};
                Put(line.Item1+" 서빙 벨트","belt",line.Item2+3,line.Item3);
                kitchen.plans=new[]{LocalPlan("food:grain-ration",4,12,pipedPot)};
                kitchen.fluid=items["water"];kitchen.fluidUnits=8;
            }
            Put("농업 서 서빙 벨트","belt",197,58);
            Put("하층 원수 펌프","groundwater-pump",160,40).plans=new[]{new Plan{product=items["raw-water"],low=16,high=24,scope=DungeonStory.World.Production.ProductionStockScope.Facility}};
            Put("하층 식수 창고","demo-start-storage",146,40).stock=new[]{Stock("drinking-water",20,8)};
            Put("서쪽 휴게 식수함","demo-start-storage",51,40).stock=new[]{Stock("drinking-water",20,8),Stock("food:grain-ration",12,8)};
            Put("서쪽 화장실","flush-toilet",55,40);
            Put("서쪽 세면대","washbasin",59,40);
            Put("서쪽 샤워실","shower",86,40);
            Put("하층 화장실","flush-toilet",116,40);
            Put("하층 세면대","washbasin",122,40);
            var lowerCounter=Put("하층 배식대","unattended-buffet",156,40);
            lowerCounter.stock=new[]{Stock("food:grain-ration",16,0)};
            lowerCounter.menu="buffet-cultivation-grain-ration";lowerCounter.displayLow=8;lowerCounter.displayHigh=16;lowerCounter.serviceGroup="하층 식당";
            Put("하층 식탁","commons-table",165,40).serviceGroup="하층 식당";
            Light("정비실등",130,40);Light("채굴 회랑등",106,34);Light("채굴 동쪽등",230,34);
            var waterPipes=new HashSet<Vector2Int>();var wastePipes=new HashSet<Vector2Int>();var powerCells=new HashSet<Vector2Int>();
            void H(HashSet<Vector2Int> path,int left,int right,int y){for(int x=left;x<=right;x++)path.Add(new Vector2Int(x,y));}
            void V(HashSet<Vector2Int> path,int x,int bottom,int top){for(int y=bottom;y<=top;y++)path.Add(new Vector2Int(x,y));}
            Put("공동 지하수 펌프","groundwater-pump",85,58).plans=new[]{new Plan{product=items["raw-water"],low=16,high=24,scope=DungeonStory.World.Production.ProductionStockScope.Facility}};
            H(waterPipes,54,238,56);
            var townFeeds=new[]{88,115,213};
            foreach(int x in townFeeds)V(waterPipes,x,57,58);
            V(waterPipes,54,38,55);H(waterPipes,54,152,38);
            foreach(int x in new[]{58,85,115,121,148,152})V(waterPipes,x,39,40);
            foreach(int x in new[]{56,60,87,117,123,150})V(wastePipes,x,40,42);
            H(wastePipes,56,242,42);
            Put("하층 조리실 세면대","washbasin",149,40);
            foreach(int x in new[]{65,73,77,81,125,194,202,226})V(waterPipes,x,57,58);
            Put("주방 화장실","flush-toilet",91,58);Put("주방 세면대","washbasin",95,58);
            V(waterPipes,90,57,58);V(waterPipes,94,57,58);
            V(wastePipes,92,58,60);V(wastePipes,96,58,60);
            for(int i=0;i<6;i++)
            {
                int x=139+i*5;
                Put("위생 시설 "+i,i<2?"shower":i%2==0?"washbasin":"flush-toilet",x,58);
                V(waterPipes,x-1,57,58);V(wastePipes,x+1,58,60);
            }
            Put("농업 화장실","flush-toilet",234,58);Put("농업 세면대","washbasin",239,58);
            foreach(var point in new[]{(88,58),(242,58),(158,46),(162,46)})
            {
                var rest=Put("작업구역 휴게 식탁 "+point,"commons-table",point.Item1,point.Item2);
                rest.stock=new[]{Stock("drinking-water",0,12)};
                if(point.Item2==46)rest.serviceGroup="공방 식당";
            }
            V(waterPipes,233,57,58);V(waterPipes,238,57,58);
            V(wastePipes,235,58,60);V(wastePipes,240,58,60);
            // Fixture ports occupy the adjacent cells on the pipe layer.
            // Keep both clear of the next fixture's inlet, drain and crop ports.
            var localWaterBranches=new HashSet<int>();
            void PlumbingBranch(string title,string fixture,int x)
            {
                Put(title+" "+x,fixture,x,58);
                localWaterBranches.Add(x-1);
                V(waterPipes,x-1,57,58);V(wastePipes,x+1,58,60);
            }
            foreach(int x in new[]{28,38,68,104,111,183,187,220})
                PlumbingBranch("생활권 화장실","flush-toilet",x);
            foreach(int x in new[]{34,53,71,107,191,224})
                PlumbingBranch("생활권 세면대","washbasin",x);
            PlumbingBranch("농장 샤워실","shower",217);
            H(waterPipes,25,53,56);
            // The riser goes around the west end of the waste header, keeping
            // irrigation, kitchen inlets and the return line physically separate.
            V(waterPipes,25,57,77);
            // The west pump feeds the market. Supply the eastern glasshouses
            // and bridge independently so each branch serves local consumers.
            H(waterPipes,26,156,63);
            Put("동쪽 관개 펌프","groundwater-pump",168,64);
            H(waterPipes,171,265,63);
            V(waterPipes,171,64,64);
            H(powerCells,167,210,64);
            H(waterPipes,26,107,77);
            H(waterPipes,55,138,45);
            V(powerCells,96,56,78);V(powerCells,85,56,64);
            V(powerCells,79,46,55);V(powerCells,260,63,64);
            var risers=placements.Where(t=>t.crop || t.plans.Any(a=>a.recipe==pipedPot || a.recipe==pipedPurification))
                .Select(t=>t.cell+Vector2Int.down).ToHashSet();
            // Cooks and diners wash at their own tables' floor. The overhead
            // return joins the waste main beyond the last clean-water riser.
            void Plumb(int y, int returnY, string wing, bool toilet, params int[] locations)
            {
                foreach(int x in locations)
                {
                    Put(wing+(toilet?" 화장실 ":" 세면대 ")+x,toilet?"flush-toilet":"washbasin",x,y);
                    risers.Add(new Vector2Int(x-1,y-1));
                    waterPipes.Add(new Vector2Int(x-1,y));
                    V(wastePipes,x+1,y,returnY);
                }
            }
            Plumb(64,66,"식당",false,34,49,68,81,94,118,156,259);
            Plumb(64,66,"식당",true,64,74,113,153,255);
            Plumb(46,48,"공방 생활동",false,57,63,77,90,115,136);
            Plumb(46,48,"공방 생활동",true,84,93,112,129);
            Plumb(78,80,"옥상",false,58,85);
            Plumb(78,80,"옥상",true,64);
            // The rooftop return is routed outside the irrigation header.
            H(wastePipes,59,110,80);
            V(wastePipes,110,67,79);
            H(wastePipes,58,167,48);
            V(wastePipes,167,43,47);
            H(wastePipes,35,266,66);
            V(wastePipes,266,60,65);H(wastePipes,243,265,60);
            H(wastePipes,28,91,60);
            H(wastePipes,92,242,60);V(wastePipes,242,36,59);H(wastePipes,183,241,36);V(wastePipes,183,37,40);
            H(wastePipes,187,235,40);
            Put("처리수 배출구","treated-water-outlet",236,40);
            H(powerCells,177,234,46);V(powerCells,84,56,58);H(powerCells,85,174,56);
            H(powerCells,64,84,56);H(powerCells,175,211,56);
            foreach(int x in new[]{64,124,111,201,209})V(powerCells,x,56,58);
            V(powerCells,174,40,55);H(powerCells,175,176,46);H(powerCells,175,183,40);
            H(powerCells,159,174,40);
            V(powerCells,211,57,64);H(powerCells,212,303,64);
            Light("목욕실등",169,58);
            var treatment=Put("하수 처리기","sewage-treatment",184,40);treatment.stock=new[]{Stock("wood",4,4)};
            treatment.plans=new[]{new Plan{product=items["sewage-sludge"],low=0,high=16,scope=DungeonStory.World.Production.ProductionStockScope.Facility}};
            ConduitPoint WaterPoint(Vector2Int p)
            {
                // Only a fixture inlet turns east. Vertical mains pass through
                // the same floors on their way to other districts.
                if((p.y==64 || p.y==46) && risers.Contains(p+Vector2Int.down))
                    return new ConduitPoint{cell=p,blueprint=blueprints["pipe"]};
                if(p==new Vector2Int(171,64))return new ConduitPoint{cell=p,rotation=3,blueprint=blueprints["pipe"]};
                if(p==new Vector2Int(25,56))return new ConduitPoint{cell=p,rotation=1,blueprint=blueprints["pipe"]};
                if(p==new Vector2Int(25,63))return new ConduitPoint{cell=p,blueprint=northFork};
                if(p==new Vector2Int(54,45))return new ConduitPoint{cell=p,rotation=1,blueprint=lowerWaterJunction};
                if(p.y==63 || p.y==77 || p.y==45)return new ConduitPoint{cell=p,blueprint=risers.Contains(p)?waterJunction:blueprints["pipe"]};
                if(p.x==25 && p.y>56)return new ConduitPoint{cell=p,rotation=1,blueprint=blueprints["pipe"]};
                if(p==new Vector2Int(54,56))return new ConduitPoint{cell=p,blueprint=lowerWaterJunction};
                if(p==new Vector2Int(54,40))return new ConduitPoint{cell=p,rotation=3,blueprint=waterJunction};
                if(p.x==54 && p.y>38)return new ConduitPoint{cell=p,rotation=3,blueprint=blueprints["pipe"]};
                if(p.y==38)return new ConduitPoint{cell=p,blueprint=new[]{58,85,115,121,148,152}.Contains(p.x)?waterJunction:blueprints["pipe"]};
                if(p.y==39 || p.y==40)return new ConduitPoint{cell=p,rotation=p.y==39?1:0,blueprint=blueprints["pipe"]};
                bool branch=p.y==56 && (localWaterBranches.Contains(p.x) || new[]{65,73,77,81,90,94,125,138,143,148,153,158,163,194,202,226,233}.Contains(p.x));
                int rotation=townFeeds.Contains(p.x) && p.y>56?3:p.y==57 || p==new Vector2Int(238,56)?1:0;
                if(p==new Vector2Int(88,56))return new ConduitPoint{cell=p,blueprint=waterFork};
                if(p.y==56 && p.x<88)return new ConduitPoint{cell=p,rotation=branch?0:2,blueprint=branch?westWaterJunction:blueprints["pipe"]};
                return new ConduitPoint{cell=p,rotation=rotation,blueprint=branch?waterJunction:blueprints["pipe"]};
            }
            ConduitPoint WastePoint(Vector2Int p)
            {
                if(p.x<=167 && p.y>42 && p.y<=48)
                    return new ConduitPoint{cell=p,rotation=p.x==167?3:p.y==48?0:1,blueprint=blueprints["pipe"]};
                if(p.y>66)
                    return new ConduitPoint{cell=p,rotation=p.x==110?3:p.y==80?0:1,blueprint=blueprints["pipe"]};
                if(p.y>=64 || p.x>242 && p.y>=60)
                    return new ConduitPoint{cell=p,rotation=p.y==66?(p.x==266?3:0):p.y==60?2:p.x==266?3:1,blueprint=blueprints["pipe"]};
                if(p.y==42 && p.x<242 || (p.y==40 || p.y==41) && new[]{56,60,87,117,123,150}.Contains(p.x))
                    return new ConduitPoint{cell=p,rotation=p.y==42?0:1,blueprint=blueprints["pipe"]};
                int rotation=p.x==242 && p.y>36?3:p.y==36?(p.x==183?1:2):
                    p.x==183 && p.y<40 || p.y>57 && p.y<60?1:0;
                return new ConduitPoint{cell=p,rotation=rotation,blueprint=blueprints["pipe"]};
            }
            Light("하수실등",199,40);
            var equipment=new[]{items["equipment-item:clothing:underwear"],items["equipment-item:clothing:shirt"],items["equipment-item:clothing:trousers"]};
            Crew Crew(string name,string work,int count,int x,int y,string race="beastfolk")=>new(){name=name,work=work,count=count,
                spawn=new RectInt(x,y,count,1),species=species[race],equipment=equipment,
                scheduleOffsets=work==ResidentWorkKinds.Construction || work==ResidentWorkKinds.Research?new[]{0}:
                    work==ResidentWorkKinds.Cultivation?new[]{0,4,20}:new[]{0,8,16},
                secondaryWork=work==ResidentWorkKinds.Construction?new[]{ResidentWorkKinds.Harvesting,ResidentWorkKinds.Hauling}:
                    work==ResidentWorkKinds.Production?new[]{ResidentWorkKinds.Cooking}:
                    work==ResidentWorkKinds.Checkout?new[]{ResidentWorkKinds.Production}:
                    work==ResidentWorkKinds.Hauling?new[]{ResidentWorkKinds.Production}:
                    work==ResidentWorkKinds.Harvesting?new[]{ResidentWorkKinds.Hauling}:Array.Empty<string>(),
                flexibleLeisure=work!=ResidentWorkKinds.Research && work!=ResidentWorkKinds.Construction};
            foreach(var point in stairs.SelectMany(s=>new[]{s.from,s.to}).Distinct())
                Light("계단참 등 "+point,point.x-1,point.y);
            // Drinking does not need a dining seat. Finite drinking water is
            // stocked in accessible district stores, independently of meal seats.
            var tableWater=placements.Where(p=>p.blueprint.Id=="commons-table" || p.blueprint.Id=="quest:dining-table")
                .SelectMany(p=>p.stock).Where(s=>s.item.Id=="drinking-water").ToArray();
            foreach(var water in tableWater){water.initial=0;water.target=0;}
            // Real floor-mounted lights fill gaps between furniture, without overlapping it.
            foreach(var room in rooms.Where(r=>r.enclose && r.floor && r.lighting).ToArray())
                for(int desired=room.bounds.xMin+2;desired<room.bounds.xMax-1;desired+=5)
                {
                    if(placements.Any(p=>p.blueprint.Id=="cave-torch" && p.cell.y==room.bounds.yMin && p.cell.x>room.bounds.xMin && p.cell.x<room.bounds.xMax && Math.Abs(p.cell.x-desired)<3))continue;
                    for(int offset=0;offset<8;offset++)
                    {
                        int x=desired+(offset%2==0?offset/2:-(offset+1)/2);
                        if(x<=room.bounds.xMin || x>=room.bounds.xMax-1)continue;
                        var bounds=new RectInt(x,room.bounds.yMin,1,2);
                        if(placements.Any(p=>{var b=p.blueprint.LocalBounds;b.position+=p.cell;return b.Overlaps(bounds);}))continue;
                        Light(room.name+" 벽등 "+x,x,room.bounds.yMin);break;
                    }
                }
            var setup=new Setup{catalog=catalog,inventoryItems=items.Values.ToArray(),width=360,height=88,seed=61429,
                initialNeeds=new[]{new InitialNeedRange{need="need:hunger",range=new Vector2(.3f,1)},
                    new InitialNeedRange{need="need:thirst",range=new Vector2(.35f,1)},
                    new InitialNeedRange{need="need:sleep",range=new Vector2(.35f,1)},
                    new InitialNeedRange{need="need:excretion",range=new Vector2(.35f,1)},
                    new InitialNeedRange{need="need:fun",range=new Vector2(.4f,1)}},
                initialKnowledge=new[]{AssetDatabase.LoadAssetAtPath<ResearchProjectSO>("Assets/Settings/World/WaterCycle/Water purification research.asset")},
                researchQueue=new[]{AssetDatabase.LoadAssetAtPath<ResearchProjectSO>("Assets/Settings/World/SandboxContent/Field medicine research.asset"),
                    AssetDatabase.LoadAssetAtPath<ResearchProjectSO>("Assets/Settings/World/SandboxContent/Cultivation/Cave mushroom research.asset")},
                surface=AnimationCurve.Linear(0,64,359,64),rooms=rooms.ToArray(),stairs=stairs.ToArray(),facilities=placements.ToArray(),
                harvests=Enumerable.Range(0,24).Select(i=>new Harvest{source=AssetDatabase.LoadAssetAtPath<WorldHarvestSourceSO>("Assets/Settings/World/SandboxContent/Wood logging.asset"),cell=new Vector2Int(307+i*2,64),units=32,ordered=true}).ToArray(),
                conduits=new[]{new Conduit{name="공업 전력선",medium=DungeonStory.World.Industry.PortMedium.Power,points=powerCells.Select(p=>new ConduitPoint{cell=p,blueprint=blueprints["wire"]}).ToArray()},
                    new Conduit{name="깨끗한 급수관",medium=DungeonStory.World.Industry.PortMedium.Pipe,points=waterPipes.Select(WaterPoint).ToArray()},
                    new Conduit{name="하수 처리관",medium=DungeonStory.World.Industry.PortMedium.Pipe,points=wastePipes.Select(WastePoint).ToArray()}},
                sites=new[]{new Vector2Int(85,57),new Vector2Int(112,57),new Vector2Int(210,57),new Vector2Int(168,63),new Vector2Int(160,39)}.Select(p=>new Site{name="지하수층 "+p,definition=AssetDatabase.LoadAssetAtPath<DungeonStory.World.ResourceSites.ResourceSiteDefinitionSO>("Assets/Settings/World/Demo/NaturalTerrain/Spring.asset"),cell=p}).ToArray(),
                doors=new[]{new Door{cell=new Vector2Int(22,64)},new Door{cell=new Vector2Int(176,64)},new Door{cell=new Vector2Int(260,64)}},
                excavations=Enumerable.Range(232,4).SelectMany(x=>Enumerable.Range(34,3).Select(y=>new Vector2Int(x,y))).ToArray(),
                lakes=new[]{new RectInt(5,60,14,4),new RectInt(267,60,13,4)},entry=new Vector2Int(1,64),core=new Vector2Int(149,64),
                crews=new[]{Crew("접객조",ResidentWorkKinds.Checkout,8,37,64,"human"),Crew("옥상 농경조",ResidentWorkKinds.Cultivation,11,50,78),Crew("농경조",ResidentWorkKinds.Cultivation,15,184,64),Crew("조리조",ResidentWorkKinds.Production,3,65,58,"human"),Crew("옥상 조리조",ResidentWorkKinds.Production,2,87,78,"human"),Crew("임산 조리조",ResidentWorkKinds.Production,1,265,64,"human"),Crew("식당 조리조",ResidentWorkKinds.Production,4,30,64,"human"),Crew("농업 조리조",ResidentWorkKinds.Production,5,194,58,"human"),Crew("하층 조리조",ResidentWorkKinds.Production,3,136,40,"human"),
                    Crew("식당 운반조",ResidentWorkKinds.Hauling,7,43,78),Crew("운반조",ResidentWorkKinds.Hauling,7,108,58),Crew("농장 운반조",ResidentWorkKinds.Hauling,8,206,64),Crew("공업 운반조",ResidentWorkKinds.Hauling,4,210,46),Crew("임산 운반조",ResidentWorkKinds.Hauling,4,299,64),
                    Crew("공방조",ResidentWorkKinds.Production,6,108,46),Crew("건설조",ResidentWorkKinds.Construction,2,30,46),Crew("벌목조",ResidentWorkKinds.Harvesting,4,307,64),Crew("생활 운반조",ResidentWorkKinds.Hauling,4,139,46),
                    Crew("연구조",ResidentWorkKinds.Research,2,64,40,"human")}};
            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
            var asset=AssetDatabase.LoadAssetAtPath<LateDungeonScenarioSO>(AssetPath);
            if(!asset){asset=ScriptableObject.CreateInstance<LateDungeonScenarioSO>();AssetDatabase.CreateAsset(asset,AssetPath);}
            asset.ConfigureForAuthoring(setup);EditorUtility.SetDirty(asset);AssetDatabase.SaveAssetIfDirty(asset);
        }
        public static void RepairDailyBudgetAndCheckForBatch()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use isolated batch.");
            if(!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Apply Demo Daily Food And Water Budget"))
                throw new InvalidOperationException("Daily consumption authoring command is unavailable.");
            CheckForBatch();
        }
        public static void RepairKitchenRoleAndCheckForBatch()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use isolated batch.");
            var pantry=AssetDatabase.LoadAssetAtPath<FacilityInventorySO>("Assets/Settings/World/SandboxContent/Kitchen pantry.asset");
            var data=new SerializedObject(pantry);
            data.FindProperty("transport").intValue=(int)DungeonStory.World.Industry.TransportRole.None;
            data.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.SaveAssetIfDirty(pantry);
            CheckForBatch();
        }
        private static void CheckAutomaticProductionEvents()
        {
            var world=DungeonStory.Tests.WorldContracts.AutomaticProductionWorldTests.CreateSharedScene();
            if(!world.Facilities.TryPauseProductionPlan("kiln-b","ingot"))throw new InvalidOperationException("Cannot pause second kiln.");
            string root=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            string before=Path.Combine(root,"automatic-before"),after=Path.Combine(root,"automatic-restored");
            Directory.CreateDirectory(before);Directory.CreateDirectory(after);
            void Until(Func<bool> reached)
            {
                for(int i=0;i<600 && !reached();i++)world.Tick(.05,new DungeonStory.World.Environment.EnvironmentStepInputs(20,70));
                if(!reached())throw new InvalidOperationException("Unattended production did not reach its expected physical stock.");
            }
            int Stock()=>world.Facilities.Snapshots.Sum(n=>n.Inventory.Count("ingot"));
            GridWorldSaveData saved;
            using(var metrics=new LateDungeonMetrics(world,before))
            {
                Until(()=>Stock()==1);
                Until(()=>world.Facilities.TryGetSnapshot("kiln",out var node) && node.Progress>0);
                if(metrics.Produced!=1)throw new InvalidOperationException("First actual production did not publish once.");
                saved=GridWorldPersistence.CaptureForSceneReload(world);
            }
            if(!GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var why))throw new InvalidOperationException(why);
            world=loaded;
            using(var metrics=new LateDungeonMetrics(world,after))
            {
                Until(()=>Stock()==3);
                for(int i=0;i<20;i++)world.Tick(.05,new DungeonStory.World.Environment.EnvironmentStepInputs(20,70));
                if(metrics.Produced!=2)throw new InvalidOperationException("Unattended completion duplicated after restore or target stop.");
                if(!world.Facilities.TryWithdrawItem("kiln","ingot",3) || !world.Facilities.TryDepositItem("kiln","ore",6) || !world.Facilities.TryDepositItem("kiln","wood",3))throw new InvalidOperationException("Cannot prepare refill inputs.");
                Until(()=>Stock()==3);
                for(int i=0;i<20;i++)world.Tick(.05,new DungeonStory.World.Environment.EnvironmentStepInputs(20,70));
                if(metrics.Produced!=5)throw new InvalidOperationException("Unattended refill did not publish three new completions.");
            }
            foreach(string folder in new[]{before,after})
                foreach(string line in File.ReadLines(Path.Combine(folder,"production.tsv")).Skip(1))
                {
                    var row=line.Split('\t');
                    if(row.Length!=5 || row[1]!="" || row[2]!="kiln" || row[3]!="ingot" || row[4]!="1")throw new InvalidOperationException("Unexpected unattended completion payload.");
                }
        }
        public static void InspectSupplyForBatch()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use isolated batch.");
            string output=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            Directory.CreateDirectory(output);
            var scenario=AssetDatabase.LoadAssetAtPath<LateDungeonScenarioSO>(AssetPath);
            var baseline=scenario.Create(out var inputs);
            var snapshot=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_LATE_INSPECT_SAVE")));
            if(!GridWorldPersistence.TryRestoreForSceneReload(snapshot,baseline,out var world,out var reason))throw new InvalidOperationException(reason);
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_LATE_OPERATION_SECONDS") is string inspectSeconds && double.TryParse(inspectSeconds,out var inspectDuration))
            {
                using var actors=new StreamWriter(Path.Combine(output,"resident-actions.tsv")){AutoFlush=true};
                using var choices=new StreamWriter(Path.Combine(output,"resident-decisions.tsv")){AutoFlush=true};
                actors.WriteLine("seconds\tactor\tcell\tstage\tactivity\ttarget\taction\thunger\tthirst\tfixation\tbag");
                choices.WriteLine("seconds\tactor\tkind\tactivity\ttarget\tphase\tthirst");
                world.Residents.ObserveDecisionsForQa(row=>
                {
                    if(row.Kind is "urgent" or "decision")return;
                    choices.WriteLine(FormattableString.Invariant($"{row.Seconds:F2}\t{row.Actor}\t{row.Kind}\t{row.Activity}\t{row.Target}\t{row.Phase}\t{row.TrackedNeedSatisfaction:F3}"));
                },trackedNeed:"need:thirst");
                double next=0;
                for(double t=0;t<inspectDuration;t+=.05)
                {
                    world.Tick(.05,inputs);
                    if(t<next)continue;
                    foreach(var worker in world.Construction.Workforce.WorkerSnapshots)
                    {
                        if(!world.Residents.TryRead(worker.Id,out var actor))continue;
                        world.Residents.TryReadNeed(worker.Id,"need:hunger",out var hunger);
                        world.Residents.TryReadNeed(worker.Id,"need:thirst",out var thirst);
                        actors.WriteLine(FormattableString.Invariant($"{t:F2}\t{worker.Id}\t{worker.Cell}\t{worker.Stage}\t{actor.ActivityId}\t{actor.TargetId}\t{actor.Action}\t{hunger:F3}\t{thirst:F3}\t{actor.FixationCause}\t{worker.Bag.CountedTotal}"));
                    }
                    next+=5;
                }
                var end=GridWorldPersistence.CaptureForSceneReload(world);
                File.WriteAllText(Path.Combine(output,"operating.json"),JsonUtility.ToJson(end));
                if(!GridWorldPersistence.TryRestoreForSceneReload(end,world,out _,out reason))throw new InvalidOperationException(reason);
                Debug.Log("LATE_DUNGEON_OPERATION_INSPECT_RESTORE=PASS");
                return;
            }
            using var log=new StreamWriter(Path.Combine(output,"supply-inspection.txt")){AutoFlush=true};
            foreach(var demand in world.Facilities.Restocking.Demands)
                log.WriteLine($"DEMAND {((DungeonStory.World.Hauling.IHaulDestination)demand).Id} {demand.Item} available={demand.Available} keep={demand.KeepInStock} reserved={demand.Reserved}");
            foreach(var supply in world.Construction.SupplySnapshots)
                if(supply.Inventory.Count("wood")>0)log.WriteLine($"SUPPLY {supply.Id} {supply.Cell} wood={supply.Inventory.Count("wood")}");
            foreach(var node in world.Facilities.Snapshots)
                if(node.Definition.Id=="wood-generator")log.WriteLine($"GENERATOR {node.Id} operational={node.Operational} stock={node.Inventory.Count("wood")} incoming={world.Facilities.IncomingUnits(node.Id,"wood")}");
            foreach(var porter in world.Construction.Workforce.WorkerSnapshots.Where(w=>w.Id.Contains("운반")))
            {
                if(!world.Construction.Workforce.TryGet(porter.Id,out var worker))continue;
                log.WriteLine($"WORKER {worker.Id} {worker.Cell} stage={porter.Stage} autonomy={porter.Autonomy} carry={worker.HasCargo}");
                using var routes=worker.Navigation.BeginRouteSelection(world.Construction.Travel);
                for(int i=0;i<world.Construction.Restocking.DemandCount;i++)
                {
                    var demand=world.Construction.Restocking.ReadDemand(i);
                    if(demand.Item!="wood" && demand.Item!="food:grain")continue;
                    int need=Math.Min(demand.Available,worker.FreeCarryUnits(demand.Item));
                    bool found=DungeonStory.World.Construction.NearbyHaulPlanner.TryFindSupply(worker,demand.Destination,demand.Destination.Area,demand.Item,need,out var source,out var route,out int units);
                    log.WriteLine($"ROUTE {demand.Destination.Id} {demand.Item} need={need} found={found} source={source?.Id} units={units} cost={(found?route.pickup.Cost+route.outward.Cost:-1)}");
                }
                foreach(var pile in world.Construction.Ground.Piles.Take(6))
                {
                    bool routed=worker.Navigation.TryPlan(world.Construction.Travel,worker.Cell,pile.Area,out var path);
                    log.WriteLine($"GROUND {pile.Item} {pile.Cell} available={pile.Inventory.Available(pile.Item)} routed={routed} cost={(routed?path.Cost:-1)}");
                }
            }
        }
        public static void CheckDirectPickupSwitchForBatch()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use isolated batch.");
            var test=new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests();
            test.DirectFoodPickupCanYieldToDrinkAndFailedReplacementKeepsItsClaim(true);
            test.DirectFoodPickupCanYieldToDrinkAndFailedReplacementKeepsItsClaim(false);
            test.PendingToiletTripUsesNewCloserAvailableSeatWithoutLosingItsOriginalClaim(true);
            test.PendingToiletTripUsesNewCloserAvailableSeatWithoutLosingItsOriginalClaim(false);
            Debug.Log("LATE_DUNGEON_DIRECT_PICKUP_SWITCH=PASS");
        }
        public static void CheckForBatch()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use isolated batch.");
            CheckDirectPickupSwitchForBatch();
            CheckBreakdownDeliveryForBatch();
            DungeonStory.Tests.WorldContracts.ResidentFacilityNeedTests.FacilityTravelBudgetPreservesDistantCapacity();
            CheckAutomaticProductionEvents();
            Debug.Log("LATE_DUNGEON_AUTOMATIC_PRODUCTION_EVENTS=PASS");
            CreateLayout();
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().PreferredSafePickupAboveEmergencyThresholdSurvivesJsonReloadAndConsumesOnlyOnArrival();
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().ActiveUnloadedWorkCanYieldToSafePickupAndCancellationReleasesTheDrink();
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().StoredRawWaterIsEmergencyOnlyAndRestoresWithoutDuplicatingConsumption();
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().UrgentDrinkInterruptsLoadedDeliveryPreservesCargoAndResumesAfterReload(false);
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().UrgentDrinkInterruptsLoadedDeliveryPreservesCargoAndResumesAfterReload(true);
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().MoreUrgentDrinkCanReplaceMealTravelWithoutOscillatingOrLosingFood(.02,true);
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().MoreUrgentDrinkCanReplaceMealTravelWithoutOscillatingOrLosingFood(.23,false);
            new DungeonStory.Tests.WorldContracts.PrimitiveCareTakeoverTests().UrgentDrinkInterruptsLoadedDeliveryPreservesCargoAndResumesAfterReload(true,true);
            Debug.Log("LATE_DUNGEON_DIRECT_DRINK_RESTORE=PASS");
            new DungeonStory.Tests.WorldContracts.PipedPurifierContractTests().ActualPurifierRequiresPowerAndConsumesFiniteFluidOnceAcrossReload();
            Debug.Log("LATE_DUNGEON_PIPED_PURIFICATION_RESTORE=PASS");
            new DungeonStory.Tests.WorldContracts.HygieneRegressionContractTests().BuffetExposureBelongsToDinerAfterReload();
            Debug.Log("LATE_DUNGEON_BUFFET_EXPOSURE_RESTORE=PASS");
            var washing=new DungeonStory.Tests.WorldContracts.HygieneRegressionContractTests();
            washing.UrgentMealInterruptsAStationThroughNearbyHandwashing();
            washing.ProductionHandwashingFollowsTheActiveKitchenRecipe("cultivation-grain-ration","food:grain-ration",1,true,false);
            washing.ProductionHandwashingFollowsTheActiveKitchenRecipe("cultivation-grain-ration","food:grain-ration",1,true,true);
            washing.ProductionHandwashingFollowsTheActiveKitchenRecipe("boil-drinking-water","drinking-water",4,false,false);
            Debug.Log("LATE_DUNGEON_PROCESSING_HYGIENE=PASS");
            var checks=GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.NearestCultivationStationTests))
                .Concat(GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.NearestRestockTests)))
                .Concat(GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests))).ToArray();
            foreach(var check in checks) if(check.StartsWith("FAIL ",StringComparison.Ordinal))throw new InvalidOperationException(check);
            var scenario=AssetDatabase.LoadAssetAtPath<LateDungeonScenarioSO>(AssetPath);
            string output=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            Directory.CreateDirectory(output);
            File.WriteAllLines(Path.Combine(output,"nearest-cultivation-contracts.txt"),checks);
            var world=scenario.Create(out var inputs);
            var priorPath=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_LATE_INSPECT_SAVE");
            if(!string.IsNullOrEmpty(priorPath))
            {
                var previous=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(priorPath));
                if(!GridWorldPersistence.TryRestoreForSceneReload(previous,world,out var continued,out var error))
                    throw new InvalidOperationException("Previous operation: "+error);
                for(int tick=0;tick<500;tick++)continued.Tick(continued.WorkStepDurationSeconds,inputs);
                var next=GridWorldPersistence.CaptureForSceneReload(continued);
                if(!GridWorldPersistence.TryRestoreForSceneReload(next,continued,out _,out error))
                    throw new InvalidOperationException("Continued operation: "+error);
                File.WriteAllText(Path.Combine(output,"continued.json"),JsonUtility.ToJson(next));
                Debug.Log("LATE_DUNGEON_PREVIOUS_SAVE_RESUMED=PASS");
            }
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            File.WriteAllText(Path.Combine(output,"access.txt"),scenario.ValidateAccess(world));
            File.WriteAllText(Path.Combine(output,"initial.json"),JsonUtility.ToJson(saved));
            if(!GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var reason))throw new InvalidOperationException(reason);
            File.WriteAllText(Path.Combine(output,"restored.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(loaded)));
            File.WriteAllText(Path.Combine(output,"restore-access.txt"),scenario.ValidateAccess(loaded));
            Debug.Log("LATE_DUNGEON_LAYOUT=PASS");
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_LATE_OPERATION_SECONDS") is string secondsText && double.TryParse(secondsText,out double duration))
            {
                using var trace=new StreamWriter(Path.Combine(output,"operating-batch.tsv")){AutoFlush=true};
                using var admissions=new StreamWriter(Path.Combine(output,"admission.tsv")){AutoFlush=true};
                using var metrics=new LateDungeonMetrics(world,output);
                admissions.WriteLine("seconds\tpermit\tcores\tconnected\tbuffet\trequested\tready\tadmitted\tadmission\tdining");
                trace.WriteLine("seconds\tmeals\tsales\twalking\tadmitted");
                int meals=0,admitted=0,attempt=0;double sample=0,nextGuest=30;
                world.Residents.MealConsumed+=(actor,item,units)=>meals+=units;
                string[] buffets=scenario.Buffets.ToArray();
                double step=world.WorkStepDurationSeconds;
                for(double t=0;t<duration;t+=step)
                {
                    world.Tick(step,inputs);
                    if(t>=nextGuest && admitted<100)
                    {
                        var buffet=buffets[attempt++%buffets.Length];
                        world.Shops.TryReadBuffetPlan(buffet,scenario.MenuFor(buffet),out var plan);
                        var access=world.DungeonAccess;
                        bool accepted=world.Shops.TryAdmitDiner(scenario.Entry,30,buffet,scenario.MenuFor(buffet));
                        if(accepted)admitted++;
                        admissions.WriteLine($"{t:F2}\t{world.Shops.CanAdmitNewCustomers}\t{access.CoreCount}\t{access.ConnectedCoreCount}\t{buffet}\t{world.Facilities.RequestedStock(buffet,"food:grain-ration")}\t{plan.Ready}\t{accepted}\t{world.Shops.AdmissionDiagnostics}\t{world.Shops.CustomerDiningDiagnostics}");
                        nextGuest=t+2;
                    }
                    if(t>=sample)
                    {
                        trace.WriteLine($"{t:F2}\t{meals}\t{world.Shops.CompletedSales}\t{world.Construction.Workforce.WorkerSnapshots.Count(w=>w.NextCell.HasValue)}\t{admitted}");
                        File.WriteAllText(Path.Combine(output,$"state-{sample:0000}.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                        sample+=60;
                    }
                }
                var operating=GridWorldPersistence.CaptureForSceneReload(world);
                File.WriteAllText(Path.Combine(output,"water-delivery.tsv"),scenario.CheckWaterDelivery(world));
                File.WriteAllText(Path.Combine(output,"operating.json"),JsonUtility.ToJson(operating));
                if(!GridWorldPersistence.TryRestoreForSceneReload(operating,world,out var resumed,out var restoreReason))
                    throw new InvalidOperationException("Operating dungeon restore: "+restoreReason);
                File.WriteAllText(Path.Combine(output,"operating-restore-access.txt"),scenario.ValidateAccess(resumed));
                metrics.WriteTotals(Path.Combine(output,"production-totals.tsv"));
                File.WriteAllText(Path.Combine(output,"dining.txt"),world.Shops.DescribeDiningAccessForQa(scenario.Entry));
                Debug.Log($"LATE_DUNGEON_OBSERVATION meals={meals} sales={world.Shops.CompletedSales} admitted={admitted}");
            }
        }
        public static void CheckBreakdownDeliveryForBatch()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use isolated batch.");
            var test=new DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests();
            test.FoodSecurityResumesCargoCleanupBeforeCollectingOwnFood();
            test.BreakdownInterruptsDeliveryBeforePlanningCareAndPreservesCargo(false);
            test.BreakdownInterruptsDeliveryBeforePlanningCareAndPreservesCargo(true);
            test.InvalidEpisodePayloadIsRejectedWithoutChangingTheLiveWorld();
            Debug.Log("LATE_DUNGEON_BREAKDOWN_DELIVERY=PASS");
        }
        internal static string PrepareScene()
        {
            CheckForBatch();
            const string scenePath="Assets/Scenes/QA/LateDungeon.unity";
            var scene=EditorSceneManager.OpenScene("Assets/Scenes/Demo.unity",OpenSceneMode.Single);
            const string launchPath="Assets/Settings/World/QA/LateDungeonLaunch.asset";
            var launch=AssetDatabase.LoadAssetAtPath<DemoScenarioSO>(launchPath);
            var original=AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            if(!launch){launch=UnityEngine.Object.Instantiate(original);AssetDatabase.CreateAsset(launch,launchPath);}
            var launchData=new SerializedObject(launch);
            launchData.FindProperty("saveFileName").stringValue="late-dungeon-qa.json";
            launchData.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.SaveAssetIfDirty(launch);
            var entry=new SerializedObject(UnityEngine.Object.FindFirstObjectByType<DemoGameEntry>());
            entry.FindProperty("scenario").objectReferenceValue=launch;entry.ApplyModifiedPropertiesWithoutUndo();
            var runner=new GameObject("Late dungeon operating verification").AddComponent<LateDungeonPlayer>();
            var data=new SerializedObject(runner);
            data.FindProperty("layout").objectReferenceValue=AssetDatabase.LoadAssetAtPath<LateDungeonScenarioSO>(AssetPath);
            data.FindProperty("demo").objectReferenceValue=launch;
            data.ApplyModifiedPropertiesWithoutUndo();
            if(!EditorSceneManager.SaveScene(scene,scenePath,true))throw new InvalidOperationException("Cannot save late dungeon QA scene.");
            // Publication requires a real runtime root. These definitions belong to the
            // QA scene being built, not the normal game's catalog or Resources folder.
            var priorScenes=EditorBuildSettings.scenes;
            try
            {
                EditorBuildSettings.scenes=priorScenes.Where(s=>s.path!=scenePath)
                    .Concat(new[]{new EditorBuildSettingsScene(scenePath,true)}).ToArray();
                if(!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                    throw new InvalidOperationException("Cannot register the referenced QA scene definitions.");
            }
            finally{EditorBuildSettings.scenes=priorScenes;}
            return scenePath;
        }
    }
}
