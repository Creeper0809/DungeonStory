using System;
using System.Collections.Generic;

namespace DungeonStory.World.Presentation
{
    internal enum RuneHostCategory { Trap, Weapon, Resident }
    internal enum RuneWorkshopTab { Assembly, Engraving }
    internal enum RuneInventoryFilter { All, Action, Buff, Structure }

    internal readonly struct RuneTargetRowViewModel
    {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly string PatternTier;
        internal readonly float OverloadPercent;
        internal readonly bool Warning;
        internal readonly string Buffer;

        internal RuneTargetRowViewModel(
            string id, string name, string patternTier, float overloadPercent, bool warning,
            string buffer = null)
        {
            Id = id;
            Name = name;
            PatternTier = patternTier;
            OverloadPercent = overloadPercent;
            Warning = warning;
            Buffer = buffer;
        }
    }

    // 표시명에는 필요에 따라 보유량을 포함한다. 선택과 명령은 ID를 사용한다.
    internal readonly struct RuneItemOptionViewModel
    {
        internal readonly string Id;
        internal readonly string Label;

        internal RuneItemOptionViewModel(
            string id, string label)
        {
            Id = id;
            Label = label;
        }
    }

    // Stock은 호스트에 맞는 재고 표시다. 예를 들어 창고 12 · 버퍼 3/5와 같이 쓴다.
    internal readonly struct RuneBindingViewModel
    {
        internal readonly IReadOnlyList<RuneItemOptionViewModel> Options;
        internal readonly string SelectedId;
        internal readonly string Stock;

        internal RuneBindingViewModel(
            IReadOnlyList<RuneItemOptionViewModel> options, string selectedId, string stock)
        {
            Options = options;
            SelectedId = selectedId;
            Stock = stock;
        }
    }

    // Column과 Row는 0부터 시작한다. Order는 실행 순서(1부터), 0은 순서 표시 없음.
    internal readonly struct RuneSlotNodeViewModel
    {
        internal readonly int SlotId;
        internal readonly int Column;
        internal readonly int Row;
        internal readonly int Order;
        internal readonly string Name;
        internal readonly int? ParentId;
        internal readonly bool IsTrigger;
        internal readonly bool Movable;
        internal readonly bool Equipped;
        internal readonly bool Locked;
        internal readonly bool Cracked;
        internal readonly bool Corrupted;
        internal readonly bool Overloaded;
        internal readonly IReadOnlyList<RuneBindingViewModel> Bindings;
        internal readonly int? SecondParentId;

        internal RuneSlotNodeViewModel(
            int slotId, int column, int row, int order, string name, int? parentId = null,
            bool isTrigger = false, bool movable = false, bool equipped = false, bool locked = false,
            bool cracked = false, bool corrupted = false, bool overloaded = false,
            IReadOnlyList<RuneBindingViewModel> bindings = null, int? secondParentId = null)
        {
            SlotId = slotId;
            Column = column;
            Row = row;
            Order = order;
            Name = name;
            ParentId = parentId;
            IsTrigger = isTrigger;
            Movable = movable;
            Equipped = equipped;
            Locked = locked;
            Cracked = cracked;
            Corrupted = corrupted;
            Overloaded = overloaded;
            Bindings = bindings;
            SecondParentId = secondParentId;
        }
    }

    internal readonly struct RuneInventoryItemViewModel
    {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly int Count;
        internal readonly bool Available;
        internal readonly string Hint;

        internal RuneInventoryItemViewModel(
            string id, string name, int count, bool available = true, string hint = null)
        {
            Id = id;
            Name = name;
            Count = count;
            Available = available;
            Hint = hint;
        }
    }

