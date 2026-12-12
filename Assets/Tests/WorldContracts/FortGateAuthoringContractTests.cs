using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FortGateAuthoringContractTests
    {
        [TestCase(0)]
        [TestCase(2)]
        [TestCase(3)]
        public void ExplicitGateListCompilesZeroOrMultipleGatesWithTypedEntranceRelations(int count)
        {
            using var f = new Fixture(count);
            var fort = f.Compile();
            Assert.That(fort.Layout.Gates.Count, Is.EqualTo(count));
            for (int i = 0; i < count; i++)
            {
                var gate = fort.Layout.Gates[i];
                Assert.That(gate.Id, Is.EqualTo("gate:" + i));
                Assert.That(gate.Outside, Is.EqualTo(new CellCoord(2 + 3 * i, 0)));
                Assert.That(gate.Inside, Is.EqualTo(new CellCoord(3 + 3 * i, 0)));
                Assert.That(gate.Lever, Is.EqualTo(gate.Outside));
                Assert.That(fort.Layout.GateFor(fort.Entrances[i]), Is.SameAs(gate));
            }
            if (count == 0)
            {
                Assert.That(fort.Layout.TryGetGateFor(fort.Entrances[0], out _), Is.False);
                Assert.That(fort.Entrances[0].GateId, Is.Null);
                Assert.That(fort.Entrances[0].RequiresGate, Is.False);
                Assert.That(fort.Entrances[0].TargetsGate, Is.False);
            }
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void ARelatedEntranceRequiresAnExplicitGateEvenWhenOnlyOneGateExists(bool requiresGate, bool targetsGate)
        {
            using var f = new Fixture(1);
            f.EntranceGate(null, requiresGate, targetsGate);
            var error = Assert.Throws<ArgumentException>(() => f.Compile());
            Assert.That(error.Message, Does.Contain("gate belonging to its fortress"));
        }

        [Test]
        public void EntranceRejectsAForeignGateSOEvenWhenItsIdMatches()
        {
            using var f = new Fixture(1);
            var foreign = f.Gate("gate:0", new Vector2Int(2, 0), new Vector2Int(3, 0));
            f.EntranceGate(foreign, true, true);
            var error = Assert.Throws<ArgumentException>(() => f.Compile());
            Assert.That(error.Message, Does.Contain("gate belonging to its fortress"));
        }

        [TestCase(2, 4)]
        [TestCase(12, 13)]
        public void GateGeometryRejectsNonAdjacentOrOutOfBoundsCells(int outside, int inside)
        {
            using var f = new Fixture(1);
            f.ReplaceGate(f.Gate("gate:invalid", new Vector2Int(outside, 0), new Vector2Int(inside, 0)));
            Assert.Throws<ArgumentException>(() => f.Compile());
        }

        private sealed class Fixture : IDisposable
        {
            private readonly List<Object> objects = new();
            private readonly FortressSiteSO site;
            private readonly WorldItemSO ration;
            internal Fixture(int gateCount)
            {
                ration = New<WorldItemSO>(); Edit(ration, d => d.FindProperty("id").stringValue = "ration:gate-test");
                var gates = new FortGateSO[gateCount];
                for (int i = 0; i < gates.Length; i++) gates[i] = Gate("gate:" + i, new Vector2Int(2 + 3 * i, 0), new Vector2Int(3 + 3 * i, 0));
                site = New<FortressSiteSO>(); Edit(site, d =>
                {
                    d.FindProperty("id").stringValue = "fort:gate-test";
                    d.FindProperty("label").stringValue = "성문 검사 거점";
                    d.FindProperty("travelSeconds").floatValue = 1;
                    d.FindProperty("gateWork").floatValue = 1;
                    d.FindProperty("captureWork").floatValue = 1;
                    d.FindProperty("dimensions").vector2IntValue = new Vector2Int(12, 3);
                    var volumes = d.FindProperty("volumes"); volumes.arraySize = 1;
                    var volume = volumes.GetArrayElementAtIndex(0);
                    volume.FindPropertyRelative("origin").vector2IntValue = Vector2Int.zero;
                    volume.FindPropertyRelative("size").vector2IntValue = new Vector2Int(12, 3);
                    volume.FindPropertyRelative("area").enumValueIndex = (int)CellArea.Interior;
                    d.FindProperty("rationItem").objectReferenceValue = ration;
                    d.FindProperty("objective").vector2IntValue = new Vector2Int(11, 0);
                    d.FindProperty("patrolStart").vector2IntValue = Vector2Int.zero;
                    d.FindProperty("patrolEnd").vector2IntValue = Vector2Int.right;
                    var floors = d.FindProperty("floors"); floors.arraySize = 1;
                    var floor = floors.GetArrayElementAtIndex(0);
                    floor.FindPropertyRelative("firstX").intValue = 0;
                    floor.FindPropertyRelative("lastX").intValue = 11;
                    var list = d.FindProperty("gates"); list.arraySize = gates.Length;
                    for (int i = 0; i < gates.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = gates[i];
                    var entries = d.FindProperty("entrances"); entries.arraySize = Math.Max(1, gates.Length);
                    for (int i = 0; i < entries.arraySize; i++)
                    {
                        var entry = entries.GetArrayElementAtIndex(i);
                        entry.FindPropertyRelative("id").stringValue = "entry:" + i;
                        entry.FindPropertyRelative("label").stringValue = "입구 " + i;
                        entry.FindPropertyRelative("cell").vector2IntValue = new Vector2Int(gates.Length == 0 ? 0 : 2 + 3 * i, 0);
                        entry.FindPropertyRelative("strikeInterval").floatValue = 1;
                        entry.FindPropertyRelative("requiresGate").boolValue = false;
                        entry.FindPropertyRelative("targetsGate").boolValue = gates.Length > 0;
                        entry.FindPropertyRelative("gate").objectReferenceValue = gates.Length == 0 ? null : gates[i];
                    }
                });
            }
            internal FortDefinition Compile() => CampaignContentCompiler.CompileFort(site, item => item == ration);
            internal FortGateSO Gate(string id, Vector2Int outside, Vector2Int inside)
            {
                var gate = New<FortGateSO>(); Edit(gate, d =>
                {
                    d.FindProperty("id").stringValue = id;
                    d.FindProperty("outside").vector2IntValue = outside;
                    d.FindProperty("inside").vector2IntValue = inside;
                    d.FindProperty("lever").vector2IntValue = outside;
                });
                return gate;
            }
            internal void EntranceGate(FortGateSO gate, bool requiresGate, bool targetsGate) => Edit(site, d =>
            {
                var entry = d.FindProperty("entrances").GetArrayElementAtIndex(0);
                entry.FindPropertyRelative("gate").objectReferenceValue = gate;
                entry.FindPropertyRelative("requiresGate").boolValue = requiresGate;
                entry.FindPropertyRelative("targetsGate").boolValue = targetsGate;
            });
            internal void ReplaceGate(FortGateSO gate)
            {
                Edit(site, d => d.FindProperty("gates").GetArrayElementAtIndex(0).objectReferenceValue = gate);
                EntranceGate(gate, true, true);
            }
            private T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); value.name = typeof(T).Name; objects.Add(value); return value; }
            private static void Edit(Object value, Action<SerializedObject> edit) { using var d = new SerializedObject(value); edit(d); d.ApplyModifiedPropertiesWithoutUndo(); }
            public void Dispose() { for (int i = objects.Count - 1; i >= 0; i--) Object.DestroyImmediate(objects[i]); }
        }
    }
}
