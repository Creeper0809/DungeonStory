#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using DungeonStory.World.Inventory;
using DungeonStory.World.Loading;

namespace DungeonStory.World.Presentation
{
    internal static class WorldCodePreparation
    {
        private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance |
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static bool ready;

        internal static void Prepare()
        {
            if (ready) return;
            var clock = Stopwatch.StartNew();
            var collections = new HashSet<Type>();
            int count = 0;
            // The scene world has been composed. A marked routine follows its owning assembly when it moves.
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic || !assembly.GetName().Name.StartsWith("DungeonStory.World.", StringComparison.Ordinal)) continue;
#if DUNGEONSTORY_GRID_RENDERED_QA
                int before = count;
#endif
                foreach (var type in assembly.GetTypes())
                {
                    var profile = type.GetCustomAttribute<PrepareOnWorldLoadAttribute>(false);
                    if (profile == null) continue;
                    PrepareType(type, profile, collections, ref count);
                }
#if DUNGEONSTORY_GRID_RENDERED_QA
                if (count != before) UnityEngine.Debug.Log($"World load prepared {count - before} marked methods from {assembly.GetName().Name}.");
#endif
            }
            // The inventory domain has no engine or world-loading dependency.
            PrepareType(typeof(StockInventory), new PrepareOnWorldLoadAttribute(nameof(StockInventory.TryReserve)), collections, ref count);
            PrepareType(typeof(FluidStock), new PrepareOnWorldLoadAttribute("RemoveFirst", nameof(FluidStock.TransferTo)), collections, ref count);
            foreach (var storage in collections)
                foreach (var method in storage.GetMethods(Declared))
                    if (method.IsPrivate && !method.IsVirtual && !method.IsStatic) PrepareBody(method, ref count);

            ready = true;
            clock.Stop();
            UnityEngine.Debug.Log($"World load prepared {count} Mono method bodies in {clock.Elapsed.TotalMilliseconds:F2} ms.");
        }

        private static void PrepareType(Type type, PrepareOnWorldLoadAttribute profile, HashSet<Type> collections, ref int count)
        {
            foreach (var method in type.GetMethods(Declared))
            {
                if (profile.Includes(method.Name)) PrepareBody(method, ref count);
            }
            // Mono specializes dictionary implementations for value-type keys/values.
            // Prepare the closed storage types actually owned by these systems.
            foreach (var field in type.GetFields(Declared))
            {
                var storage = field.FieldType;
                if (storage.IsGenericType && storage.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                    collections.Add(storage);
            }
        }

        private static void PrepareBody(MethodInfo method, ref int count)
        {
            if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null) return;
            method.MethodHandle.GetFunctionPointer();
            count++;
        }
    }
}
#endif
