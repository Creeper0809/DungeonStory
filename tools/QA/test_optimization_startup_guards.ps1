$ErrorActionPreference = 'Stop'
$qaSource = Join-Path $PSScriptRoot 'run_isolated_unity_batch.ps1'
$qaTokens = $null
$qaErrors = $null
$qaAst = [System.Management.Automation.Language.Parser]::ParseFile($qaSource, [ref]$qaTokens, [ref]$qaErrors)
if ($qaErrors.Count) { throw 'Launcher PowerShell did not parse.' }
$qaNames = @('qaFocusedRegressionEditEntries','qaFocusedRegressionPlayEntries')
$qaAssignments = @($qaAst.FindAll({ param($n)
    $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
    $n.Left.Extent.Text.TrimStart('$') -in $qaNames
}, $true))
$qaGuards = @($qaAst.FindAll({ param($n)
    $n -is [System.Management.Automation.Language.IfStatementAst] -and
    $n.Extent.Text.StartsWith('if ($ExecuteMethod -in @($qaFocusedRegressionEditEntries + $qaFocusedRegressionPlayEntries))')
}, $true))
if ($qaAssignments.Count -ne 2 -or $qaGuards.Count -ne 1) { throw 'Production focused guards not found uniquely.' }
$qaParam = @'
param([string]$ExecuteMethod,[string]$OutputDirectory,[string]$Mode='edit',
 [string]$UnityExecutable,[switch]$SerializedStartup,[switch]$U0E09EnvironmentExposure,
 [string]$CampaignResumeWorld)
'@
$qaCheck = [ScriptBlock]::Create($qaParam + "`n" +
    (($qaAssignments | ForEach-Object { $_.Extent.Text }) -join "`n") + "`n" + $qaGuards[0].Extent.Text)
$qaCases = 0
foreach ($qaEntry in @(
    @{ Method='DungeonStory.World.Editor.WorldAuthoringVerification.InstallSurvivalAndPlay'; Mode='play' },
    @{ Method='DungeonStory.World.Editor.WorldAuthoringVerification.InstallHealthAndPlay'; Mode='play' },
    @{ Method='OperationalPlayerBuildBatch.RunForBatch'; Mode='edit' },
    @{ Method='PerformanceOptimizationBatch.RunForBatch'; Mode='edit' },
    @{ Method='PerformanceOptimizationBatch.RunGlobalCanonicalForBatch'; Mode='edit' },
    @{ Method='PerformanceOptimizationBatch.RunHeritableQueryForBatch'; Mode='edit' },
    @{ Method='PerformanceOptimizationBatch.RunQueryCostForBatch'; Mode='edit' },
    @{ Method='PerformanceOptimizationBatch.RunRevisionKeysForBatch'; Mode='edit' },
    @{ Method='PerformanceOptimizationBatch.RunPageMaterializationForBatch'; Mode='edit' },
    @{ Method='PerformanceOptimizationBatch.RunSourceHashForBatch'; Mode='edit' },
    @{ Method='OutcomePagePayloadVerificationBatch.RunForBatch'; Mode='edit' },
    @{ Method='EditorSpawnerLifetimeVerificationBatch.RunForBatch'; Mode='edit' },
    @{ Method='MemorySnapshotAnalysisBatch.RunInteropForBatch'; Mode='edit' },
    @{ Method='PerformanceAuditBatch.RequestOptimizedAttributionForBatch'; Mode='play' },
    @{ Method='PerformanceAuditBatch.RequestMeasuredOptimizationForBatch'; Mode='play' },
    @{ Method='ManagedMemoryAuditBatch.RequestForBatch'; Mode='play' },
    @{ Method='MemoryAnalysisPackageInstallBatch.RequestForBatch'; Mode='play' },
    @{ Method='OutcomePagePayloadVerificationBatch.RequestRawMeasurementsForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestCaptureForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch'; Mode='play' })) {
    foreach ($qaSerial in @($false,$true)) {
        & $qaCheck -ExecuteMethod $qaEntry.Method -Mode $qaEntry.Mode -SerializedStartup:$qaSerial
        $qaCases++
    }
    foreach ($qaMode in @('edit','play','campaign') | Where-Object { $_ -ne $qaEntry.Mode }) {
        $qaRejected = $false
        try { & $qaCheck -ExecuteMethod $qaEntry.Method -Mode $qaMode } catch { $qaRejected = $true }
        if (!$qaRejected) { throw "Wrong mode accepted: $($qaEntry.Method) $qaMode" }
        $qaCases++
    }
    foreach ($qaExtra in @(@{U0E09EnvironmentExposure=$true},@{CampaignResumeWorld='foreign.json'})) {
        $qaRejected = $false
        try { & $qaCheck -ExecuteMethod $qaEntry.Method -Mode $qaEntry.Mode @qaExtra } catch { $qaRejected = $true }
        if (!$qaRejected) { throw 'Extra selector/resume accepted.' }
        $qaCases++
    }
}
$qaManagedMemoryEntry = 'ManagedMemoryAuditBatch.RequestForBatch'
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaManagedMemoryEntry } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Managed memory audit accepted an omitted mode.' }
$qaCases++
foreach ($qaMissingMode in @($null, '')) {
    $qaRejected = $false
    try { & $qaCheck -ExecuteMethod $qaManagedMemoryEntry -Mode $qaMissingMode } catch { $qaRejected = $true }
    if (!$qaRejected) { throw 'Managed memory audit accepted an empty mode.' }
    $qaCases++
}
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaManagedMemoryEntry -Mode play -U0E09EnvironmentExposure:$false } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Managed memory audit accepted an explicitly false selector.' }
$qaCases++
$qaMembership = [ScriptBlock]::Create($qaParam + "`n" +
    (($qaAssignments | ForEach-Object { $_.Extent.Text }) -join "`n") + "`n" +
    '$ExecuteMethod -in @($qaFocusedRegressionEditEntries + $qaFocusedRegressionPlayEntries)')
