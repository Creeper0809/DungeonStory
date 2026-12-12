using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WeaponGasAuthoringContractTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void PositiveExposureRejectsAnAuthoredNonGasChannel(bool ammunition)
        {
            using var f = new Fixture();
            var channel = f.Channel("channel:temperature", false);
            f.AssignGas(ammunition, channel);
            // Registration acceptance cannot turn a non-gas channel into a valid gas definition.
            var error = Assert.Throws<ArgumentException>(() => f.Compile(_ => true));
            Assert.That(error.Message, Does.Contain(ammunition ? "ammunition gas" : "weapon discharge gas"));
            if (ammunition) Assert.Throws<ArgumentException>(() => f.Catalog.CompileAmmunition(_ => true));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PositiveExposureRejectsAnUnregisteredSOWithTheSameGasId(bool ammunition)
        {
            using var f = new Fixture();
            var registered = ammunition ? f.GasB : f.GasA;
            var other = f.Channel(registered.Id, true);
            Assert.That(other, Is.Not.SameAs(registered));
            Assert.That(other.Id, Is.EqualTo(registered.Id));
            f.AssignGas(ammunition, other);
            var error = Assert.Throws<ArgumentException>(() => f.Compile());
            Assert.That(error.Message, Does.Contain(ammunition ? "ammunition gas" : "weapon discharge gas"));
            if (ammunition) Assert.Throws<ArgumentException>(() => f.Catalog.CompileAmmunition(f.IsRegisteredGas));
        }

        [Test]
        public void RegisteredDistinctGasReferencesCompileWithoutCombiningTheirExposure()
        {
            using var f = new Fixture();
            var weapon = f.Compile();
            Assert.That(weapon.DischargeGas, Is.EqualTo(f.GasA.Id));
            Assert.That(weapon.SmokeExposure, Is.EqualTo(.25));
            Assert.That(weapon.Ammunition.Single().AirborneGas, Is.EqualTo(f.GasB.Id));
            Assert.That(weapon.Ammunition.Single().AirborneExposure, Is.EqualTo(.5));
            var ammunition = f.Catalog.CompileAmmunition(f.IsRegisteredGas).Single();
            Assert.That(ammunition.AirborneGas, Is.EqualTo(f.GasB.Id));
            Assert.That(ammunition.AirborneExposure, Is.EqualTo(.5));
        }

        private sealed class Fixture : IDisposable
        {
            private readonly List<Object> objects = new();
            private readonly HashSet<EnvironmentChannelSO> registered = new();
            private readonly WorldItemSO weaponItem;
            private readonly WeaponSpecSO weapon;
            private readonly AmmunitionSpecSO ammunition;
            internal readonly EnvironmentChannelSO GasA, GasB;
            internal readonly EquipmentCatalogSO Catalog;

            internal Fixture()
            {
                GasA = Channel("gas:A", true); GasB = Channel("gas:B", true);
                registered.Add(GasA); registered.Add(GasB);
                weaponItem = Item("item:gas-weapon", true);
                var ammoItem = Item("item:gas-ammunition", false);
                var materialItem = Item("item:metal", false);
                var material = New<WeaponMaterialSO>(); Edit(material, d =>
                { d.FindProperty("id").stringValue = "material:metal"; d.FindProperty("item").objectReferenceValue = materialItem; });
                var attack = New<WeaponAttackSO>(); Edit(attack, d =>
                {
                    d.FindProperty("kind").enumValueIndex = (int)WeaponAttackKind.Projectile;
                    d.FindProperty("damage").doubleValue = 10;
                    d.FindProperty("projectileSpeed").doubleValue = 20;
                });
                ammunition = New<AmmunitionSpecSO>(); Edit(ammunition, d =>
                {
                    d.FindProperty("item").objectReferenceValue = ammoItem;
                    d.FindProperty("effects").intValue = (int)AmmunitionEffects.SmokeScreen;
                    d.FindProperty("airborneGas").objectReferenceValue = GasB;
                    d.FindProperty("airborneExposure").doubleValue = .5;
                });
                weapon = New<WeaponSpecSO>(); Edit(weapon, d =>
                {
                    d.FindProperty("id").stringValue = "weapon:gas";
                    Refs(d.FindProperty("attacks"), attack); Refs(d.FindProperty("ammunition"), ammunition);
                    d.FindProperty("defaultMaterial").objectReferenceValue = material;
                    d.FindProperty("magazineCapacity").intValue = 6;
                    d.FindProperty("smokeExposure").doubleValue = .25;
                    d.FindProperty("dischargeGas").objectReferenceValue = GasA;
                    var ranges = d.FindProperty("ranges"); ranges.arraySize = 1;
                    var range = ranges.GetArrayElementAtIndex(0);
                    range.FindPropertyRelative("band").enumValueIndex = (int)WeaponRangeBand.Contact;
                    range.FindPropertyRelative("accuracy").doubleValue = 1;
                    range.FindPropertyRelative("damage").doubleValue = 1;
                });
                var mount = New<BodyAttachmentKindSO>(); Edit(mount, d => d.FindProperty("id").stringValue = "hand");
                var layer = New<EquipmentWearLayerSO>(); Edit(layer, d =>
                { d.FindProperty("id").stringValue = "layer:hand"; d.FindProperty("label").stringValue = "손"; });
                var definition = New<EquipmentDefinitionSO>(); Edit(definition, d =>
                {
                    d.FindProperty("id").stringValue = "equipment:gas";
                    d.FindProperty("item").objectReferenceValue = weaponItem;
                    d.FindProperty("layer").objectReferenceValue = layer;
                    Refs(d.FindProperty("features"), weapon);
                    var mounts = d.FindProperty("mounts"); mounts.arraySize = 1;
                    mounts.GetArrayElementAtIndex(0).FindPropertyRelative("kind").objectReferenceValue = mount;
                    mounts.GetArrayElementAtIndex(0).FindPropertyRelative("count").intValue = 1;
                });
                Catalog = New<EquipmentCatalogSO>(); Edit(Catalog, d =>
                { Refs(d.FindProperty("definitions"), definition); Refs(d.FindProperty("ammunition"), ammunition); Refs(d.FindProperty("materials"), material); });
            }
            internal bool IsRegisteredGas(EnvironmentChannelSO channel) => channel && registered.Contains(channel) && channel.CreateGas() != null;
            internal WeaponSpec Compile(Predicate<EnvironmentChannelSO> registeredGas = null) => Catalog.Compile(item =>
            {
                if (item != weaponItem || !item.Compile(_ => false).requiresIdentity) throw new ArgumentException("Unregistered individual item.");
                return item.Id;
            }, registeredGas ?? IsRegisteredGas).Single().Features.Single().Weapon;
            internal void AssignGas(bool toAmmunition, EnvironmentChannelSO channel) =>
                Edit(toAmmunition ? (Object)ammunition : weapon, d => d.FindProperty(toAmmunition ? "airborneGas" : "dischargeGas").objectReferenceValue = channel);
            internal EnvironmentChannelSO Channel(string id, bool gas)
            {
                var channel = New<EnvironmentChannelSO>(); Edit(channel, d =>
                { d.FindProperty("id").stringValue = id; d.FindProperty("displayName").stringValue = id; d.FindProperty("registerGas").boolValue = gas; });
                return channel;
            }
            private WorldItemSO Item(string id, bool individual)
            {
                var item = New<WorldItemSO>(); Edit(item, d =>
                { d.FindProperty("id").stringValue = id; d.FindProperty("handling").enumValueIndex = individual ? 1 : 0; });
                return item;
            }
            private T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); value.name = typeof(T).Name; objects.Add(value); return value; }
            private static void Edit(Object value, Action<SerializedObject> edit) { using var d = new SerializedObject(value); edit(d); d.ApplyModifiedPropertiesWithoutUndo(); }
            private static void Refs(SerializedProperty field, params Object[] values)
            { field.arraySize = values.Length; for (int i = 0; i < values.Length; i++) field.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
            public void Dispose() { for (int i = objects.Count - 1; i >= 0; i--) Object.DestroyImmediate(objects[i]); }
        }
    }
}