    internal readonly struct RunePreviewViewModel
    {
        internal readonly string Order;
        internal readonly IReadOnlyList<string> Reactions;
        internal readonly string Cost;
        internal readonly string Buffer;
        internal readonly string OutputAndRearm;
        internal readonly float OverloadPercent;
        internal readonly bool Warning;
        internal readonly bool CanTestFire;
        internal readonly string Error;

        internal RunePreviewViewModel(
            string order, IReadOnlyList<string> reactions, string cost, string buffer,
            string outputAndRearm, float overloadPercent, bool warning, bool canTestFire,
            string error = null)
        {
            Order = order;
            Reactions = reactions;
            Cost = cost;
            Buffer = buffer;
            OutputAndRearm = outputAndRearm;
            OverloadPercent = overloadPercent;
            Warning = warning;
            CanTestFire = canTestFire;
            Error = error;
        }
    }

    internal readonly struct RuneTestFireStepViewModel
    {
        internal readonly string Text;
        internal readonly IReadOnlyList<string> Reactions;
        internal readonly int? SlotId;

        internal RuneTestFireStepViewModel(
            string text, IReadOnlyList<string> reactions = null, int? slotId = null)
        {
            Text = text;
            Reactions = reactions;
            SlotId = slotId;
        }
    }

    internal readonly struct RuneTestFireResultViewModel
    {
        internal readonly IReadOnlyList<RuneTestFireStepViewModel> Steps;
        internal readonly string DummyHit;
        internal readonly string Backlash;
        internal readonly string Error;

        internal RuneTestFireResultViewModel(
            IReadOnlyList<RuneTestFireStepViewModel> steps, string dummyHit, string backlash = null,
            string error = null)
        {
            Steps = steps;
            DummyHit = dummyHit;
            Backlash = backlash;
            Error = error;
        }
    }

    internal readonly struct RuneEngravingStateViewModel
    {
        internal readonly bool Unlocked;
        internal readonly IReadOnlyList<RuneItemOptionViewModel> Inputs;
        internal readonly IReadOnlyList<RuneItemOptionViewModel> Catalysts;
        internal readonly string TransmuteCost;
        internal readonly bool CanTransmute;
        internal readonly string Pattern;
        internal readonly int FreeCharges;
        internal readonly float JackpotPercent;
        internal readonly float CrackPercent;
        internal readonly bool CanReengrave;
        internal readonly string CorruptionStatus;
        internal readonly bool CanCorrupt;

        internal RuneEngravingStateViewModel(
            bool unlocked, IReadOnlyList<RuneItemOptionViewModel> inputs = null,
            IReadOnlyList<RuneItemOptionViewModel> catalysts = null, string transmuteCost = null,
            bool canTransmute = false, string pattern = null, int freeCharges = 0,
            float jackpotPercent = 0, float crackPercent = 0, bool canReengrave = false,
            string corruptionStatus = null, bool canCorrupt = false)
        {
            Unlocked = unlocked;
            Inputs = inputs;
            Catalysts = catalysts;
            TransmuteCost = transmuteCost;
            CanTransmute = canTransmute;
            Pattern = pattern;
            FreeCharges = freeCharges;
            JackpotPercent = jackpotPercent;
            CrackPercent = crackPercent;
            CanReengrave = canReengrave;
            CorruptionStatus = corruptionStatus;
            CanCorrupt = canCorrupt;
        }
    }