foreach ($qaSimilarEntry in @(($qaManagedMemoryEntry + 'Unexpected'), ('Unexpected.' + $qaManagedMemoryEntry))) {
    if (& $qaMembership -ExecuteMethod $qaSimilarEntry) { throw 'Similar managed memory audit entry entered the focused allowlist.' }
    $qaCases++
}
$qaMemoryAnalysisPackageEntry = 'MemoryAnalysisPackageInstallBatch.RequestForBatch'
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaMemoryAnalysisPackageEntry } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Memory analysis package install accepted an omitted mode.' }
$qaCases++
foreach ($qaMissingMode in @($null, '')) {
    $qaRejected = $false
    try { & $qaCheck -ExecuteMethod $qaMemoryAnalysisPackageEntry -Mode $qaMissingMode } catch { $qaRejected = $true }
    if (!$qaRejected) { throw 'Memory analysis package install accepted an empty mode.' }
    $qaCases++
}
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaMemoryAnalysisPackageEntry -Mode play -U0E09EnvironmentExposure:$false } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Memory analysis package install accepted an explicitly false selector.' }
$qaCases++
foreach ($qaSimilarEntry in @(($qaMemoryAnalysisPackageEntry + 'Unexpected'), ('Unexpected.' + $qaMemoryAnalysisPackageEntry))) {
    if (& $qaMembership -ExecuteMethod $qaSimilarEntry) { throw 'Similar memory analysis package install entry entered the focused allowlist.' }
    $qaCases++
}
$qaMemorySnapshotEntries = @(
    @{ Method='MemorySnapshotAnalysisBatch.RunInteropForBatch'; Mode='edit' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestCaptureForBatch'; Mode='play' },
    @{ Method='MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch'; Mode='play' })
foreach ($qaSnapshotEntry in $qaMemorySnapshotEntries) {
    $qaRejected = $false
    try { & $qaCheck -ExecuteMethod $qaSnapshotEntry.Method } catch { $qaRejected = $true }
    if ($qaRejected -ne ($qaSnapshotEntry.Mode -ne 'edit')) { throw 'Memory snapshot entry changed the existing omitted-mode contract.' }
    $qaCases++
    foreach ($qaMissingMode in @($null, '')) {
        $qaRejected = $false
        try { & $qaCheck -ExecuteMethod $qaSnapshotEntry.Method -Mode $qaMissingMode } catch { $qaRejected = $true }
        if (!$qaRejected) { throw 'Memory snapshot entry accepted an empty mode.' }
        $qaCases++
    }
    $qaRejected = $false
    try { & $qaCheck -ExecuteMethod $qaSnapshotEntry.Method -Mode $qaSnapshotEntry.Mode -U0E09EnvironmentExposure:$false } catch { $qaRejected = $true }
    if (!$qaRejected) { throw 'Memory snapshot entry accepted an explicitly false selector.' }
    $qaCases++
    foreach ($qaSimilarEntry in @(($qaSnapshotEntry.Method + 'Unexpected'), ('Unexpected.' + $qaSnapshotEntry.Method))) {
        if (& $qaMembership -ExecuteMethod $qaSimilarEntry) { throw 'Similar memory snapshot entry entered the focused allowlist.' }
        $qaCases++
    }
}
$qaEditorSpawnerLifetimeEntry = 'EditorSpawnerLifetimeVerificationBatch.RunForBatch'
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaEditorSpawnerLifetimeEntry } catch { $qaRejected = $true }
if ($qaRejected) { throw 'Editor spawner lifetime verification rejected the existing default edit mode.' }
$qaCases++
foreach ($qaMissingMode in @($null, '')) {
    $qaRejected = $false
    try { & $qaCheck -ExecuteMethod $qaEditorSpawnerLifetimeEntry -Mode $qaMissingMode } catch { $qaRejected = $true }
    if (!$qaRejected) { throw 'Editor spawner lifetime verification accepted an empty mode.' }
    $qaCases++
}
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaEditorSpawnerLifetimeEntry -Mode edit -U0E09EnvironmentExposure:$false } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Editor spawner lifetime verification accepted an explicitly false selector.' }
$qaCases++
foreach ($qaSimilarEntry in @(($qaEditorSpawnerLifetimeEntry + 'Unexpected'), ('Unexpected.' + $qaEditorSpawnerLifetimeEntry))) {
    if (& $qaMembership -ExecuteMethod $qaSimilarEntry) { throw 'Similar editor spawner lifetime verification entry entered the focused allowlist.' }
    $qaCases++
}
$qaOutcomePagePayloadEntry = 'OutcomePagePayloadVerificationBatch.RunForBatch'
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaOutcomePagePayloadEntry } catch { $qaRejected = $true }
if ($qaRejected) { throw 'Outcome page payload verification rejected the existing default edit mode.' }
$qaCases++
foreach ($qaMissingMode in @($null, '')) {
    $qaRejected = $false
    try { & $qaCheck -ExecuteMethod $qaOutcomePagePayloadEntry -Mode $qaMissingMode } catch { $qaRejected = $true }
    if (!$qaRejected) { throw 'Outcome page payload verification accepted an empty mode.' }
    $qaCases++
}
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaOutcomePagePayloadEntry -Mode edit -U0E09EnvironmentExposure:$false } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Outcome page payload verification accepted an explicitly false selector.' }
$qaCases++
foreach ($qaSimilarEntry in @(($qaOutcomePagePayloadEntry + 'Unexpected'), ('Unexpected.' + $qaOutcomePagePayloadEntry))) {
    if (& $qaMembership -ExecuteMethod $qaSimilarEntry) { throw 'Similar outcome page payload verification entry entered the focused allowlist.' }
    $qaCases++
}
$qaOutcomePageRawEntry = 'OutcomePagePayloadVerificationBatch.RequestRawMeasurementsForBatch'
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaOutcomePageRawEntry } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Outcome page raw measurements accepted an omitted mode.' }
$qaCases++
foreach ($qaMissingMode in @($null, '')) {
    $qaRejected = $false
    try { & $qaCheck -ExecuteMethod $qaOutcomePageRawEntry -Mode $qaMissingMode } catch { $qaRejected = $true }
    if (!$qaRejected) { throw 'Outcome page raw measurements accepted an empty mode.' }
    $qaCases++
}
$qaRejected = $false
try { & $qaCheck -ExecuteMethod $qaOutcomePageRawEntry -Mode play -U0E09EnvironmentExposure:$false } catch { $qaRejected = $true }
if (!$qaRejected) { throw 'Outcome page raw measurements accepted an explicitly false selector.' }
$qaCases++
foreach ($qaSimilarEntry in @(($qaOutcomePageRawEntry + 'Unexpected'), ('Unexpected.' + $qaOutcomePageRawEntry))) {
    if (& $qaMembership -ExecuteMethod $qaSimilarEntry) { throw 'Similar outcome page raw measurement entry entered the focused allowlist.' }
    $qaCases++
}
Write-Output "OPTIMIZATION_STARTUP_GUARDS=PASS; cases=$qaCases; UnityStarted=false"

