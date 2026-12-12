using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Characters/Role behavior tree")]
    public sealed class CharacterRoleTreeSO : ScriptableObject
    {
        [Tooltip("Reusable behaviors tried in order. Each selects an action offered by the current location.")]
        [SerializeField] private CharacterRoleBehaviorSO[] behaviors = System.Array.Empty<CharacterRoleBehaviorSO>();
        [Tooltip("Legacy action branches, used only when no behavior assets are assigned.")]
        [SerializeField] private CharacterActionKind[] branches = { CharacterActionKind.Duty };
        public CharacterRoleTree Compile()
        {
            if (behaviors.Length == 0) return new CharacterRoleTree(branches);
            var compiled = new CharacterRoleBehavior[behaviors.Length];
            for (int i = 0; i < behaviors.Length; i++)
                compiled[i] = behaviors[i] ? behaviors[i].Compile() : throw new System.ArgumentException("Missing role behavior on " + name);
            return new CharacterRoleTree(compiled);
        }
    }
}
