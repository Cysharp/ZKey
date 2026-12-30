using Android.OS;
using Android.Util;

namespace ZKey;

// Throwaway instrumentation for the runtime spike. Read it with: adb logcat -s ZKey
static class Perf
{
    const string Tag = "ZKey";

    static long touchCount;
    static long touchTotalMs;
    static long touchMaxMs;

    // Milliseconds since the process was forked, i.e. how long startup took to reach this point.
    public static void Mark(string name)
    {
        var sinceStart = SystemClock.ElapsedRealtime() - Process.StartElapsedRealtime;
        Log.Info(Tag, $"{name}: +{sinceStart}ms since process start");
    }

    // Delay between the kernel timestamp of a touch and our handler running.
    public static void TouchDown(long latencyMs)
    {
        touchCount++;
        touchTotalMs += latencyMs;
        touchMaxMs = Math.Max(touchMaxMs, latencyMs);
        Log.Info(Tag, $"touch latency {latencyMs}ms (avg {touchTotalMs / (double)touchCount:F1}ms, max {touchMaxMs}ms, n={touchCount})");
    }
}