$qaPlayerGuard = @($qaAst.FindAll({ param($n)
    $n -is [System.Management.Automation.Language.IfStatementAst] -and
    $n.Extent.Text.StartsWith("if (`$Mode -eq 'player' -or `$ExecuteMethod -in `$qaRenderedPlayerEntries)")
}, $true))
if ($qaPlayerGuard.Count -ne 1) { throw 'Exact rendered Player guard missing.' }
$qaPlayerEntries = $qaAst.Find({ param($n)
    $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq '$qaRenderedPlayerEntries'
}, $true)
$qaPlayerCheck = [ScriptBlock]::Create($qaParam + "`n" + $qaPlayerEntries.Extent.Text + "`n" + $qaPlayerGuard[0].Extent.Text)
& $qaPlayerCheck -ExecuteMethod DungeonGameplayPerformanceProbe.RunOperationalPlayer -Mode player -UnityExecutable 'C:\qa\DungeonStory.exe'
foreach ($qaInvalidPlayer in @(
    @{ ExecuteMethod='DungeonGameplayPerformanceProbe.RunOperationalPlayer'; Mode='edit'; UnityExecutable='C:\qa\DungeonStory.exe' },
    @{ ExecuteMethod='DungeonGameplayPerformanceProbe.RunOperationalPlayerUnexpected'; Mode='player'; UnityExecutable='C:\qa\DungeonStory.exe' },
    @{ ExecuteMethod='DungeonGameplayPerformanceProbe.RunOperationalPlayer'; Mode='player'; UnityExecutable='' },
    @{ ExecuteMethod='DungeonGameplayPerformanceProbe.RunOperationalPlayer'; Mode='player'; UnityExecutable='C:\qa\DungeonStory.exe'; SerializedStartup=$false },
    @{ ExecuteMethod='DungeonGameplayPerformanceProbe.RunOperationalPlayer'; Mode='player'; UnityExecutable='C:\qa\DungeonStory.exe'; U0E09EnvironmentExposure=$false })) {
    $qaRejected = $false
    try { & $qaPlayerCheck @qaInvalidPlayer } catch { $qaRejected = $true }
    if (!$qaRejected) { throw 'Rendered Player accepted invalid mode, entry, path or selector.' }
}
Write-Output 'RENDERED_PLAYER_GUARDS=PASS; cases=6; UnityStarted=false'
