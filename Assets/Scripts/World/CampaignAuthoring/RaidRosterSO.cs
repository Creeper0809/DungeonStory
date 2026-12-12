using System;
using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Campaign/Raid Roster")]
    public sealed class RaidRosterSO : ScriptableObject
    {
        [Serializable] private sealed class Entry
        {
            [SerializeField] internal InvaderBlueprintSO invader;
            [SerializeField,Min(1)] internal int count=1;
            [SerializeField] internal FortRecruitmentProfileSO recruitment;
        }
        [SerializeField] private Entry[] entries=Array.Empty<Entry>();
        internal RaidRosterEntry[] Compile(Predicate<string> knownKind)
        {
            if(entries==null || entries.Length==0)throw new ArgumentException("Missing roster entries on "+name);
            var rows=new RaidRosterEntry[entries.Length];
            for(int i=0;i<rows.Length;i++)
            {
                var row=entries[i];
                if(row==null || !row.invader || !knownKind(row.invader.Id))throw new ArgumentException("Missing or unregistered invader at roster entry "+i+" on "+name);
                rows[i]=new(row.invader.Id,row.count,row.recruitment?row.recruitment.Id:null);
            }
            return rows;
        }
    }
}
