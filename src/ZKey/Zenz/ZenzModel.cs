using Android.Content;
using Android.OS;
using Android.Util;
using ZenzInfer;

namespace ZKey.Zenz;

// The zenz language model, for the two things the keyboard asks of it: converting a reading
// as it is typed (live conversion), and saying which of Mozc's candidates fits the text
// before the cursor best. The engine answers one question at a time.
public sealed class ZenzModel : IDisposable
{
    public const string ModelFileName = "zenz-v3.5-xsmall-Q8_0.gguf";

    const string Tag = "Zenz";
    const int Threads = 2;
    const int ContextSize = 256;
    const int MaxOutputTokens = 96;
    // A keystroke does not wait longer than this for a scoring in progress to finish.
    const int ConvertWaitMs = 20;

    readonly string modelPath;
    readonly Handler main = new(Looper.MainLooper!);
    // Guards the engine: the scoring thread and the caller of Convert take turns.
    readonly object engineGate = new();
    ZenzEngine? engine;
    // Guards the question waiting for the scoring thread.
    readonly object gate = new();
    Request? pending;
    bool stopping;

    sealed record Request(string Reading, string Before, string[] Candidates, Action<ZenzScore[]> Completed);

    public ZenzModel(string modelPath)
    {
        this.modelPath = modelPath;
        new Thread(Work) { IsBackground = true, Name = "zenz" }.Start();
    }

    // The model is not part of the APK: the app's screen copies the file the user picks to
    // here. In the app's private folder, not the one on shared storage: a file there can be
    // replaced over USB, and the native engine parses whatever the file holds.
    public static string ModelPath(Context context) => Path.Combine(context.FilesDir!.AbsolutePath, ModelFileName);

    // The reading as zenz would write it after `before`. Runs on the caller's thread: a few
    // milliseconds. Null when there is no answer (model not loaded yet, busy, or failed).
    public string? Convert(string reading, string before)
    {
        if (!Monitor.TryEnter(engineGate, ConvertWaitMs)) return null;
        try
        {
            // No reset between calls: a keystroke's reading starts like the one before it,
            // and the engine reuses that work.
            return engine?.Convert(reading, before.Length == 0 ? null : new ZenzContext(Before: before), MaxOutputTokens);
        }
        catch (Exception ex)
        {
            Log.Warn(Tag, "conversion failed: " + ex.Message);
            engine?.Reset();
            return null;
        }
        finally
        {
            Monitor.Exit(engineGate);
        }
    }

    // What the end of the reading was probably meant to be, or null to leave it as typed.
    // Runs on the caller's thread like Convert. `busy`: there is no answer because the
    // engine is scoring candidates; worth asking again once that is done.
    public TypoCorrector.Correction? Correct(TypoCorrector corrector, string before, string reading, out bool busy)
    {
        busy = !Monitor.TryEnter(engineGate, ConvertWaitMs);
        if (busy) return null;
        try
        {
            return engine is null ? null : corrector.Correct(engine, before, reading);
        }
        catch (Exception ex)
        {
            Log.Warn(Tag, "typo check failed: " + ex.Message);
            engine?.Reset();
            return null;
        }
        finally
        {
            Monitor.Exit(engineGate);
        }
    }

    // Scores the candidates on the model's own thread. The scores come back on the main
    // thread, in the order of the candidates. A question still waiting is dropped in favor
    // of this one.
    public void Score(string reading, string before, string[] candidates, Action<ZenzScore[]> completed)
    {
        lock (gate)
        {
            pending = new Request(reading, before, candidates, completed);
            Monitor.Pulse(gate);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            stopping = true;
            pending = null;
            Monitor.Pulse(gate);
        }
    }

    void Work()
    {
        try
        {
            var loaded = new ZenzEngine(modelPath, Threads, ContextSize);
            lock (engineGate) engine = loaded;
        }
        catch (Exception ex)
        {
            Log.Error(Tag, "zenz is unavailable: " + ex.Message);
            return;
        }

        while (true)
        {
            Request request;
            lock (gate)
            {
                while (pending is null && !stopping) Monitor.Wait(gate);
                if (stopping) break;
                request = pending!;
                pending = null;
            }

            lock (engineGate)
            {
                try
                {
                    var scores = engine!.Score(request.Reading, request.Candidates, new ZenzContext(Before: request.Before));
                    main.Post(() => request.Completed(scores));
                }
                catch (Exception ex)
                {
                    // E.g. a question longer than the model's context. Mozc's order stands.
                    Log.Warn(Tag, "scoring failed: " + ex.Message);
                    engine!.Reset();
                }
            }
        }

        lock (engineGate)
        {
            engine!.Dispose();
            engine = null;
        }
    }
}
