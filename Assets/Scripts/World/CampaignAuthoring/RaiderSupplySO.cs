using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Campaign/Raider supply")]
    public sealed class RaiderSupplySO : ScriptableObject
    {
        [Serializable] private struct Provision
        {
            [SerializeField] internal InvaderBlueprintSO invader;
            [SerializeField] internal WorldItemSO item;
            [SerializeField,Min(1)] internal int unitsPerMember;
        }
        [SerializeField] private Provision[] provisions=Array.Empty<Provision>();
        internal RaidProvision[] Compile(Predicate<string> knownKind,Predicate<WorldItemSO> knownItem)
        {
            if(provisions==null || knownItem==null)throw new ArgumentException("Missing raid supply list or item catalog on "+name);
            var rows=new RaidProvision[provisions.Length];
            for(int i=0;i<rows.Length;i++)
            {
                var row=provisions[i];
                if(!row.invader || !knownKind(row.invader.Id) || !row.item || !knownItem(row.item))throw new ArgumentException("Missing or unregistered raid supply relation at "+i+" on "+name);
                rows[i]=new(row.invader.Id,row.item.Id,row.unitsPerMember);
            }
            return rows;
        }
    }
}
