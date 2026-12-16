using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Editor
{
    public static class VisualOverhaulDecorAuthoring
    {
        private const string DecorArtFolder = "Assets/Art/Environment/VisualOverhaulDecor";
        private const string DecorSoFolder = "Assets/Settings/World/VisualOverhaulDecor";
        private const string LanternLightPath = "Assets/Settings/World/VisualOverhaulDecor/LanternLight.asset";
        private const string WoodWallPath = "Assets/Art/Environment/PixelSet/TerrainDepth__tiles__wood-rear-wall.png";
        private const string WoodenStairPath = "Assets/Art/Environment/PixelSet/starbound-wooden-stair.png";
        private const string WoodenStairTilePath = "Assets/Art/Environment/PixelSet/WoodenStair.asset";

        private readonly struct PropSpec
        {
            public readonly string Id, DisplayName, FileName;
            public readonly OccupancyLayer Layer;
            public readonly SupportRequirement Support;
            public readonly int CellsW;
            public readonly float MountY, DepthOffset;
            public readonly bool EmitsLight, HasShadow, BottomLeftAnchor, ForegroundOnly;

            public PropSpec(string id, string displayName, string fileName, OccupancyLayer layer, SupportRequirement support,
                int cellsW = 1, float mountY = 0f, bool emitsLight = false, bool hasShadow = true,
                float depthOffset = 0f, bool bottomLeftAnchor = false, bool foregroundOnly = false)
            {
                Id = id; DisplayName = displayName; FileName = fileName; Layer = layer; Support = support;
                CellsW = cellsW; MountY = mountY; EmitsLight = emitsLight; HasShadow = hasShadow;
                DepthOffset = depthOffset; BottomLeftAnchor = bottomLeftAnchor; ForegroundOnly = foregroundOnly;
            }
        }

        private static readonly PropSpec[] Specs =
        {
            // Ceiling lights (flush under ceiling beam, wide warm room radius!)
            new("decor:ceiling-lantern", "천장 랜턴", "ceiling-lantern.png", OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 1, -0.34f, emitsLight: true, hasShadow: false),
            new("decor:chandelier",      "샹들리에",  "chandelier.png",      OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 2, -0.34f, emitsLight: true, hasShadow: false),

            // Architectural backwall finishes (WallFixture, bottom-left 4x4 anchor, behind windows & furniture!)
            new("decor:wall-bath-tile",   "욕실 타일벽",   "wall-bath-tile.png",   OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.025f, bottomLeftAnchor: true),
            new("decor:wall-infirmary",   "의무실 회벽",   "wall-infirmary.png",   OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.025f, bottomLeftAnchor: true),
            new("decor:wall-prison",      "감방 석벽",     "wall-prison.png",      OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.025f, bottomLeftAnchor: true),
            new("decor:wall-prison-tall", "대형 감방 석벽","wall-prison-tall.png", OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.025f, bottomLeftAnchor: true),
            new("decor:wall-corruption",  "타락실 감시 석벽","wall-corruption.png",  OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.025f, bottomLeftAnchor: true),
            new("decor:wall-fishbowl",    "어항 파놉티콘 벽","wall-fishbowl.png",    OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.025f, bottomLeftAnchor: true),
            new("decor:wall-cave-arch",   "동굴 암벽",     "wall-cave-arch.png",   OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.025f, bottomLeftAnchor: true),

            // Foreground prison iron bars & fishbowl reinforced viewing glass (draws IN FRONT OF captives!)
            new("decor:prison-bars",      "감방 철창",     "prison-bars-fg.png",   OccupancyLayer.FloorOverlay, SupportRequirement.None, 1, 0f, false, false, depthOffset: 0.180f, bottomLeftAnchor: true, foregroundOnly: true),
            new("decor:prison-bars-tall", "대형 감방 철창","prison-bars-tall.png", OccupancyLayer.FloorOverlay, SupportRequirement.None, 1, 0f, false, false, depthOffset: 0.180f, bottomLeftAnchor: true, foregroundOnly: true),
            new("decor:fishbowl-glass",   "어항 강화유리창","fishbowl-glass.png",  OccupancyLayer.FloorOverlay, SupportRequirement.None, 1, 0f, false, false, depthOffset: 0.180f, bottomLeftAnchor: true, foregroundOnly: true),

            // Architectural roof, stalls, sanctum dais, and hot-spring steam
            new("decor:roof-segment",    "기와 지붕",   "roof-segment.png",    OccupancyLayer.WallFixture,  SupportRequirement.None, 1, -0.18f, false, false, depthOffset: 0f, bottomLeftAnchor: true),
            new("decor:roof-chimney",    "지붕 굴뚝",   "roof-chimney.png",    OccupancyLayer.WallFixture,  SupportRequirement.None, 1, -0.18f, false, false, depthOffset: -0.005f),
            new("decor:wall-toilet-stall","화장실 칸막이","wall-toilet-stall.png", OccupancyLayer.FloorOverlay, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.008f),
            new("decor:wall-shower-stall","샤워 유리부스","wall-shower-stall.png", OccupancyLayer.FloorOverlay, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.008f, bottomLeftAnchor: true),
            new("decor:dais-steps",      "성소 석재 제단","dais-steps.png",    OccupancyLayer.FloorOverlay, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.006f),
            new("decor:hot-spring-steam","온천 수증기", "hot-spring-steam.png",OccupancyLayer.WallFixture,  SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.004f),

            // Windows (WallFixture behind furniture & characters, IN FRONT of backwall finishes!)
            new("decor:window-curtain",   "커튼 창문",   "window-curtain.png",   OccupancyLayer.WallFixture, SupportRequirement.None, 2, 0f, false, false, depthOffset: -0.012f),
            new("decor:window-infirmary", "병실 창문",   "window-infirmary.png", OccupancyLayer.WallFixture, SupportRequirement.None, 2, 0f, false, false, depthOffset: -0.012f),
            new("decor:window-tavern",    "식당 창문",   "window-tavern.png",    OccupancyLayer.WallFixture, SupportRequirement.None, 2, 0f, false, false, depthOffset: -0.012f),
            new("decor:window-bath",      "욕실 창문",   "window-bath.png",      OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.012f),
            new("decor:window-arrow",     "성벽 창문",   "window-arrow.png",     OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.012f),

            // Infirmary (Clinic/Surgery) & Recovery Ward synergy
            new("decor:operating-table",  "수술 처치대", "operating-table.png",  OccupancyLayer.Structure,   SupportRequirement.Floor, 3, 0f, emitsLight: true, hasShadow: true),
            new("decor:apothecary-bench", "약제 조제대", "apothecary-bench.png", OccupancyLayer.Structure,   SupportRequirement.Floor, 3, 0f, false, true),
            new("decor:ward-screen",      "병실 가림막", "ward-screen.png",      OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),
            new("decor:surgical-cart",    "수술 기구 카트","surgical-cart.png",  OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),
            new("decor:anatomy-chart",    "해부도 차트", "anatomy-chart.png",    OccupancyLayer.WallFixture, SupportRequirement.None,  2, 0f, false, false, depthOffset: -0.010f),
            new("decor:clinic-sign",      "의무실 현판", "clinic-sign.png",      OccupancyLayer.WallFixture, SupportRequirement.None,  1, 0f, false, false, depthOffset: -0.010f),

            // Bedroom synergy
            new("decor:wardrobe",        "원목 옷장", "wardrobe.png",        OccupancyLayer.Structure, SupportRequirement.Floor, 1, 0f, false, true),
            new("decor:nightstand",      "침대 협탁", "nightstand.png",      OccupancyLayer.Structure, SupportRequirement.Floor, 1, 0f, false, true),

            // Restroom & Shower synergy
            new("decor:towel-rack",      "수건 걸이", "towel-rack.png",      OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.010f),
            new("decor:herb-shelf",      "허브 선반", "herb-shelf.png",      OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.010f),
            new("decor:towel-hooks",     "수건 고리", "towel-hooks.png",     OccupancyLayer.WallFixture, SupportRequirement.None, 1, 0f, false, false, depthOffset: -0.010f),
            new("decor:towel-basket",    "수건 바구니", "towel-basket.png",  OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),
            new("decor:mop-bucket",      "청소 양동이", "mop-bucket.png",    OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),

            // Tavern synergy
            new("decor:keg-rack",        "오크통 거치대", "keg-rack.png",    OccupancyLayer.Structure, SupportRequirement.Floor, 2, 0f, false, true),

            // Trap Hall ceiling & floor traps
            new("decor:trap-pendulum",   "진자 도끼",   "trap-pendulum.png",   OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 2, -1.34f, false, false),
            new("decor:trap-slime-tank", "슬라임 탱크", "trap-slime-tank.png", OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 2, -1.34f, false, false),
            new("decor:trap-magnet",     "천장 전자석", "trap-magnet.png",     OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 2, -1.34f, false, false),
            new("decor:trap-sawblade",   "회전 톱날",   "trap-sawblade.png",   OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),

            // Forge synergy
            new("decor:weapon-rack",     "무기 거치대", "weapon-rack.png",   OccupancyLayer.WallFixture, SupportRequirement.None, 2, 0f, false, false, depthOffset: -0.010f),
            new("decor:grindstone",      "대장간 숫돌", "grindstone.png",    OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),
            new("decor:quench-barrel",   "담금질 통",   "quench-barrel.png", OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),

            // Study synergy
            new("decor:bookshelf",       "원목 책장", "bookshelf.png",       OccupancyLayer.Structure, SupportRequirement.Floor, 1, 0f, false, true),
            new("decor:lectern",         "연구 독서대", "lectern.png",       OccupancyLayer.Structure, SupportRequirement.Floor, 1, 0f, false, true),

            // Prison & Exhibition Gallery synergy props
            new("decor:prison-cot",           "감방 침대",        "prison-cot.png",          OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),
            new("decor:chains",               "벽면 사슬",        "chains.png",              OccupancyLayer.WallFixture,    SupportRequirement.None,    1,  0f,    false, false, depthOffset: -0.010f),
            new("decor:bucket",               "감방 양동이",      "bucket.png",              OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true),
            new("decor:prison-viewing-rope",  "관람 통제선",      "prison-viewing-rope.png", OccupancyLayer.FloorOverlay,   SupportRequirement.None,    2,  0f,    false, false, depthOffset: 0.190f, foregroundOnly: true),
            new("decor:prison-bounty-plaque", "수감자 안내판",    "prison-bounty-plaque.png",OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true,  depthOffset: 0.185f, foregroundOnly: true),
            new("decor:prison-viewing-bench", "관람 벤치",        "prison-viewing-bench.png",OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),
            new("decor:prison-spotlight",     "전시 스포트라이트","prison-spotlight.png",    OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 1, -0.34f, emitsLight: true, hasShadow: false),
            new("decor:prison-hanging-cage",  "공중 철제 우리",   "prison-hanging-cage.png", OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 2, -2.34f, false, false),
            new("decor:prison-pillory",       "전시용 차꼬 연단", "prison-pillory.png",      OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),

            // Rooftop Terrace lounge props
            new("decor:terrace-railing",      "테라스 난간",      "terrace-railing.png",     OccupancyLayer.WallFixture,    SupportRequirement.None,    1,  0f,    false, false, depthOffset: -0.012f),
            new("decor:terrace-parasol",      "테라스 파라솔",    "terrace-parasol.png",     OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),
            new("decor:terrace-planter",      "테라스 화분",      "terrace-planter.png",     OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true),
            new("decor:terrace-lamp",         "테라스 가로등",    "terrace-lamp.png",        OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    emitsLight: true, hasShadow: true),

            // Public Captive Refectory / Spectacle Dining Theater props
            new("decor:stage-valance",        "극장 무대 커튼",   "stage-valance.png",       OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 4, -0.34f, false, false, depthOffset: 0.012f),
            new("decor:captive-dining-stage", "공개 식사 무대",   "captive-dining-stage.png",OccupancyLayer.Structure,      SupportRequirement.Floor,   3,  0f,    false, true),
            new("decor:gruel-cauldron",       "급식용 대형 쇠솥", "gruel-cauldron.png",      OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),
            new("decor:gallery-tier-seating", "2단 벨벳 관람석",  "gallery-tier-seating.png",OccupancyLayer.Structure,      SupportRequirement.Floor,   3,  0f,    false, true),

            // Corruption / Dread & Broken-Will Chamber props
            new("decor:corruption-circle",    "타락 마법진 러그", "corruption-circle.png",   OccupancyLayer.FloorOverlay,   SupportRequirement.None,    3,  0f,    false, false, depthOffset: -0.004f),
            new("decor:corruption-chair",     "타락의 마력 의자", "corruption-chair.png",    OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    emitsLight: true, hasShadow: true),
            new("decor:whisper-mirror",       "속삭임의 암흑 거울","whisper-mirror.png",     OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),
            new("decor:occult-shelf",         "금서·주술 선반",   "occult-shelf.png",        OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),
            new("decor:incense-brazier",      "최면 훈향 화로",   "incense-brazier.png",     OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true),
            new("decor:interrogation-spot",   "심문 하향 조명",   "interrogation-spot.png",  OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 1, -0.34f, emitsLight: true, hasShadow: false),
            new("decor:iron-maiden",          "철의 처녀",        "iron-maiden.png",         OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true),
            new("decor:exposure-dais",        "노출 구속 연단",   "exposure-dais.png",       OccupancyLayer.Structure,      SupportRequirement.Floor,   3,  0f,    false, true),
            new("decor:inquisitor-desk",      "심문관 기록·낙인대","inquisitor-desk.png",    OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    emitsLight: true, hasShadow: true),
            new("decor:broken-trophies",      "꺾인 전의의 벽",   "broken-trophies.png",     OccupancyLayer.WallFixture,    SupportRequirement.None,    2,  0f,    false, false, depthOffset: -0.010f),
            new("decor:abyss-eye-emblem",     "심연의 감시 눈",   "abyss-eye-emblem.png",    OccupancyLayer.WallFixture,    SupportRequirement.None,    2,  0f,    false, false, depthOffset: -0.010f),

            // Fishbowl Panopticon & Public Humiliation Showcase props
            new("decor:humiliation-bowl",     "바닥 급식기·목줄", "humiliation-bowl.png",    OccupancyLayer.FloorOverlay,   SupportRequirement.None,    1,  0f,    false, true,  depthOffset: 0.008f),
            new("decor:shame-mirror-stage",   "3면 거울 지령단상","shame-mirror-stage.png",  OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    false, true),
            new("decor:exam-chair",           "진찰용 리클라이닝 의자","exam-chair.png",     OccupancyLayer.Structure,      SupportRequirement.Floor,   2,  0f,    emitsLight: true, hasShadow: true),
            new("decor:humiliation-board",    "수치 과제 게시판", "humiliation-board.png",   OccupancyLayer.WallFixture,    SupportRequirement.None,    2,  0f,    false, false, depthOffset: -0.010f),
            new("decor:jeer-basket",          "야유·투척 바구니", "jeer-basket.png",         OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true),

            // Sanctum & Hot Spring Grotto synergy
            new("decor:banner",            "성소 깃발",       "banner.png",            OccupancyLayer.WallFixture,    SupportRequirement.None,    1,  0f,    false, false, depthOffset: -0.010f),
            new("decor:cave-crystals",     "동굴 수정",       "cave-crystals.png",     OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    emitsLight: true, hasShadow: true),
            new("decor:spring-spout",      "온천 토출구",     "spring-spout.png",      OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true),
            new("decor:stone-lantern",     "온천 석등",       "stone-lantern.png",     OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    emitsLight: true, hasShadow: true),
            new("decor:bath-stool",        "목욕 의자",       "bath-stool.png",        OccupancyLayer.Structure,      SupportRequirement.Floor,   1,  0f,    false, true),
            new("decor:cave-waterfall",    "동굴 온천 폭포",  "cave-waterfall.png",    OccupancyLayer.WallFixture,    SupportRequirement.None,    3,  0f,    false, false, depthOffset: -0.015f),
            new("decor:onsen-pavilion",    "온천 목조 정자",  "onsen-pavilion.png",    OccupancyLayer.FloorOverlay,   SupportRequirement.None,    4,  0f,    emitsLight: true, hasShadow: false, depthOffset: -0.014f),
            new("decor:cave-stalactites",  "동굴 종유석·초롱","cave-stalactites.png",  OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 4, -1.34f, emitsLight: true, hasShadow: false, depthOffset: -0.008f),
            new("decor:cave-stalactites-b","동굴 종유석 아치","cave-stalactites-b.png",OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling, 4, -1.34f, emitsLight: true, hasShadow: false, depthOffset: -0.008f),
            new("decor:onsen-rock-garden", "온천 이끼 바위정원","onsen-rock-garden.png",OccupancyLayer.Structure,     SupportRequirement.Floor,   2,  0f,    emitsLight: true, hasShadow: true),
            new("decor:onsen-relax-set",   "히노끼 욕조·다과상","onsen-relax-set.png", OccupancyLayer.Structure,      SupportRequirement.Floor,   3,  0f,    false, true),
            new("decor:onsen-pool-rim",    "온천 바위턱·술상","onsen-pool-rim.png",    OccupancyLayer.FloorOverlay,   SupportRequirement.None,    1,  0f,    false, false, depthOffset: 0.180f, bottomLeftAnchor: true, foregroundOnly: true),

            // Exterior yard tree & wood cart
            new("decor:oak-tree",        "야외 참나무", "oak-tree.png",      OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),
            new("decor:wood-cart",       "통나무 수레", "wood-cart.png",     OccupancyLayer.Structure,   SupportRequirement.Floor, 1, 0f, false, true),
        };

        [MenuItem("DungeonStory/Verification/Author visual overhaul decor and site art")]
        public static void Run()
        {
            ConfigureWoodRearWallAndStair();
            ConfigureDecorBlueprintsAndArt();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("VISUAL_OVERHAUL_AUTHORING=PASS");
        }

        private static void ConfigureWoodRearWallAndStair()
        {
            var woodImp = AssetImporter.GetAtPath(WoodWallPath) as TextureImporter;
            if (woodImp == null) throw new InvalidOperationException("Missing " + WoodWallPath);
            woodImp.textureType = TextureImporterType.Sprite;
            woodImp.spriteImportMode = SpriteImportMode.Multiple;
            woodImp.spritePixelsToUnits = 64;
            woodImp.filterMode = FilterMode.Point;
            woodImp.textureCompression = TextureImporterCompression.Uncompressed;
            woodImp.mipmapEnabled = false;
            woodImp.alphaIsTransparency = true;
            var metas = new SpriteMetaData[5];
            for (int i = 0; i < 5; i++)
            {
                metas[i] = new SpriteMetaData
                {
                    name = $"wood-rear-wall_{i}",
                    rect = new Rect(i * 64, 0, 64, 128),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                };
            }
#pragma warning disable CS0618
            woodImp.spritesheet = metas;
#pragma warning restore CS0618
            woodImp.SaveAndReimport();

            var woodSprites = new List<Sprite>();
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(WoodWallPath))
                if (obj is Sprite s) woodSprites.Add(s);
            woodSprites.Sort((a, b) => a.rect.x.CompareTo(b.rect.x));
            if (woodSprites.Count != 5) throw new InvalidOperationException("Expected 5 wood wall sprites, got " + woodSprites.Count);

            var stairImp = AssetImporter.GetAtPath(WoodenStairPath) as TextureImporter;
            if (stairImp == null) throw new InvalidOperationException("Missing " + WoodenStairPath);
            stairImp.textureType = TextureImporterType.Sprite;
            stairImp.spriteImportMode = SpriteImportMode.Single;
            stairImp.spritePixelsToUnits = 64;
            stairImp.filterMode = FilterMode.Point;
            stairImp.textureCompression = TextureImporterCompression.Uncompressed;
            stairImp.mipmapEnabled = false;
            stairImp.alphaIsTransparency = true;
            stairImp.SaveAndReimport();

            var stairSprite = AssetDatabase.LoadAssetAtPath<Sprite>(WoodenStairPath);
            var stairTile = AssetDatabase.LoadAssetAtPath<Tile>(WoodenStairTilePath);
            if (stairTile == null)
            {
                stairTile = ScriptableObject.CreateInstance<Tile>();
                AssetDatabase.CreateAsset(stairTile, WoodenStairTilePath);
            }
            stairTile.sprite = stairSprite;
            stairTile.colliderType = Tile.ColliderType.None;
            EditorUtility.SetDirty(stairTile);

            foreach (var artPath in new[] { "Assets/Settings/World/Demo/DemoSiteArt.asset", "Assets/Scripts/World/Presentation/Resources/DungeonSiteArt.asset" })
            {
                var siteArt = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(artPath);
                if (siteArt == null) continue;
                var so = new SerializedObject(siteArt);
                var cols = so.FindProperty("aboveGroundWallpaperColumns");
                cols.arraySize = woodSprites.Count;
                for (int i = 0; i < woodSprites.Count; i++)
                    cols.GetArrayElementAtIndex(i).objectReferenceValue = woodSprites[i];
                so.FindProperty("stair").objectReferenceValue = stairTile;
                so.FindProperty("wallpaperLightScale").floatValue = 0.72f;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(siteArt);
            }
        }

        private static FacilityFeatureSO EnsureLanternLight(FacilityFeatureSO torchLight)
        {
            var lantern = AssetDatabase.LoadAssetAtPath<FacilityFeatureSO>(LanternLightPath);
            if (lantern == null)
            {
                lantern = UnityEngine.Object.Instantiate(torchLight);
                lantern.name = "LanternLight";
                AssetDatabase.CreateAsset(lantern, LanternLightPath);
            }
            var so = new SerializedObject(lantern);
            so.FindProperty("strength").floatValue = 95f;
            so.FindProperty("radius").intValue = 9;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(lantern);
            return lantern;
        }

        private static void ConfigureDecorBlueprintsAndArt()
        {
            Directory.CreateDirectory(DecorSoFolder);
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var artCatalog = AssetDatabase.LoadAssetAtPath<FacilityArtCatalogSO>("Assets/Resources/FacilityArtCatalog.asset");
            var woodItem = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            var torchLight = AssetDatabase.LoadAssetAtPath<FacilityFeatureSO>("Assets/Settings/World/Demo/CaveTorch/Torch light.asset");
            if (!catalog || !artCatalog || !woodItem || !torchLight)
                throw new InvalidOperationException("Missing DemoCatalog, FacilityArtCatalog, Wood, or Torch light asset.");

            var lanternLight = EnsureLanternLight(torchLight);

            var catSo = new SerializedObject(catalog);
            var facProp = catSo.FindProperty("facilities");
            var existingFacs = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < facProp.arraySize; i++)
                if (facProp.GetArrayElementAtIndex(i).objectReferenceValue is FacilityBlueprintSO fb)
                    existingFacs.Add(fb.Id);

            var artSo = new SerializedObject(artCatalog);
            var entriesProp = artSo.FindProperty("entries");
            var existingArt = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < entriesProp.arraySize; i++)
            {
                var def = entriesProp.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO;
                if (def != null) existingArt[def.Id] = i;
            }

            foreach (var spec in Specs)
            {
                string pngPath = $"{DecorArtFolder}/{spec.FileName}";
                var imp = AssetImporter.GetAtPath(pngPath) as TextureImporter;
                if (imp == null) throw new InvalidOperationException("Missing decor PNG: " + pngPath);
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.spritePixelsToUnits = 64;
                imp.filterMode = FilterMode.Point;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.mipmapEnabled = false;
                imp.alphaIsTransparency = true;
                var settings = new TextureImporterSettings();
                imp.ReadTextureSettings(settings);
                settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
                settings.spritePivot = new Vector2(0.5f, 0f);
                imp.SetTextureSettings(settings);
                imp.SaveAndReimport();

                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(pngPath);
                if (!sprite) throw new InvalidOperationException("Failed to load sprite: " + pngPath);

                string assetName = spec.Id.Replace(':', '_');
                string bpPath = $"{DecorSoFolder}/{assetName}.asset";
                var bp = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(bpPath);
                if (bp == null)
                {
                    bp = ScriptableObject.CreateInstance<FacilityBlueprintSO>();
                    AssetDatabase.CreateAsset(bp, bpPath);
                }

                var bpSo = new SerializedObject(bp);
                bpSo.FindProperty("id").stringValue = spec.Id;
                bpSo.FindProperty("displayName").stringValue = spec.DisplayName;
                bpSo.FindProperty("buildCategory").stringValue = spec.EmitsLight ? "조명" : "장식";
                bpSo.FindProperty("showInBuildMenu").boolValue = true;
                var cells = bpSo.FindProperty("cells");
                cells.arraySize = spec.CellsW;
                for (int cx = 0; cx < spec.CellsW; cx++)
                    cells.GetArrayElementAtIndex(cx).vector2IntValue = new Vector2Int(cx, 0);
                bpSo.FindProperty("layer").enumValueIndex = (int)spec.Layer;
                bpSo.FindProperty("support").intValue = (int)spec.Support;
                bpSo.FindProperty("providesSupport").boolValue = false;
                bpSo.FindProperty("blocksMovement").boolValue = false;
                bpSo.FindProperty("requiresEnclosedRoom").boolValue = false;
                bpSo.FindProperty("allowsWaterPlacement").boolValue = true;
                bpSo.FindProperty("buildSeconds").floatValue = 1f;
                var mats = bpSo.FindProperty("materials");
                mats.arraySize = 1;
                mats.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = woodItem;
                mats.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                var feats = bpSo.FindProperty("features");
                if (spec.EmitsLight)
                {
                    feats.arraySize = 1;
                    feats.GetArrayElementAtIndex(0).objectReferenceValue = lanternLight;
                }
                else
                {
                    feats.arraySize = 0;
                }
                bpSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bp);

                if (!existingFacs.Contains(spec.Id))
                {
                    int idx = facProp.arraySize;
                    facProp.InsertArrayElementAtIndex(idx);
                    facProp.GetArrayElementAtIndex(idx).objectReferenceValue = bp;
                    existingFacs.Add(spec.Id);
                }

                int artIdx;
                if (!existingArt.TryGetValue(spec.Id, out artIdx))
                {
                    artIdx = entriesProp.arraySize;
                    entriesProp.InsertArrayElementAtIndex(artIdx);
                    existingArt[spec.Id] = artIdx;
                }
                var ent = entriesProp.GetArrayElementAtIndex(artIdx);
                ent.FindPropertyRelative("definition").objectReferenceValue = bp;
                ent.FindPropertyRelative("body").objectReferenceValue = sprite;
                ent.FindPropertyRelative("contents").objectReferenceValue = null;
                ent.FindPropertyRelative("activity").objectReferenceValue = null;
                ent.FindPropertyRelative("foreground").objectReferenceValue = spec.ForegroundOnly ? sprite : null;
                ent.FindPropertyRelative("seating").objectReferenceValue = null;
                ent.FindPropertyRelative("occupiedForeground").objectReferenceValue = null;
                ent.FindPropertyRelative("pixelsPerCell").floatValue = 64f;
                // BottomLeftAnchor: align left edge of sprite to cell left edge (floorX = 32 = half of 1-cell foot center!)
                float floorX = spec.BottomLeftAnchor ? 32f : sprite.rect.width * 0.5f;
                ent.FindPropertyRelative("floorPixel").vector2Value = new Vector2(floorX, 0f);
                ent.FindPropertyRelative("mountOffset").vector2Value = new Vector2(0f, spec.MountY);
                ent.FindPropertyRelative("depthOffset").floatValue = spec.DepthOffset;
                ent.FindPropertyRelative("alignToWalkSurface").boolValue = spec.Layer == OccupancyLayer.Structure;
                ent.FindPropertyRelative("contactShadowSize").vector2Value = spec.HasShadow ? new Vector2(Mathf.Min(spec.CellsW * 0.85f, sprite.rect.width / 64f * 0.85f), 0.1f) : Vector2.zero;
                ent.FindPropertyRelative("contactShadowOpacity").floatValue = spec.HasShadow ? 0.55f : 0f;
                ent.FindPropertyRelative("activitySource").enumValueIndex = 0;
                ent.FindPropertyRelative("showSurfaceDetails").boolValue = false;
                ent.FindPropertyRelative("showStoredItems").boolValue = false;
                ent.FindPropertyRelative("constructionHeight").floatValue = sprite.rect.height / 64f;
                ent.FindPropertyRelative("constructionWidth").floatValue = sprite.rect.width / 64f;
                ent.FindPropertyRelative("detailOrigin").vector2Value = new Vector2(0f, 0.25f);
                ent.FindPropertyRelative("detailWidth").floatValue = 0.55f;
            }

            catSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            artSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(artCatalog);
        }
    }
}
