using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Runtime
{
    public sealed class RaidTravelOrigin
    {
        public string SourceId { get; }
        public JourneyOriginDefinition Origin { get; }
        public int RetainedGuards { get; }
        public string Recruitment { get; }
        public RaidTravelOrigin(string sourceId,JourneyOriginDefinition origin,int retainedGuards=0,string recruitment=null)
        {if(string.IsNullOrWhiteSpace(sourceId)||origin==null||retainedGuards<0||recruitment!=null&&string.IsNullOrWhiteSpace(recruitment))throw new ArgumentException("Missing raid origin.");SourceId=sourceId;Origin=origin;RetainedGuards=retainedGuards;Recruitment=recruitment;}
    }
    public sealed partial class RaidTravel
    {
        private Dictionary<string,RaidTravelOrigin> sourceOrigins;
        private IGarrisonMobilization garrisons;
        private IRaidOriginSupply originSupply;
        private ItemInstances supplyItems;
        private Func<string,double> supplyCapacity;
        public event Action<string,string> ReturnedToGarrison;
        public event Action<string,string,long,string> DeploymentReturned;
        public void ConfigureSupplies(IRaidOriginSupply origins,ItemInstances items,Func<string,double> carryingFactor)
        {
            if(originSupply!=null)throw new InvalidOperationException("Raid supply is already configured.");
            originSupply=origins??throw new ArgumentNullException(nameof(origins));supplyItems=items??throw new ArgumentNullException(nameof(items));supplyCapacity=carryingFactor??throw new ArgumentNullException(nameof(carryingFactor));
        }
        private IFortCampaignQuery outcomes;
        private readonly List<TravelPartyView> returningParties=new();
        public void ConfigureCampaignOrigins(IReadOnlyList<RaidTravelOrigin> origins,IGarrisonMobilization garrisons,IFortCampaignQuery outcomes)
        {
            if(sourceOrigins!=null)throw new InvalidOperationException("Raid origins are already configured.");
            var map=new Dictionary<string,RaidTravelOrigin>(StringComparer.Ordinal);
            foreach(var r in origins)if(r==null||!map.TryAdd(r.SourceId,r))throw new ArgumentException("Missing or duplicate raid source.");
            this.garrisons=garrisons??throw new ArgumentNullException(nameof(garrisons));this.outcomes=outcomes??throw new ArgumentNullException(nameof(outcomes));sourceOrigins=map;
        }
        private JourneyOriginDefinition OriginFor(string source)
        {if(source==null)return definition;return sourceOrigins!=null&&sourceOrigins.TryGetValue(source,out var value)?value.Origin:null;}
        private bool DispatchGarrison(string source,long plan,int count,string objective,string target,out string party,out string reason)
        {
            party=null;var origin=OriginFor(source);var map=region();
            if(origin==null||map==null||!map.TryGetSite(origin.Site,out var site)) {reason="습격대 출발 거점이 없습니다.";return false;}
            if(!garrisons.TryReserve(origin.Site,source,plan,count,out var muster,out reason,sourceOrigins[source].RetainedGuards,sourceOrigins[source].Recruitment))return false;
            bool Start(IReadOnlyList<string> members,out string id,out string problem)=>people.TryDepartExisting(origin.PartyDefinition,members,site.Cell,map.Home,out id,out problem,objective,target);
            if(!muster.TryDepart(Start,out party,out reason))return false;
            foreach(var id in muster.Members)admissions.RecordRaidJourney(id,"주둔 거점에서 습격에 출정했다 · "+origin.Site);
            return true;
        }
        private bool DispatchRosterGarrison(string source,long plan,IReadOnlyList<RaidTroopRequest> roster,string objective,string target,
            out string party,out RaidMemberAssignment[] assignments,out string reason)
        {
            party=null;assignments=null;var origin=OriginFor(source);var map=region();
            if(origin==null || map==null || !map.TryGetSite(origin.Site,out var site)){reason="Missing raid garrison origin.";return false;}
            var reservations=new List<IGarrisonMuster>();var members=new List<string>();var mapped=new List<RaidMemberAssignment>();
            var targets=new List<StockTransferTarget>();StockInventory.TransferBatch supplyBatch=null;
            try
            {
                foreach(var request in roster)
                {
                    string recruitment=request.Entry.Recruitment??sourceOrigins[source].Recruitment;
                    if(!garrisons.TryReserve(origin.Site,source,plan,request.Entry.Count,out var muster,out reason,0,recruitment))return false;
                    reservations.Add(muster);
                    foreach(var member in muster.Members)
                    {
                        if(!people.MatchesRaidTroop(member,request,out reason))return false;
                        members.Add(member);mapped.Add(new(member,request.Entry.InvaderKind));
                        foreach(var provision in request.Provisions)
                        {
                            if(provision.InvaderKind!=request.Entry.InvaderKind)continue;
                            if(originSupply==null || supplyItems==null){reason="Raid supply owners are not configured.";return false;}
                            int missing=Math.Max(0,provision.UnitsPerMember-supplyItems.AvailableContents(IndividualContainerKey.Character(member),provision.Item));
                            if(missing==0)continue;
                            if(!supplyItems.TryCreateTransferTarget(IndividualContainerKey.Character(member),provision.Item,missing,supplyCapacity(member),out var receiving))
                            {reason="Raid provisions require the actual member's available bag capacity: "+member;return false;}
                            targets.Add(receiving);
                        }
                    }
                }
                if(!garrisons.TryReadAvailable(origin.Site,out int remaining,out reason,sourceOrigins[source].Recruitment))return false;
                if(remaining<sourceOrigins[source].RetainedGuards){reason="Insufficient guards remain after the complete roster reservation.";return false;}
                if(targets.Count>0 && !originSupply.TryPrepare(origin.Site,"raid-provision:"+source+":"+plan,targets,out supplyBatch,out reason))return false;
                // Every reservation and actual actor has been checked. The existing muster
                // contract only commits after its callback succeeds; no later rejection path exists.
                bool Depart(int index,out string id,out string problem)
                {
                    if(index==reservations.Count)
                    {
                        if(supplyBatch==null)return people.TryDepartExisting(origin.PartyDefinition,members,site.Cell,map.Home,out id,out problem,objective,target);
                        string startedParty=null,departureReason=null;
                        bool committed=supplyBatch.TryCommit(()=>people.TryDepartExisting(origin.PartyDefinition,members,site.Cell,map.Home,out startedParty,out departureReason,objective,target));
                        id=startedParty;problem=committed?null:departureReason??"Prepared raid provisions are no longer usable.";return committed;
                    }
                    return reservations[index].TryDepart((IReadOnlyList<string> _,out string p,out string r)=>Depart(index+1,out p,out r),out id,out problem);
                }
                if(!Depart(0,out party,out reason))return false;
                assignments=mapped.ToArray();
                foreach(var member in members)admissions.RecordRaidJourney(member,"주둔 거점에서 습격에 출정했다 · "+origin.Site);
                return true;
            }
            finally { supplyBatch?.Dispose();foreach(var reservation in reservations)reservation.Release(); }
        }
        public bool OwnsCharacter(string id)=>garrisons!=null&&garrisons.TryReadDeployment(id,out _);
        public bool OwnsMusterParty(string id)
        {
            if(garrisons==null||!travel.TryRead(id,out var p)||p.Members.Count==0)return false;
            foreach(var member in p.Members)if(!garrisons.TryReadDeployment(member,out _))return false;
            return true;
        }
        internal bool TryBeginCapturedReturn(string actor,string victim,string captiveDefinition,Func<bool> commit,out string reason)
        {
            var map=region();if(map==null){reason="A real region is required for captive return.";return false;}
            JourneyOriginDefinition origin=definition;
            if(garrisons!=null && garrisons.TryReadDeployment(actor,out var assignment))origin=OriginFor(assignment.SourceId);
            if(origin==null || !map.TryGetSite(origin.Site,out var destination))
            {reason="The captor has no living registered return origin.";return false;}
            if(garrisons!=null && garrisons.TryReadDeployment(actor,out _) && !FindReturnSite(origin.PartyDefinition,map.Home,out destination))
            {reason="No living return site is reachable.";return false;}
            bool musterOwned=garrisons!=null && garrisons.TryReadDeployment(actor,out _);
            return people.TryStartCapturedReturn(origin.PartyDefinition,captiveDefinition,actor,victim,map.Home,destination.Cell,commit,out reason,!musterOwned);
        }
        internal bool TryBeginReturn(string actor,out string reason)
        {
            if(garrisons==null||!garrisons.TryReadDeployment(actor,out var assignment)) {reason="원래 수비대 배치를 찾을 수 없습니다.";return false;}
            var origin=OriginFor(assignment.SourceId);var map=region();
            if(origin==null||map==null||!FindReturnSite(origin.PartyDefinition,map.Home,out var destination)) {reason="도달 가능한 귀환 거점이 없습니다.";return false;}
            return people.TryDepartExisting(origin.PartyDefinition,new[]{actor},map.Home,destination.Cell,out _,out reason);
        }
        private bool FindReturnSite(string profile,HexCoord from,out HexSite site)
        {
            site=default;double best=double.MaxValue;var map=region();
            foreach(var candidate in map.Sites)
            {
                if(!candidate.IsAttackTarget||!outcomes.TryReadOutcome(candidate.Id,out var state)||state.Captured||!travel.TryEstimateTravel(profile,from,candidate.Cell,out double cost))continue;
                if(cost<best||cost==best&&(site.Id==null||string.CompareOrdinal(candidate.Id,site.Id)<0)){best=cost;site=candidate;}
            }
            return site.Id!=null;
        }
        public bool IsReturningFrom(string source, long plan, string character)
        {
            if (garrisons == null || !garrisons.TryReadDeployment(character, out var deployment) ||
                deployment.PlanId != plan || deployment.SourceId != source) return false;
            var map = region();
            returningParties.Clear();
            travel.CollectParties(returningParties);
            foreach (var party in returningParties)
                if (party.Origin == map.Home && ContainsMember(party.Id, character)) return true;
            return false;
        }

        public void AdvanceReturns()
        {
            if(garrisons==null)return;
            returningParties.Clear();travel.CollectParties(returningParties);var map=region();
            foreach(var party in returningParties)
            {
                if(party.Origin!=map.Home||party.CaptureSite!=null||party.Held||!OwnsMusterParty(party.Id))continue;
                string site=null;
                foreach(var location in map.Sites)if(location.Cell==party.Destination&&outcomes.TryReadOutcome(location.Id,out var state)&&!state.Captured)site=location.Id;
                if(site==null)
                {
                    if(FindReturnSite(party.Definition.Id,party.Cell,out var next)&&!travel.TryRedirect(party.Id,next.Cell,out var redirectProblem))
                        throw new InvalidOperationException("Cannot redirect returning garrison: "+redirectProblem);
                    continue;
                }
                if(!party.Arrived)continue;
                foreach(var member in party.Members)
                {
                    if(!garrisons.TryReadDeployment(member,out var deployment))
                        throw new InvalidOperationException("Missing returning deployment: "+member);
                    if(!travel.TryTransferArrivedMember(party.Id,member,()=>garrisons.TryReceiveReturn(member,site,out _),out var problem))
                        throw new InvalidOperationException("Cannot receive returning guard: "+problem);
                    admissions.RecordRaidJourney(member,"부상과 소지품을 유지한 채 주둔 거점으로 귀환했다 · "+site);
                    DeploymentReturned?.Invoke(site,deployment.SourceId,deployment.PlanId,member);
                    ReturnedToGarrison?.Invoke(member,site);
                }
                people.CompleteTransferredParty(party.Id);
            }
        }
    }
}
