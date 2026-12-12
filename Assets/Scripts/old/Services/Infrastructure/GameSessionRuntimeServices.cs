using System;
using DungeonStory.Foundation;
using UnityEngine;
using VContainer.Unity;

public sealed class GameCalendarRuntime : IGameCalendar, ITickable
{
    private static readonly Unity.Profiling.ProfilerMarker TickMarker = new("GameCalendarRuntime.Tick");
    private static readonly Unity.Profiling.ProfilerMarker MidnightMarker = new("GameCalendar.MidnightState");
    private static readonly Unity.Profiling.ProfilerMarker DayEndMarker = new("GameCalendar.DayEnded");
    private static readonly Unity.Profiling.ProfilerMarker DayStartMarker = new("GameCalendar.DayStarted");
    private static readonly Unity.Profiling.ProfilerMarker ClockStateMarker = new("GameCalendar.ClockState");
    private readonly IGameSessionStateProvider sessionStateProvider;
    private readonly IGameEventBus gameEventBus;
    private readonly IGameClock gameClock;
    private bool isRunning;

    public GameCalendarRuntime(
        IGameSessionStateProvider sessionStateProvider,
        IGameEventBus gameEventBus,
        IGameClock gameClock)
    {
        this.sessionStateProvider = sessionStateProvider
            ?? throw new ArgumentNullException(nameof(sessionStateProvider));
        this.gameEventBus = gameEventBus
            ?? throw new ArgumentNullException(nameof(gameEventBus));
        this.gameClock = gameClock
            ?? throw new ArgumentNullException(nameof(gameClock));
    }

    public int Day => RequireState().day.Value;
    public int Hour => RequireState().hour.Value;
    public CalendarDateTime Current => GameCalendarRules.Project(Day, Hour);
    public int Year => Current.Year;
    public int DayOfYear => Current.DayOfYear;
    public Season Season => Current.Season;
    public int DayOfSeason => Current.DayOfSeason;
    public long AbsoluteHour => Current.AbsoluteHour;
    public float ElapsedSeconds => RequireState().curTime.Value;
    public TimeOfDay TimeOfDay => RequireState().timeOfDay.Value;
    public bool IsRunning => isRunning;

    public CalendarDateTime GetRegionalTime(int utcOffsetHours) =>
        GameCalendarRules.ProjectRegional(Day, Hour, utcOffsetHours);

    public void Start()
    {
        if (isRunning)
        {
            return;
        }

        isRunning = true;
        gameEventBus.Publish(new OperatingDayStartedEvent(Day));
    }

    public void Tick()
    {
        using var sample = TickMarker.Auto();
        if (!isRunning)
        {
            return;
        }

        GameSessionState state = RequireState();
        float elapsed = state.curTime.Value + Mathf.Max(0f, gameClock.DeltaTime);
        while (elapsed >= GameCalendarRules.SecondsPerDay)
        {
            int endedDay = state.day.Value;
            elapsed -= GameCalendarRules.SecondsPerDay;
            // Midnight has occurred before either notification. Ended carries
            // the completed accounting day; listeners that advance life or
            // ambition to endedDay + 1 must see that same authoritative date.
            // Publish a coherent midnight, not next-day/old-hour mixed state.
            using (MidnightMarker.Auto())
            {
                state.curTime.Value = 0f;
                state.hour.Value = 0;
                state.timeOfDay.Value = ResolveTimeOfDay(0f);
                state.day.Value = checked(endedDay + 1);
            }
            using (DayEndMarker.Auto())
                gameEventBus.Publish(new OperatingDayEndedEvent(endedDay));
            using (DayStartMarker.Auto())
                gameEventBus.Publish(new OperatingDayStartedEvent(state.day.Value));
        }

        using (ClockStateMarker.Auto())
        {
            state.curTime.Value = elapsed;
            state.hour.Value = Mathf.FloorToInt(
                elapsed / GameCalendarRules.SecondsPerDay * GameCalendarRules.HoursPerDay)
                % GameCalendarRules.HoursPerDay;
            state.timeOfDay.Value = ResolveTimeOfDay(elapsed);
        }
    }

