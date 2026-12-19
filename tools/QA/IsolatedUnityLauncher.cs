// Standalone .NET Framework launcher, never imported into the Unity project.
// No SwitchDesktop, SetForegroundWindow, SendInput or interactive fallback.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

internal static class IsolatedUnityLauncher
{
    private const uint AllStationAccess = 0x37f, AllDesktopAccess = 0x1ff;
    private const string GridDistressEntry = "GridRenderedBenchmark.RunResidentFoodShortage";
    private const string GridBodyHealthyEntry = "GridRenderedBenchmark.RunResidentBodyHealthy";
    private const string GridBodyInjuryEntry = "GridRenderedBenchmark.RunResidentBodyInjury";
    private const string ResidentThreadTrace = "GridRenderedBenchmark.RunResidentThreadTrace";
    private const string GridResidentEntry = "GridRenderedBenchmark.RunResidentRoutines";
    private const string GridDefenseEntry = "GridRenderedBenchmark.RunResidentDefense";
    private const string DefenseThreadTrace = "GridRenderedBenchmark.RunDefenseThreadTrace";
    private const string GridOffscreenEntry = "GridRenderedBenchmark.RunOffscreenCrowd";
    private const string GridPlayerEntry = "GridRenderedBenchmark.RunPlayer";
    private const string GridBuildEntry = "DungeonStory.World.Editor.GridRenderedPlayerBuild.RunForBatch";
    private static string output;
    private static bool ownsOutput;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--self-test") return SelfTest();
            if (args.Length == 4 && args[0] == "--child-probe")
                return ChildProbe(args[1], args[2], args[3]);
            bool probeOnly = args.Length == 2 && args[0] == "--probe";
            bool unity = (args.Length == 6 || args.Length == 7) && args[0] == "--unity";
            bool player = args.Length == 6 && args[0] == "--player";
            Require(probeOnly || unity || player, "Expected --probe OUTPUT or --unity EXE PROJECT METHOD OUTPUT MODE [serial-import-job1].");
            output = FullPath(args[probeOnly ? 1 : 4]);
            Require(!Directory.Exists(output) && !File.Exists(output), "Create-only evidence directory already exists.");
            string exe = (unity || player) ? FullPath(args[1]) : null;
            string project = (unity || player) ? FullPath(args[2]) : null;
            string method = (unity || player) ? args[3] : null;
            string mode = (unity || player) ? args[5] : null;
            string startupProfile = unity && args.Length == 7 ? args[6] : null;
            bool forceDirectRendering = false;
            bool renderSmoke = false;
            int? jobWorkers = null;
            bool multithreadedRendering = false;
            string[] preparedUnityArguments = null;
            if (unity || player)
            {
                string rendering = Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RENDER_MT");
                Require(string.IsNullOrEmpty(rendering) || rendering == "1", "Render MT diagnostic must be 1 or unset.");
                multithreadedRendering = rendering == "1";
                Require(!multithreadedRendering || player, "Render MT diagnostic requires a Player.");
                string workers = Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_JOB_WORKERS");
                if (!string.IsNullOrEmpty(workers))
                {
                    int count;
                    Require(player && int.TryParse(workers, out count) && count >= 1 && count <= 128,
                        "Job worker diagnostic requires a Player and a count from 1 to 128.");
                    jobWorkers = int.Parse(workers);
                }
                string renderDiagnostic = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RENDER_THREAD_DIRECT");
                Require(string.IsNullOrEmpty(renderDiagnostic) || renderDiagnostic == "0" || renderDiagnostic == "1",
                    "Direct rendering diagnostic must be 0, 1, or unset.");
                forceDirectRendering = renderDiagnostic == "1";
                Require(!forceDirectRendering || player, "Direct rendering diagnostic requires the isolated Player entry.");
                string smokeDiagnostic = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RENDER_SMOKE");
                Require(string.IsNullOrEmpty(smokeDiagnostic) || smokeDiagnostic == "0" || smokeDiagnostic == "1",
                    "Render smoke must be 0, 1, or unset.");
                renderSmoke = smokeDiagnostic == "1";
                Require(!renderSmoke || player, "Render smoke requires the isolated Player entry.");
                Require(File.Exists(exe) && string.Equals(Path.GetFileName(exe), player ? "DungeonStory.exe" : "Unity.exe", StringComparison.OrdinalIgnoreCase), "Expected Unity Editor or local DungeonStory Player executable.");
                if (player)
                    Require(exe.StartsWith(Path.Combine(project, "Artifacts", "QA") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                        && Directory.Exists(Path.Combine(Path.GetDirectoryName(exe), "DungeonStory_Data")),
                        "Rendered Player must be a local QA build with its data directory.");
                Require(Directory.Exists(Path.Combine(project, "Assets")) && Directory.Exists(Path.Combine(project, "ProjectSettings")), "Actual Unity project is required.");
                Require(output.StartsWith(Path.Combine(project, "Artifacts", "QA") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "Evidence must be inside project Artifacts/QA.");
                Require(System.Text.RegularExpressions.Regex.IsMatch(method, @"^[A-Za-z_][A-Za-z0-9_.]+$"), "Invalid execute method.");
                Require(player ? mode == "player" : (mode == "edit" || mode == "play" || mode == "campaign"), "Unknown verification mode.");
                preparedUnityArguments = player ? BuildPlayerArguments(method, output, mode, startupProfile, forceDirectRendering, renderSmoke, jobWorkers, multithreadedRendering)
                    : BuildUnityArguments(project, method, output, mode, startupProfile);
                // This process and its owned children only. Serialized builds
                // bound compiler fan-out without reducing the memory safety floor.
                if (startupProfile != null)
                {
                    Environment.SetEnvironmentVariable("BEE_BUILD_THREADS", "1");
                    // Roslyn's bundled runtimeconfig enables server GC. On a
                    // many-core workstation its compiler heaps can exhaust commit.
                    // This inherited setting affects this owned process family only.
                    Environment.SetEnvironmentVariable("DOTNET_gcServer", "0");
                }
                if (method == "CaptivityWildlifeLifecyclePlayModeVerifier.RunBatch"
                    || method == "CaptivityWildlifeLifecyclePlayModeVerifier.RunFeedColdResumeBatch"
                    || method == "CaptivityWildlifeLifecyclePlayModeVerifier.RunHusbandryPendingColdResumeBatch")
                    Require(FullCaptureReportBindingIsValid(mode,
                        Environment.GetEnvironmentVariable("DUNGEONSTORY_U0_E11_CAPTURE_REPORT_PATH"), output),
                        "Full captivity/wildlife lifecycle requires PlayMode and its exact scoped report binding.");
                Require(player || mode == "edit" || IsOwnedPlayEntry(method), "Only an owned PlayMode entry may omit quit.");
                Require(!HasExistingUnityEditor(), "An existing Unity Editor process must not be overlapped.");
                foreach (string pending in new[]
                {
                    "Temp/playmode-persistence-snapshots",
                    "Temp/full-world-round-trip-playmode.request",
                    "Temp/full-world-round-trip-playmode-console.buffer",
                    "Temp/captivity-wildlife-lifecycle-playmode.flag",
                    "Temp/wim029-companion-role-outcome.flag",
                    "Temp/wim-048-resident-room-evacuation.flag",
                    "Temp/phase80-infrastructure-command-playmode.request"
                })
                    Require(!File.Exists(Path.Combine(project, pending)) && !Directory.Exists(Path.Combine(project, pending)), "Preserve existing verification state: " + pending);
            }
            Directory.CreateDirectory(output);
            ownsOutput = true;
            using (var isolated = new IsolatedStation())
            {
                string self = Process.GetCurrentProcess().MainModule.FileName;
                string proof = Path.Combine(output, "isolation-probe.txt");
                int probeExit = isolated.Run(self, new[] { "--child-probe", proof, isolated.StationName, isolated.DesktopName }, output, 20);
                Require(probeExit == 0 && File.Exists(proof) && File.ReadAllText(proof).Contains("PASS_NONINTERACTIVE_PROBE"), "Noninteractive child probe failed; Unity was not started.");
                WriteNew(Path.Combine(output, "launcher-context.txt"), "station=" + isolated.StationName + "\ndesktop=" + isolated.DesktopName
                    + "\nplayerSwapChainProfile=" + (player ? "project-default" : "not-player")
                    + "\nplayerRenderThreadProfile=" + (player ? forceDirectRendering ? "single-thread-diagnostic" : multithreadedRendering ? "multithreaded-diagnostic" : "project-default" : "not-player")
                    + "\nplayerRenderSmoke=" + renderSmoke
                    + "\nplayerJobWorkers=" + (jobWorkers.HasValue ? jobWorkers.Value.ToString() : "project-default")
                    + "\nchildWindowShowState=" + (player ? "shown-no-activate-in-isolated-desktop" : "hidden")
                    + "\nvisible=false\njobUiRestrictions=255\nkillChildrenOnClose=true\ninteractiveFallback=false\nstartupResourceProfile="
                    + (startupProfile ?? "default") + "\nbeeBuildThreads="
                    + (Environment.GetEnvironmentVariable("BEE_BUILD_THREADS") ?? "default")
                    + "\ndotnetGcServer=" + (Environment.GetEnvironmentVariable("DOTNET_gcServer") ?? "default")
                    + "\nmemoryHeadroomPolicy=available-physical-only\ncommitIsDiagnosticOnly=true"
                    + "\ndesiredImportWorkerCount=" + (startupProfile == null ? "default" : "1")
                    + "\nstandbyImportWorkerCount=" + (startupProfile == null ? "default" : "0") + "\n");
                if (probeOnly) return 0;
                string unityEvidence = Path.Combine(output, "unity-evidence");
                Environment.SetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT", unityEvidence);
                Environment.SetEnvironmentVariable("DUNGEONSTORY_QA_PERSISTENCE_ROOT",
                    RequiresIsolatedPersistence(method, mode)
                        ? Path.Combine(unityEvidence, "persistent-data")
                        : null);
                Environment.SetEnvironmentVariable("DUNGEONSTORY_QA_PROJECT_ROOT", player ? project : null);
                if (player)
                {
                    Environment.SetEnvironmentVariable("DUNGEONSTORY_V27_HEADLESS_EVIDENCE", null);
                    // The normal settings service reapplies its saved resolution
                    // in every scene. Supply only this QA profile's display fields;
                    // JsonUtility preserves the current defaults for other fields.
                    string settings = Path.Combine(unityEvidence, "persistent-data", "Settings");
                    Directory.CreateDirectory(settings);
                    WriteNew(Path.Combine(settings, "user-settings.json"),
                        "{\"windowMode\":0,\"resolutionWidth\":2560,\"resolutionHeight\":1440}");
                }
                if (IsFocusedRegressionEntry(method))
                    Environment.SetEnvironmentVariable("DUNGEONSTORY_V27_HEADLESS_EVIDENCE", "1");
                Environment.SetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE", mode == "campaign" ? "1" : null);
                bool fullSkillReplay = mode == "campaign"
                    && method == "DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch"
                    && Environment.GetEnvironmentVariable("DUNGEONSTORY_SOURCE_V9_SKILL_REPLAY") == "1";
                // Exact long runs include their bounded simulation and startup allowance.
                // The 30-minute R80 entry has a 2280s inner guard; other entries keep their prior budget.
                bool r80Soak = mode == "play" && method == "R80ExtendedPlayModeVerifier.RequestSoakForBatch";
                int code = isolated.Run(exe, preparedUnityArguments, project, r80Soak ? 2400 : fullSkillReplay ? 1920 : 900);
                WriteNew(Path.Combine(output, "launcher-exit.txt"), (player ? "playerExit=" : "unityExit=") + code + "\nnoninteractiveStation=true\n");
                return code;
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            if (ownsOutput && output != null && Directory.Exists(output))
            {
                string failure = Path.Combine(output, "launcher-failure.txt");
                if (!File.Exists(failure)) WriteNew(failure, error.ToString());
            }
            return 1;
        }
    }

    private static bool IsPackagedHubCli(string executable)
    {
        if (string.IsNullOrEmpty(executable)) return false;
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps")
            + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(executable);
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        string[] parts = path.Substring(root.Length).Split(Path.DirectorySeparatorChar);
        return parts.Length == 4
            && parts[0].StartsWith("UnityTechnologies.UnityHub_", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[1], "app", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[2], "resources", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[3], "unity.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasExistingUnityEditor()
    {
        foreach (Process process in Process.GetProcessesByName("Unity"))
        {
            using (process)
            {
                string executable;
                try { executable = process.MainModule.FileName; }
                catch (InvalidOperationException)
                {
                    if (process.HasExited) continue;
                    throw;
                }
                // Unknown or inaccessible executables still block verification.
                // The Hub's packaged CLI shares Unity.exe's process name.
                if (IsPackagedHubCli(executable)) continue;
                FileVersionInfo version = FileVersionInfo.GetVersionInfo(executable);
                if (!IsStandaloneUnityCli(executable, version.ProductName, version.CompanyName)) return true;
            }
        }
        return false;
    }

    private static bool IsStandaloneUnityCli(string executable, string productName, string companyName)
    {
        string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Unity", "bin", "unity.exe");
        return !string.IsNullOrEmpty(executable)
            && string.Equals(Path.GetFullPath(executable), installed, StringComparison.OrdinalIgnoreCase)
            && string.Equals(productName, "unity", StringComparison.Ordinal)
            && string.Equals(companyName, "Unity Technologies", StringComparison.Ordinal);
    }

    private static int ChildProbe(string proof, string expectedStation, string expectedDesktop)
    {
        IntPtr station = Native.GetProcessWindowStation();
        string stationName = ObjectName(station);
        string desktopName = ObjectName(Native.GetThreadDesktop(Native.GetCurrentThreadId()));
        Require(stationName == expectedStation && stationName != "WinSta0" && !IsVisible(station), "Child did not enter the noninteractive window station.");
        Require(desktopName == expectedDesktop, "Child desktop binding differs from launcher.");
        bool inJob;
        Check(Native.IsProcessInJob(Native.GetCurrentProcess(), IntPtr.Zero, out inJob), "IsProcessInJob");
        Require(inJob, "Probe is not contained in a job.");
        // Test a real window only AFTER OS identity proves this station cannot
        // display UI or receive user input. Never activate a user's window.
        IntPtr window = Native.CreateWindowExW(0x08000000, "STATIC", "Noninteractive QA probe", 0x10000000,
            0, 0, 32, 32, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Check(window != IntPtr.Zero, "CreateWindowEx probe");
        bool windowVisible = Native.IsWindowVisible(window);
        Native.SetLastError(0);
        uint windowStyle = unchecked((uint)Native.GetWindowLongPtrW(window, -16).ToInt64());
        int windowStyleError = Marshal.GetLastWin32Error();
        IntPtr parent = Native.GetAncestor(window, 1);
        bool parentVisible = parent != IntPtr.Zero && Native.IsWindowVisible(parent);
        Native.SetLastError(0);
        uint parentStyle = parent == IntPtr.Zero ? 0 : unchecked((uint)Native.GetWindowLongPtrW(parent, -16).ToInt64());
        int parentStyleError = Marshal.GetLastWin32Error();
        Check(Native.DestroyWindow(window), "DestroyWindow probe");
        Native.MemoryStatus memory = ReadMemoryStatus();
        WriteNew(proof, "PASS_NONINTERACTIVE_PROBE\nstation=" + stationName + "\ndesktop=" + desktopName
            + "\nvisible=false\nwindowCreatedAndDestroyed=true\ninJob=true\nwindowVisible=" + windowVisible
            + "\nwindowStyle=" + windowStyle.ToString("X8") + "\nwindowStyleError=" + windowStyleError
            + "\nancestorPresent=" + (parent != IntPtr.Zero) + "\nancestorVisible=" + parentVisible
            + "\nancestorStyle=" + parentStyle.ToString("X8") + "\nancestorStyleError=" + parentStyleError
            + "\navailablePhysicalBytes="
            + memory.AvailablePhysical + "\navailableCommitBytes=" + memory.AvailablePageFile + "\n");
        return 0;
    }

    private sealed class IsolatedStation : IDisposable
    {
        private IntPtr station, desktop, job;
        internal string StationName, DesktopName;

        internal IsolatedStation()
        {
            IntPtr originalStation = Native.GetProcessWindowStation();
            IntPtr originalDesktop = Native.GetThreadDesktop(Native.GetCurrentThreadId());
            IntPtr descriptor = IntPtr.Zero;
            bool success = false;
            try
            {
                string sid = WindowsIdentity.GetCurrent().User.Value;
                uint descriptorLength;
                Check(Native.ConvertStringSecurityDescriptorToSecurityDescriptorW("D:P(A;;GA;;;SY)(A;;GA;;;" + sid + ")", 1, out descriptor, out descriptorLength), "Create owner-only ACL");
                var security = new Native.SecurityAttributes { Length = Marshal.SizeOf(typeof(Native.SecurityAttributes)), Descriptor = descriptor };
                // NULL requests an OS-generated noninteractive station name and
                // works without creating an account, service or requiring elevation.
                station = Native.CreateWindowStationW(null, 0, AllStationAccess, ref security);
                Check(station != IntPtr.Zero, "CreateWindowStation");
                StationName = ObjectName(station);
                Require(!string.Equals(StationName, "WinSta0", StringComparison.OrdinalIgnoreCase) && !IsVisible(station), "Refusing interactive station.");
                Check(Native.SetProcessWindowStation(station), "Set launcher station");
                DesktopName = "DungeonStoryQA_" + Guid.NewGuid().ToString("N");
                desktop = Native.CreateDesktopExW(DesktopName, null, IntPtr.Zero, 0, AllDesktopAccess, ref security, 4096, IntPtr.Zero);
                Check(desktop != IntPtr.Zero, "Create isolated desktop");
                job = Native.CreateJobObjectW(IntPtr.Zero, null);
                Check(job != IntPtr.Zero, "Create owned job");
                var limits = new Native.ExtendedLimit { Basic = new Native.BasicLimit { LimitFlags = 0x2000 } };
                SetJobInfo(job, 9, limits); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                SetJobInfo(job, 4, new Native.UiRestrictions { Flags = 0xff });
                success = true;
            }
            finally
            {
                bool restored = Native.SetProcessWindowStation(originalStation);
                bool threadRestored = Native.SetThreadDesktop(originalDesktop);
                if (descriptor != IntPtr.Zero) Native.LocalFree(descriptor);
                if (!success || !restored || !threadRestored) Dispose();
                Check(restored && threadRestored, "Restore launcher's original station/desktop");
            }
        }

        internal int Run(string executable, string[] arguments, string workingDirectory, int timeoutSeconds)
        {
            bool unityChild = arguments.Contains("-projectPath") || IsRenderedPlayer(arguments);
            if (unityChild) RequireMemoryHeadroom(ReadMemoryStatus(), starting: true);
            var startup = new Native.StartupInfo
            {
                Size = Marshal.SizeOf(typeof(Native.StartupInfo)), Desktop = StationName + "\\" + DesktopName,
                Flags = 0x81, ShowWindow = StartupWindowState(arguments) // never activates a window
            };
            Native.ProcessInformation process;
            var command = new StringBuilder(Quote(executable) + " " + string.Join(" ", arguments.Select(Quote)));
            Check(Native.CreateProcessW(executable, command, IntPtr.Zero, IntPtr.Zero, false,
                0x08000004 | 0x00004000, IntPtr.Zero, workingDirectory, ref startup, out process), "Create isolated suspended process");
            bool assigned = false;
            ulong minimumPhysical = ulong.MaxValue, minimumCommit = ulong.MaxValue;
            long lowPhysicalSinceMs = -1, longestLowPhysicalMs = 0;
            int lowPhysicalSamples = 0;
            try
            {
                Check(Native.AssignProcessToJobObject(job, process.Process), "Contain child before first instruction");
                assigned = true;
                Require(Native.ResumeThread(process.Thread) != uint.MaxValue, "Resume isolated child failed.");
                Console.WriteLine("ISOLATED_PROCESS pid=" + process.ProcessId + "; station=" + StationName + "; desktop=" + DesktopName);
                var timer = Stopwatch.StartNew();
                while (true)
                {
                    uint wait = Native.WaitForSingleObject(process.Process, 250);
                    if (wait == 0) break;
                    Require(wait == 258, "Child wait failed.");
                    Require(timer.Elapsed.TotalSeconds < timeoutSeconds, "Isolated child exceeded bounded execution time.");
                    if (unityChild)
                    {
                        Native.MemoryStatus memory = ReadMemoryStatus();
                        minimumPhysical = Math.Min(minimumPhysical, memory.AvailablePhysical);
                        minimumCommit = Math.Min(minimumCommit, memory.AvailablePageFile);
                        long nowMs = timer.ElapsedMilliseconds;
                        bool headroom = HasRuntimeMemoryHeadroom(memory.AvailablePhysical, nowMs, ref lowPhysicalSinceMs);
                        if (lowPhysicalSinceMs >= 0)
                        {
                            lowPhysicalSamples++;
                            longestLowPhysicalMs = Math.Max(longestLowPhysicalMs, nowMs - lowPhysicalSinceMs);
                        }
                        if (!headroom) RequireMemoryHeadroom(memory, starting: false);
                    }
                }
                uint code;
                Check(Native.GetExitCodeProcess(process.Process, out code), "Read child exit code");
                return unchecked((int)code);
            }
            catch
            {
                if (assigned) Native.TerminateJobObject(job, 1);
                else Native.TerminateProcess(process.Process, 1); // exact suspended child only
                Native.WaitForSingleObject(process.Process, 5000);
                throw;
            }
            finally
            {
                Native.ExtendedLimit observed;
                uint returned;
                if (unityChild && Native.QueryInformationJobObject(job, 9, out observed,
                        Marshal.SizeOf(typeof(Native.ExtendedLimit)), out returned))
                    WriteNew(Path.Combine(output, "owned-job-memory.txt"),
                        "peakJobPrivateCommitBytes=" + observed.PeakJobMemoryUsed.ToUInt64()
                        + "\npeakProcessPrivateCommitBytes=" + observed.PeakProcessMemoryUsed.ToUInt64()
                        + "\nminimumAvailablePhysicalBytes=" + (minimumPhysical == ulong.MaxValue ? "-1" : minimumPhysical.ToString())
                        + "\nminimumAvailableCommitBytes=" + (minimumCommit == ulong.MaxValue ? "-1" : minimumCommit.ToString())
                        + "\nlowPhysicalSamples=" + lowPhysicalSamples
                        + "\nlongestObservedLowPhysicalMilliseconds=" + longestLowPhysicalMs
                        + "\nruntimeLowPhysicalGraceMilliseconds=2000\nruntimeCriticalPhysicalBytes=536870912\n");
                Native.CloseHandle(process.Thread);
                Native.CloseHandle(process.Process);
            }
        }

        public void Dispose()
        {
            if (job != IntPtr.Zero) { Native.CloseHandle(job); job = IntPtr.Zero; }
            if (desktop != IntPtr.Zero) { Native.CloseDesktop(desktop); desktop = IntPtr.Zero; }
            if (station != IntPtr.Zero) { Native.CloseWindowStation(station); station = IntPtr.Zero; }
        }
    }

    private static void SetJobInfo<T>(IntPtr job, int kind, T value) where T : struct
    {
        int size = Marshal.SizeOf(typeof(T));
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try { Marshal.StructureToPtr(value, buffer, false); Check(Native.SetInformationJobObject(job, kind, buffer, (uint)size), "Set job restriction " + kind); }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    private static string ObjectName(IntPtr handle)
    {
        uint needed;
        var name = new StringBuilder(512);
        Check(Native.GetUserObjectInformationW(handle, 2, name, (uint)(name.Capacity * 2), out needed), "Read OS object identity");
        return name.ToString();
    }
    private static bool IsVisible(IntPtr station)
    {
        Native.UserFlags flags;
        uint needed;
        Check(Native.GetUserObjectFlags(station, 1, out flags, (uint)Marshal.SizeOf(typeof(Native.UserFlags)), out needed), "Read station visibility");
        return (flags.Flags & 1) != 0;
    }
    private static string FullPath(string path)
    {
        Require(Path.IsPathRooted(path), "Absolute path required.");
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        for (var cursor = new DirectoryInfo(Directory.Exists(full) ? full : Path.GetDirectoryName(full)); cursor != null; cursor = cursor.Parent)
            Require(!cursor.Exists || (cursor.Attributes & FileAttributes.ReparsePoint) == 0, "Reparse-point path rejected.");
        return full;
    }
    private static string Quote(string value)
    {
        Require(value != null && value.IndexOf('\0') < 0 && value.IndexOf('\n') < 0 && value.IndexOf('\r') < 0, "Invalid command argument.");
        var result = new StringBuilder("\"");
        int slashes = 0;
        foreach (char ch in value)
        {
            if (ch == '\\') { slashes++; continue; }
            if (ch == '"') result.Append('\\', slashes * 2 + 1).Append(ch);
            else result.Append('\\', slashes).Append(ch);
            slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }
    private static bool IsOwnedPlayEntry(string method)
    {
        return method == "R80ExtendedPlayModeVerifier.RequestProfilesForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestSoakForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestHistoryRecoveryForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestSaveProfileForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestTraitAnchorRecoveryForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestSkillAnchorRecoveryForBatch"
            || method == "TrainedNarrativeModelPlayModeVerifier.RequestForBatch"
            || IsFocusedRegressionPlayEntry(method)
            || method == "DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch"
            || method == "E09EnvironmentExposurePlayModeVerifier.RequestRun"
            || method == "UiUxAuditCapture.RequestForBatch"
            || method == "UiUxAuditCapture.RequestRemainingForBatch"
            || method == "ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch"
            || method == "GameWorldLineageDebugScenarios.RequestActualContainerForBatch"
            || method == "GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch"
            || method == "GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestActualContainerForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestDestinationlessForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestDeprivationForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestPrimitiveForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestRestockForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch"
            || method == "MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch"
            || method == "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch"
            || method == "NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch"
            || method == "V20CampaignDebugScenarios.RequestWim044IsolatedBatch"
            || method == "DungeonFullWorldRoundTripPlayModeFacade.RequestInjuredReturneeSaveRegression"
            || method == "DungeonFullWorldRoundTripPlayModeFacade.RequestExteriorDepartureExposureRegression"
            || method == "DungeonLiveNarrativeCampaignRunner.RequestSkillBlueprintHaulDiagnostics"
            || method == "DungeonLiveNarrativeCampaignRunner.RequestConstructionHaulDiagnostics"
            || method == "DungeonLiveNarrativeCampaignRunner.RequestSkillResearchDiagnostics"
            || method == "DungeonLiveNarrativeCampaignRunner.RequestSkillBattleDiagnostics"
            || method == "DungeonLiveNarrativeCampaignRunner.RequestCompletedCraftDeliveryDiagnostics"
            || method == "DungeonLiveNarrativeCampaignRunner.RequestOriginalSkillPendingDiagnostics"
            || method == "CaptivityWildlifeLifecyclePlayModeVerifier.RunTransportBatch"
            || method == "CaptivityWildlifeLifecyclePlayModeVerifier.RunBatch"
            || method == "CaptivityWildlifeLifecyclePlayModeVerifier.RunFeedColdResumeBatch"
            || method == "CaptivityWildlifeLifecyclePlayModeVerifier.RunHusbandryPendingColdResumeBatch"
            || method == "Wim029CompanionRoleOutcomePlayModeVerifier.RunBatch"
            || method == "Wim029CompanionRoleOutcomePlayModeVerifier.RunHaulBatch"
            || method == "InfrastructureCommandOutcomePlayModeFacade.RequestRunFromMenu"
            || method == "DefenseEngagementPlayModeVerifier.StartWim048Batch";
    }
    private static bool IsFocusedRegressionEditEntry(string method)
    {
        if (method == "DungeonStory.World.Editor.AuthoredCharacterRevisionImporter.Import") return true;
        if (method == "DungeonStory.World.Editor.AsepriteCharacterAuthoring.InstallContent") return true;
        if (method == "DungeonStory.World.Editor.WorldPropsAuthoring.InstallBatch") return true;
        if (method == "DungeonStory.World.Editor.AsepriteCharacterAuthoring.RepairImportedBindings") return true;
        if (method == "DungeonStory.World.Editor.AsepriteCharacterAuthoring.FitImportedCharacterScale") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyCharacterAppearance") return true;
        if (method == "DungeonStory.World.Editor.ThreadWaitProfileExport.RunForBatch") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyQuestTrapContracts") return true;
        if (method == "DungeonStory.World.Editor.HealthExpansionVerification.VerifyContracts") return true;
        if (method == "DungeonStory.World.Editor.HealthExpansionVerification.VerifyTransmission") return true;
        if (method == "DungeonStory.World.Editor.HealthExpansionVerification.VerifyOrgans") return true;
        if (method == "DungeonStory.World.Editor.HealthExpansionVerification.InstallContent") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyDemoStartContracts") return true;
        if (method == "DungeonStory.World.Editor.DemoUpgradeAuthoring.Install") return true;
        if (method == "DungeonStory.World.Editor.DemoUpgradeAuthoring.InstallStonework") return true;
        if (method == "DungeonStory.World.Editor.DemoFieldEquipmentAuthoring.Install") return true;
        if (method == "DungeonStory.World.Editor.WildlifeHuntingSuppliesAuthoring.Install") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyFieldWork") return true;
        if (method == "DungeonStory.World.Editor.AutonomousRaidAuthoring.Install") return true;
        if (method == "DungeonStory.World.Editor.StartingTerrainAuthoring.Install") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyDemoRun") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyAutonomousRaids") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyStartingTerrain") return true;
        if (method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyDiningCultureContracts") return true;
        if (method == "DungeonStory.World.Editor.WorldMapAuthoring.ConfigureForBatch") return true;
        if (method == "DungeonStory.World.Editor.WorldTravelContentAuthoring.SetupForBatch") return true;
        return method == "OperationalPlayerBuildBatch.RunForBatch"
            || method == GridBuildEntry
            || method == "DungeonStory.World.Editor.WorldOutfittingAssetSetup.ConfigureForBatch"
            || method == "DungeonStory.World.Editor.WorkPerformanceAssetSetup.GenerateForPilot"
            || method == "DungeonStory.World.Editor.WorldResidentAssetSetup.InstallRoleTrees"
            || method == "ContentIdentityProtection.AppendNewPublishedIdentities"
            || method == "DungeonStory.World.Editor.WorldAuthoringVerification.DefenseAssets"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.CreateAndVerify"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RepairSceneDefinition"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.ConfigurePlacementAndVerify"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyEnvironment"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.ConfigureNavigationAndVerify"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.ConfigureEnvironmentModulesAndVerify"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.VerifyPersistence"
            || method == "CharacterBubbleDebugScenarios.SynchronizeAndVerifyForBatch"
            || method == "EnvironmentalFieldDebugScenarios.SynchronizeFuelHeatAndVerifyForBatch"
            || method == "ScheduledDungeonSaveDebugScenarios.VerifyForBatch"
            || method == "CharacterAiPriorityCornerCaseDebugScenarios.VerifyFacilityCoverageForBatch"
            || method == "CharacterAiPriorityCornerCaseDebugScenarios.VerifyHierarchicalCandidateProgressForBatch"
            || method == "CharacterAiPriorityCornerCaseDebugScenarios.VerifyWorkScanRebuildForBatch"
            || method == "CustomerAiDebugScenarios.VerifyPrimitiveTravelDeadlineForBatch"
            || method == "GridPathCacheAccountingVerifier.RunSearchAllocationForBatch"
            || method == "HaulPlanConstructionSafetyDebugScenarios.RunSurvivalTransitReserveForBatch"
            || method == "BranchedProductionNetworkDebugScenarios.VerifyConsumerSupportForBatch"
            || method == "PhysicalItemDebugScenarios.VerifyManualWaterReadinessForBatch"
            || method == "PerformanceAuditBatch.RunFluidOwnerQueryForBatch"
            || method == "PerformanceAuditBatch.RunSpawnDiagnosisForBatch"
            || method == "PerformanceAuditBatch.RunFactionRelationshipForBatch"
            || method == "PerformanceAuditBatch.RunRoomWeatherForBatch"
            || method == "PerformanceAuditBatch.RunThermalContextForBatch"
            || method == "ServiceRoomContentAssetBuilder.RepairLodgingCapacityForBatch"
            || method == "ServiceRoomDebugScenarios.VerifyLodgingCapacityForBatch"
            || method == "StaffDiscontentDebugScenarios.VerifyExposureRetirementForBatch"
            || method == "R29StructureRemediationBatch.RunContracts"
            || method == "PerformanceOptimizationBatch.RunForBatch"
            || method == "PerformanceOptimizationBatch.RunGlobalCanonicalForBatch"
            || method == "PerformanceOptimizationBatch.RunHeritableQueryForBatch"
            || method == "PerformanceOptimizationBatch.RunQueryCostForBatch"
            || method == "PerformanceOptimizationBatch.RunRevisionKeysForBatch"
            || method == "PerformanceOptimizationBatch.RunPageMaterializationForBatch"
            || method == "PerformanceOptimizationBatch.RunSourceHashForBatch"
            || method == "OutcomePagePayloadVerificationBatch.RunForBatch"
            || method == "MemorySnapshotAnalysisBatch.RunInteropForBatch"
            || method == "EditorSpawnerLifetimeVerificationBatch.RunForBatch"
            || method == "V20ContentResolutionRecoveryDebugScenarios.RunPrioritizedEffectBoundaries"
            || method == "R26SoRemediationBatch.CapturePublicationCandidate"
            || method == "R26SoRemediationBatch.RunAll"
            || method == "V27CiEvidenceBatch.RunImpactEffectContracts"
            || method == "V27CiEvidenceBatch.RunImpactEffectDefinitionContracts"
            || method == "V27CiEvidenceBatch.RunImpactEffectRecoveryContracts"
            || method == "V27CiEvidenceBatch.RunImpactAcquiredTraitContracts"
            || method == "V27CiEvidenceBatch.RunImpactCoreContracts"
            || method == "V27CiEvidenceBatch.RunImpactCharacterContracts";
    }
    private static bool IsFocusedRegressionPlayEntry(string method)
    {
        return method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallSurvivalAndPlay" || method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallHealthAndPlay" || method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallPerformanceAndPlay" || method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallWorkAndPlay" || method == "V27CiEvidenceBatch.RunImpactWorldRestore"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestQuestPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestDemoStartPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestDemoRunPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestFieldWorkPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestSurfaceLife"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestLocalMapPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestAutonomousRaidPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestStartingTerrainPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestDiningCulturePlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestTrapTuningPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestCombatCompositionPlay"
            || method == "DungeonStory.World.Editor.GridEnvironmentPerformanceVerification.RequestPlay"
            || method == "MovementOwnershipDebugScenarios.RequestEnvironmentalShelterForBatch"
            || method == "PerformanceAuditBatch.RequestOptimizedAttributionForBatch"
            || method == "PerformanceAuditBatch.RequestMeasuredOptimizationForBatch"
            || method == "PerformanceAuditBatch.RequestExposureAttributionForBatch"
            || method == "ManagedMemoryAuditBatch.RequestForBatch"
            || method == "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch"
            || method == "MemoryAnalysisPackageInstallBatch.RequestForBatch"
            || method == "OutcomePagePayloadVerificationBatch.RequestRawMeasurementsForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch"
            || method == "MemorySnapshotAnalysisBatch.RequestCaptureForBatch"
            || method == "PerformanceAuditBatch.RequestForBatch"
            || method == "PerformanceAuditBatch.RequestSimulationForBatch"
            || method == "PerformanceAuditBatch.RequestAttributionForBatch"
            || method == "PersonaAdmissionDebugScenarios.RequestForBatch"
            || method == "V27CiEvidenceBatch.RunImpactCrops";
    }
    private static bool IsFocusedRegressionEntry(string method)
    {
        return IsFocusedRegressionEditEntry(method) || IsFocusedRegressionPlayEntry(method);
    }
    private static bool RequiresIsolatedPersistence(string method, string mode)
    {
        return mode != "edit" || IsFocusedRegressionEntry(method);
    }
    private static bool FullCaptureReportBindingIsValid(string mode, string configuredReport, string evidenceRoot)
    {
        return mode == "play" && string.Equals(configuredReport,
            Path.Combine(evidenceRoot, "captivity-wildlife-lifecycle-report.txt"), StringComparison.OrdinalIgnoreCase);
    }
    private static bool IsRenderedPlayer(string[] arguments)
    {
        return arguments.Contains("-performance-operational-world") || arguments.Contains("-gridRenderedBenchmark");
    }
    private static ushort StartupWindowState(string[] arguments)
    {
        // This is only used after binding to the noninteractive station. A
        // hidden Player can skip swap-chain rendering; show it without activation
        // inside that unreachable desktop. Editors/probes retain SW_HIDE.
        return IsRenderedPlayer(arguments) ? (ushort)4 : (ushort)0;
    }
    private static string[] BuildPlayerArguments(string method, string evidenceRoot, string mode, string startupProfile,
        bool forceDirectRendering = false, bool renderSmoke = false, int? jobWorkers = null, bool multithreadedRendering = false)
    {
        Require(!jobWorkers.HasValue || jobWorkers.Value >= 1 && jobWorkers.Value <= 128, "Invalid Player job worker count.");
        bool bodyTrial = method == GridBodyHealthyEntry || method == GridBodyInjuryEntry;
        bool residentTrial = method == GridResidentEntry || method == ResidentThreadTrace || method == GridDistressEntry || bodyTrial || method == GridDefenseEntry || method == DefenseThreadTrace;
        bool gridTrial = method == GridPlayerEntry || method == GridOffscreenEntry || residentTrial;
        Require(!jobWorkers.HasValue || gridTrial, "Job worker diagnostic requires a rendered grid Player entry.");
        Require(!multithreadedRendering || method == GridOffscreenEntry || residentTrial,
            "Render MT diagnostic requires an offscreen rendered grid Player entry.");
        Require((method == "DungeonGameplayPerformanceProbe.RunOperationalPlayer" || gridTrial) && mode == "player" && startupProfile == null,
            "Rendered Player requires its exact entry without Editor startup overrides.");
        if (gridTrial)
        {
            Require(!forceDirectRendering && !renderSmoke, "Grid benchmark requires the project rendering profile without direct-render or smoke diagnostics.");
            var gridArgs = new List<string> { "-screen-width", "2560", "-screen-height", "1440", "-screen-fullscreen", "0",
                "-gridRenderedBenchmark", "-logFile", Path.Combine(evidenceRoot, "unity.log") };
            // This desktop has no cursor. Windowed raw-input polling flushes an error to
            // disk on the main thread each frame. Keep the world camera and the project graphics API/threading settings.
            if (method == GridOffscreenEntry || residentTrial)
                gridArgs.AddRange(multithreadedRendering ? new[] { "-batchmode", "-force-gfx-mt" }
                    : new[] { "-batchmode" });
            if (method == GridOffscreenEntry) gridArgs.AddRange(new[] { "-gridOffscreenCamera", "-gridCrowdConstruction" });
            if (residentTrial) gridArgs.AddRange(new[] { "-gridOffscreenCamera", "-gridResidentRoutines" });
            if (method == ResidentThreadTrace) gridArgs.Add("-gridSpikeTrace");
            if (method == GridDistressEntry) gridArgs.Add("-gridFoodShortage");
            if (bodyTrial) gridArgs.Add("-gridResidentBody");
            if (method == GridBodyInjuryEntry) gridArgs.Add("-gridBodyInjury");
            if (method == GridDefenseEntry || method == DefenseThreadTrace) gridArgs.Add("-gridDefense");
            if (method == DefenseThreadTrace) gridArgs.Add("-gridSpikeTrace");
            if (jobWorkers.HasValue) gridArgs.AddRange(new[] { "-job-worker-count", jobWorkers.Value.ToString() });
            return gridArgs.ToArray();
        }
        Require(!forceDirectRendering || !renderSmoke, "Render smoke and thread diagnostics require separate runs.");
        string[] arguments = new[] { "-screen-width", "2560", "-screen-height", "1440", "-screen-fullscreen", "0",
            "-gameplay-performance-profile", "-performance-operational-world",
            "-performance-report", Path.Combine(evidenceRoot, "operational-player-report.json"),
            "-performance-screenshot", Path.Combine(evidenceRoot, "operational-player.png"),
            "-logFile", Path.Combine(evidenceRoot, "unity.log") };
        return forceDirectRendering ? arguments.Concat(new[] { "-force-gfx-direct" }).ToArray()
            : renderSmoke ? arguments.Concat(new[] { "-performance-render-smoke" }).ToArray() : arguments;
    }
    private static string[] BuildUnityArguments(string project, string method, string evidenceRoot, string mode, string startupProfile)
    {
        Require(method != "DungeonGameplayPerformanceProbe.RunOperationalPlayer" && method != GridPlayerEntry && method != GridOffscreenEntry && method != GridResidentEntry && method != ResidentThreadTrace && method != GridDistressEntry && method != GridBodyHealthyEntry && method != GridBodyInjuryEntry && method != GridDefenseEntry && method != DefenseThreadTrace, "Player entry cannot execute in the Editor.");
        Require(method != GridBuildEntry || (mode == "edit" && startupProfile == "serial-import-job1"),
            "Grid Player build requires serialized Editor startup in edit mode.");
        Require(method != "DungeonStory.World.Editor.WorldOutfittingAssetSetup.ConfigureForBatch" || mode == "edit",
            "Outfitting asset setup is an edit-only entry.");
        bool uiCapture = method == "UiUxAuditCapture.RequestForBatch" || method == "UiUxAuditCapture.RequestRemainingForBatch"
            || method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallSurvivalAndPlay" || method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallHealthAndPlay" || method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallPerformanceAndPlay" || method == "DungeonStory.World.Editor.WorldAuthoringVerification.InstallWorkAndPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestQuestPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestDemoStartPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestDemoRunPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestFieldWorkPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestSurfaceLife"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestLocalMapPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestAutonomousRaidPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestStartingTerrainPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestDiningCulturePlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestTrapTuningPlay"
            || method == "DungeonStory.World.Editor.GridSandboxVerification.RequestCombatCompositionPlay"
            || method == "DungeonStory.World.Editor.GridEnvironmentPerformanceVerification.RequestPlay";
        Require((method != "R80ExtendedPlayModeVerifier.RequestProfilesForBatch"
                && method != "R80ExtendedPlayModeVerifier.RequestSoakForBatch"
                && method != "R80ExtendedPlayModeVerifier.RequestHistoryRecoveryForBatch"
                && method != "R80ExtendedPlayModeVerifier.RequestSaveProfileForBatch"
                && method != "R80ExtendedPlayModeVerifier.RequestTraitAnchorRecoveryForBatch"
                && method != "R80ExtendedPlayModeVerifier.RequestSkillAnchorRecoveryForBatch") || mode == "play",
            "Extended R80 requires its exact play-mode entry.");
        Require(method != "TrainedNarrativeModelPlayModeVerifier.RequestForBatch" || mode == "play",
            "Trained model test requires its dedicated PlayMode entry.");
        Require(!uiCapture || mode == "play", "UI capture requires its dedicated isolated PlayMode entry.");
        Require(method != "V20CampaignDebugScenarios.RequestWim044IsolatedBatch" || mode == "play",
            "WIM044 requires its dedicated PlayMode entry.");
        Require(method != "ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch" || mode == "play",
            "Composition closure requires its dedicated PlayMode entry.");
        Require(method != "GameWorldLineageDebugScenarios.RequestActualContainerForBatch" || mode == "play",
            "Game-world lineage requires its dedicated PlayMode entry.");
        Require(method != "GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch" || mode == "play",
            "Character restore lifetime requires its dedicated PlayMode entry.");
        Require(method != "GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch" || mode == "play",
            "Restore outcome requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestActualContainerForBatch" || mode == "play",
            "Movement ownership requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestDestinationlessForBatch" || mode == "play",
            "Destinationless movement requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestDeprivationForBatch" || mode == "play",
            "Deprivation movement requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestPrimitiveForBatch" || mode == "play",
            "Primitive movement requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestRestockForBatch" || mode == "play",
            "Restock movement requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch" || mode == "play",
            "Medical transfer requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch" || mode == "play",
            "Work accident requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch" || mode == "play",
            "Faction reinforcement requires its dedicated PlayMode entry.");
        Require(method != "MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch" || mode == "play",
            "Skill targeting requires its dedicated PlayMode entry.");
        Require(method != "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch" || mode == "play",
            "Physical destructive drain requires its dedicated PlayMode entry.");
        Require(method != "NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch" || mode == "play",
            "Narrative context lifetime requires its dedicated PlayMode entry.");
        Require(!IsFocusedRegressionEditEntry(method) || mode == "edit",
            "Focused EditMode regression requires its dedicated edit-mode entry.");
        Require(!IsFocusedRegressionPlayEntry(method) || mode == "play",
            "Focused PlayMode regression requires its dedicated play-mode entry.");
        Require((method != "ArchitectureRefactorVerificationBatch.RunCore"
                && method != "ArchitectureRefactorVerificationBatch.RunCampaign"
                && method != "ArchitectureRefactorVerificationBatch.RunProductionBills"
                && method != "ArchitectureRefactorVerificationBatch.RunBuildings"
                && method != "ArchitectureRefactorVerificationBatch.RunDefense"
                && method != "ArchitectureRefactorVerificationBatch.RunBuildingVisual"
                && method != "ArchitectureRefactorVerificationBatch.RunCropPersistence"
                && method != "ArchitectureRefactorVerificationBatch.RunCharacterDefinitions"
                && method != "ArchitectureRefactorVerificationBatch.RunEquipmentEvolution"
                && method != "ArchitectureRefactorVerificationBatch.RunConsumablePolicies"
                && method != "ArchitectureRefactorVerificationBatch.RunConsumableExecution") || mode == "edit",
            "Architecture verification requires its dedicated edit-mode entry.");
        Require(startupProfile == null || startupProfile == "serial-import-job1", "Unknown startup resource profile.");
        if (startupProfile != null)
            Require((mode == "edit" && (method == "TrainedNarrativeModelPlayModeVerifier.CompileForBatch"
                || method == "FacilityShopPurchaseT01DebugScenarios.RunFromBatch"
                || method == "FacilityWishlistProcurementCausalProductionEntryDebugScenarios.RunT02FromBatch"
                || method == "EnvironmentCropProductionEntryDebugScenarios.RunCropCommandObserversFromBatch"
                || method == "EnvironmentCropProductionEntryDebugScenarios.RunCropAndFastingObserversFromBatch"
                || method == "ResearchWorkObserverDebugScenarios.RunFromBatch"
                || method == "RemainingPresentationObserverDebugScenarios.RunForBatch"
                || method == "MigratedProducerRunOffenseEntryE2EDebugScenarios.RunRelationshipObservationBatch"
                || method == "ObserverCompositionClosureDebugScenarios.RunForBatch"
                || method == "PilotInputExperienceProfileExporter.RunForBatch"
                || method == "ArchitectureRefactorVerificationBatch.RunCore"
                || method == "ArchitectureRefactorVerificationBatch.RunCampaign"
                || method == "ArchitectureRefactorVerificationBatch.RunProductionBills"
                || method == "ArchitectureRefactorVerificationBatch.RunBuildings"
                || method == "ArchitectureRefactorVerificationBatch.RunDefense"
                || method == "ArchitectureRefactorVerificationBatch.RunBuildingVisual"
                || method == "ArchitectureRefactorVerificationBatch.RunCropPersistence"
                || method == "ArchitectureRefactorVerificationBatch.RunCharacterDefinitions"
                || method == "ArchitectureRefactorVerificationBatch.RunEquipmentEvolution"
                || method == "ArchitectureRefactorVerificationBatch.RunConsumablePolicies"
                || method == "ArchitectureRefactorVerificationBatch.RunConsumableExecution"
                || method == "V25NarrativeInferenceDebugScenarios.RunSkillNarrativeEvidenceBatch"
                || method == "MigratedProducerEconomyServiceEntryE2EDebugScenarios.RunFacilityUseObserverBatch"
                || IsFocusedRegressionEditEntry(method)))
                || (mode == "play" && (method == "DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch"
                    || method == "TrainedNarrativeModelPlayModeVerifier.RequestForBatch"
                    || method == "R80ExtendedPlayModeVerifier.RequestProfilesForBatch"
                    || method == "R80ExtendedPlayModeVerifier.RequestSoakForBatch"
                    || method == "R80ExtendedPlayModeVerifier.RequestHistoryRecoveryForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestSaveProfileForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestTraitAnchorRecoveryForBatch"
            || method == "R80ExtendedPlayModeVerifier.RequestSkillAnchorRecoveryForBatch"
                    || method == "ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch"
                    || method == "GameWorldLineageDebugScenarios.RequestActualContainerForBatch"
                    || method == "GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch"
                    || method == "GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestActualContainerForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestDestinationlessForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestDeprivationForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestPrimitiveForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestRestockForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch"
                    || method == "MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch"
                    || method == "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch"
                    || method == "NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch"
                    || IsFocusedRegressionPlayEntry(method)
                    || method == "E09EnvironmentExposurePlayModeVerifier.RequestRun"
            || method == "UiUxAuditCapture.RequestForBatch"
                    || method == "UiUxAuditCapture.RequestRemainingForBatch")),
                "Serialized startup requires a dedicated supported edit or owned whole-world PlayMode entry.");
        var arguments = new System.Collections.Generic.List<string>
        {
            "-batchmode", "-nographics", "-projectPath", project, "-executeMethod", method,
            "-logFile", Path.Combine(evidenceRoot, "unity.log")
        };
        // Actual UI pixels require a graphics device. This exact entry still runs
        // inside the same noninteractive station/desktop, probe and restricted job.
        if (uiCapture)
        {
            arguments.Remove("-nographics");
            arguments.AddRange(new[] { "-force-d3d11", "-screen-width", "1920", "-screen-height", "1080" });
        }
        if (method == "DefenseEngagementPlayModeVerifier.StartWim048Batch")
        {
            arguments.Add("-wim048Report");
            arguments.Add(Path.Combine(evidenceRoot, "resident-evacuation-ui02-report.txt"));
            arguments.Add("-wim048Exit");
        }
        if (method == "OperationalPlayerBuildBatch.RunForBatch" || method == GridBuildEntry
            || method == "DungeonStory.World.Editor.WorldOutfittingAssetSetup.ConfigureForBatch")
            arguments.AddRange(new[] { "-buildTarget", "Win64" });
        if (mode == "edit") arguments.Add("-quit");
        if (startupProfile != null)
            // Job threads and import processes have separate limits. PlayMode
            // can request import workers even after an in-process initial refresh.
            arguments.AddRange(new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" });
        return arguments.ToArray();
    }
    private static int SelfTest()
    {
        Require(IsFocusedRegressionEditEntry("DungeonStory.World.Editor.WorldOutfittingAssetSetup.ConfigureForBatch") &&
            !IsFocusedRegressionPlayEntry("DungeonStory.World.Editor.WorldOutfittingAssetSetup.ConfigureForBatch"),
            "Outfitting setup must remain an exact edit-only entry.");
        string apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
        string hubCli = Path.Combine(apps, "UnityTechnologies.UnityHub_3.22.5.65535_x64__2vrhnee42bhxm", "app", "resources", "unity.exe");
        Require(IsPackagedHubCli(hubCli), "Packaged Hub CLI was mistaken for an Editor.");
        Require(!IsPackagedHubCli(Path.Combine(apps, "UnityTechnologies.UnityHub_3.22.5.65535_x64__2vrhnee42bhxm", "app", "Editor", "Unity.exe")),
            "Editor inside a Hub package was ignored.");
        Require(!IsPackagedHubCli(@"C:\Unity\6000.3.28f1\Editor\Unity.exe")
            && !IsPackagedHubCli(@"C:\tools\unity.exe") && !IsPackagedHubCli(null),
            "An Editor or unidentified Unity process was ignored.");
        string cli = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unity", "bin", "unity.exe");
        Require(IsStandaloneUnityCli(cli, "unity", "Unity Technologies"), "Standalone CLI auth broker was mistaken for an Editor.");
        Require(!IsStandaloneUnityCli(cli, "Unity Editor", "Unity Technologies")
            && !IsStandaloneUnityCli(cli, "unity", "Unknown")
            && !IsStandaloneUnityCli(@"C:\Unity\Editor\Unity.exe", "unity", "Unity Technologies"),
            "An Editor or unrecognized executable was ignored as the standalone CLI.");
        const string playerEntry = "DungeonGameplayPerformanceProbe.RunOperationalPlayer";
        string[] gridPlayerArguments = BuildPlayerArguments(GridPlayerEntry, @"C:\qa", "player", null);
        Require(BuildPlayerArguments(GridDefenseEntry, @"C:\qa", "player", null, false, false, null, true).SequenceEqual(
            BuildPlayerArguments(GridDefenseEntry, @"C:\qa", "player", null)
                .SelectMany(a => a == "-batchmode" ? new[] { a, "-force-gfx-mt" } : new[] { a })),
            "Render MT diagnostic must preserve the workload and change only rendering threading.");
        bool rejectedUnsupportedMt = false;
        try { BuildPlayerArguments(GridPlayerEntry, @"C:\qa", "player", null, false, false, null, true); }
        catch (InvalidOperationException) { rejectedUnsupportedMt = true; }
        Require(rejectedUnsupportedMt, "An unsupported MT diagnostic must fail instead of reporting a mode it did not apply.");
        Require(BuildPlayerArguments(GridDefenseEntry, @"C:\qa", "player", null, false, false, 4).SequenceEqual(
            BuildPlayerArguments(GridDefenseEntry, @"C:\qa", "player", null).Concat(new[] { "-job-worker-count", "4" })),
            "Worker diagnostic must preserve the rendered defense workload and isolation arguments.");
        Require(!gridPlayerArguments.Contains("-force-d3d11") && !gridPlayerArguments.Contains("-force-gfx-mt") &&
            !gridPlayerArguments.Contains("-force-gfx-jobs") && !gridPlayerArguments.Contains("-force-gfx-direct"),
            "Default grid Player must preserve project graphics API and rendering threading settings.");
        var offscreenArgs = gridPlayerArguments.Concat(new[] { "-batchmode" });
        Require(BuildPlayerArguments(GridOffscreenEntry, @"C:\qa", "player", null)
            .SequenceEqual(offscreenArgs.Concat(new[] { "-gridOffscreenCamera", "-gridCrowdConstruction" })),
            "Offscreen grid arguments must preserve the QHD camera profile.");
        Require(BuildPlayerArguments(GridDistressEntry, @"C:\qa", "player", null)
            .SequenceEqual(offscreenArgs.Concat(new[] { "-gridOffscreenCamera", "-gridResidentRoutines", "-gridFoodShortage" })),
            "Food shortage benchmark must use the isolated resident Player.");
        Require(BuildPlayerArguments(GridResidentEntry, @"C:\qa", "player", null)
            .SequenceEqual(offscreenArgs.Concat(new[] { "-gridOffscreenCamera", "-gridResidentRoutines" })),
            "Resident benchmark must render the isolated QHD world camera.");
        Require(BuildPlayerArguments(ResidentThreadTrace, @"C:\qa", "player", null).SequenceEqual(
            BuildPlayerArguments(GridResidentEntry, @"C:\qa", "player", null).Concat(new[] { "-gridSpikeTrace" })), "Frame tracing must preserve the resident workload.");
        var bodyControl = BuildPlayerArguments(GridBodyHealthyEntry, @"C:\qa", "player", null);
        Require(BuildPlayerArguments(GridDefenseEntry, @"C:\qa", "player", null).SequenceEqual(
            BuildPlayerArguments(GridResidentEntry, @"C:\qa", "player", null).Concat(new[] { "-gridDefense" })),
            "Defense must retain the full resident workload and rendered QHD world.");
        Require(BuildPlayerArguments(DefenseThreadTrace, @"C:\qa", "player", null).SequenceEqual(
            BuildPlayerArguments(GridDefenseEntry, @"C:\qa", "player", null).Concat(new[] { "-gridSpikeTrace" })),
            "Defense frame tracing must preserve the full defense workload.");
        Require(bodyControl.SequenceEqual(BuildPlayerArguments(GridResidentEntry, @"C:\qa", "player", null).Concat(new[] { "-gridResidentBody" })) &&
            BuildPlayerArguments(GridBodyInjuryEntry, @"C:\qa", "player", null).SequenceEqual(bodyControl.Concat(new[] { "-gridBodyInjury" })),
            "Injury and control must share the isolated resident workload and QHD camera.");
        Require(gridPlayerArguments.SequenceEqual(new[] { "-screen-width", "2560", "-screen-height", "1440",
            "-screen-fullscreen", "0", "-gridRenderedBenchmark", "-logFile", @"C:\qa\unity.log" })
            && IsRenderedPlayer(gridPlayerArguments) && StartupWindowState(gridPlayerArguments) == 4,
            "Grid Player requires its isolated QHD rendering profile.");
        Require(IsFocusedRegressionEditEntry(GridBuildEntry) && !IsFocusedRegressionPlayEntry(GridBuildEntry)
            && BuildUnityArguments(@"C:\qa", GridBuildEntry, @"C:\qa", "edit", "serial-import-job1").Contains("Win64"),
            "Grid Player builder guard failed.");
        string[] playerArguments = BuildPlayerArguments(playerEntry, @"C:\qa", "player", null);
        Require(StartupWindowState(playerArguments) == 4 && StartupWindowState(new[] { "--child-probe" }) == 0
            && StartupWindowState(new[] { "-projectPath", "C:\\qa" }) == 0, "Noninteractive no-activation startup policy failed.");
        Require(!playerArguments.Contains("-force-d3d11") && !playerArguments.Contains("-force-d3d11-bitblt-model") && playerArguments.Contains("2560") && playerArguments.Contains("1440")
            && !playerArguments.Contains("-batchmode") && !playerArguments.Contains("-nographics"), "Rendered Player graphics arguments failed.");
        Require(!playerArguments.Contains("-force-gfx-direct")
            && BuildPlayerArguments(playerEntry, @"C:\qa", "player", null, true)
                .SequenceEqual(playerArguments.Concat(new[] { "-force-gfx-direct" })),
            "Direct rendering diagnostic must change only the explicit graphics-thread argument.");
        Require(!playerArguments.Contains("-performance-render-smoke")
            && BuildPlayerArguments(playerEntry, @"C:\qa", "player", null, false, true)
                .SequenceEqual(playerArguments.Concat(new[] { "-performance-render-smoke" })),
            "Render smoke must retain the normal isolated Player arguments.");
        bool combinedRenderingRejected = false;
        try { BuildPlayerArguments(playerEntry, @"C:\qa", "player", null, true, true); }
        catch (InvalidOperationException) { combinedRenderingRejected = true; }
        Require(combinedRenderingRejected, "Combined rendering experiments were accepted.");
        foreach (string[] invalid in new[] { new[] { playerEntry, "edit", (string)null },
            new[] { playerEntry + "Unexpected", "player", (string)null }, new[] { playerEntry, "player", "serial-import-job1" } })
        {
            bool playerRejected = false;
            try { BuildPlayerArguments(invalid[0], @"C:\qa", invalid[1], invalid[2]); }
            catch (InvalidOperationException) { playerRejected = true; }
            Require(playerRejected, "Invalid rendered Player entry was accepted.");
        }
        Require(IsFocusedRegressionEditEntry("OperationalPlayerBuildBatch.RunForBatch")
            && !IsFocusedRegressionPlayEntry("OperationalPlayerBuildBatch.RunForBatch")
            && BuildUnityArguments(@"C:\qa", "OperationalPlayerBuildBatch.RunForBatch", @"C:\qa", "edit", "serial-import-job1").Contains("Win64"),
            "Release Player builder guard failed.");
        const string gridEdit = "DungeonStory.World.Editor.GridSandboxVerification.CreateAndVerify";
        const string gridPlacement = "DungeonStory.World.Editor.GridSandboxVerification.ConfigurePlacementAndVerify";
        const string gridEnvironment = "DungeonStory.World.Editor.GridSandboxVerification.VerifyEnvironment";
        const string gridNavigation = "DungeonStory.World.Editor.GridSandboxVerification.ConfigureNavigationAndVerify";
        const string gridEnvironmentProfile = "DungeonStory.World.Editor.GridEnvironmentPerformanceVerification.RequestPlay";
        Require(IsFocusedRegressionPlayEntry(gridEnvironmentProfile) && !IsFocusedRegressionEditEntry(gridEnvironmentProfile)
            && !IsFocusedRegressionEntry(gridEnvironmentProfile + "Unexpected"), "Environment profile requires its exact Play entry.");
        const string gridPersistence = "DungeonStory.World.Editor.GridSandboxVerification.VerifyPersistence";
        Require(IsFocusedRegressionEditEntry(gridPersistence) && !IsFocusedRegressionPlayEntry(gridPersistence)
            && !IsFocusedRegressionEntry(gridPersistence + "Unexpected"), "Grid persistence must use its exact Edit entry.");
        const string gridModules = "DungeonStory.World.Editor.GridSandboxVerification.ConfigureEnvironmentModulesAndVerify";
        Require(IsFocusedRegressionEditEntry(gridModules) && !IsFocusedRegressionPlayEntry(gridModules)
            && !IsFocusedRegressionEditEntry(gridModules + "Unexpected"), "Environment module entry must be exact and edit-only.");
        Require(IsFocusedRegressionEditEntry(gridNavigation) && !IsFocusedRegressionPlayEntry(gridNavigation)
            && !IsFocusedRegressionEditEntry(gridNavigation + "Unexpected"), "Grid navigation entry must be exact and edit-only.");
        Require(IsFocusedRegressionEditEntry(gridEnvironment) && !IsFocusedRegressionPlayEntry(gridEnvironment)
            && !IsFocusedRegressionEditEntry(gridEnvironment + "Unexpected"), "Grid environment entry must be exact and edit-only.");
        Require(IsFocusedRegressionEditEntry(gridPlacement) && !IsFocusedRegressionPlayEntry(gridPlacement)
            && !IsFocusedRegressionEditEntry(gridPlacement + "Unexpected"), "Grid placement entry must be exact and edit-only.");
        const string gridPlay = "DungeonStory.World.Editor.GridSandboxVerification.RequestPlay";
        Require(IsFocusedRegressionEditEntry(gridEdit) && !IsFocusedRegressionEditEntry(gridEdit + "Unexpected")
            && !IsFocusedRegressionPlayEntry(gridEdit), "Grid authoring entry must be exact and edit-only.");
        Require(IsFocusedRegressionPlayEntry(gridPlay) && IsOwnedPlayEntry(gridPlay)
            && !IsFocusedRegressionPlayEntry(gridPlay + "Unexpected") && !IsFocusedRegressionEditEntry(gridPlay),
            "Grid Play entry must be exact and owned.");
        var gridArgs = BuildUnityArguments(@"C:\qa", gridPlay, @"C:\qa", "play", "serial-import-job1");
        Require(gridArgs.Contains("-force-d3d11") && !gridArgs.Contains("-nographics") && !gridArgs.Contains("-quit"),
            "Grid Play must use isolated graphics and own its completion.");
        const string uiEntry = "UiUxAuditCapture.RequestForBatch";
        Require(IsOwnedPlayEntry(uiEntry) && !IsOwnedPlayEntry(uiEntry + "Unexpected"), "UI capture entry guard failed.");
        Require(IsFocusedRegressionEditEntry("ScheduledDungeonSaveDebugScenarios.VerifyForBatch")
            && !IsFocusedRegressionPlayEntry("ScheduledDungeonSaveDebugScenarios.VerifyForBatch")
            && BuildUnityArguments(@"C:\qa", "ScheduledDungeonSaveDebugScenarios.VerifyForBatch", @"C:\qa", "edit", "serial-import-job1").Contains("-job-worker-count"),
            "Scheduled save regression must retain the isolated serialized edit profile.");
        foreach (string entry in new[] { "ServiceRoomContentAssetBuilder.RepairLodgingCapacityForBatch", "ServiceRoomDebugScenarios.VerifyLodgingCapacityForBatch", "StaffDiscontentDebugScenarios.VerifyExposureRetirementForBatch", "CharacterAiPriorityCornerCaseDebugScenarios.VerifyFacilityCoverageForBatch", "CharacterAiPriorityCornerCaseDebugScenarios.VerifyHierarchicalCandidateProgressForBatch", "CharacterAiPriorityCornerCaseDebugScenarios.VerifyWorkScanRebuildForBatch", "CustomerAiDebugScenarios.VerifyPrimitiveTravelDeadlineForBatch", "GridPathCacheAccountingVerifier.RunSearchAllocationForBatch", "HaulPlanConstructionSafetyDebugScenarios.RunSurvivalTransitReserveForBatch", "BranchedProductionNetworkDebugScenarios.VerifyConsumerSupportForBatch", "PhysicalItemDebugScenarios.VerifyManualWaterReadinessForBatch", "PerformanceAuditBatch.RunThermalContextForBatch", "PerformanceAuditBatch.RunRoomWeatherForBatch", "PerformanceAuditBatch.RunFactionRelationshipForBatch", "PerformanceAuditBatch.RunSpawnDiagnosisForBatch", "PerformanceAuditBatch.RunFluidOwnerQueryForBatch" })
            Require(IsFocusedRegressionEditEntry(entry) && !IsFocusedRegressionPlayEntry(entry)
                && !IsFocusedRegressionEditEntry(entry + "Unexpected")
                && BuildUnityArguments(@"C:\qa", entry, @"C:\qa", "edit", "serial-import-job1").Contains("-job-worker-count"),
                "Focused fixture regression requires the isolated serialized edit profile.");
        string[] uiArguments = BuildUnityArguments("C:\\project", uiEntry, "C:\\project\\Artifacts\\QA\\ui", "play", "serial-import-job1");
        Require(uiArguments.Contains("-batchmode") && uiArguments.Contains("-force-d3d11")
            && !uiArguments.Contains("-nographics") && !uiArguments.Contains("-quit"), "UI capture graphics profile failed.");
        bool uiWrongModeRejected = false;
        try { BuildUnityArguments("C:\\project", uiEntry, "C:\\project\\Artifacts\\QA\\ui", "edit", null); }
        catch (InvalidOperationException) { uiWrongModeRejected = true; }
        Require(uiWrongModeRejected, "UI capture accepted edit mode.");
        const string uiRemaining = "UiUxAuditCapture.RequestRemainingForBatch";
        Require(IsOwnedPlayEntry(uiRemaining) && !IsOwnedPlayEntry(uiRemaining + "Unexpected"), "UI remaining entry guard failed.");
        string[] remainingArguments = BuildUnityArguments("C:\\project", uiRemaining, "C:\\project\\Artifacts\\QA\\ui", "play", "serial-import-job1");
        Require(remainingArguments.Contains("-force-d3d11") && !remainingArguments.Contains("-nographics"), "UI remaining graphics profile failed.");
        Require(Quote("") == "\"\"", "Empty argument quoting failed.");
        Require(Quote("a b") == "\"a b\"", "Space quoting failed.");
        Require(Quote("x\\") == "\"x\\\\\"", "Trailing slash quoting failed.");
        Require(Quote("x\"y") == "\"x\\\"y\"", "Embedded quote escaping failed.");
        bool rejected = false;
        try { Quote("bad\nargument"); } catch (InvalidOperationException) { rejected = true; }
        Require(rejected, "Control argument accepted.");
        Require(IsOwnedPlayEntry("DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch"), "Whole-world PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("V20CampaignDebugScenarios.RequestWim044IsolatedBatch"), "WIM044 PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("V20CampaignDebugScenarios.RequestWim044IsolatedBatchUnexpected"), "Prefixed WIM044 entry accepted.");
        Require(IsOwnedPlayEntry("Wim029CompanionRoleOutcomePlayModeVerifier.RunBatch"), "Companion PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("Wim029CompanionRoleOutcomePlayModeVerifier.RunHaulBatch"), "Haul PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("E09EnvironmentExposurePlayModeVerifier.RequestRun"), "E09 focused entry rejected.");
        Require(!IsOwnedPlayEntry("E09EnvironmentExposurePlayModeVerifier.RequestRunUnexpected"), "Prefixed E09 entry accepted.");
        Require(!IsOwnedPlayEntry(null), "Missing PlayMode entry accepted.");
        Require(!IsOwnedPlayEntry("UnknownVerifier.RunHaulBatch"), "Foreign PlayMode entry accepted.");
        Require(IsOwnedPlayEntry("ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch"), "Composition PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatchUnexpected"), "Prefixed composition entry accepted.");
        foreach (string extended in new[] { "R80ExtendedPlayModeVerifier.RequestProfilesForBatch", "R80ExtendedPlayModeVerifier.RequestSoakForBatch", "R80ExtendedPlayModeVerifier.RequestHistoryRecoveryForBatch", "R80ExtendedPlayModeVerifier.RequestSaveProfileForBatch", "R80ExtendedPlayModeVerifier.RequestTraitAnchorRecoveryForBatch", "R80ExtendedPlayModeVerifier.RequestSkillAnchorRecoveryForBatch" })
        {
            Require(IsOwnedPlayEntry(extended) && !IsOwnedPlayEntry(extended + "Unexpected"), "Exact extended R80 entry guard failed.");
            Require(!BuildUnityArguments("C:\\qa", extended, "C:\\qa", "play", "serial-import-job1").Contains("-quit"), "Extended R80 lost owned Play lifetime.");
            bool extendedRejected = false;
            try { BuildUnityArguments("C:\\qa", extended, "C:\\qa", "edit", null); }
            catch (InvalidOperationException) { extendedRejected = true; }
            Require(extendedRejected, "Extended R80 accepted edit mode.");
        }
        Require(IsOwnedPlayEntry("TrainedNarrativeModelPlayModeVerifier.RequestForBatch"), "Trained model PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("TrainedNarrativeModelPlayModeVerifier.RequestForBatchUnexpected"), "Prefixed trained model entry accepted.");
        Require(IsOwnedPlayEntry("GameWorldLineageDebugScenarios.RequestActualContainerForBatch"), "Game-world lineage PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch"), "Character restore lifetime PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch"), "Restore outcome PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestActualContainerForBatch"), "Movement ownership PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestDestinationlessForBatch"), "Destinationless movement PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestDeprivationForBatch"), "Deprivation movement PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestPrimitiveForBatch"), "Primitive movement PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestRestockForBatch"), "Restock movement PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch"), "Medical transfer PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestMedicalTransferForBatchUnexpected"), "Prefixed medical transfer entry accepted.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch"), "Work accident PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestWorkAccidentForBatchUnexpected"), "Prefixed work accident entry accepted.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch"), "Faction reinforcement PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatchUnexpected"), "Prefixed faction reinforcement entry accepted.");
        Require(IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch"), "Skill targeting PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestSkillTargetingForBatchUnexpected"), "Prefixed skill targeting entry accepted.");
        Require(IsOwnedPlayEntry("PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch"), "Physical destructive-drain PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatchUnexpected"), "Prefixed physical destructive-drain entry accepted.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestRestockForBatchUnexpected"), "Prefixed restock movement entry accepted.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestDestinationlessForBatchUnexpected"), "Prefixed destinationless movement entry accepted.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestDeprivationForBatchUnexpected"), "Prefixed deprivation movement entry accepted.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestPrimitiveForBatchUnexpected"), "Prefixed primitive movement entry accepted.");
        Require(!IsOwnedPlayEntry("GameWorldLineageDebugScenarios.RequestActualContainerForBatchUnexpected"), "Prefixed game-world lineage entry accepted.");
        Require(!IsOwnedPlayEntry("GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatchUnexpected"), "Prefixed character restore lifetime entry accepted.");
        Require(!IsOwnedPlayEntry("GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatchUnexpected"), "Prefixed restore outcome entry accepted.");
        Require(!IsOwnedPlayEntry("MovementOwnershipDebugScenarios.RequestActualContainerForBatchUnexpected"), "Prefixed movement ownership entry accepted.");
        Require(IsOwnedPlayEntry("NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch"), "Narrative context lifetime PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatchUnexpected"), "Prefixed narrative context lifetime entry accepted.");
        Require(!IsOwnedPlayEntry("Wim029CompanionRoleOutcomePlayModeVerifier.RunHaulBatchUnexpected"), "Prefixed PlayMode entry accepted.");
        Require(IsOwnedPlayEntry("V27CiEvidenceBatch.RunImpactWorldRestore"), "Impact world PlayMode entry rejected.");
        Require(IsOwnedPlayEntry("V27CiEvidenceBatch.RunImpactCrops"), "Impact crop PlayMode entry rejected.");
        Require(!IsOwnedPlayEntry("V27CiEvidenceBatch.RunImpactWorldRestoreUnexpected"), "Prefixed impact world entry accepted.");
        Require(!IsOwnedPlayEntry("V27CiEvidenceBatch.RunImpactCropsUnexpected"), "Prefixed impact crop entry accepted.");
        Require(IsFocusedRegressionEntry("V20ContentResolutionRecoveryDebugScenarios.RunPrioritizedEffectBoundaries"),
            "Prioritized effect boundary was not recognized as a focused regression.");
        Require(IsFocusedRegressionEntry("V27CiEvidenceBatch.RunImpactCoreContracts"),
            "V27 impact entry was not recognized as a focused regression.");
        Require(IsFocusedRegressionEditEntry("PerformanceOptimizationBatch.RunForBatch"),
            "Optimization edit entry rejected.");
        Require(!IsFocusedRegressionEntry("PerformanceOptimizationBatch.RunForBatchUnexpected"),
            "Prefixed optimization entry accepted.");
        Require(RequiresIsolatedPersistence("PerformanceOptimizationBatch.RunForBatch", "edit"),
            "Optimization entry lost isolated persistence.");
        Require(IsFocusedRegressionEditEntry("PerformanceOptimizationBatch.RunGlobalCanonicalForBatch")
            && RequiresIsolatedPersistence("PerformanceOptimizationBatch.RunGlobalCanonicalForBatch", "edit"),
            "Canonical query entry lost its isolated edit contract.");
        Require(!IsFocusedRegressionEntry("PerformanceOptimizationBatch.RunGlobalCanonicalForBatchUnexpected"),
            "Prefixed canonical query entry accepted.");
        Require(IsFocusedRegressionEditEntry("PerformanceOptimizationBatch.RunHeritableQueryForBatch")
            && RequiresIsolatedPersistence("PerformanceOptimizationBatch.RunHeritableQueryForBatch", "edit"),
            "Hereditary query entry lost its isolated edit contract.");
        Require(!IsFocusedRegressionEntry("PerformanceOptimizationBatch.RunHeritableQueryForBatchUnexpected"),
            "Prefixed hereditary query entry accepted.");
        Require(IsFocusedRegressionEditEntry("PerformanceOptimizationBatch.RunQueryCostForBatch")
            && RequiresIsolatedPersistence("PerformanceOptimizationBatch.RunQueryCostForBatch", "edit"),
            "Query cost entry lost its isolated edit contract.");
        Require(!IsFocusedRegressionEntry("PerformanceOptimizationBatch.RunQueryCostForBatchUnexpected"),
            "Prefixed query cost entry accepted.");
        Require(IsFocusedRegressionEditEntry("PerformanceOptimizationBatch.RunRevisionKeysForBatch")
            && RequiresIsolatedPersistence("PerformanceOptimizationBatch.RunRevisionKeysForBatch", "edit"),
            "Revision key entry lost its isolated edit contract.");
        Require(!IsFocusedRegressionEntry("PerformanceOptimizationBatch.RunRevisionKeysForBatchUnexpected"),
            "Prefixed revision key entry accepted.");
        Require(IsFocusedRegressionEditEntry("PerformanceOptimizationBatch.RunPageMaterializationForBatch")
            && RequiresIsolatedPersistence("PerformanceOptimizationBatch.RunPageMaterializationForBatch", "edit"),
            "Page materialization entry lost its isolated edit contract.");
        Require(!IsFocusedRegressionEntry("PerformanceOptimizationBatch.RunPageMaterializationForBatchUnexpected"),
            "Prefixed page materialization entry accepted.");
        Require(IsFocusedRegressionEditEntry("PerformanceOptimizationBatch.RunSourceHashForBatch")
            && RequiresIsolatedPersistence("PerformanceOptimizationBatch.RunSourceHashForBatch", "edit"),
            "Source hash entry lost its isolated edit contract.");
        Require(!IsFocusedRegressionEntry("PerformanceOptimizationBatch.RunSourceHashForBatchUnexpected"),
            "Prefixed source hash entry accepted.");
        const string outcomePagePayloadEntry = "OutcomePagePayloadVerificationBatch.RunForBatch";
        Require(IsFocusedRegressionEditEntry(outcomePagePayloadEntry) && !IsFocusedRegressionPlayEntry(outcomePagePayloadEntry)
            && !IsOwnedPlayEntry(outcomePagePayloadEntry) && RequiresIsolatedPersistence(outcomePagePayloadEntry, "edit"),
            "Outcome page payload verification lost its owned isolated EditMode contract.");
        Require(!IsFocusedRegressionEntry(outcomePagePayloadEntry + "Unexpected")
            && !IsOwnedPlayEntry(outcomePagePayloadEntry + "Unexpected"),
            "Prefixed outcome page payload verification entry accepted.");
        const string outcomePageRawEntry = "OutcomePagePayloadVerificationBatch.RequestRawMeasurementsForBatch";
        Require(IsFocusedRegressionPlayEntry(outcomePageRawEntry) && IsOwnedPlayEntry(outcomePageRawEntry)
            && RequiresIsolatedPersistence(outcomePageRawEntry, "play") && !IsFocusedRegressionEditEntry(outcomePageRawEntry),
            "Outcome page raw measurements lost their owned isolated no-quit contract.");
        Require(!IsFocusedRegressionEntry(outcomePageRawEntry + "Unexpected")
            && !IsOwnedPlayEntry(outcomePageRawEntry + "Unexpected"),
            "Prefixed outcome page raw measurement entry accepted.");
        Require(IsFocusedRegressionPlayEntry("PerformanceAuditBatch.RequestOptimizedAttributionForBatch"),
            "Optimization PlayMode entry rejected.");
        Require(!IsFocusedRegressionEntry("PerformanceAuditBatch.RequestOptimizedAttributionForBatchUnexpected"),
            "Prefixed optimization PlayMode entry accepted.");
        Require(IsFocusedRegressionPlayEntry("PerformanceAuditBatch.RequestMeasuredOptimizationForBatch"),
            "Measured optimization PlayMode entry rejected.");
        Require(!IsFocusedRegressionEntry("PerformanceAuditBatch.RequestMeasuredOptimizationForBatchUnexpected"),
            "Prefixed measured optimization entry accepted.");
        Require(IsFocusedRegressionPlayEntry("PerformanceAuditBatch.RequestExposureAttributionForBatch"),
            "Exposure attribution PlayMode entry rejected.");
        Require(!IsFocusedRegressionEntry("PerformanceAuditBatch.RequestExposureAttributionForBatchUnexpected"),
            "Prefixed exposure attribution entry accepted.");
        Require(!IsFocusedRegressionEditEntry("PerformanceAuditBatch.RequestExposureAttributionForBatch"),
            "Exposure attribution accepted as EditMode.");
        const string managedMemoryEntry = "ManagedMemoryAuditBatch.RequestForBatch";
        Require(IsFocusedRegressionPlayEntry(managedMemoryEntry) && IsOwnedPlayEntry(managedMemoryEntry)
            && RequiresIsolatedPersistence(managedMemoryEntry, "play"),
            "Managed memory audit lost its owned isolated PlayMode contract.");
        Require(!IsFocusedRegressionEditEntry(managedMemoryEntry),
            "Managed memory audit accepted as EditMode.");
        Require(!IsFocusedRegressionEntry(managedMemoryEntry + "Unexpected")
            && !IsOwnedPlayEntry(managedMemoryEntry + "Unexpected"),
            "Prefixed managed memory audit entry accepted.");
        const string memoryAnalysisPackageEntry = "MemoryAnalysisPackageInstallBatch.RequestForBatch";
        Require(IsFocusedRegressionPlayEntry(memoryAnalysisPackageEntry) && IsOwnedPlayEntry(memoryAnalysisPackageEntry)
            && RequiresIsolatedPersistence(memoryAnalysisPackageEntry, "play"),
            "Memory analysis package install lost its owned isolated no-quit contract.");
        Require(!IsFocusedRegressionEditEntry(memoryAnalysisPackageEntry),
            "Memory analysis package install accepted as EditMode.");
        Require(!IsFocusedRegressionEntry(memoryAnalysisPackageEntry + "Unexpected")
            && !IsOwnedPlayEntry(memoryAnalysisPackageEntry + "Unexpected"),
            "Prefixed memory analysis package install entry accepted.");
        const string editorSpawnerLifetimeEntry = "EditorSpawnerLifetimeVerificationBatch.RunForBatch";
        Require(IsFocusedRegressionEditEntry(editorSpawnerLifetimeEntry) && !IsFocusedRegressionPlayEntry(editorSpawnerLifetimeEntry)
            && !IsOwnedPlayEntry(editorSpawnerLifetimeEntry) && RequiresIsolatedPersistence(editorSpawnerLifetimeEntry, "edit"),
            "Editor spawner lifetime verification lost its owned isolated EditMode contract.");
        Require(!IsFocusedRegressionEntry(editorSpawnerLifetimeEntry + "Unexpected")
            && !IsOwnedPlayEntry(editorSpawnerLifetimeEntry + "Unexpected"),
            "Prefixed editor spawner lifetime verification entry accepted.");
        const string snapshotInteropEntry = "MemorySnapshotAnalysisBatch.RunInteropForBatch";
        string[] snapshotPlayEntries = {
            "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch",
            "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch",
            "MemorySnapshotAnalysisBatch.RequestCaptureForBatch",
            "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch",
            "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch",
            "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch",
            "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch",
            "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch",
            "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch",
        };
        Require(IsFocusedRegressionEditEntry(snapshotInteropEntry) && !IsFocusedRegressionPlayEntry(snapshotInteropEntry)
            && !IsOwnedPlayEntry(snapshotInteropEntry) && RequiresIsolatedPersistence(snapshotInteropEntry, "edit"),
            "Memory snapshot interop lost its owned isolated EditMode contract.");
        Require(!IsFocusedRegressionEntry(snapshotInteropEntry + "Unexpected")
            && !IsOwnedPlayEntry(snapshotInteropEntry + "Unexpected"),
            "Prefixed memory snapshot interop entry accepted.");
        foreach (string entry in snapshotPlayEntries)
        {
            Require(IsFocusedRegressionPlayEntry(entry) && IsOwnedPlayEntry(entry)
                && RequiresIsolatedPersistence(entry, "play") && !IsFocusedRegressionEditEntry(entry),
                "Memory snapshot analysis lost its owned isolated no-quit contract.");
            Require(!IsFocusedRegressionEntry(entry + "Unexpected") && !IsOwnedPlayEntry(entry + "Unexpected"),
                "Prefixed memory snapshot analysis entry accepted.");
        }
        Require(!IsFocusedRegressionEntry("V27CiEvidenceBatch.RunImpactCoreContractsUnexpected"),
            "Prefixed focused regression entry accepted.");
        Require(RequiresIsolatedPersistence(
                "V20ContentResolutionRecoveryDebugScenarios.RunPrioritizedEffectBoundaries", "edit"),
            "Focused EditMode regression lost isolated persistence.");
        Require(RequiresIsolatedPersistence("V27CiEvidenceBatch.RunImpactWorldRestore", "play"),
            "Focused PlayMode regression lost isolated persistence.");
        Require(!RequiresIsolatedPersistence("Unknown.EditBatch", "edit"),
            "Unrelated EditMode entry unexpectedly changed persistence behavior.");
        const string captureRoot = @"C:\DungeonStory-QA";
        string captureReport = Path.Combine(captureRoot, "captivity-wildlife-lifecycle-report.txt");
        Require(FullCaptureReportBindingIsValid("play", captureReport, captureRoot), "Full capture report binding rejected.");
        Require(FullCaptureReportBindingIsValid("play", captureReport.ToUpperInvariant(), captureRoot), "Windows report case binding rejected.");
        Require(!FullCaptureReportBindingIsValid("edit", captureReport, captureRoot), "Full capture EditMode accepted.");
        Require(!FullCaptureReportBindingIsValid("campaign", captureReport, captureRoot), "Full capture campaign mode accepted.");
        Require(!FullCaptureReportBindingIsValid("play", null, captureRoot), "Full capture missing report binding accepted.");
        Require(!FullCaptureReportBindingIsValid("play", Path.Combine(captureRoot, "wildlife-capture-release-report.txt"), captureRoot), "Full capture transport report accepted.");
        Require(!FullCaptureReportBindingIsValid("play", captureReport, captureRoot + "-other"), "Full capture foreign evidence root accepted.");
        const string shopEntry = "FacilityShopPurchaseT01DebugScenarios.RunFromBatch";
        string[] defaultShopArguments = BuildUnityArguments(captureRoot, shopEntry, captureRoot, "edit", null);
        Require(defaultShopArguments.SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
            "-executeMethod", shopEntry, "-logFile", Path.Combine(captureRoot, "unity.log"), "-quit" }),
            "Default Unity arguments changed.");
        Require(BuildUnityArguments(captureRoot, outcomePageRawEntry, captureRoot, "play", null)
            .SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
                "-executeMethod", outcomePageRawEntry, "-logFile", Path.Combine(captureRoot, "unity.log") }),
            "Default outcome page raw measurement arguments changed.");
        Require(BuildUnityArguments(captureRoot, outcomePagePayloadEntry, captureRoot, "edit", null)
            .SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
                "-executeMethod", outcomePagePayloadEntry, "-logFile", Path.Combine(captureRoot, "unity.log"), "-quit" }),
            "Default outcome page payload verification arguments changed.");
        foreach (string entry in new[] { shopEntry, outcomePagePayloadEntry, "FacilityWishlistProcurementCausalProductionEntryDebugScenarios.RunT02FromBatch",
            "EnvironmentCropProductionEntryDebugScenarios.RunCropCommandObserversFromBatch",
            "EnvironmentCropProductionEntryDebugScenarios.RunCropAndFastingObserversFromBatch",
            "ResearchWorkObserverDebugScenarios.RunFromBatch",
            "RemainingPresentationObserverDebugScenarios.RunForBatch",
            "MigratedProducerRunOffenseEntryE2EDebugScenarios.RunRelationshipObservationBatch",
            "ObserverCompositionClosureDebugScenarios.RunForBatch",
            "PilotInputExperienceProfileExporter.RunForBatch",
            "ArchitectureRefactorVerificationBatch.RunCore",
            "ArchitectureRefactorVerificationBatch.RunCampaign",
            "ArchitectureRefactorVerificationBatch.RunProductionBills",
            "ArchitectureRefactorVerificationBatch.RunBuildings",
            "ArchitectureRefactorVerificationBatch.RunDefense",
            "ArchitectureRefactorVerificationBatch.RunBuildingVisual",
            "ArchitectureRefactorVerificationBatch.RunCropPersistence",
            "ArchitectureRefactorVerificationBatch.RunCharacterDefinitions",
            "ArchitectureRefactorVerificationBatch.RunEquipmentEvolution",
            "ArchitectureRefactorVerificationBatch.RunConsumablePolicies",
            "ArchitectureRefactorVerificationBatch.RunConsumableExecution",
            "MigratedProducerEconomyServiceEntryE2EDebugScenarios.RunFacilityUseObserverBatch",
            "V25NarrativeInferenceDebugScenarios.RunSkillNarrativeEvidenceBatch",
            "V20ContentResolutionRecoveryDebugScenarios.RunPrioritizedEffectBoundaries",
            "V27CiEvidenceBatch.RunImpactEffectContracts",
            "V27CiEvidenceBatch.RunImpactCoreContracts",
            "V27CiEvidenceBatch.RunImpactCharacterContracts",
            "R29StructureRemediationBatch.RunContracts", snapshotInteropEntry, editorSpawnerLifetimeEntry })
            Require(BuildUnityArguments(captureRoot, entry, captureRoot, "edit", "serial-import-job1")
                .Skip(9).SequenceEqual(new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
                "Serialized startup arguments differ.");
        foreach (string entry in new[] { "V27CiEvidenceBatch.RunImpactWorldRestore", "V27CiEvidenceBatch.RunImpactCrops", "PerformanceAuditBatch.RequestForBatch", "PerformanceAuditBatch.RequestSimulationForBatch", "PerformanceAuditBatch.RequestAttributionForBatch", managedMemoryEntry, memoryAnalysisPackageEntry, outcomePageRawEntry }.Concat(snapshotPlayEntries))
            Require(BuildUnityArguments(captureRoot, entry, captureRoot, "play", "serial-import-job1")
                .Skip(8).SequenceEqual(new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
                "Serialized focused PlayMode startup arguments differ.");
        Require(BuildUnityArguments(captureRoot, managedMemoryEntry, captureRoot, "play", null)
            .SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
                "-executeMethod", managedMemoryEntry, "-logFile", Path.Combine(captureRoot, "unity.log") }),
            "Default managed memory audit PlayMode arguments changed.");
        Require(BuildUnityArguments(captureRoot, memoryAnalysisPackageEntry, captureRoot, "play", null)
            .SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
                "-executeMethod", memoryAnalysisPackageEntry, "-logFile", Path.Combine(captureRoot, "unity.log") }),
            "Default memory analysis package install arguments changed.");
        Require(BuildUnityArguments(captureRoot, editorSpawnerLifetimeEntry, captureRoot, "edit", null)
            .SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
                "-executeMethod", editorSpawnerLifetimeEntry, "-logFile", Path.Combine(captureRoot, "unity.log"), "-quit" }),
            "Default editor spawner lifetime verification arguments changed.");
        Require(BuildUnityArguments(captureRoot, snapshotInteropEntry, captureRoot, "edit", null)
            .SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
                "-executeMethod", snapshotInteropEntry, "-logFile", Path.Combine(captureRoot, "unity.log"), "-quit" }),
            "Default memory snapshot interop arguments changed.");
        foreach (string entry in snapshotPlayEntries)
            Require(BuildUnityArguments(captureRoot, entry, captureRoot, "play", null)
                .SequenceEqual(new[] { "-batchmode", "-nographics", "-projectPath", captureRoot,
                    "-executeMethod", entry, "-logFile", Path.Combine(captureRoot, "unity.log") }),
                "Default memory snapshot analysis arguments changed.");
        Require(BuildUnityArguments(captureRoot, "DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized PlayMode startup arguments differ.");
        Require(BuildUnityArguments(captureRoot, "ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized composition PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "GameWorldLineageDebugScenarios.RequestActualContainerForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized game-world lineage PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized character restore lifetime PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized restore outcome PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestActualContainerForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized movement ownership PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestDestinationlessForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized destinationless movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestDeprivationForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized deprivation movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestPrimitiveForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized primitive movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestRestockForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized restock movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized medical transfer movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized work accident movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized faction reinforcement movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized skill targeting movement PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized physical destructive-drain PlayMode arguments differ.");
        Require(BuildUnityArguments(captureRoot, "NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch",
            captureRoot, "play", "serial-import-job1").Skip(8).SequenceEqual(
                new[] { "-refreshImportMode", "InProcess", "-job-worker-count", "1", "-desiredWorkerCount", "1", "-standbyWorkerCount", "0" }),
            "Serialized narrative context lifetime PlayMode arguments differ.");
        foreach (string[] invalid in new[]
        {
            new[] { outcomePageRawEntry, "edit", null },
            new[] { outcomePageRawEntry, "edit", "serial-import-job1" },
            new[] { outcomePageRawEntry, "campaign", null },
            new[] { outcomePageRawEntry, "campaign", "serial-import-job1" },
            new[] { outcomePageRawEntry, null, null },
            new[] { outcomePageRawEntry, "", "serial-import-job1" },
            new[] { outcomePageRawEntry, "play", "unsupported-profile" },
            new[] { outcomePageRawEntry + "Unexpected", "play", "serial-import-job1" },
            new[] { outcomePagePayloadEntry, "play", null },
            new[] { outcomePagePayloadEntry, "play", "serial-import-job1" },
            new[] { outcomePagePayloadEntry, "campaign", null },
            new[] { outcomePagePayloadEntry, "campaign", "serial-import-job1" },
            new[] { outcomePagePayloadEntry, null, null },
            new[] { outcomePagePayloadEntry, "", "serial-import-job1" },
            new[] { outcomePagePayloadEntry, "edit", "unsupported-profile" },
            new[] { outcomePagePayloadEntry + "Unexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCore", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunCore", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCoreUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCampaign", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunCampaign", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCampaignUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunProductionBills", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunProductionBills", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunProductionBillsUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunBuildings", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunBuildings", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunBuildingsUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunDefense", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunDefense", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunDefenseUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunBuildingVisual", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunBuildingVisual", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunBuildingVisualUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCropPersistence", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunCropPersistence", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCropPersistenceUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCharacterDefinitions", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunCharacterDefinitions", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunCharacterDefinitionsUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunEquipmentEvolution", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunEquipmentEvolution", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunEquipmentEvolutionUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunConsumablePolicies", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunConsumablePolicies", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunConsumablePoliciesUnexpected", "edit", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunConsumableExecution", "play", null },
            new[] { "ArchitectureRefactorVerificationBatch.RunConsumableExecution", "play", "serial-import-job1" },
            new[] { "ArchitectureRefactorVerificationBatch.RunConsumableExecutionUnexpected", "edit", "serial-import-job1" },
            new[] { "V20ContentResolutionRecoveryDebugScenarios.RunPrioritizedEffectBoundaries", "play", "serial-import-job1" },
            new[] { "V20ContentResolutionRecoveryDebugScenarios.RunPrioritizedEffectBoundariesUnexpected", "edit", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactEffectContracts", "play", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactEffectContractsUnexpected", "edit", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactCoreContracts", "play", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactCoreContractsUnexpected", "edit", "serial-import-job1" },
            new[] { "R29StructureRemediationBatch.RunContracts", "play", "serial-import-job1" },
            new[] { "R29StructureRemediationBatch.RunContractsUnexpected", "edit", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactCharacterContracts", "play", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactCharacterContractsUnexpected", "edit", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactWorldRestore", "edit", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactWorldRestoreUnexpected", "play", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactCrops", "edit", "serial-import-job1" },
            new[] { "V27CiEvidenceBatch.RunImpactCropsUnexpected", "play", "serial-import-job1" },
            new[] { shopEntry, "play", "serial-import-job1" },
            new[] { "Unknown.Run", "edit", "serial-import-job1" },
            new[] { "MigratedProducerEconomyServiceEntryE2EDebugScenarios.RunFacilityUseObserverBatch", "play", "serial-import-job1" },
            new[] { "MigratedProducerEconomyServiceEntryE2EDebugScenarios.RunFacilityUseObserverBatchUnexpected", "edit", "serial-import-job1" },
            new[] { "V25NarrativeInferenceDebugScenarios.RunSkillNarrativeEvidenceBatch", "play", "serial-import-job1" },
            new[] { "V25NarrativeInferenceDebugScenarios.RunSkillNarrativeEvidenceBatchUnexpected", "edit", "serial-import-job1" },
            new[] { "RemainingPresentationObserverDebugScenarios.RunForBatch", "play", "serial-import-job1" },
            new[] { "RemainingPresentationObserverDebugScenarios.RunForBatchUnexpected", "edit", "serial-import-job1" },
            new[] { "MigratedProducerRunOffenseEntryE2EDebugScenarios.RunRelationshipObservationBatch", "play", "serial-import-job1" },
            new[] { "MigratedProducerRunOffenseEntryE2EDebugScenarios.RunRelationshipObservationBatchUnexpected", "edit", "serial-import-job1" },
            new[] { "ObserverCompositionClosureDebugScenarios.RunForBatch", "play", "serial-import-job1" },
            new[] { "ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch", "edit", "serial-import-job1" },
            new[] { "ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch", "campaign", "serial-import-job1" },
            new[] { "ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestActualContainerForBatch", "edit", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch", "edit", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestActualContainerForBatch", "edit", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestActualContainerForBatch", "campaign", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch", "campaign", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestActualContainerForBatch", "campaign", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestActualContainerForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestActualContainerForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestDestinationlessForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestDestinationlessForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestDestinationlessForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestDeprivationForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestDeprivationForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestDeprivationForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestPrimitiveForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestPrimitiveForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestPrimitiveForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestRestockForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestRestockForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestRestockForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestMedicalTransferForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestWorkAccidentForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch", "edit", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch", "campaign", "serial-import-job1" },
            new[] { "MovementOwnershipDebugScenarios.RequestSkillTargetingForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch", "edit", null },
            new[] { "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch", "campaign", null },
            new[] { "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch", "edit", "serial-import-job1" },
            new[] { "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch", "campaign", "serial-import-job1" },
            new[] { "PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch", "edit", "serial-import-job1" },
            new[] { "NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch", "campaign", "serial-import-job1" },
            new[] { "NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch", "campaign", "serial-import-job1" },
            new[] { shopEntry, "edit", "serial-import-job1-extra" },
            new[] { "V20CampaignDebugScenarios.RequestWim044IsolatedBatch", "edit", null },
            new[] { editorSpawnerLifetimeEntry, "play", null },
            new[] { editorSpawnerLifetimeEntry, "play", "serial-import-job1" },
            new[] { editorSpawnerLifetimeEntry, "campaign", null },
            new[] { editorSpawnerLifetimeEntry, "campaign", "serial-import-job1" },
            new[] { editorSpawnerLifetimeEntry, null, null },
            new[] { editorSpawnerLifetimeEntry, "", "serial-import-job1" },
            new[] { editorSpawnerLifetimeEntry, "edit", "unsupported-profile" },
            new[] { editorSpawnerLifetimeEntry + "Unexpected", "edit", "serial-import-job1" },
            new[] { snapshotInteropEntry, "play", null },
            new[] { snapshotInteropEntry, "play", "serial-import-job1" },
            new[] { snapshotInteropEntry, "campaign", null },
            new[] { snapshotInteropEntry, "campaign", "serial-import-job1" },
            new[] { snapshotInteropEntry, null, null },
            new[] { snapshotInteropEntry, "", "serial-import-job1" },
            new[] { snapshotInteropEntry, "edit", "unsupported-profile" },
            new[] { snapshotInteropEntry + "Unexpected", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch", "edit", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch", "campaign", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch", "campaign", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch", null, null },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch", "", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch", "play", "unsupported-profile" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorBaselineForBatch" + "Unexpected", "play", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch", "edit", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch", "campaign", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch", "campaign", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch", null, null },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch", "", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch", "play", "unsupported-profile" },
            new[] { "MemorySnapshotAnalysisBatch.RequestGameBaselineForBatch" + "Unexpected", "play", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch", "edit", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch", "campaign", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch", "campaign", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch", null, null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch", "", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch", "play", "unsupported-profile" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPopulation100ForBatch" + "Unexpected", "play", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch", "edit", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch", "campaign", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch", "campaign", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch", null, null },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch", "", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch", "play", "unsupported-profile" },
            new[] { "MemorySnapshotAnalysisBatch.RequestEditorAfterPlayForBatch" + "Unexpected", "play", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch", "edit", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch", "campaign", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch", "campaign", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch", null, null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch", "", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch", "play", "unsupported-profile" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationPopulation100ForBatch" + "Unexpected", "play", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch", "edit", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch", "campaign", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch", "campaign", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch", null, null },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch", "", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch", "play", "unsupported-profile" },
            new[] { "MemorySnapshotAnalysisBatch.RequestPostOptimizationEditorAfterPlayForBatch" + "Unexpected", "play", "serial-import-job1" },
            new[] { memoryAnalysisPackageEntry, "edit", null },
            new[] { memoryAnalysisPackageEntry, "edit", "serial-import-job1" },
            new[] { memoryAnalysisPackageEntry, "campaign", null },
            new[] { memoryAnalysisPackageEntry, "campaign", "serial-import-job1" },
            new[] { memoryAnalysisPackageEntry, null, null },
            new[] { memoryAnalysisPackageEntry, "", "serial-import-job1" },
            new[] { memoryAnalysisPackageEntry, "play", "unsupported-profile" },
            new[] { memoryAnalysisPackageEntry + "Unexpected", "play", "serial-import-job1" },
            new[] { managedMemoryEntry, "edit", null },
            new[] { managedMemoryEntry, "edit", "serial-import-job1" },
            new[] { managedMemoryEntry, "campaign", null },
            new[] { managedMemoryEntry, "campaign", "serial-import-job1" },
            new[] { managedMemoryEntry, null, null },
            new[] { managedMemoryEntry, "", "serial-import-job1" },
            new[] { managedMemoryEntry, "play", "unsupported-profile" },
            new[] { managedMemoryEntry + "Unexpected", "play", "serial-import-job1" },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch", "edit", null },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch", "edit", "serial-import-job1" },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch", "campaign", null },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch", "campaign", "serial-import-job1" },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch", null, null },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch", "", "serial-import-job1" },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatch", "play", "unsupported-profile" },
            new[] { "ManagedMemoryAuditBatch.RequestDefinitionValidationForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch", "edit", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch", "edit", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch", "campaign", null },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch", "campaign", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch", null, null },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch", "", "serial-import-job1" },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatch", "play", "unsupported-profile" },
            new[] { "MemorySnapshotAnalysisBatch.RequestDefinitionValidationForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "PerformanceAuditBatch.RequestForBatch", "edit", null },
            new[] { "PerformanceAuditBatch.RequestForBatch", "campaign", "serial-import-job1" },
            new[] { "PerformanceAuditBatch.RequestForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "PerformanceAuditBatch.RequestSimulationForBatch", "edit", null },
            new[] { "PerformanceAuditBatch.RequestSimulationForBatch", "campaign", "serial-import-job1" },
            new[] { "PerformanceAuditBatch.RequestSimulationForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "PerformanceAuditBatch.RequestAttributionForBatch", "edit", null },
            new[] { "PerformanceAuditBatch.RequestAttributionForBatch", "campaign", "serial-import-job1" },
            new[] { "PerformanceAuditBatch.RequestAttributionForBatchUnexpected", "play", "serial-import-job1" },
            new[] { "V20CampaignDebugScenarios.RequestWim044IsolatedBatch", "campaign", null }
        })
        {
            rejected = false;
            try { BuildUnityArguments(captureRoot, invalid[0], captureRoot, invalid[1], invalid[2]); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Unsupported startup profile or entry accepted.");
        }
        Require(Marshal.SizeOf(typeof(Native.StartupInfo)) == (IntPtr.Size == 8 ? 104 : 68), "STARTUPINFO layout mismatch.");
        Require(Marshal.SizeOf(typeof(Native.ExtendedLimit)) == (IntPtr.Size == 8 ? 144 : 112), "Job limit layout mismatch.");
        Require(Marshal.SizeOf(typeof(Native.MemoryStatus)) == 64, "Memory status layout mismatch.");
        const ulong gib = 1024UL * 1024 * 1024;
        Require(HasMemoryHeadroom(2 * gib, true), "Startup memory boundary rejected.");
        Require(!HasMemoryHeadroom(2 * gib - 1, true), "Low startup physical memory accepted.");
        Require(HasMemoryHeadroom(gib, false), "Runtime memory boundary rejected.");
        Require(!HasMemoryHeadroom(gib - 1, false), "Low runtime physical memory accepted.");
        Require(!HasMemoryHeadroom(0, false), "Zero physical memory accepted.");
        long lowSince = -1;
        Require(HasRuntimeMemoryHeadroom(gib - 1, 100, ref lowSince) && lowSince == 100,
            "First low physical sample should start the bounded grace interval.");
        Require(HasRuntimeMemoryHeadroom(gib - 1, 2099, ref lowSince), "Low physical grace ended early.");
        Require(!HasRuntimeMemoryHeadroom(gib - 1, 2100, ref lowSince), "Sustained low physical memory accepted.");
        Require(HasRuntimeMemoryHeadroom(gib, 2200, ref lowSince) && lowSince == -1,
            "Physical memory recovery did not reset the interval.");
        Require(HasRuntimeMemoryHeadroom(gib / 2, 2300, ref lowSince), "Critical physical boundary rejected.");
        Require(!HasRuntimeMemoryHeadroom(gib / 2 - 1, 2301, ref lowSince),
            "Critical physical pressure must stop immediately.");
        lowSince = -1;
        Require(!HasRuntimeMemoryHeadroom(0, 0, ref lowSince), "Zero runtime physical memory accepted.");
        // Commit remains observable, including zero, without being an execution gate.
        RequireMemoryHeadroom(new Native.MemoryStatus { AvailablePhysical = 2 * gib, AvailablePageFile = 0 }, true);
        RequireMemoryHeadroom(new Native.MemoryStatus { AvailablePhysical = gib, AvailablePageFile = 0 }, false);
        Console.WriteLine("PASS pure quoting/layout, owned PlayMode entry allowlist, full capture report binding, startup resource profile and memory-headroom policy checks; no desktop or process created.");
        return 0;
    }
    private static void WriteNew(string path, string text)
    {
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(text);
    }
    private static bool HasMemoryHeadroom(ulong physical, bool starting)
    {
        const ulong gib = 1024UL * 1024 * 1024;
        return physical >= (starting ? 2 * gib : gib);
    }
    private static bool HasRuntimeMemoryHeadroom(ulong physical, long nowMs, ref long lowSinceMs)
    {
        const ulong gib = 1024UL * 1024 * 1024;
        if (physical >= gib) { lowSinceMs = -1; return true; }
        if (lowSinceMs < 0) lowSinceMs = nowMs;
        return physical >= gib / 2 && nowMs - lowSinceMs < 2000;
    }
    private static Native.MemoryStatus ReadMemoryStatus()
    {
        var memory = new Native.MemoryStatus { Length = 64 };
        Check(Native.GlobalMemoryStatusEx(ref memory), "Read current QA memory headroom");
        return memory;
    }
    private static void RequireMemoryHeadroom(Native.MemoryStatus memory, bool starting)
    {
        Require(HasMemoryHeadroom(memory.AvailablePhysical, starting),
            "QA_MEMORY_PRESSURE: " + (starting ? "Unity was not started" : "stopping only this owned isolated job")
            + "; availablePhysicalBytes=" + memory.AvailablePhysical
            + "; availableCommitBytes=" + memory.AvailablePageFile
            + "; requiredPhysicalBytes=" + (starting ? 2147483648UL : 1073741824UL)
            + "; memoryHeadroomPolicy=available-physical-only; commitIsDiagnosticOnly=true; no other application or OS setting was changed.");
    }
    private static void Check(bool okay, string step) { if (!okay) throw new Win32Exception(Marshal.GetLastWin32Error(), step); }
    private static void Require(bool okay, string message) { if (!okay) throw new InvalidOperationException(message); }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)] internal struct SecurityAttributes { internal int Length; internal IntPtr Descriptor; [MarshalAs(UnmanagedType.Bool)] internal bool Inherit; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] internal struct StartupInfo
        {
            internal int Size; internal string Reserved, Desktop, Title;
            internal uint X, Y, XSize, YSize, XCount, YCount, Fill, Flags;
            internal ushort ShowWindow, ReservedSize; internal IntPtr ReservedBytes, Input, Output, Error;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct ProcessInformation { internal IntPtr Process, Thread; internal uint ProcessId, ThreadId; }
        [StructLayout(LayoutKind.Sequential)] internal struct UserFlags { internal int Inherit, Reserved; internal uint Flags; }
        [StructLayout(LayoutKind.Sequential)] internal struct UiRestrictions { internal uint Flags; }
        [StructLayout(LayoutKind.Sequential)] internal struct BasicLimit { internal long ProcessTime, JobTime; internal uint LimitFlags; internal UIntPtr MinimumWorkingSet, MaximumWorkingSet; internal uint ActiveProcessLimit; internal UIntPtr Affinity; internal uint PriorityClass, SchedulingClass; }
        [StructLayout(LayoutKind.Sequential)] internal struct IoCounters { internal ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
        [StructLayout(LayoutKind.Sequential)] internal struct ExtendedLimit { internal BasicLimit Basic; internal IoCounters Io; internal UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }
        [StructLayout(LayoutKind.Sequential)] internal struct MemoryStatus { internal uint Length, Load; internal ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual; }
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool GlobalMemoryStatusEx(ref MemoryStatus memory);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool QueryInformationJobObject(
            IntPtr job, int infoClass, out ExtendedLimit information, int informationLength, out uint returnLength);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr CreateWindowStationW(string name, uint flags, uint access, ref SecurityAttributes security);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll")] internal static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr CreateDesktopExW(string name, string device, IntPtr mode, uint flags, uint access, ref SecurityAttributes security, uint heapKb, IntPtr reserved);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll")] internal static extern IntPtr GetThreadDesktop(uint threadId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder buffer, uint length, out uint needed);
        [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", SetLastError = true)] internal static extern bool GetUserObjectFlags(IntPtr handle, int index, out UserFlags flags, uint length, out uint needed);
        [DllImport("user32.dll")] internal static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll")] internal static extern bool CloseWindowStation(IntPtr station);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("kernel32.dll")] internal static extern void SetLastError(uint error);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string descriptor, uint revision, out IntPtr result, out uint length);
        [DllImport("kernel32.dll")] internal static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] internal static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool CreateProcessW(string application, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation process);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr CreateJobObjectW(IntPtr security, string name);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool SetInformationJobObject(IntPtr job, int kind, IntPtr value, uint length);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32.dll")] internal static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll")] internal static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
    }
}
