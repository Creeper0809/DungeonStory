#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Unity.Profiling;

internal sealed class HarnessLookupB44Reference
{
    private static readonly ProfilerMarker HarnessLookupMarker = new(ProfilerCategory.Scripts, "CharacterCarry.HarnessLookup");
    private static readonly Func<CharacterCarryInventory, CharacterActor> ReadActor = BuildActorReader();
    private readonly CharacterCarryInventory source;
    private readonly Func<CharacterId> readId;
    internal HarnessLookupB44Reference(CharacterCarryInventory source)
    {
        this.source=source;
        readId=(Func<CharacterId>)typeof(CharacterCarryInventory).GetProperty("CharacterId",BindingFlags.Instance|BindingFlags.NonPublic).GetMethod.CreateDelegate(typeof(Func<CharacterId>),source);
    }
    private CharacterActor actor=>ReadActor(source);
    private CharacterId CharacterId=>readId();
    private static Func<CharacterCarryInventory,CharacterActor> BuildActorReader()
    {
        var method=new DynamicMethod("ReadB44CarryActor",typeof(CharacterActor),new[]{typeof(CharacterCarryInventory)},typeof(HarnessLookupB44Reference),true);
        var il=method.GetILGenerator();il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,typeof(CharacterCarryInventory).GetField("actor",BindingFlags.Instance|BindingFlags.NonPublic));il.Emit(OpCodes.Ret);
        return (Func<CharacterCarryInventory,CharacterActor>)method.CreateDelegate(typeof(Func<CharacterCarryInventory,CharacterActor>));
    }
    internal bool TryGetEquippedHaulingHarness(
        out WorldItemStackSnapshot stack)
    {
        using var observation = HarnessLookupMarker.Auto();
        stack = null;
        IWorldItemStackRuntime physicalItems = actor?.WorldItemStackRuntime;
        if (!CharacterId.IsValid || physicalItems == null)
        {
            return false;
        }

        string destination = CharacterApparelAggregate.EquippedDestinationPrefix
            + CharacterId.Value;
        stack = physicalItems.GetAllStacks()
            .Where(candidate => candidate != null
                && candidate.Quantity == 1
                && string.Equals(
                    candidate.ItemId,
                    DurableToolItemRules.HaulingHarness,
                    StringComparison.Ordinal)
                && string.Equals(
                    candidate.DestinationId,
                    destination,
                    StringComparison.Ordinal))
            .OrderBy(candidate => candidate.ItemInstanceId, StringComparer.Ordinal)
            .FirstOrDefault();
        return stack != null;
    }
}
#endif
