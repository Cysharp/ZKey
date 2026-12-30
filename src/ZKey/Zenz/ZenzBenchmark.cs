using System.Diagnostics;
using System.Text;
using Android.Content;
using Android.Util;
using ZenzInfer;

namespace ZKey.Zenz;

// Spike: is zenz, through ZenzInfer, fast and small enough on this phone to rerank Mozc's
// candidates? Runs every *.gguf found in the app's private files folder and reports the
// load time, the memory it takes and the time of the calls an IME would make.
public static class ZenzBenchmark
{
    const string Tag = "ZenzBench";
    const int ContextSize = 256;
    const int Rounds = 5;

    static readonly int[] ThreadCounts = [1, 2, 4];

    // Typed one character at a time, converting after each: what live conversion costs.
    static readonly string[] Phrases =
    [
        "きょうはいいてんきです",
        "よろしくおねがいします",
        "とうきょうえきまで",
        "にほんごにゅうりょく",
        "あしたはあめです",
        "おつかれさまでした",
    ];

    const string LongReading = "あしたまでにもういちどかくにんしてれんらくします";
    const string LongBefore = "お世話になっております。";

    // The reranking case: candidates as a dictionary-based converter might list them.
    const string RerankReading = "きしゃのきしゃがきしゃできしゃした";
    static readonly string[] RerankCandidates =
    [
        "記者の記者が記者で記者した",
        "汽車の汽車が汽車で汽車した",
        "貴社の記者が汽車で帰社した",
        "貴社の貴社が貴社で貴社した",
    ];

    // Reading, text before the cursor, and the candidates to choose between.
    static readonly (string Reading, string? Before, string[] Candidates)[] ContextCases =
    [
        ("はし", "川に架かる", ["端", "箸", "橋"]),
        ("はし", "ご飯を食べるときは", ["端", "箸", "橋"]),
        ("あつい", "今日は気温が高くて", ["厚い", "熱い", "暑い"]),
        ("あつい", "この本はとても", ["厚い", "熱い", "暑い"]),
        ("かえる", "池で", ["帰る", "変える", "蛙"]),
        ("かえる", "そろそろ家に", ["帰る", "変える", "蛙"]),
    ];

    static readonly string[] ConvertSamples =
    [
        "きょうはいいてんきです",
        "わたしのなまえはなかのです",
        "きしゃのきしゃがきしゃできしゃした",
        "すもももももももものうち",
        "らいしゅうのかいぎのしりょうをおくります",
    ];

    // Where the app's screen puts the model (see ZenzModel.ModelPath).
    public static string ModelFolder(Context context) => context.FilesDir!.AbsolutePath;

    public static void Run(Context context, Action<string> report)
    {
        void Line(string text)
        {
            Log.Info(Tag, text);
            report(text);
        }

        var folder = ModelFolder(context);
        var models = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.gguf") : [];
        Array.Sort(models, StringComparer.Ordinal);
        if (models.Length == 0)
        {
            Line($"no *.gguf in {folder}");
            return;
        }

        Line($"cores {Environment.ProcessorCount}, {Rounds} rounds, times in ms as median / worst");
        foreach (var model in models)
        {
            try
            {
                RunModel(model, Line);
            }
            catch (Exception ex)
            {
                Line($"{Path.GetFileName(model)}: FAILED {ex.GetType().Name}: {ex.Message}");
            }
        }
        Line("done");
    }

    static void RunModel(string path, Action<string> line)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        line($"== {name} ({new FileInfo(path).Length / 1000000.0:F1} MB)");

