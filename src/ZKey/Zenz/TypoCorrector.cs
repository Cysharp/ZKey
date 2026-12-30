using System.Text;
using ZenzInfer;

namespace ZKey.Zenz;

// Finds what was probably meant when the kana typed so far look like a slip of the finger.
// It makes the readings the slips a QWERTY keyboard produces could have come from (see
// KeySlips) and lets the zenz model say which reading is the likeliest; a different one has
// to beat what was typed by a margin.
public sealed class TypoCorrector
{
    const int MaxCandidates = 160;
    // A correction is sure enough to be made unasked once this many characters have been
    // typed after the slip: what follows says what was meant. Measured: judging after one
    // character fixes a few more slips but turns twice as many into something else that was
    // not meant either. Before that it is only good enough to be offered.
    public int Following { get; set; } = 2;
    // A reading with one more token is by nature less likely than a shorter one. This much
    // (natural log) a token of ordinary text costs, and readings are compared after adding
    // it back, so that leaving something out is not a correction by itself.
    const float TokenAllowance = 2f;

    // A token of the reading this unlikely (natural log) makes the reading worth a second look.
    public float SurpriseThreshold { get; set; } = -6f;
    // By how much a correction has to be likelier than what was typed: when what was typed
    // is all kana, and when letters are left over in it, which is broken to begin with.
    public float CleanMargin { get; set; } = 7f;
    public float StrayMargin { get; set; } = 3f;
    // And by how much likelier than the next best correction: two that are close are a guess.
    public float RunnerUpMargin { get; set; } = 2f;
    // The same three for a correction that is only offered: being wrong costs little there.
    public float OfferedCleanMargin { get; set; } = 4f;
    public float OfferedStrayMargin { get; set; } = 1f;
    public float OfferedRunnerUpMargin { get; set; } = 0.5f;

    // What the last call did, for measurements.
    public int Steps { get; private set; }
    public int Candidates { get; private set; }
    public float Gain { get; private set; }
    public float Surprise { get; private set; }

    // The reading from Start on is probably meant to be Tail. Sure: enough so to change it
    // unasked; otherwise it is worth offering and no more.
    public readonly record struct Correction(int Start, string Tail, bool Sure);

    // `reading` is the kana typed so far, letters that made no kana included (half-width),
    // without the letters still waiting at its end. Returns the end of the reading as it
    // was probably meant, or null when it is best left as it is.
    public Correction? Correct(ZenzEngine engine, string before, string reading)
    {
        Steps = 0;
        Candidates = 0;
        Gain = 0;
        Surprise = 0;
        if (reading.Length == 0) return null;

        var start = KeySlips.WindowStart(reading);
        var tail = reading[start..];

        // The same beginning as the engine's own prompt for a conversion, so that the two
        // share the work already done for it.
        before = Plain(before);
        var prompt = new List<ushort>(engine.Tokenize((before.Length == 0 ? "" : "\uEE02" + before) + "\uEE00" + Katakana(reading[..start])));
        var root = new Node();
        var typed = Add(engine, root, tail);
        if (typed is null) return null;

        // First only what was typed: all kana and nothing surprising in it is the usual case.
        Score(engine, prompt, root, float.NegativeInfinity);
        Surprise = typed.Lowest;

        // Where the slip is: the letters that made no kana, or else the surprising token.
        var first = tail.AsSpan().IndexOfAnyInRange('a', 'z');
        var last = first;
        var stray = first >= 0;
        if (stray)
        {
            while (last + 1 < tail.Length && Romaji.IsLetter(tail[last + 1])) last++;
        }
        else
        {
            if (typed.Lowest >= SurpriseThreshold) return null;
            // One token per character, give or take.
            first = last = Math.Min(tail.Length - 1, (typed.LowestDepth - 1) * tail.Length / typed.Depth);
        }
        var settled = tail.Length - 1 - last >= Following;

        var leaves = new Dictionary<string, Node>();
        foreach (var spelling in Romaji.ToKeys(tail))
        {
            // Only the keys around the slip are in doubt.
            var from = spelling.Starts[Math.Max(0, first - 1)];
            var to = spelling.Ends[Math.Min(tail.Length - 1, last + 1)];
            foreach (var edited in KeySlips.Edits(spelling.Keys, from, to))
            {
                var kana = Romaji.ToKana(edited);
                if (kana == tail || leaves.ContainsKey(kana) || kana.Any(Romaji.IsLetter)) continue;
                if (Add(engine, root, kana) is not { } leaf) continue;

                leaves.Add(kana, leaf);
                if (leaves.Count == MaxCandidates) break;
            }
        }
        Candidates = leaves.Count;
        if (leaves.Count == 0) return null;

        // A reading only gets less likely with every token: one that has already fallen
        // below what a correction needs is not followed any further. A correction has at
        // most two tokens more than what was typed.
        var needed = Adjusted(typed) + (stray ? OfferedStrayMargin : OfferedCleanMargin);
        Score(engine, prompt, root, needed - TokenAllowance * (typed.Depth + 2));

        string? best = null;
        var bestScore = float.NegativeInfinity;
        var runnerUp = float.NegativeInfinity;
        foreach (var (kana, leaf) in leaves)
        {
            if (!leaf.Scored) continue;

            var score = Adjusted(leaf);
            if (score > bestScore)
            {
                runnerUp = bestScore;
                bestScore = score;
                best = kana;
            }
            else if (score > runnerUp)
            {
                runnerUp = score;
            }
        }
        if (best is null || bestScore < needed || bestScore - runnerUp < OfferedRunnerUpMargin) return null;

        Gain = bestScore - Adjusted(typed);
        var sure = settled && Gain >= (stray ? StrayMargin : CleanMargin) && bestScore - runnerUp >= RunnerUpMargin;
        return new Correction(start, best, sure);

        static float Adjusted(Node node) => node.Total + TokenAllowance * node.Depth;
    }

