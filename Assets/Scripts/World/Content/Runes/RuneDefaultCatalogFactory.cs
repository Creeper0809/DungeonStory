using DungeonStory.World.Runes;
using static DungeonStory.World.Runes.RuneCategory;
using static DungeonStory.World.Runes.RuneTier;
using static DungeonStory.World.Runes.RunePostTriggerEffect;
using Pre = DungeonStory.World.Runes.RunePreTriggerEffect;

namespace DungeonStory.World.Content
{
    public static class RuneDefaultCatalogFactory
    {
        private const string Flame = "#combat-flame", Cold = "#combat-freeze", Electric = "#combat-shock",
            Acid = "#combat-corrosion", Bleed = "#combat-bleeding", Push = "#combat-knockback",
            Dark = "#combat-darkness", Fear = "#combat-fear", Stun = "#combat-stun", Wet = "#wet";

        public static RuneCatalog CreateDefaultDemoCatalog()
        {
            var kit = new RuneStarterKitDefinition(
                new[] { "spray", "launch", "nonlethal-stun", "unstable-amplify", "friend-foe", "coating" },
                new[] { "linear-2", "starter-y-3", "starter-weapon-2", "starter-resident-1" });
            var engraving = new RuneEngravingPolicy(new RuneCatalystPolicy(mineralItemId: "deep-mineral", mineralUnits: 1),
                reengraveCost: 1, corruptCost: 1);
            return new RuneCatalog(Runes(), Patterns(), Materials(), engraving, kit, new RuneReactionHint[]
            {
                new(Cold, Flame, "열충격"), new(Cold, Acid, "쇄빙"), new(Cold, Electric, "전도"),
                new(Wet, Electric, "전도"), new(Bleed, Push, "출혈 폭딜"), new(Dark, Fear, "공포 증폭"),
                new("#fuel", Flame, "유막/분진 폭연"),
                new(Flame, Dark, "화염+암흑", true), new(Wet, Flame, "물+화염", true),
                new(Stun, Bleed, "기절+출혈", true)
            });
        }

        private static CircuitPatternDefinition[] Patterns()
        {
            var trap = new[] { CircuitHostKind.Trap };
            var all = new[] { CircuitHostKind.Trap, CircuitHostKind.Weapon, CircuitHostKind.Character };
            CircuitSlotNode[] Slots(params int[] parents) => CircuitSlots.Build(parents, "demo");
            return new CircuitPatternDefinition[]
            {
                new("linear-2", "일자", Common, trap, Slots(-1, 0, 1), 1),
                new("starter-y-3", "입문 Y자", Common, trap, Slots(-1, 0, 1, 1), 1),
                new("starter-weapon-2", "무기 연쇄", Common, new[] { CircuitHostKind.Weapon }, Slots(-1, 0, 1)),
                new("starter-resident-1", "주민 각인", Common, new[] { CircuitHostKind.Character }, Slots(-1, 0)),
                new("rare-merge-4", "이중 감지 합류", Rare, all, Slots(-1, 0, 1, 2, 2), 2),
                new("legendary-movable-6", "가변 분기", Legendary, all, Slots(-1, 0, 1, 1, 2, 2, 3), 1, true),
                new("highrisk-indiscriminate-3", "무차별 연쇄", Rare, all, Slots(-1, 0, 1, 2),
                    indiscriminateTrigger: true, indiscriminatePowerBonus: .5)
            };
        }

