using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    // Keys referenced by saved worlds remain stable after this definition is published.
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class WorldContentIdentityAttribute : PropertyAttribute { }
}