    // The text before the composition the way the engine itself would feed it to the model.
    static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\n' or '\r' || c is >= '\uEE00' and <= '\uEE08') continue;
            plain.Append(c == ' ' ? '\u3000' : c is >= '\uFF01' and <= '\uFF5E' ? (char)(c - 65248) : c);
        }
        return plain.ToString();
    }

    // The model reads kana as katakana.
    static string Katakana(string text) => string.Create(text.Length, text, (span, source) =>
    {
        for (var i = 0; i < span.Length; i++) span[i] = source[i] is >= 'ぁ' and <= 'ゖ' ? (char)(source[i] + 96) : source[i];
    });

    // The readings share their beginnings: a tree of tokens, so that each beginning is
    // run through the model once.
    sealed class Node
    {
        public ushort Token;
        public List<Node>? Children;
        public bool Scored;
        // How many tokens the reading has up to here.
        public int Depth;
        // Log probability of the reading up to here, and of its least likely token, which
        // is the one at LowestDepth.
        public float Total;
        public float Lowest;
        public int LowestDepth;
    }

    static Node? Add(ZenzEngine engine, Node root, string kana)
    {
        var tokens = engine.Tokenize(Katakana(kana));
        if (tokens.Length == 0) return null;

        var node = root;
        foreach (var token in tokens)
        {
            node.Children ??= [];
            var child = node.Children.Find(c => c.Token == token);
            if (child is null)
            {
                child = new Node { Token = token, Depth = node.Depth + 1 };
                node.Children.Add(child);
            }
            node = child;
        }
        return node;
    }

    void Score(ZenzEngine engine, List<ushort> path, Node node, float needed)
    {
        if (node.Children is null) return;

        if (node.Children.Exists(c => !c.Scored))
        {
            var logits = engine.Evaluate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(path));
            Steps++;

            var max = float.NegativeInfinity;
            foreach (var logit in logits) max = MathF.Max(max, logit);
            var sum = 0f;
            foreach (var logit in logits) sum += MathF.Exp(logit - max);
            var normalizer = max + MathF.Log(sum);

            foreach (var child in node.Children)
            {
                if (child.Scored) continue;
                var probability = logits[child.Token] - normalizer;
                child.Total = node.Total + probability;
                var lowest = !node.Scored || probability < node.Lowest;
                child.Lowest = lowest ? probability : node.Lowest;
                child.LowestDepth = lowest ? child.Depth : node.LowestDepth;
                child.Scored = true;
            }
        }

        foreach (var child in node.Children)
        {
            if (child.Total < needed) continue;
            path.Add(child.Token);
            Score(engine, path, child, needed);
            path.RemoveAt(path.Count - 1);
        }
    }
}
