using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Trade;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Runtime
{
    internal sealed class InformationContactProfile
    {
        internal string Key { get; }
        internal string Label { get; }
        internal InformationChannel Channel { get; }
        internal IReadOnlyList<string> KnownSites { get; }
        internal bool SharesRaidPlans { get; }
        internal InformationContactProfile(string key, InformationChannel channel, string[] sites, bool sharesRaidPlans, string label)
        { Key = key; Label = label; Channel = channel; KnownSites = Array.AsReadOnly((string[])sites.Clone()); SharesRaidPlans = sharesRaidPlans; }
    }

    internal static class ContactInformation
    {
        internal static InformationContactProfile Find(IReadOnlyList<InformationContactProfile> profiles, InformationChannel channel, string key)
        {
            foreach (var p in profiles) if (p.Channel == channel && p.Key == key) return p;
            return null;
        }
        internal static void Offers(List<InformationOffer> offers, InformationContactProfile profile, string source,
            HexWorld region, DefenseSystem defense, List<RaidPlanView> plans = null)
        {
            if (region == null || profile == null) return;
            foreach (var id in profile.KnownSites)
                if (region.TryGetSite(id, out var site)) offers.Add(new InformationOffer(source, profile.Label, "site:" + id, site.Label));
            if(profile.SharesRaidPlans && defense!=null) {
                plans ??= new List<RaidPlanView>();
                defense.PlanQuery.CopyPlans(plans);
                foreach(var plan in plans)if(KnowsPlan(profile,plan))offers.Add(new InformationOffer(source,profile.Label,"raid:"+plan.PlanId,plan.Label));
            }
        }
        private static bool KnowsPlan(InformationContactProfile profile,RaidPlanView plan) {
            if(plan.SourceSiteId==null)return true;
            foreach(var site in profile.KnownSites)if(site==plan.SourceSiteId)return true;
            return false;
        }
        internal static bool TryBrief(InformationContactProfile profile, string subject, string station, HexWorld region,
            DefenseSystem defense, double now, out InformationBrief brief)
        {
            brief = default;
            if (region == null || profile == null) return false;
            foreach (var id in profile.KnownSites)
                if (subject == "site:" + id && region.TryGetSite(id, out var site))
                {
                    brief = new InformationBrief("contact:" + profile.Channel + ":" + profile.Key + ":site:" + id,
                        subject, site.Label, station, site.Cell, id);
                    return true;
                }
            if (profile.SharesRaidPlans && subject!=null && subject.StartsWith("raid:",StringComparison.Ordinal) && long.TryParse(subject.Substring(5),out long planId) &&
                defense.PlanQuery.TryReadPlan(planId,out var plan) && KnowsPlan(profile,plan) && plan.EstimatedArrivalRemaining.HasValue)
            {
                brief = new InformationBrief("raid:" + plan.PlanId + ":dispatch", subject, plan.Label,
                    station, region.Home, null, now + plan.EstimatedArrivalRemaining.Value);
                return true;
            }
            return false;
        }
    }

    internal sealed class GuestInformationSource : IInformationSource
    {
        private readonly ShopSystem shops;
        private readonly Patronage patrons;
        private readonly Func<HexWorld> region;
        private readonly DefenseSystem defense;
        private readonly List<RaidPlanView> planBuffer = new();
        private readonly Func<IReadOnlyList<InformationContactProfile>> profiles;
        public InformationChannel Channel => InformationChannel.Guest;
        internal GuestInformationSource(ShopSystem shops, Patronage patrons, Func<HexWorld> region, DefenseSystem defense,
            Func<IReadOnlyList<InformationContactProfile>> profiles)
        { this.shops = shops; this.patrons = patrons; this.region = region; this.defense = defense; this.profiles = profiles; }
        private static string Station(CustomerSnapshot guest) => guest.Phase switch
        {
            ShopPhase.Browsing or ShopPhase.Picking => guest.ShelfId,
            ShopPhase.Waiting or ShopPhase.Paying => guest.CheckoutId,
            ShopPhase.AwaitingMeal or ShopPhase.Eating => guest.TableId,
            _ => null
        };
        public IReadOnlyList<InformationOffer> Offers(InformationMethod method)
        {
            var rows = new List<InformationOffer>();
            foreach (var guest in shops.Customers)
                if (Station(guest) != null && shops.CanConverseWith(guest.CharacterId) && patrons.TryRead(guest.CharacterId, out var patron) && patron.IsVisiting && patron.Favor >= method.MinimumFavor)
                    ContactInformation.Offers(rows, ContactInformation.Find(profiles(), Channel, patron.OriginId), guest.CharacterId, region(), defense, planBuffer);
            return rows.AsReadOnly();
        }
        public bool TryPrepare(InformationMethod method, string source, string subject, double now, out InformationBrief brief, out string reason)
        {
            brief = default; reason = "손님이 서비스 시설에 머물며 대화에 필요한 호감을 갖춰야 합니다.";
            foreach (var guest in shops.Customers)
                if (guest.CharacterId == source && shops.CanConverseWith(source) && Station(guest) is string station && patrons.TryRead(source, out var patron) &&
                    patron.IsVisiting && patron.Favor >= method.MinimumFavor &&
                    ContactInformation.TryBrief(ContactInformation.Find(profiles(), Channel, patron.OriginId), subject, station, region(), defense, now, out brief))
                { reason = null; return true; }
            return false;
        }
        public bool IsAvailable(string source, string station)
        {
            foreach (var guest in shops.Customers)
                if (guest.CharacterId == source && shops.CanConverseWith(source) && station != null && Station(guest) == station && patrons.TryRead(source, out var p) && p.IsVisiting) return true;
            return false;
        }
        public bool TryComplete(string source, string station, int price, out string reason)
        { reason = price == 0 ? null : "손님 탐문에는 비용을 지불할 수 없습니다."; return price == 0; }
    }

    internal sealed class PrisonerInformationSource : IInformationSource
    {
        private readonly CustodySimulation captivity;
        private readonly Func<HexWorld> region;
        public InformationChannel Channel => InformationChannel.Prisoner;
        private readonly Func<IReadOnlyList<InformationContactProfile>> profiles;
        internal PrisonerInformationSource(CustodySimulation captivity, Func<HexWorld> region, Func<IReadOnlyList<InformationContactProfile>> profiles)
        { this.captivity = captivity; this.region = region; this.profiles = profiles; }
        private static bool CanTalk(CaptiveView p) => !p.InTransit && p.IsConscious && (p.HasIntel || p.CanIntimidate);
        public IReadOnlyList<InformationOffer> Offers(InformationMethod method)
        {
            var rows = new List<InformationOffer>();
            if (region() != null) foreach (var p in captivity.Prisoners)
                if (CanTalk(p) && captivity.CanInterrogateMission(p.CharacterId,out _,out _))
                {
                    rows.Add(new InformationOffer(p.CharacterId, p.CharacterId, "captured-mission", "출발 당시 임무"));
                    ContactInformation.Offers(rows, ContactInformation.Find(profiles(), Channel, p.MissionObjectiveId),p.CharacterId,region(),null);
                }
            return rows.AsReadOnly();
        }
        public bool TryPrepare(InformationMethod method, string source, string subject, double now, out InformationBrief brief, out string reason)
        {
            brief = default; reason = "포로가 감옥에 도착하고 의식과 면담 가능 상태를 갖춰야 합니다.";
            var map = region();
            if (map == null || !captivity.TryRead(source, out var p) || !CanTalk(p)) return false;
            if (!captivity.CanInterrogateMission(source, out var mission, out reason)) return false;
            if (subject == "captured-mission")
                brief = new InformationBrief("captive:" + source + ":mission", subject, mission, p.PrisonId, map.Home);
            else if (!ContactInformation.TryBrief(ContactInformation.Find(profiles(), Channel, p.MissionObjectiveId),subject,p.PrisonId,map,null,now,out brief))
            { reason = "포로가 알지 못하는 지역 정보입니다."; return false; }
            reason = null; return true;
        }
        public bool IsAvailable(string source, string station) => station != null && captivity.TryRead(source, out var p) && CanTalk(p) && p.PrisonId == station && captivity.CanInterrogateMission(source,out _,out _);
        public bool TryComplete(string source, string station, int price, out string reason)
        {
            if (price != 0) { reason = "포로 탐문에는 비용을 지불할 수 없습니다."; return false; }
            if (!IsAvailable(source, station)) { reason = "포로가 면담할 수 없는 상태입니다."; return false; }
            if (captivity.TryRead(source, out var person) && person.HasIntel) { reason = null; return true; }
            return captivity.TryIntimidate(source, out reason);
        }
    }

    internal sealed class MerchantInformationSource : IInformationSource, IInformationContactLocation
    {
        private readonly CaravanMarket market;
        private readonly IInformationPayment payments;
        private readonly Func<HexWorld> region;
        private readonly DefenseSystem defense;
        private readonly List<RaidPlanView> planBuffer = new();
        private readonly List<DungeonStory.World.Trade.CaravanVisitView> visitBuffer = new();
        private readonly Func<IReadOnlyList<InformationContactProfile>> profiles;
        public InformationChannel Channel => InformationChannel.Purchase;
        internal MerchantInformationSource(CaravanMarket market, IInformationPayment payments, Func<HexWorld> region, DefenseSystem defense,
            Func<IReadOnlyList<InformationContactProfile>> profiles)
        { this.market = market; this.payments = payments ?? throw new ArgumentNullException(nameof(payments)); this.region = region; this.defense = defense; this.profiles = profiles; }
        public IReadOnlyList<InformationOffer> Offers(InformationMethod method)
        {
            var rows = new List<InformationOffer>();
            if (!defense.RaidInProgress)
            {
                visitBuffer.Clear(); market.CollectVisits(visitBuffer);
                foreach (var visit in visitBuffer)
                    if (visit.IsVisiting)
                        ContactInformation.Offers(rows, ContactInformation.Find(profiles(), Channel, visit.CaravanId), visit.Id, region(), defense, planBuffer);
            }
            return rows.AsReadOnly();
        }
        public bool TryPrepare(InformationMethod method, string source, string subject, double now, out InformationBrief brief, out string reason)
        {
            brief = default; reason = "현재 상단이 제공하는 정보가 아닙니다.";
            if (defense.RaidInProgress || !TryResolveVisit(source, out var visit)) return false;
            string station = method.RequiredWork > 0 ? ContactStation(visit.Id) : null;
            if (!ContactInformation.TryBrief(ContactInformation.Find(profiles(), Channel, visit.CaravanId),
                subject, station, region(), defense, now, out var report)) return false;
            brief = new InformationBrief(report.Origin, report.Subject, report.Label, station, report.Center, report.SiteId, report.Arrival, visit.Id);
            reason = null; return true;
        }
        private static string ContactStation(string source) => "information:" + source;
        private static bool MatchesStation(string source, string station) => source != null && station != null &&
            station.StartsWith("information:", StringComparison.Ordinal) && station.AsSpan("information:".Length).SequenceEqual(source.AsSpan());
        private bool TryResolveVisit(string source, out CaravanVisitView visit)
        {
            if (source != null && market.TryReadVisit(source, out visit)) return visit.IsVisiting;
            visit = default; bool found = false;
            visitBuffer.Clear(); market.CollectVisits(visitBuffer);
            foreach (var candidate in visitBuffer)
                if (candidate.IsVisiting && candidate.CaravanId == source)
                {
                    if (found) { visit = default; return false; }
                    visit = candidate; found = true;
                }
            return found;
        }
        public bool IsAvailable(string source, string station) => !defense.RaidInProgress &&
            market.TryReadVisit(source, out var visit) && visit.IsVisiting && (station == null || MatchesStation(source, station));
        public bool TryReadContactCell(string source, string station, out CellCoord cell)
        {
            cell = default;
            if (!MatchesStation(source, station) || defense.RaidInProgress || !market.TryReadVisit(source, out var visit) || !visit.IsVisiting) return false;
            cell = visit.Entrance; return true;
        }
        public bool TryComplete(string source, string station, int price, out string reason)
        {
            if (!IsAvailable(source, station)) { reason = "현재 이 상단에게 정보를 살 수 없습니다."; return false; }
            return payments.TryPay(source, price, out reason);
        }
    }
}
