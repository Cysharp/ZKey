using System.Diagnostics;
using Android.Content;
using Android.Util;

namespace ZKey.Mozc;

// Throwaway check that libmozc.so loads and converts under Native AOT.
// Run with: adb shell am start -n com.cysharp.zkey/.MainActivity --ez mozc_smoke true
static class MozcSmokeTest
{
    const string Tag = "ZKey";

    public static string Run(Context context)
    {
        var log = new List<string>();
        void Report(string line)
        {
            Log.Info(Tag, "[mozc] " + line);
            log.Add(line);
        }

        static string Preedit(MozcOutput output) => string.Join(" | ", output.Preedit.Select(s => s.Highlighted ? $"[{s.Value}]" : s.Value));
        static string Candidates(MozcOutput output) => string.Join(", ", output.Candidates.Take(8).Select(c => c.Value)) + $" ({output.Candidates.Count} total, focused {output.FocusedCandidate})";

        try
        {
            var watch = Stopwatch.StartNew();
            MozcSession.EnsureEngine(context);
            Report($"engine ready in {watch.ElapsedMilliseconds}ms, data version '{MozcSession.DataVersion}'");

            var session = MozcSession.Create();

            const string romaji = "kyouhaiitenkidesune";
            MozcOutput output = new();
            var slowest = 0.0;
            watch.Restart();
            foreach (var c in romaji)
            {
                var start = watch.Elapsed.TotalMilliseconds;
                output = session.SendKey(c);
                slowest = Math.Max(slowest, watch.Elapsed.TotalMilliseconds - start);
            }
            Report($"typed '{romaji}': preedit '{Preedit(output)}' ({watch.Elapsed.TotalMilliseconds / romaji.Length:F2}ms/key avg, {slowest:F2}ms max)");
            Report($"suggestions while typing: {Candidates(output)}");

            watch.Restart();
            output = session.SendKey(MozcSpecialKey.Space);
            Report($"convert: '{Preedit(output)}' in {watch.Elapsed.TotalMilliseconds:F2}ms; {Candidates(output)}");

            output = session.SendKey(MozcSpecialKey.Enter);
            Report($"commit: '{output.Result}', consumed {output.Consumed}; next-word suggestions: {Candidates(output)}");

            output = session.SendKey(MozcSpecialKey.Backspace);
            Report($"backspace with nothing composed: consumed {output.Consumed}");
        }
        catch (Exception ex)
        {
            Report("FAILED: " + ex);
        }

        return string.Join("\n", log);
    }
}