        foreach (var threads in ThreadCounts)
        {
            GC.Collect();
            var pssBefore = Android.OS.Debug.Pss;
            var start = Stopwatch.GetTimestamp();
            using var engine = new ZenzEngine(path, threads, ContextSize);
            var open = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            start = Stopwatch.GetTimestamp();
            engine.Convert(Phrases[0]);
            var first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var pss = (Android.OS.Debug.Pss - pssBefore) / 1024.0;

            var cold = new List<double>();
            var keys = new List<double>();
            var longConvert = new List<double>();
            var rerank = new List<double>();
            var choose = new List<double>();
            var scores = new ZenzScore[RerankCandidates.Length];
            var chooseScores = new ZenzScore[3];

            for (var round = 0; round < Rounds; round++)
            {
                foreach (var phrase in Phrases)
                {
                    engine.Reset();
                    cold.Add(Time(() => engine.Convert(phrase)));

                    engine.Reset();
                    for (var length = 1; length <= phrase.Length; length++)
                    {
                        var prefix = phrase[..length];
                        keys.Add(Time(() => engine.Convert(prefix)));
                    }
                }

                engine.Reset();
                longConvert.Add(Time(() => engine.Convert(LongReading, new ZenzContext(Before: LongBefore))));

                engine.Reset();
                rerank.Add(Time(() => engine.Score(RerankReading, RerankCandidates, scores)));

                foreach (var (reading, before, candidates) in ContextCases)
                {
                    engine.Reset();
                    choose.Add(Time(() => engine.Score(reading, candidates, chooseScores, new ZenzContext(Before: before))));
                }
            }

            line($"t={threads}: open {open:F0}, first {first:F1}, +{pss:F0} MB | convert {Stats(cold)} | per key {Stats(keys)} | long {Stats(longConvert)} | rank 4 long {Stats(rerank)} | rank 3 short {Stats(choose)}");

            line($"t={threads}: {Typos(engine)}");

            // What it answers does not depend on the thread count: once is enough.
            if (threads == ThreadCounts[0]) Quality(engine, line);
        }
    }

    // Sentences typed with one slip each, key by key, the way the keyboard would feed them
    // to the typo check: what the check costs per keystroke and when it has work to do.
    static readonly string[] TypoKeys =
    [
        "tyttotetudattehosii", "kyouhaiitebkidesune", "asitanokaugihajuujikaradesu", "otukareasmadesita",
        "arigtougozaimasu", "raisyuunokinyoubihayasumimasu", "sumimasn,okuremasu", "siryouwookurimasunode,kakuninsitekudasai",
    ];

    static string Typos(ZenzEngine engine)
    {
        var corrector = new TypoCorrector();
        var quiet = new List<double>();
        var busy = new List<double>();
        var busySteps = 0;
        var corrected = 0;
        foreach (var typed in TypoKeys)
        {
            engine.Reset();
            var keys = "";
            var previous = "";
            foreach (var key in typed)
            {
                keys += key;
                var text = Romaji.ToKana(keys);
                var length = text.Length;
                while (length > 0 && Romaji.IsLetter(text[length - 1])) length--;
                var reading = text[..length];
                if (reading == previous || reading.Length == 0) continue;
                previous = reading;

                TypoCorrector.Correction? correction = null;
                var elapsed = Time(() => correction = corrector.Correct(engine, "", reading));
                if (corrector.Candidates == 0)
                {
                    quiet.Add(elapsed);
                }
                else
                {
                    busy.Add(elapsed);
                    busySteps += corrector.Steps;
                }

                // Live conversion converts after every key: the two take turns with the engine.
                engine.Convert(reading);
                if (correction is not { Sure: true } found) continue;

                corrected++;
                previous = reading[..found.Start] + found.Tail;
                keys = Romaji.ToKeys(previous)[0].Keys + text[length..];
            }
        }
        return $"typo check, nothing to do {Stats(quiet)} | candidates to score ({busy.Count}x, {busySteps / Math.Max(1, busy.Count)} steps) {(busy.Count == 0 ? "-" : Stats(busy))} | fixed {corrected}/{TypoKeys.Length}";
    }

    static void Quality(ZenzEngine engine, Action<string> line)
    {
        foreach (var reading in ConvertSamples)
        {
            engine.Reset();
            line($"  {reading} -> {engine.Convert(reading)}");
        }

        engine.Reset();
        line($"  {LongBefore}|{LongReading} -> {engine.Convert(LongReading, new ZenzContext(Before: LongBefore))}");

        engine.Reset();
        line($"  {RerankReading}: {Ranking(RerankCandidates, engine.Score(RerankReading, RerankCandidates))}");

        foreach (var (reading, before, candidates) in ContextCases)
        {
            engine.Reset();
            var context = new ZenzContext(Before: before);
            line($"  {before}|{reading}: {Ranking(candidates, engine.Score(reading, candidates, context))} / free: {engine.Convert(reading, context)}");
        }
    }

    // Best first, each with its log probability.
    static string Ranking(string[] candidates, ZenzScore[] scores)
    {
        var order = Enumerable.Range(0, candidates.Length).OrderByDescending(i => scores[i].LogProbability);
        var text = new StringBuilder();
        foreach (var i in order)
        {
            if (text.Length > 0) text.Append(" > ");
            text.Append(candidates[i]).Append(' ').Append(scores[i].LogProbability.ToString("F1"));
        }
        return text.ToString();
    }

    static double Time(Action action)
    {
        var start = Stopwatch.GetTimestamp();
        action();
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    static string Stats(List<double> times)
    {
        times.Sort();
        return $"{times[times.Count / 2]:F2} / {times[^1]:F1}";
    }
}
