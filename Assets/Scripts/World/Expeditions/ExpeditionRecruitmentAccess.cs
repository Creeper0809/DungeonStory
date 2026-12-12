using System;

namespace DungeonStory.World.Expeditions
{
    public sealed partial class ExpeditionMap
    {
        private readonly IFortRecruitmentEquipment trainingEquipment;
        private IFortRecruitment recruitmentPort;
        private bool initializeRecruitment = true, restoredCampaign;
        internal IFortRecruitment Recruitment => recruitmentPort ??= new RecruitmentPort(this);
        internal bool RequiresAdvance
        {
            get { if (garrisons.Count > 0) return true;
                if (initializeRecruitment) foreach (var fort in Forts) if ((fort.Recruitments.Count > 0 || fort.Economy != null) && HasCampaignSite(fort.Id)) return true;
                return false; }
        }
        internal void PrepareCapture() => EnsureRecruitmentInitialized();
        internal void RestoreLegacy()
        {
            if (garrisons.Count != 0 || Phase != ExpeditionPhase.Home) throw new InvalidOperationException("Legacy expedition restore requires an unused world.");
            initializeRecruitment = false; restoredCampaign = true;
        }
        private void EnsureRecruitmentInitialized()
        {
            if (initializeRecruitment)
            {
                foreach (var fort in Forts)
                    if ((fort.Recruitments.Count > 0 || fort.Economy != null) && HasCampaignSite(fort.Id) && !IsCaptured(fort.Id) && !garrisons.ContainsKey(fort.Id))
                        LoadGarrison(fort, false);
                initializeRecruitment = false;
                InitializeSupplyRoutes();
            }
        }
        private void AdvanceRecruitment(double seconds)
        {
            EnsureRecruitmentInitialized();
            foreach (var pair in garrisons)
                pair.Value.AdvanceRecruitment(seconds, IsCaptured(pair.Key) || Phase == ExpeditionPhase.Siege && FortId == pair.Key);
        }
        internal void FinishRecruitmentRestore()
        {
            foreach (var site in garrisons.Values) site.FinishRecruitmentRestore();
            if (pendingSupplyRestore != null) { InitializeSupplyRoutes(pendingSupplyRestore); pendingSupplyRestore = null; }
        }
        private sealed class RecruitmentPort : IFortRecruitment
        {
            private readonly ExpeditionMap world;
            internal RecruitmentPort(ExpeditionMap world) => this.world = world;
            public bool TryRead(string site, out FortRecruitmentView view, string program = null)
            {
                view = default;
                if (site == null || !world.garrisons.TryGetValue(site, out var garrison) || garrison.Recruitment(program) == null) return false;
                view = garrison.Recruitment(program).Read(); return true;
            }
            public bool TrySetPaused(string site, bool paused, out string reason, string program = null)
            {
                if (!world.acceptsCommands() || site == null || !world.garrisons.TryGetValue(site, out var garrison) || garrison.Recruitment(program) == null)
                { reason = "훈련 명령을 받을 거점이 없습니다."; return false; }
                garrison.Recruitment(program).SetPaused(paused); reason = null; return true;
            }
        }
    }
}