    // 호출자는 목록을 변경하지 않고, 선택 이외의 표시 값이 바뀌면 Revision을 갱신한다. RelayTargets가 null이면 릴레이가 없다.
    internal readonly struct RuneWorkshopSnapshotViewModel
    {
        internal readonly long Revision;
        internal readonly RuneHostCategory Category;
        internal readonly IReadOnlyList<RuneTargetRowViewModel> Targets;
        internal readonly string TargetId;
        internal readonly IReadOnlyList<RuneSlotNodeViewModel> Slots;
        internal readonly int? SelectedSlot;
        internal readonly IReadOnlyList<RuneInventoryItemViewModel> Inventory;
        internal readonly RunePreviewViewModel Preview;
        internal readonly RuneWorkshopTab Tab;
        internal readonly RuneInventoryFilter Filter;
        internal readonly RuneEngravingStateViewModel Engraving;
        internal readonly IReadOnlyList<RuneItemOptionViewModel> RelayTargets;
        internal readonly string RelayTargetId;
        internal readonly string RelayHops;

        internal RuneWorkshopSnapshotViewModel(
            long revision, RuneHostCategory category, IReadOnlyList<RuneTargetRowViewModel> targets,
            string targetId, IReadOnlyList<RuneSlotNodeViewModel> slots, int? selectedSlot,
            IReadOnlyList<RuneInventoryItemViewModel> inventory, RunePreviewViewModel preview,
            RuneWorkshopTab tab = RuneWorkshopTab.Assembly,
            RuneInventoryFilter filter = RuneInventoryFilter.All,
            RuneEngravingStateViewModel engraving = default,
            IReadOnlyList<RuneItemOptionViewModel> relayTargets = null, string relayTargetId = null,
            string relayHops = null)
        {
            Revision = revision;
            Category = category;
            Targets = targets;
            TargetId = targetId;
            Slots = slots;
            SelectedSlot = selectedSlot;
            Inventory = inventory;
            Preview = preview;
            Tab = tab;
            Filter = filter;
            Engraving = engraving;
            RelayTargets = relayTargets;
            RelayTargetId = relayTargetId;
            RelayHops = relayHops;
        }
    }

    // 장착(슬롯, 기질 ID), 이동(-1 또는 +1), 결합(슬롯, 결합 칸 번호 0부터, 품목 ID), 연성(기질 ID 3개, 촉매 ID).
    internal readonly struct RuneWorkshopCallbacks
    {
        internal readonly Action<RuneHostCategory> OnSelectCategory;
        internal readonly Action<string> OnSelectTarget;
        internal readonly Action<RuneWorkshopTab> OnSelectSubTab;
        internal readonly Action<int> OnSelectSlot;
        internal readonly Action<int, string> OnEquipRune;
        internal readonly Action<int> OnUnequipSlot;
        internal readonly Action<int> OnShiftTrigger;
        internal readonly Action<int, int, string> OnBindSlotItem;
        internal readonly Action<string> OnSelectRelayTarget;
        internal readonly Action OnTestFire;
        internal readonly Action<RuneInventoryFilter> OnFilterInventory;
        internal readonly Action<string, string, string, string> OnTransmuteCatalyst;
        internal readonly Action OnReengravePattern;
        internal readonly Action OnCorruptPattern;
        internal readonly Action OnClose;

        internal RuneWorkshopCallbacks(
            Action<RuneHostCategory> onSelectCategory, Action<string> onSelectTarget,
            Action<RuneWorkshopTab> onSelectSubTab, Action<int> onSelectSlot,
            Action<int, string> onEquipRune, Action<int> onUnequipSlot, Action<int> onShiftTrigger,
            Action<int, int, string> onBindSlotItem, Action<string> onSelectRelayTarget, Action onTestFire,
            Action<RuneInventoryFilter> onFilterInventory,
            Action<string, string, string, string> onTransmuteCatalyst, Action onReengravePattern,
            Action onCorruptPattern, Action onClose)
        {
            OnSelectCategory = onSelectCategory;
            OnSelectTarget = onSelectTarget;
            OnSelectSubTab = onSelectSubTab;
            OnSelectSlot = onSelectSlot;
            OnEquipRune = onEquipRune;
            OnUnequipSlot = onUnequipSlot;
            OnShiftTrigger = onShiftTrigger;
            OnBindSlotItem = onBindSlotItem;
            OnSelectRelayTarget = onSelectRelayTarget;
            OnTestFire = onTestFire;
            OnFilterInventory = onFilterInventory;
            OnTransmuteCatalyst = onTransmuteCatalyst;
            OnReengravePattern = onReengravePattern;
            OnCorruptPattern = onCorruptPattern;
            OnClose = onClose;
        }
    }
}