    public void SetDateTime(int day, int hour)
    {
        GameSessionState state = RequireState();
        int normalizedHour = Mathf.Clamp(hour, 0, 23);
        float elapsed = normalizedHour
            / (float)GameCalendarRules.HoursPerDay
            * GameCalendarRules.SecondsPerDay;
        state.day.Value = Mathf.Max(1, day);
        state.curTime.Value = elapsed;
        state.hour.Value = normalizedHour;
        state.timeOfDay.Value = ResolveTimeOfDay(elapsed);
    }

    private GameSessionState RequireState()
    {
        return sessionStateProvider.TryGetSessionState(out GameSessionState state)
            && state != null
            ? state
            : throw new InvalidOperationException("The game session state is not initialized.");
    }

    private static TimeOfDay ResolveTimeOfDay(float elapsed)
    {
        if (elapsed < 40f) return TimeOfDay.Night;
        if (elapsed < 50f) return TimeOfDay.Morning;
        if (elapsed < 145f) return TimeOfDay.Noon;
        if (elapsed < 155f) return TimeOfDay.Evening;
        return TimeOfDay.Night;
    }
}

public sealed class GameSpeedController : IGameSpeedController
{
    private readonly IGameSessionStateProvider sessionStateProvider;
    private readonly IGameSessionPauseAuthority pauseAuthority;
    private readonly IGameTimeScaleController timeScaleController;
    private readonly IDungeonRestoreSafetyQuery restoreSafety;

    public GameSpeedController(
        IGameSessionStateProvider sessionStateProvider,
        IGameSessionPauseAuthority pauseAuthority,
        IGameTimeScaleController timeScaleController,
        IDungeonRestoreSafetyQuery restoreSafety)
    {
        this.sessionStateProvider = sessionStateProvider
            ?? throw new ArgumentNullException(nameof(sessionStateProvider));
        this.pauseAuthority = pauseAuthority
            ?? throw new ArgumentNullException(nameof(pauseAuthority));
        this.timeScaleController = timeScaleController
            ?? throw new ArgumentNullException(nameof(timeScaleController));
        this.restoreSafety = restoreSafety
            ?? throw new ArgumentNullException(nameof(restoreSafety));
    }

    public int Speed => RequireState().gameSpeed.Value;
    public bool IsPaused => pauseAuthority.IsPaused;

    public void CycleSpeed()
    {
        SetSpeed(Speed % 5 + 1);
    }

    public void SetSpeed(int speed)
    {
        RequireSafeProgression();
        GameSessionState state = RequireState();
        state.gameSpeed.Value = Mathf.Clamp(speed, 1, 5);
        if (!IsPaused)
        {
            timeScaleController.Scale = state.gameSpeed.Value;
        }
    }

    public void TogglePause()
    {
        SetPaused(!RequireState().IsPaused);
    }

    public void SetPaused(bool paused)
    {
        if (!paused) RequireSafeProgression();
        pauseAuthority.SetPaused(paused);
    }

    public IDisposable AcquirePause()
    {
        IDisposable request = pauseAuthority.AcquirePause();
        return new GamePauseRequest(() =>
        {
            if (restoreSafety.RequiresRecovery)
                pauseAuthority.SetPaused(true);
            request.Dispose();
        });
    }

    private void RequireSafeProgression()
    {
        if (restoreSafety.RequiresRecovery)
            throw new InvalidOperationException(restoreSafety.RecoveryMessage);
    }

    private GameSessionState RequireState()
    {
        return sessionStateProvider.TryGetSessionState(out GameSessionState state)
            && state != null
            ? state
            : throw new InvalidOperationException("The game session state is not initialized.");
    }
}

internal sealed class GamePauseRequest : IDisposable
{
    private Action release;

    public GamePauseRequest(Action release)
    {
        this.release = release ?? throw new ArgumentNullException(nameof(release));
    }

    public void Dispose()
    {
        Action pending = release;
        if (pending == null) return;
        release = null;
        pending();
    }
}
