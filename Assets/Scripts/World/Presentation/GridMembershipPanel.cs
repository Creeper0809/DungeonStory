using System.Collections.Generic;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridMembershipPanel
    {
        private readonly VisualElement panel, capture, interview;
        private readonly GridWorldBehaviour host;
        private readonly Label state;
        private readonly DropdownField prison, escortResidents;
        private readonly VisualElement escortOrders;
        private readonly Button assign, release, resume;
        private readonly List<string> roster = new();
        private readonly Button persuade, intimidate, convert, captureButton, redirectButton;
        private GridWorld prisonWorld;
        private long prisonLayout, prisonOccupancy;
        private string assignedPrison;

        internal GridMembershipPanel(VisualElement toolbar, GridWorldBehaviour host)
        {
            this.host = host;
            panel = toolbar.Q("dungeon-membership");
            state = panel.Q<Label>("membership-state");
            capture = panel.Q("capture-order");
            interview = panel.Q("prisoner-orders");
            prison = capture.Q<DropdownField>("capture-prison");
            escortOrders = capture.Q("escort-orders");
            escortResidents = escortOrders.Q<DropdownField>("escort-resident");
            assign = escortOrders.Q<Button>("facility-assign-escort");
            release = escortOrders.Q<Button>("facility-release-escort");
            resume = escortOrders.Q<Button>("facility-auto-escort");
            prison.formatListItemCallback = PrisonLabel;
            prison.formatSelectedValueCallback = PrisonLabel;
            escortResidents.formatListItemCallback = escortResidents.formatSelectedValueCallback = id => GridDisplayNames.Character(host.World, id);
            captureButton = capture.Q<Button>("facility-capture");
            redirectButton = capture.Q<Button>("facility-redirect-prisoner");
            HudIcons.Apply(captureButton, "lock", true, 16);
            HudIcons.Apply(redirectButton, "move", true, 16);
            HudIcons.Apply(assign, "villager", true, 16);
            HudIcons.Apply(release, "cancel", true, 16);
            HudIcons.Apply(resume, "play", true, 16);
            persuade = interview.Q<Button>("facility-persuade");
            intimidate = interview.Q<Button>("facility-intimidate");
            convert = interview.Q<Button>("facility-convert");
            panel.style.display = DisplayStyle.None;
        }

        internal void Unbind()
        {
            prison.formatListItemCallback = null;
            prison.formatSelectedValueCallback = null;
            escortResidents.formatListItemCallback = escortResidents.formatSelectedValueCallback = null;
            prisonWorld = null;
            assignedPrison = null;
            roster.Clear();
        }

        internal void Refresh(GridWorld world, string id, bool invader)
        {
            bool prisoner = false, escorting = false;
            string description = null;
            if (id != null && world.Captivity.TryRead(id, out var captive))
            {
                prisoner = true;
                escorting = captive.InTransit;
                if (escorting)
                {
                    RefreshPrisons(world, captive.PrisonId);
                    var workers = world.Construction.Workforce.WorkerSnapshots;
                    bool changed = roster.Count != workers.Count;
                    for (int i = 0; !changed && i < workers.Count; i++) changed = roster[i] != workers[i].Id;
                    if (changed)
                    {
                        roster.Clear();
                        for (int i = 0; i < workers.Count; i++) roster.Add(workers[i].Id);
                        GridSandboxTools.SetChoices(escortResidents, roster);
                    }
                    assign.SetEnabled(workers.Count > 0 && captive.EscortResidentId == null);
                    release.SetEnabled(captive.EscortResidentId != null);
                    resume.SetEnabled(captive.AwaitingManualEscort);
                }
                description = (captive.InTransit
                    ? $"{GridDisplayNames.Place(host, captive.PrisonId)} · {EscortStatus(captive)}" +
                        (captive.EscortBlocked ? "\n통로가 막혔습니다. 감옥까지 길을 열어 주세요." : string.Empty)
                    : $"{GridDisplayNames.Place(host, captive.PrisonId)} · 노역 {captive.CompletedWork}회 · 신뢰 {captive.Trust}") +
                    (!captive.IsConscious ? "\n의식을 잃었습니다." : captive.IsDowned ? "\n쓰러져 걸을 수 없습니다." : string.Empty) +
                    (captive.HumanSkills.Count > 0 ? $"\n계승할 기술 {captive.HumanSkills.Count}개" : string.Empty) +
                    (captive.HasIntel ? "\n확보한 정보 · " + captive.Intel : string.Empty) +
                    (captive.WillMutate ? "\n포로가 변이에 동의했습니다." : string.Empty) +
                    (captive.InterviewWait > 0 ? $" · 다음 면담까지 {captive.InterviewWait:0.0}초" : string.Empty);
                persuade.SetEnabled(captive.CanPersuade);
                intimidate.SetEnabled(captive.CanIntimidate);
                convert.SetEnabled(captive.CanConvert);
            }
            else if (id != null && world.TryReadKinAppearance(id, out var kin))
            {
                description = "변이한 권속";
                if (world.Construction.Workforce.TryReadWorker(id, out var worker) && worker.Qualifications.Ids.Count > 0)
                    description += $"\n계승한 기술 {worker.Qualifications.Ids.Count}개";
            }
            else if (id != null && world.TryReadKinOrigin(id, out string origin, out var favorite))
                description = $"던전 권속 · 출신 {OriginName(world, origin, null)}" + (string.IsNullOrEmpty(favorite) ? "" : "\n선호 품목 · " + host.Definition.ItemDisplayName(favorite));
            else if (id != null && world.Patrons.TryRead(id, out var guest))
            {
                description = $"출신 {OriginName(world, guest.OriginId, guest.HomeSite)} · 방문 {guest.Visits}회 · 호감 {guest.Favor:0.##}";
                if (!string.IsNullOrEmpty(guest.FavoriteItemId)) description += "\n선호 품목 · " + host.Definition.ItemDisplayName(guest.FavoriteItemId);
            }
            else if (invader && id != null)
            {
                RefreshPrisons(world);
                if (prison.value != null && world.Facilities.TryGetSnapshot(prison.value, out var site))
                    description = $"{GridDisplayNames.Place(host, site.Id)} · 배정 {world.Captivity.Occupied(site.Id)}/{site.Definition.PrisonCapacity}";
                else description = "배정할 빈 수감 자리가 없습니다.";
                if (world.Bodies.TryReadVitals(id, out var vitals) && vitals.IsDowned)
                    description += vitals.IsConscious ? "\n쓰러짐 · 운반 필요" : "\n의식 없음 · 운반 필요";
            }
            panel.style.display = description == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (description == null) return;
            state.text = description;
            capture.style.display = invader || escorting ? DisplayStyle.Flex : DisplayStyle.None;
            captureButton.style.display = invader ? DisplayStyle.Flex : DisplayStyle.None;
            redirectButton.style.display = escorting ? DisplayStyle.Flex : DisplayStyle.None;
            escortOrders.style.display = escorting ? DisplayStyle.Flex : DisplayStyle.None;
            interview.style.display = prisoner ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private string OriginName(GridWorld world, string origin, string site)
        {
            var region = world.Campaign?.Region;
            if (site != null && region != null && region.TryGetSite(site, out var home)) return home.Label;
            return host.Definition.Content.DungeonDisplayName(origin);
        }

        private string EscortStatus(CaptiveView captive)
        {
            if (captive.EscortResidentId == null)
                return captive.AwaitingManualEscort ? "담당 지정 대기" : captive.IsDowned ? "운반할 주민 대기" : "호송할 주민 대기";
            string escort = GridDisplayNames.Character(host.World, captive.EscortResidentId);
            if (!captive.EscortTogether) return escort + " · 포로에게 가는 중";
            return escort + (captive.IsCarried ? " · 포로를 들어 운반 중" : " · 감옥까지 동행 중");
        }

        private string PrisonLabel(string id) =>
            id != null && prisonWorld != null && prisonWorld.Facilities.TryGetSnapshot(id, out var site)
                ? $"{GridDisplayNames.Place(host, id)} · 배정 {prisonWorld.Captivity.Occupied(id)}/{site.Definition.PrisonCapacity}" : "감옥 선택";

        private void RefreshPrisons(GridWorld world, string exclude = null)
        {
            if (prisonWorld == world && prisonLayout == world.Facilities.LayoutRevision &&
                prisonOccupancy == world.Captivity.OccupancyRevision && assignedPrison == exclude) return;
            prisonWorld = world;
            prisonLayout = world.Facilities.LayoutRevision;
            prisonOccupancy = world.Captivity.OccupancyRevision;
            assignedPrison = exclude;
            var ids = new List<string>();
            foreach (var site in world.Facilities.Snapshots)
                if (site.Id != exclude && world.Captivity.HasVacancy(site.Id)) ids.Add(site.Id);
            GridSandboxTools.SetChoices(prison, ids);
            captureButton.SetEnabled(ids.Count > 0);
            redirectButton.SetEnabled(ids.Count > 0);
        }

        internal bool Execute(string command, string id, GridWorld world, out string message)
        {
            message = "인물을 먼저 선택하세요.";
            if (id == null) return false;
            switch (command)
            {
                case "facility-capture":
                    if (!world.TryCaptureInvader(id, prison.value, out message)) return false;
                    message = string.Empty;
                    return true;
                case "facility-persuade":
                    if (!world.TryPersuadePrisoner(id, out message)) return false;
                    message = string.Empty;
                    return true;
                case "facility-assign-escort":
                    if (!world.Captivity.TryAssignEscort(id, escortResidents.value, out message)) return false;
                    message = string.Empty;
                    return true;
                case "facility-release-escort":
                    if (!world.Captivity.TryRead(id, out var held) ||
                        !world.Captivity.TryReleaseEscort(id, held.EscortResidentId, out message)) return false;
                    message = "새 담당을 고르거나 자동 배정을 재개하세요.";
                    return true;
                case "facility-auto-escort":
                    if (!world.Captivity.TryResumeEscortDispatch(id, out message)) return false;
                    message = string.Empty;
                    return true;
                case "facility-redirect-prisoner":
                    if (!world.TryRedirectPrisoner(id, prison.value, out message)) return false;
                    message = string.Empty;
                    return true;
                case "facility-intimidate":
                    if (!world.TryIntimidatePrisoner(id, out message)) return false;
                    return true;
                case "facility-convert":
                    if (!world.TryConvertPrisoner(id, out message)) return false;
                    message = string.Empty;
                    return true;
                default:
                    return false;
            }
        }
    }
}
