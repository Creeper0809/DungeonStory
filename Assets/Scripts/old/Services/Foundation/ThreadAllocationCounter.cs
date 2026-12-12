using System;

/// <summary>Calibrates the thread counter once; unavailable measurements use -1.</summary>
public static class ThreadAllocationCounter
{
    public const long Unavailable = -1L;
    public const int CalibrationPayloadBytes = 4096;
    [ThreadStatic] private static bool calibrated;
    [ThreadStatic] private static bool supported;
    [ThreadStatic] private static long calibrationDelta;

    public static bool IsSupported { get { Calibrate(); return supported; } }
    public static long CalibrationDelta { get { Calibrate(); return calibrationDelta; } }

    public static long Read() => IsSupported ? GC.GetAllocatedBytesForCurrentThread() : Unavailable;
    public static long ReadDelta(long before) => before < 0L ? Unavailable : Delta(before, Read());
    public static long Delta(long before, long after) => before >= 0L && after >= before ? after - before : Unavailable;

    private static void Calibrate()
    {
        if (calibrated) return;
        calibrated = true;
        calibrationDelta = Unavailable;
        try
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var payload = new byte[CalibrationPayloadBytes];
            payload[0] = 1;
            long after = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(payload);
            calibrationDelta = Delta(before, after);
            supported = calibrationDelta >= CalibrationPayloadBytes;
        }
        catch (NotSupportedException) { supported = false; }
    }
}
