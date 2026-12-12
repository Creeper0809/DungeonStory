using System;
using VContainer;
using VContainer.Unity;

public static class DungeonCharacterRegistration
{
    public static void RegisterDungeonCharacterSystems(
        this IContainerBuilder builder,
        CharacterSceneRuntimeReferences runtimeReferences)
    {
        if (builder == null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        builder.RegisterSocialLifeGameplayOutcomeBridges();
        builder.RegisterEnvironmentGameplayOutcomeBridges();
        builder.RegisterWorkCompletionIdentityGameplayOutcomes();
        builder.RegisterVisitorExitGameplayOutcomes();
        builder.RegisterFacilityVandalismGameplayOutcomes();
        builder.RegisterCharacterSkillActivationGameplayOutcomes();
        builder.RegisterCharacterRitualFastingGameplayOutcomes();
        builder.RegisterEntryPoint<CharacterVitalsActivityObserver>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterLevelActivityObserver>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterAiDiagnosticActivityObserver>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterActionActivityObserver>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterStateNarrativeObserver>(Lifetime.Singleton);

        builder.RegisterInstance(runtimeReferences
            ?? throw new ArgumentNullException(nameof(runtimeReferences)));
        builder.Register<ExperiencePacingApplicationAdapter>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<ExperiencePacingRuntime>(Lifetime.Singleton)
            .AsSelf()
            .As<IExperiencePacingRuntime>();
        builder.RegisterEntryPoint<DungeonRunFlowRuntime>(Lifetime.Singleton)
            .As<IDungeonRunFlowRuntime>()
            .As<IDungeonSaveRestoreCompletedHook>();
        builder.Register<RunVariableRuntimeReader>(Lifetime.Singleton)
            .As<IRunVariableRuntimeReader>()
            .As<IRunSeedProvider>()
            .As<ISurvivalPressureProvider>();
        builder.Register<ResourceRunCharacterCatalog>(Lifetime.Singleton)
            .As<IRunCharacterCatalog>();
        builder.Register<CharacterRuntimeProfileFactory>(Lifetime.Singleton)
            .As<ICharacterRuntimeProfileFactory>();
        builder.Register<CharacterNarrativeCatalog>(Lifetime.Singleton)
            .As<ICharacterNarrativeCatalog>();
        builder.Register<WorkCompletionIdentityDeliveryLedger>(
            Lifetime.Singleton);
        builder.Register<CharacterNarrativeRuntime>(Lifetime.Singleton)
            .As<ICharacterNarrativeQuery>()
            .As<ICharacterNarrativeCommand>()
            .As<ICharacterNarrativePersistence>()
            .As<ICharacterAmbitionTransitionState>()
            .As<ICharacterProficiencyQuery>()
            .As<ICharacterProficiencyCommand>()
            .As<IDungeonRestoreTransactionParticipant>();
        builder.Register<WorkerNarrativeQualificationQuery>(Lifetime.Singleton)
            .As<IWorkerNarrativeQualificationQuery>();
        builder.Register<TraitAnalysisCommandRuntime>(Lifetime.Singleton)
            .As<ITraitAnalysisCommand>()
            .As<ITraitAnalysisRecovery>();
        builder.RegisterEntryPoint<TraitAnalysisRecoveryAdapter>(
            Lifetime.Singleton);
        builder.Register<HeritableTraitEffectQuery>(Lifetime.Singleton)
            .As<IHeritableTraitEffectQuery>();
        builder.Register<CharacterCultureGameplayRuntime>(Lifetime.Singleton)
            .As<ICharacterCultureGameplayQuery>();
        builder.RegisterEntryPoint<CharacterNarrativeApplicationAdapter>(
            Lifetime.Singleton).As<IDungeonSaveRestoreCompletedHook>();
        builder.Register<V20StoryContentCatalog>(Lifetime.Singleton)
            .AsSelf()
            .As<ISocietyEventCatalog>()
            .As<IFactionStoryCatalog>()
            .As<IWorldEventCatalog>()
            .As<IEndingCatalog>();
        builder.Register<V20CampaignRuntime>(Lifetime.Singleton)
            .AsSelf()
            .As<IV20CampaignPersistence>()
            .As<IRunMilestoneQuery>()
            .As<ICommittedRunResultQuery>()
            .As<IMilestoneGameplayModifierQuery>()
            .As<IRunMilestoneCommand>()
            .As<ISeasonalEventQuery>()
            .As<ISeasonalWildlifeArrivalCommand>()
            .As<ISocietyEventQuery>()
            .As<IContentWorkDelayQuery>()
            .As<IContentWorkDelayCommand>()
            .As<IGuestRequestDeliveryStateCommand>()
            .As<ISocietyObservedMealIncidentCommand>()
            .As<ISocietyIncidentOwnedCharacterIdQuery>()
            .As<IFactionCampaignQuery>()
            .As<IFactionCampaignCommand>()
            .As<IFactionCampaignDeliveryCommand>()
            .As<IEndlessCrisisCommand>()
            .As<IEndlessCrisisQuery>();
        SeasonalTerminalFactMapping.Register(builder);
        builder.Register<SeasonalTerminalFactPreflight>(Lifetime.Singleton)
            .As<IDungeonSavePreflightValidator>().As<IDungeonCapturedSavePreflightValidator>();
        builder.Register<FacilityCapabilityQuery>(Lifetime.Singleton)
            .As<IFacilityCapabilityQuery>();
        builder.Register<SocietyVenueQuery>(Lifetime.Singleton)
            .As<ISocietyVenueQuery>();
        builder.Register<ContentRequirementEvaluator>(Lifetime.Singleton)
            .As<IContentRequirementEvaluator>();
        builder.RegisterInstance(V21ContentEffectExecutionRegistry.Default);
        builder.Register<SocietyResponseMovementProvenanceRuntime>(Lifetime.Singleton);
        builder.Register<V20ContentResolutionService>(CreateContentResolution, Lifetime.Singleton)
            .AsSelf()
            .As<IContentResolutionService>()
            .As<IObservedCareerLifeEventCommand>()
            .As<IFactionContractDeliveryQuery>()
            .As<IFactionContractDeliveryResolutionCommand>()
            .As<IDungeonSaveCaptureGuard>();
        builder.RegisterEntryPoint<ObservedProficiencyPromotionApplicationAdapter>(
            Lifetime.Singleton);
        builder.Register<V21ContentAlertChoiceActionDispatcher>(Lifetime.Singleton)
            .As<DungeonStory.Operation.IEventAlertChoiceActionDispatcher>()
            .As<DungeonStory.Operation.IEventAlertChoiceActionDispositionDispatcher>();
        builder.Register<FactionContractWorldMapServices>(Lifetime.Singleton);
        builder.Register<V20MilestoneWorldSnapshotProjector>(Lifetime.Singleton)
            .AsSelf()
            .As<IV20MilestoneWorldSnapshotQuery>();
        builder.RegisterEntryPoint<V20CampaignApplicationAdapter>(
                Lifetime.Singleton)
            .As<IV20DailyEvaluationDiagnostic>()
            .As<IV20ObservedMealIncidentDiagnostic>()
            .As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<SeasonalWildlifeVisitorApplicationAdapter>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<SeasonalSocialPresentationObserver>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<CampaignPresentationObserver>(Lifetime.Singleton).AsSelf();
        builder.RegisterEntryPoint<WorkAccidentPresentationObserver>(Lifetime.Singleton)
            .As<IWorkAccidentPresentationDiagnostic>();
        builder.RegisterEntryPoint<GuestRequestDeliveryPresentationObserver>(Lifetime.Singleton)
            .As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<FestivalVenueAlertApplicationAdapter>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<FestivalExecutionDriverAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<FactionContractDeliveryApplicationAdapter>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<GuestRequestDeliveryRuntime>(
                Lifetime.Singleton)
            .As<IGuestRequestDeliveryQuery>();
        builder.Register<ResourceCharacterSpeciesCatalog>(Lifetime.Singleton)
            .As<ICharacterSpeciesCatalog>()
            .As<ICharacterSpeciesDefinitionCatalog>()
            .As<ICharacterSpeciesEnvironmentCatalog>()
            .As<ICharacterLifeDefinitionCatalog>()
            .As<IReproductionDefinitionCatalog>();
        builder.Register<CharacterLifeRuntime>(Lifetime.Singleton)
            .AsSelf()
            .As<ICharacterLifeQuery>()
            .As<ICharacterLifeCommand>()
            .As<ICharacterLifePersistence>()
            .As<IAgeConditionAnatomyProjectionStore>();
        builder.Register<NarrativeRequestContextBuilder>(Lifetime.Singleton);
        builder.Register<GameplayCharacterSkillNarrativeContext>(Lifetime.Singleton)
            .As<ICharacterSkillNarrativeContext>();
        builder.Register<PhysicalAgeTreatmentRuntime>(Lifetime.Singleton)
            .As<ITemporalStasisMaintenanceService>()
            .As<ITemporalStasisMaintenanceRecovery>();
        builder.Register<AgeTreatmentCommandRuntime>(Lifetime.Singleton)
            .As<IAgeTreatmentCommand>();
        builder.RegisterEntryPoint<TemporalStasisMaintenanceAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<TemporalStasisMaintenanceWarningObserver>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterLifeApplicationAdapter>(Lifetime.Singleton)
            .As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<AgeConditionAnatomyProjectionRuntime>(
                Lifetime.Singleton)
            .As<IAgeConditionAnatomyProjectionCommand>()
            .As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<CharacterLifeCelebrationAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterAgeConditionBodyHealthAdapter>(
            Lifetime.Singleton);
        builder.Register<CharacterLifePublicationService>(Lifetime.Singleton)
            .As<ICharacterLifePublicationService>();
        builder.Register<KinshipHouseholdRuntime>(Lifetime.Singleton)
            .As<IKinshipQuery>()
            .As<IKinshipCommand>()
            .As<IHouseholdService>()
            .As<IKinshipHouseholdPersistence>();
        // RegisterEntryPoint advertises inherited interfaces too; this journal
        // must not replace the global IDomainFactPublisher it delegates to.
        builder.Register<SocialRitualFactJournal>(Lifetime.Singleton)
            .AsSelf().As<ISocialRitualFactPublisher>()
            .As<ITickable>()
            .As<IDungeonRestoreTransactionParticipant>().As<IDungeonSaveRestoreCompletedHook>();
        builder.Register<ReproductionRuntime>(Lifetime.Singleton)
            .As<IReproductionService>()
            .As<IReproductionPersistence>();
        builder.Register<ReproductionCommandRuntime>(Lifetime.Singleton)
            .As<IReproductionCommand>()
            .As<IReproductionStartRecovery>();
        builder.RegisterEntryPoint<ReproductionStartRecoveryAdapter>(
            Lifetime.Singleton);
        builder.Register<ReproductionFactNameQuery>(Lifetime.Singleton).As<IReproductionFactNameQuery>();
        builder.Register<ReproductionTransitionFactSource>(Lifetime.Singleton);
        builder.Register<ReproductionTransitionPublication>(Lifetime.Singleton);
        builder.Register<ReproductionProcessTransitionRuntime>(Lifetime.Singleton)
            .As<IReproductionProcessTransitionCommand>();
        builder.RegisterEntryPoint<ReproductionTransitionRecoveryAdapter>(
            Lifetime.Singleton).As<IDungeonSaveRestoreCompletedHook>();
        builder.Register<ReproductionEmergencyResponderQuery>(Lifetime.Singleton)
            .As<IReproductionEmergencyResponderQuery>();
        builder.Register<ReproductionEmergencyExtractionCommandRuntime>(
                Lifetime.Singleton)
            .As<IReproductionEmergencyExtractionCommand>();
        builder.Register<HouseholdBedInventory>(Lifetime.Singleton)
            .As<IHouseholdBedInventory>();
        builder.Register<HouseholdBirthAssignmentRuntime>(Lifetime.Singleton)
            .As<IHouseholdBirthAssignmentCommand>()
            .As<IHouseholdBirthAssignmentRecovery>();
        builder.RegisterEntryPoint<HouseholdBirthAssignmentRecoveryAdapter>(
            Lifetime.Singleton);
        builder.Register<ReproductionBirthPublicationPort>(Lifetime.Singleton)
            .As<IReproductionBirthPublicationPort>();
        builder.Register<ReproductionBirthTransactionRuntime>(Lifetime.Singleton)
            .As<IReproductionBirthCommand>()
            .As<IReproductionBirthRecovery>();
        builder.RegisterEntryPoint<ReproductionBirthRecoveryAdapter>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<FamilyPlanningPolicyCommandRuntime>(Lifetime.Singleton)
            .As<IFamilyPlanningPolicyCommand>();
        builder.RegisterEntryPoint<ReproductionProposalAdapter>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<ReproductionApplicationAdapter>(
            Lifetime.Singleton);
        builder.Register<CareerRuntime>(Lifetime.Singleton)
            .As<ICareerService>()
            .As<ICareerPersistence>();
        builder.Register<CareerMentorshipService>(Lifetime.Singleton)
            .As<ICareerMentorshipService>();
        builder.RegisterEntryPoint<CareerApplicationAdapter>(Lifetime.Singleton);
        builder.Register<GriefTraumaRuntime>(Lifetime.Singleton)
            .As<IGriefTraumaService>()
            .As<IPsychosocialPersistence>();
        builder.Register<FestivalDefinitionCatalog>(Lifetime.Singleton)
            .As<IFestivalDefinitionCatalog>();
        builder.Register<FestivalExecutionRuntime>(Lifetime.Singleton)
            .As<IFestivalCommand>()
            .As<IFestivalExecutionQuery>()
            .As<IFestivalExecutionDriver>()
            .As<IFestivalExecutionPersistence>()
            .As<IDungeonRestoreTransactionParticipant>();
        builder.Register<CareerPositionDefinitionCatalog>(Lifetime.Singleton)
            .As<ICareerPositionDefinitionCatalog>();
        builder.Register<FuneralFestivalRuntime>(Lifetime.Singleton)
            .As<IFuneralFestivalService>()
            .As<ISocialCareCommand>();
        builder.Register<CharacterIdentityStateStore>(Lifetime.Singleton);
        builder.Register<CharacterIdentityRuleRouter>(Lifetime.Singleton);
        builder.Register<CharacterPersistentNeedRuntime>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterPersistentNeedClock>(Lifetime.Singleton);
        builder.Register<CharacterMoodPolicyService>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterRitualFastingRuntime>(Lifetime.Singleton)
            .As<ICharacterRitualFastingQuery>()
            .As<ICharacterRitualFastingCommand>()
            .As<ICharacterIdentityDeathStateRetentionPolicy>();
        builder.Register<CharacterDirectOrderCostPreviewService>(Lifetime.Singleton);
        builder.Register<CharacterRelationshipMemoryService>(Lifetime.Singleton);
        builder.Register<CharacterApologyCommandRuntime>(Lifetime.Singleton)
            .As<ICharacterApologyCommand>();
        builder.Register<CharacterIdentityEventPublisher>(Lifetime.Singleton);
        builder.Register<ExtremeCraftInspirationRuntime>(Lifetime.Singleton);
        builder.Register<ExtremeTraitRuntime>(Lifetime.Singleton)
            .AsSelf()
            .As<IGoldenHarvestPreparedResolutionQuery>()
            .As<ICharacterIdentityDeathStateRetentionPolicy>();
        builder.RegisterEntryPoint<ExtremeTraitLeaseClock>(Lifetime.Singleton);
        builder.Register<ArcaneOverchargeSelfDamageRuntime>(Lifetime.Singleton)
            .As<IArcaneOverchargeSelfDamageRuntime>();
        builder.Register<ArcaneOverchargeCommandRuntime>(Lifetime.Singleton)
            .As<IArcaneOverchargeCommand>();
        builder.RegisterEntryPoint<CombatIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterDeathIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<MealIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<WorkIdentityEventAdapter>(Lifetime.Singleton)
            .As<IWorkCompletionIdentityDeliveryCommand>();
        builder.RegisterEntryPoint<RestIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<ProductIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<ResearchIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<SocialIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<FestivalIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CaptivityIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<ExpeditionIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<ApparelIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<RoomIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<HealthIdentityEventAdapter>(Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterDeathPopulationAdapter>(
            Lifetime.Singleton);
        builder.Register<ChildSafetyEnvironmentalProjection>(Lifetime.Singleton)
            .As<IChildSafetyEnvironmentalQuery>();
        builder.Register<ChildSafetyFilthProjection>(Lifetime.Singleton)
            .As<IChildSafetyFilthQuery>();
        builder.Register<WorldHazardZoneRuntime>(Lifetime.Singleton)
            .As<IWorldHazardZoneQuery>()
            .As<IWorldHazardOverlayCommand>();
        builder.Register<ChildSafetyPolicyRuntime>(Lifetime.Singleton)
            .As<IChildSafetyPolicy>();
        builder.Register<ChildSafetyGridTraversalCostPolicy>(Lifetime.Singleton)
            .As<IGridTraversalCostPolicy>();
        builder.RegisterEntryPoint<CombatHazardOverlayAdapter>(Lifetime.Singleton);
        builder.Register<ResourceDiseaseDefinitionCatalog>(Lifetime.Singleton)
            .As<IDiseaseDefinitionCatalog>();
        builder.Register<CharacterPopulationDiseaseModifierQuery>(Lifetime.Singleton)
            .As<IPopulationDiseaseModifierQuery>();
        builder.Register<PopulationHealthRuntime>(Lifetime.Singleton)
            .As<IPopulationHealthService>()
            .As<IPopulationHealthQuery>()
            .As<IDiseaseSymptomEffectQuery>()
            .As<IPopulationHealthPersistence>()
            .As<IPopulationHealthMutationTransaction>()
            .As<IDiseaseAnatomyBurdenProjectionStore>();
        builder.Register<PhysicalVaccinationRuntime>(Lifetime.Singleton)
            .As<IPhysicalVaccinationService>()
            .As<IPhysicalVaccinationRecovery>();
        builder.RegisterEntryPoint<PhysicalVaccinationRecoveryAdapter>(
            Lifetime.Singleton);
        builder.Register<DiseaseFieldResponseRuntime>(Lifetime.Singleton)
            .As<IDiseaseFieldResponseCommand>()
            .As<IDiseaseFieldResponseRecovery>();
        builder.RegisterEntryPoint<DiseaseFieldResponseRecoveryAdapter>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<DiseaseAnatomyBurdenProjectionRuntime>(
                Lifetime.Singleton)
            .As<IDiseaseAnatomyBurdenProjectionCommand>()
            .As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<PopulationHealthApplicationAdapter>(Lifetime.Singleton);
        builder.Register<SpeciesIncidentHandlerRegistry>(Lifetime.Singleton)
            .As<ISpeciesIncidentHandlerRegistry>();
        builder.RegisterEntryPoint<CharacterSpeciesRuntime>(Lifetime.Singleton)
            .As<ICharacterSpeciesQuery>()
            .As<ICharacterSpeciesCommand>()
            .As<ICharacterSpeciesContributionCommand>()
            .As<ICharacterSpeciesRechargeService>()
            .As<ICharacterSpeciesPersistence>()
            .As<IDungeonSaveRestoreCompletedHook>();
        builder.Register<ResourceOwnerCandidateCatalog>(Lifetime.Singleton)
            .As<IOwnerCandidateCatalog>();
        builder.Register<RunStartVariableCatalog>(Lifetime.Singleton)
            .As<IRunStartVariableCatalog>();
        builder.Register<RunStartVariableSelector>(Lifetime.Singleton)
            .As<IRunStartVariableSelector>();
        builder.Register<CharacterVisualRootFactory>(Lifetime.Singleton)
            .As<ICharacterVisualRootFactory>();
        builder.Register<OwnerRunDataProvider>(Lifetime.Singleton)
            .As<IOwnerRunDataProvider>()
            .As<IOwnerRunManagerProvider>();
        builder.Register<OwnerCharacterFactory>(Lifetime.Singleton)
            .As<IOwnerCharacterFactory>();
        builder.Register<OwnerSelectionOptionButtonFactory>(Lifetime.Singleton)
            .As<IOwnerSelectionOptionButtonFactory>();
        builder.Register<OwnerRunLifecycleService>(Lifetime.Singleton)
            .As<IOwnerRunLifecycleService>();
        builder.Register<CharacterSpawnerProvider>(Lifetime.Singleton)
            .As<ICharacterSpawnerProvider>();
        builder.Register<CharacterSpawnObjectFactory>(Lifetime.Singleton)
            .As<ICharacterSpawnObjectFactory>();
        builder.Register<CharacterStatMaintenanceSceneAdapter>(Lifetime.Singleton)
            .As<DungeonStory.Characters.ICharacterStatMaintenancePort>();
        builder.Register<DungeonStory.Characters.CharacterStatMaintenanceRuntime>(
            Lifetime.Singleton);
        builder.RegisterEntryPoint<CharacterStatMaintenanceRuntimeAdapter>(
                Lifetime.Singleton)
            .AsSelf();
        builder.Register<StaffDiscontentRuntimeService>(Lifetime.Singleton)
            .As<IStaffDiscontentRuntimeService>();
        builder.Register<DungeonWorkforceReplanService>(Lifetime.Singleton)
            .As<IWorkforceReplanService>()
            .As<IBuildingWorkforceReplanPort>();
        builder.Register<LocalLlmRuntimeProvider>(Lifetime.Singleton)
            .As<ILocalLlmRuntimeProvider>();
        builder.RegisterEntryPoint<CharacterAcquiredTraitManifestationRuntime>(
                Lifetime.Singleton)
            .AsSelf()
            .As<ICharacterAcquiredTraitManifestationDiagnostics>();
        builder.RegisterEntryPoint<CharacterAcquiredTraitSpecialReactionRuntime>(
            Lifetime.Singleton);
        builder.Register<ResourceCharacterSkillSystemSettingsProvider>(Lifetime.Singleton)
            .As<ICharacterSkillSystemSettingsProvider>();
        builder.Register<CharacterProgressionProfileProjector>(
            Lifetime.Transient);
        builder.Register<CharacterPerformanceFormulaCatalog>(Lifetime.Singleton);
        builder.Register<CharacterFunctionalCapacityDefinitionBoundsQuery>(
                Lifetime.Singleton)
            .As<ICharacterFunctionalCapacityDefinitionBoundsQuery>();
        builder.Register<CharacterPerformanceDefinitionMaximumQuery>(
                Lifetime.Singleton)
            .As<ICharacterPerformanceDefinitionMaximumQuery>();
        builder.Register<CharacterWorkContextDefinitionMaximumQuery>(
                Lifetime.Singleton)
            .As<ICharacterWorkContextDefinitionMaximumQuery>();
        builder.Register<CharacterPerformanceQuery>(Lifetime.Singleton)
            .As<ICharacterPerformanceQuery>();
        builder.RegisterFactory<ICharacterPerformanceQuery>(
            resolver => () => resolver.Resolve<ICharacterPerformanceQuery>(),
            Lifetime.Singleton);
        builder.Register<CharacterWorkPerformanceContextResolver>(Lifetime.Singleton);
        builder.Register<CharacterProgressionNotificationApplicationAdapter>(
            Lifetime.Singleton);
        builder.Register<CharacterStatsProjectionService>(Lifetime.Singleton);
        builder.Register<CharacterNeedStateService>(Lifetime.Singleton);
        builder.Register<CharacterMoodStateService>(Lifetime.Singleton);
        builder.Register<CharacterDeathEventFactory>(Lifetime.Singleton)
            .As<ICharacterDeathEventFactory>();
        builder.Register<CharacterStatsVitalsService>(Lifetime.Singleton);
        builder.Register<CharacterStatsMaintenanceSchedule>(Lifetime.Transient);
        builder.Register<CharacterPopulationApplicationAdapter>(Lifetime.Singleton);
        builder.Register<CharacterPopulationService>(Lifetime.Singleton)
            .As<ICharacterPopulationService>()
            .As<ICharacterVisitorExitProfileAuthority>()
            .As<ICharacterSettlementStandingQuery>();
        builder.Register<CharacterVisitorExitOutcomeRuntime>(Lifetime.Singleton)
            .As<ICharacterVisitorExitOutcomeRuntime>();
        builder.RegisterEntryPoint<VisitorExitPublicationRuntime>(Lifetime.Singleton)
            .AsSelf().As<IDungeonRestoreTransactionParticipant>().As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<SocialInteractionPublicationRuntime>(Lifetime.Singleton)
            .AsSelf().As<IDungeonRestoreTransactionParticipant>().As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<FacilityVandalismPublicationOutbox>(Lifetime.Singleton)
            .AsSelf().As<IDungeonSaveRestoreCompletedHook>();
        builder.Register<CharacterVandalismCommand>(Lifetime.Singleton)
            .As<ICharacterVandalismCommand>();
        builder.Register<CharacterSkillActivationEffectExecutor>(
                Lifetime.Singleton)
            .As<ICharacterSkillActivationEffectExecutor>();
        builder.Register<CharacterSkillActivationPublicationRuntime>(Lifetime.Singleton)
            .AsSelf().As<IDungeonRestoreTransactionParticipant>();
        builder.RegisterEntryPoint<CharacterSkillAcquisitionPublicationRuntime>(Lifetime.Singleton)
            .AsSelf().As<IDungeonRestoreTransactionParticipant>().As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<CharacterTraitInferencePublicationRuntime>(Lifetime.Singleton)
            .AsSelf().As<IDungeonRestoreTransactionParticipant>().As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<CharacterTraitReactionPublicationRuntime>(Lifetime.Singleton)
            .AsSelf().As<IDungeonRestoreTransactionParticipant>().As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<MemoryErasurePublicationRuntime>(Lifetime.Singleton)
            .AsSelf().As<IDungeonRestoreTransactionParticipant>().As<IDungeonSaveRestoreCompletedHook>();
        builder.RegisterEntryPoint<CharacterSkillActivationTransaction>(Lifetime.Singleton)
            .As<ICharacterSkillActivationTransaction>().As<ICharacterSkillAppliedActivationCommand>();
        builder.RegisterGameplayDomainFact<CharacterSkillActivationFact, CharacterSkillActivationOutcomeReceipt>(
            "log:character.skill-activated", CharacterSkillActivationFactMapping.Capture);
        builder.Register<PreparedStartPartyCharacterContext>(Lifetime.Singleton);
        builder.Register<PreparedStartPartyWorldContext>(Lifetime.Singleton);
        builder.Register<PreparedStartPartyGameplayApplier>(Lifetime.Singleton)
            .As<IPreparedStartPartyGameplayApplier>()
            .As<IPreparedStartPartyDiagnosticsQuery>();
        builder.Register<PreparedStartPartyCommitService>(Lifetime.Singleton)
            .As<IPreparedStartPartyCommitService>();
        builder.Register<StartPartyPreparationService>(Lifetime.Singleton)
            .As<IStartPartyPreparationService>();
        builder.RegisterEntryPoint<CharacterSkillGenerationService>(Lifetime.Singleton)
            .As<ICharacterSkillGenerationService>()
            .As<ICharacterSkillGenerationDiagnostics>();
        builder.RegisterEntryPoint<CharacterSkillAutomaticTriggerRuntime>(
                Lifetime.Singleton)
            .AsSelf();
        builder.RegisterEntryPoint<InvasionExposureExperienceObserver>(Lifetime.Singleton);
        builder.Register<CharacterRecordTemplateBank>(Lifetime.Singleton);
        builder.Register<CharacterLogNarrativeService>(Lifetime.Singleton)
            .AsSelf()
            .As<ICharacterLogNarrativeService>();
    }

    private static V20ContentResolutionService CreateContentResolution(IObjectResolver resolver)
    {
        T Required<T>() where T : class => resolver.Resolve<T>()
            ?? throw new InvalidOperationException("Content resolution dependency is null: " + typeof(T).Name);
        return ComposeContentResolution(
            Required<V20CampaignRuntime>(),
            Required<V20StoryContentCatalog>(),
            Required<ICharacterNarrativeCatalog>(),
            Required<IContentRequirementEvaluator>(),
            Required<ICharacterWorldQuery>(),
            Required<ICareerPersistence>(),
            Required<ICareerService>(),
            Required<IGameCalendar>(),
            Required<IKinshipQuery>(),
            Required<ICharacterNarrativeQuery>(),
            Required<ICharacterProficiencyQuery>(),
            Required<ICharacterNarrativeCommand>(),
            Required<IGriefTraumaService>(),
            Required<ICharacterBodyHealthCommand>(),
            Required<IPopulationHealthService>(),
            Required<IDiseaseDefinitionCatalog>(),
            Required<IStockQuery>(),
            Required<IItemReservationService>(),
            Required<IIdempotentAtomicItemConsumptionService>(),
            Required<IWorldItemStackRuntime>(),
            Required<IPhysicalItemExactSourcePublicationService>(),
            Required<IWorldDropZoneQuery>(),
            Required<IGameMoneyAccount>(),
            Required<IFacilityCapabilityQuery>(),
            Required<IPhysicalItemBatchDispositionService>(),
            Required<IPhysicalFacilityItemBatchTransferGateway>(),
            Required<IEconomyProjectInputOwnerPort>(),
            Required<RunAdministrativeSealDurableEquipmentRuntime>(),
            Required<ISocialRitualFactPublisher>(),
            Required<V21ContentEffectExecutionRegistry>());
    }

    private static V20ContentResolutionService ComposeContentResolution(
        V20CampaignRuntime live,
        V20StoryContentCatalog catalog,
        ICharacterNarrativeCatalog narrativeCatalog,
        IContentRequirementEvaluator requirements,
        ICharacterWorldQuery characters,
        ICareerPersistence careers,
        ICareerService careerQuery,
        IGameCalendar calendar,
        IKinshipQuery kinship,
        ICharacterNarrativeQuery narrativeQuery,
        ICharacterProficiencyQuery proficiencyQuery,
        ICharacterNarrativeCommand narrative,
        IGriefTraumaService grief,
        ICharacterBodyHealthCommand bodyHealth,
        IPopulationHealthService populationHealth,
        IDiseaseDefinitionCatalog diseases,
        IStockQuery stock,
        IItemReservationService reservations,
        IIdempotentAtomicItemConsumptionService atomicItems,
        IWorldItemStackRuntime items,
        IPhysicalItemExactSourcePublicationService exactSources,
        IWorldDropZoneQuery dropZones,
        IGameMoneyAccount money,
        IFacilityCapabilityQuery facilities,
        IPhysicalItemBatchDispositionService physicalDispositions,
        IPhysicalFacilityItemBatchTransferGateway factionContractTransfers,
        IEconomyProjectInputOwnerPort factionContractInputOwners,
        RunAdministrativeSealDurableEquipmentRuntime administrativeSealEquipment,
        ISocialRitualFactPublisher factPublisher,
        V21ContentEffectExecutionRegistry effectHandlers = null)
    {
        if (live == null || catalog == null || requirements == null || characters == null
            || stock == null || atomicItems == null || factPublisher == null)
            throw new ArgumentNullException("Required content resolution owner is null.");
        if (effectHandlers != null && !ReferenceEquals(effectHandlers, live.EffectHandlers))
            throw new ArgumentException("Campaign and content resolution must share the same effect registry.");
        var requestPlanner = new V20ContentResolutionRequestPlanner(live, catalog, narrativeCatalog, narrativeQuery, dropZones);
        var factionContractQuery = new V20FactionContractQuery(live, catalog, items, facilities, dropZones);
        var factionDeliveries = new V20FactionContractDeliveryRuntime(live, catalog, requirements,
            items, physicalDispositions, factionContractTransfers, factionContractInputOwners, factionContractQuery);
        var typedEffects = new V20ContentTypedEffectRuntime(characters, bodyHealth, grief, populationHealth,
            narrative, narrativeCatalog, narrativeQuery, diseases, live.EffectHandlers, calendar);
        var effectRollback = new V20ContentEffectRollback(live, characters, careers, bodyHealth, grief,
            populationHealth, narrative, items, money, typedEffects.Handlers);
        var effectTransaction = new V20ContentEffectTransaction(dropZones, items, money, reservations,
            stock, atomicItems, exactSources, typedEffects, effectRollback);
        var retirementPlanner = new V20RetirementSchedulePlanner(requirements, careers);
        var journal = new V20ContentResolutionJournal(live, careers, exactSources, items, money,
            factPublisher, typedEffects, effectRollback, retirementPlanner);
        var observedLifeEvents = new V20ObservedLifeEventCommands(live, catalog, characters, careerQuery, calendar,
            kinship, proficiencyQuery, narrative, factPublisher, physicalDispositions, reservations,
            effectTransaction, effectRollback, journal);
        return new V20ContentResolutionService(
            live,
            catalog,
            requirements,
            careers,
            reservations,
            items,
            facilities,
            physicalDispositions,
            factionContractTransfers,
            factionContractInputOwners,
            administrativeSealEquipment,
            factPublisher,
            requestPlanner,
            factionContractQuery,
            factionDeliveries,
            effectTransaction,
            effectRollback,
            retirementPlanner,
            journal,
            observedLifeEvents);
    }

#if UNITY_EDITOR
    public static V20ContentResolutionService CreateContentResolutionForDebug(
        V20CampaignRuntime live,
        V20StoryContentCatalog catalog,
        IContentRequirementEvaluator requirements,
        ICharacterWorldQuery characters,
        IStockQuery stock,
        IIdempotentAtomicItemConsumptionService atomicItems,
        ISocialRitualFactPublisher factPublisher,
        ICharacterNarrativeCommand narrative = null,
        IPhysicalItemExactSourcePublicationService exactSources = null,
        ICharacterNarrativeCatalog narrativeCatalog = null,
        IItemReservationService reservations = null,
        IWorldItemStackRuntime items = null,
        IWorldDropZoneQuery dropZones = null,
        IGameMoneyAccount money = null,
        ICharacterBodyHealthCommand bodyHealth = null,
        ICareerPersistence careers = null,
        ICareerService careerQuery = null,
        IPopulationHealthService populationHealth = null,
        IDiseaseDefinitionCatalog diseases = null,
        IGriefTraumaService grief = null,
        V21ContentEffectExecutionRegistry effectHandlers = null,
        IGameCalendar calendar = null) =>
        ComposeContentResolution(
            live,
            catalog,
            narrativeCatalog,
            requirements,
            characters,
            careers,
            careerQuery,
            calendar,
            null,
            narrative as ICharacterNarrativeQuery,
            null,
            narrative,
            grief,
            bodyHealth,
            populationHealth,
            diseases,
            stock,
            reservations,
            atomicItems,
            items,
            exactSources,
            dropZones,
            money,
            null,
            null,
            null,
            null,
            null,
            factPublisher,
            effectHandlers);
#endif

}