        private static RuneDefinition[] Runes() => new RuneDefinition[]
        {
            new("spray", "분사", Action, Common, Spray, acceptsMaterialItem: true,
                requiredMaterialTags: new[] { "#fluid", "#powder" }, outputCost: 1),
            new("vaporize", "기화", Action, Rare, Vaporize, acceptsMaterialItem: true,
                requiredMaterialTags: new[] { "#volatile", "#herb" }, outputCost: 2, catalystTags: new[] { "#herb" }),
            new("launch", "투척", Action, Common, Launch, acceptsMaterialItem: true, outputCost: 1),
            new("explode", "폭발", Action, Rare, Explode, acceptsMaterialItem: true,
                requiredMaterialTags: new[] { "#fuel" }, outputCost: 3, catalystTags: new[] { "#explosive" }, materialOptional: true),
            new("shockwave", "충격파", Action, Rare, Shockwave, acceptsMaterialItem: true,
                outputCost: 2, statusKeyword: Push, catalystTags: new[] { "#heavy" }, materialOptional: true),
            new("ignite", "점화", Action, Rare, Ignite, outputCost: 1, statusKeyword: Flame, catalystTags: new[] { "#fuel" }),
            new("shock", "전격", Action, Rare, Shock, outputCost: 1, statusKeyword: Electric, catalystTags: new[] { "#conductive" }),
            new("freeze", "냉각", Action, Rare, Freeze, outputCost: 1, statusKeyword: Cold, catalystTags: new[] { Wet }),
            new("coating", "도포", Buff, Common, Coating, acceptsMaterialItem: true, outputCost: 1),
            new("immunity", "면역 각인", Buff, Rare, Immunity, acceptsMaterialItem: true, outputCost: 1),
            new("friend-foe", "피아 식별", Buff, Common, FriendFoe, Pre.InvertAllegianceToAlly, outputCost: 1),
            new("haste", "가속", Buff, Rare, Haste, acceptsMaterialItem: true, materialOptional: true,
                cooldownMultiplier: .7, catalystTags: new[] { "#volatile" }),
            new("leech", "흡혈", Buff, Rare, Leech, outputCost: 2),
            new("cloak", "은폐", Buff, Rare, Cloak, Pre.StealthFromSappers, outputCost: 1, statusKeyword: Dark),
            new("shell", "껍질", Buff, Rare, Shell, outputCost: 2),
            new("frenzy", "광기 동조", Buff, Rare, Frenzy, outputCost: 2, statusKeyword: Fear),
            new("relay", "릴레이", Structural, Legendary, Relay, outputCost: 1, catalystTags: new[] { "#conductive" }),
            new("double-mix", "이중 혼합", Structural, Legendary, DoubleMix, outputCost: 1, catalystTags: new[] { "#volatile" }),
            new("room-resonance", "방 공명", Structural, Legendary, RoomResonance, Pre.RoomWideSensor, outputCost: 2),
            new("bio-siphon", "생체 착취", Structural, Legendary, BioSiphon, catalystTags: new[] { "#herb" }),
            new("absorb-convert", "흡수 변환", Structural, Legendary, AbsorbConvert, outputCost: 1),
            new("accumulate-compress", "축적 압축", Structural, Rare, AccumulateCompress, Pre.Accumulate),
            new("multi-split", "다중 분열", Structural, Rare, MultiSplit, cooldownMultiplier: 1.5),
            new("unstable-amplify", "불안정 증폭", Structural, Common, UnstableAmplify),
            new("nonlethal-stun", "비살상 기절 변환", Structural, Common, NonLethalStun, statusKeyword: Stun),
            new("delay", "지연", Structural, Common, Delay, Pre.Delay),
            new("conservation", "소모 절약", Structural, Rare, Conservation),
            new("chain", "연쇄 전이", Structural, Rare, Chain, outputCost: 2, cooldownMultiplier: 1.35,
                catalystTags: new[] { "#conductive" }, chainTargets: 3),
            new("bounce", "벽 튕김", Structural, Rare, Bounce, outputCost: 2, cooldownMultiplier: 1.25,
                catalystTags: new[] { "#explosive" }, bounceCount: 3),
            new("burst", "연발", Structural, Rare, Burst, outputCost: 2, cooldownMultiplier: 1.3,
                burstCount: 3, burstIntervalSeconds: 0.15)
        };

        private static MaterialItemDescriptor[] Materials() => new MaterialItemDescriptor[]
        {
            new("water", "물", 1000, new[] { "#fluid", Wet, "#conductive" }, primaryKeyword: Wet, isFluid: true),
            new("oil", "기름", 900, new[] { "#fluid", "#fuel", "#oil" }, new[] { "#explosive" }, primaryKeyword: "#oil", isFluid: true),
            new("gunpowder", "화약", 200, new[] { "#powder", "#fuel", "#explosive" }, new[] { "#oil" }, bonusPower: 1),
            new("poison-mushroom", "독버섯", 100, new[] { "#herb", "#powder", "#toxic" }, primaryKeyword: Acid),
            new("sleep-herb", "수면 약초", 50, new[] { "#herb" }, primaryKeyword: Stun, isNonLethal: true),
            new("alcohol", "술", 800, new[] { "#fluid", "#fuel", "#volatile" }, isNonLethal: true, isFluid: true),
            new("iron-dust", "쇳가루", 400, new[] { "#powder", "#conductive" }, primaryKeyword: Bleed),
            new("stone", "돌", 2000, new[] { "#heavy" }, bonusPower: 1),
            new("dirt", "흙", 1200, new[] { "#soil" }),
            new("wood", "목재", 800, new[] { "#wood", "#fuel" })
        };
    }
}
