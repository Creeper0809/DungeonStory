using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Editor-only asset operations. Runtime registration and validation stay with their owners.
    internal sealed class WorldContentLibrary
    {
        internal sealed class Entry
        {
            internal readonly ScriptableObject Asset;
            internal readonly string Path, Label, Key;
            internal Type Type => Asset.GetType();
            internal Entry(ScriptableObject asset, string path)
            {
                Asset = asset; Path = path;
                using var data = new SerializedObject(asset);
                var label = data.FindProperty("displayName");
                Label = label != null && label.propertyType == SerializedPropertyType.String && !string.IsNullOrWhiteSpace(label.stringValue)
                    ? label.stringValue : asset.name;
                Key = string.Join(" · ", Identities(asset.GetType()).Select(f => data.FindProperty(f.Name)?.stringValue));
            }
            internal bool Matches(string query) => string.IsNullOrWhiteSpace(query) ||
                new[] { Label, Asset.name, Key, Type.Name }.Any(s => s.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal readonly struct Reference
        {
            internal readonly string Path;
            internal readonly Type Type;
            internal readonly Object Value;
            internal Reference(string path, Type type, Object value) { Path = path; Type = type; Value = value; }
        }

        private readonly List<Entry> entries = new();
        internal IReadOnlyList<Entry> Entries => entries;

        internal static bool IsWorldType(Type type) => typeof(ScriptableObject).IsAssignableFrom(type) &&
            type.Assembly.GetName().Name.StartsWith("DungeonStory.World.", StringComparison.Ordinal);

        internal void Refresh()
        {
            entries.Clear();
            // Query indexed World types first; do not load legacy/plugin SOs just to reject them.
            string types = string.Join(" ", TypeCache.GetTypesDerivedFrom<ScriptableObject>()
                .Where(t => IsWorldType(t) && !t.IsAbstract).Select(t => "t:" + t.Name).Distinct());
            foreach (string guid in AssetDatabase.FindAssets(types, new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path).OfType<ScriptableObject>())
                    if (IsWorldType(asset.GetType())) entries.Add(new Entry(asset, path));
            }
            entries.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.CurrentCulture));
        }

        internal static IEnumerable<Type> CreatableTypes(Type required = null) => TypeCache.GetTypesDerivedFrom<ScriptableObject>()
            .Where(t => IsWorldType(t) && !t.IsAbstract && !t.ContainsGenericParameters &&
                t.IsDefined(typeof(CreateAssetMenuAttribute), false) && (required == null || required.IsAssignableFrom(t)))
            .OrderBy(t => t.Name);

        internal static IEnumerable<Reference> References(ScriptableObject asset)
        {
            using var data = new SerializedObject(asset);
            var property = data.GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference || property.propertyPath == "m_Script") continue;
                Type type = PropertyType(asset.GetType(), property.propertyPath);
                if (type != null && typeof(ScriptableObject).IsAssignableFrom(type))
                    yield return new Reference(property.propertyPath, type, property.objectReferenceValue);
            }
        }

        internal IEnumerable<Entry> Users(ScriptableObject target) => entries.Where(e => References(e.Asset).Any(r => r.Value == target));

        internal List<string> Validate(ScriptableObject asset)
        {
            var errors = new List<string>();
            using var data = new SerializedObject(asset);
            foreach (var field in Identities(asset.GetType()))
            {
                string id = data.FindProperty(field.Name)?.stringValue;
                if (string.IsNullOrWhiteSpace(id)) { errors.Add(field.Name + ": ID가 비어 있습니다."); continue; }
                foreach (var entry in entries)
                {
                    if (entry.Asset == asset || !field.DeclaringType.IsAssignableFrom(entry.Type)) continue;
                    using var other = new SerializedObject(entry.Asset);
                    if (other.FindProperty(field.Name)?.stringValue == id)
                        errors.Add(field.Name + ": 같은 ID — " + entry.Path + " (같은 카탈로그·소유 범위인지 확인)");
                }
            }
            var property = data.GetIterator();
            while (property.Next(true))
                if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue == null &&
                    property.objectReferenceInstanceIDValue != 0) errors.Add(property.propertyPath + ": 끊어진 참조입니다.");
            return errors;
        }

        internal static ScriptableObject Create(Type type, string path, ScriptableObject copy = null)
        {
            if (!IsWorldType(type) || type.IsAbstract || (copy != null && copy.GetType() != type)) throw new ArgumentException("생성할 콘텐츠 타입을 확인하세요.");
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ||
                path.Split('/').Contains("..") || !AssetDatabase.IsValidFolder(Path.GetDirectoryName(path)?.Replace('\\', '/')) || File.Exists(path))
                throw new ArgumentException("Assets 안의 새 .asset 경로를 선택하세요.");
            var asset = copy ? Object.Instantiate(copy) : ScriptableObject.CreateInstance(type);
            try
            {
                asset.name = Path.GetFileNameWithoutExtension(path);
                using var data = new SerializedObject(asset);
                foreach (var field in Identities(type))
                {
                    var property = data.FindProperty(field.Name);
                    if (property == null || property.propertyType != SerializedPropertyType.String) continue;
                    string prefix = property.stringValue;
                    int colon = prefix?.IndexOf(':') ?? -1;
                    prefix = colon > 0 ? prefix.Substring(0, colon) : type.Name.Replace("SO", "").ToLowerInvariant();
                    property.stringValue = prefix + ":" + Guid.NewGuid().ToString("N");
                }
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(asset, path); AssetDatabase.SaveAssetIfDirty(asset);
                return asset;
            }
            catch
            {
                if (!EditorUtility.IsPersistent(asset)) Object.DestroyImmediate(asset);
                throw;
            }
        }

        internal static void Assign(ScriptableObject owner, string path, Object value)
        {
            Type type = PropertyType(owner.GetType(), path);
            if (type == null || !typeof(ScriptableObject).IsAssignableFrom(type) || (value != null && !type.IsInstanceOfType(value)))
                throw new ArgumentException("연결할 콘텐츠의 타입이 맞지 않습니다: " + path);
            using var data = new SerializedObject(owner);
            var property = data.FindProperty(path);
            if (property == null || property.propertyType != SerializedPropertyType.ObjectReference) throw new ArgumentException("참조 항목을 찾을 수 없습니다: " + path);
            property.objectReferenceValue = value;
            data.ApplyModifiedProperties();
        }

        private static IEnumerable<FieldInfo> Identities(Type type)
        {
            for (; type != null; type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (field.IsDefined(typeof(WorldContentIdentityAttribute), false)) yield return field;
        }

        private static Type PropertyType(Type type, string path)
        {
            foreach (string segment in path.Split('.'))
            {
                if (segment == "Array") continue;
                if (segment.StartsWith("data[", StringComparison.Ordinal))
                { type = type.IsArray ? type.GetElementType() : type.IsGenericType ? type.GetGenericArguments()[0] : null; }
                else
                {
                    FieldInfo field = null;
                    for (Type current = type; current != null && field == null; current = current.BaseType)
                        field = current.GetField(segment, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    type = field?.FieldType;
                }
                if (type == null) return null;
            }
            return type;
        }
    }
}
