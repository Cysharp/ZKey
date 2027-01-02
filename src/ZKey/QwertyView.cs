using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;

namespace ZKey;

public enum KeyKind
{
    Character,
    Space,
    Shift,
    Backspace,
    Enter,
    // Switches the visible layer (letters, symbols, more symbols).
    Layer,
}

// A character offered while a key is held. Label is what the popup shows.
// Direct means the character is typed as it is, bypassing the conversion engine.
public readonly record struct KeyAlternate(string Label, string Output, bool Direct = false)
{
    public KeyAlternate(string output) : this(output, output) { }
}

public sealed class Key(KeyKind kind, string label, float weight = 1f)
{
    public KeyKind Kind { get; } = kind;
    public string Label { get; } = label;
    public float Weight { get; } = weight;
    public RectF Bounds { get; } = new();

    // What the key shows in Japanese mode when it differs from the Latin label.
    public string? JapaneseLabel { get; init; }

    // Layer a Layer key switches to.
    public int TargetLayer { get; init; }

    // Character sent for this key. Replaced when shift toggles.
    public string Output { get; set; } = label;

    // Characters offered when the key is held. The first one is preselected.
    public KeyAlternate[] Alternates { get; init; } = [];

    // Replaces Alternates in Japanese mode when set.
    public KeyAlternate[]? JapaneseAlternates { get; init; }

    // Typed as it is, bypassing the conversion engine (which would make it full-width).
    public bool Direct { get; init; }

    // Holding the key opens the clipboard history.
    public bool OpensClipboard { get; init; }

    // In the split layout the key belongs to the right-hand half.
    public bool Right { get; set; }

    // The second space bar of the split layout, without the mode's name on it.
    public bool Blank { get; init; }
}

// QWERTY keyboard: draws the keys on a Canvas and reports keys and gestures.
//
// On a wide screen the keys keep their width and the rows are cut in two, with the room
// left over between the halves. "6" and "b", which either hand may reach for, are on
// both halves, as "b" is on an Alice keyboard. Each half has a space bar.
//
// Gestures:
// - hold a key with alternates: a popup opens, slide to choose, release to type it
// - hold the space bar: it becomes a slider that moves the cursor, and the two edges of
//   the keyboard are the start and the end of the line
// - hold the symbols key: open the clipboard history
// - swipe sideways on the space bar: switch between Japanese and Latin input
// - tap shift twice: it stays set until it is tapped again
// - hold Backspace: its row becomes a slider, and sliding the key to the left marks word
//   after word for deletion; sliding back lets them go again, and lifting the finger
//   deletes what is marked. Text with more words than the slider is long gets a slider
//   on the rows above too: each row up takes all the words of the rows below it. With
//   text after the cursor the row below is a slider as well, for the words after it.
//   The split layout's slider goes across both halves
// - hold Enter while something is composed: a popup offers the composition as hiragana
//   and as katakana next to the key itself, slide to choose, release to commit it so
// - swipe down anywhere: close the keyboard
public sealed class QwertyView : View
{
    const int LayerLetters = 0;
    const int LayerSymbols = 1;
    const int LayerMoreSymbols = 2;

    // Row of the letters layer whose first key is shift (Latin) or the long vowel mark (Japanese).
    const int ShiftRow = 3;

    const int MaxPointers = 10;
    // Shorter than the letter rows, which makes the digit keys close to square.
    const float NumberRowHeightDp = 41f;
    const float RowHeightDp = 48f;
    // On a short screen, so that the text being written stays in sight.
    const float CompactNumberRowHeightDp = 34f;
    const float CompactRowHeightDp = 40f;
    // Split layout: the width of a key, and the least the halves are apart, in keys.
    const float SplitUnitDp = 51f;
    const float SplitMinGapUnits = 2f;
    // Split layout: a touch this far from every key is in the gap and types nothing.
    const float SplitStrayDp = 20f;
    const int RowCount = 5;
    // Gaps are only visual: touches between keys go to the nearest key.
    const float KeyGapXDp = 4.5f;
    const float KeyGapYDp = 6f;
    const float KeyRadiusDp = 8f;
    const float ShadowBlurDp = 1.5f;
    const float ShadowOffsetDp = 1f;
    const float SidePaddingDp = 3f;
    // Holding a key this long opens its alternates, or turns the space bar or Backspace
    // into a slider.
    const int HoldMs = 300;
    const float SlideStepDp = 10f;
    // Lines are coarser than characters, and a sideways slide must not drift across them.
    const float SlideLineStepDp = 22f;
    // The space-bar slide this close to an edge of the keyboard is at the end of the line,
    // and has to come this far back out before it can go there again.
    const float SlideEdgeDp = 18f;
    const float SlideEdgeSlackDp = 12f;
    // The edges, while the slide is on: a strip in the accent color, faint until reached.
    const float SlideEdgeWidthDp = 3f;
    const int SlideEdgeAlpha = 90;
    const float SwitchSwipeDp = 30f;
    const float DismissSwipeDp = 50f;
    const int DismissSwipeMs = 350;
    // A second tap on shift this soon after the first locks it.
    const int ShiftLockMs = 400;
    // The delete slide reaches one word further with every step to the left.
    const float DeleteSlideStepDp = 14f;
    // The finger has to be this far into another row for the slide to move there, so that
    // it does not flicker between two rows.
    const float DeleteLineSlackDp = 5f;
    // The slider's track, and the part of it the key has passed, in the accent color.
    const int DeleteTrackAlpha = 40;
    const int DeleteSweptAlpha = 70;
    const float PopupHeightDp = 40f;
    const float PopupMinCellDp = 40f;
    const int DimmedLabelAlpha = 70;
    // Long-press hints and everything on the space bar: present, but out of the way.
    const int SecondaryAlpha = 100;
    const float SpaceLabelInsetDp = 6f;
    const float ChevronInsetDp = 12f;
    const float ChevronWidthDp = 5f;
    const float ChevronHalfHeightDp = 5f;

    const string JapaneseName = "\u65E5\u672C\u8A9E";
    const string LatinName = "English";
    const string SymbolsLabel = "\u8A18\u53F7";
    const string LearningDisabledSuffix = " \u00B7 \u5B66\u7FD2\u30AA\u30D5";

    readonly float density;
    readonly KeyboardTheme theme;
    readonly float numberRowHeightDp;
    readonly float rowHeightDp;
    readonly bool split;
    readonly Key shiftKey = new(KeyKind.Shift, "\u21E7", 1.5f);
    // Takes shift's place in Japanese mode, where romaji input has no use for shift.
    readonly Key longVowelKey = new(KeyKind.Character, "-", 1.5f)
    {
        JapaneseLabel = "\u30FC",
        JapaneseAlternates = [new("\u301C"), new("\u30FB")],
    };
    readonly Key[][][] layers;
    readonly Key?[] pressed = new Key?[MaxPointers];
    readonly float[] downX = new float[MaxPointers];
    readonly float[] downY = new float[MaxPointers];
    readonly long[] downTime = new long[MaxPointers];
    // Carries the key shadow in themes that have one.
    readonly Paint keyPaint = new(PaintFlags.AntiAlias);
    // For shapes drawn inside another one, where a shadow would be wrong.
    readonly Paint flatPaint = new(PaintFlags.AntiAlias);
    readonly Paint textPaint = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    // For labels longer than one character ("?123", the space bar).
    readonly Paint smallTextPaint = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    // The first alternate, shown in the key's corner.
    readonly Paint hintPaint = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Right };
    readonly Paint slideMarkPaint = new(PaintFlags.AntiAlias);
    readonly Paint chevronPaint = new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round, StrokeJoin = Paint.Join.Round };
    readonly Paint hintIconPaint = new(PaintFlags.AntiAlias);
    readonly Android.Graphics.Path chevrons = new();
    readonly Android.Graphics.Path slideMark = new();
    readonly RectF popupBounds = new();
    readonly RectF popupCell = new();
    readonly Action holdAction;

    // The pointer being watched for a hold, or -1. Only the newest finger is: an earlier
    // one is committed as soon as another lands.
    int holdPointer = -1;
    Key? holdKey;
    // Space bar slider.
    bool sliding;
    float slideX;
    float slideY;
    float slideAnchorX;
    float slideAnchorY;
    // The edge the space-bar slide is at: -1 the left one, 1 the right one, 0 neither.
    int slideEdge;
    // What the popup over Enter offers: the key itself, which commits what is shown, then
    // the composition as hiragana and as katakana.
    static readonly KeyAlternate[] commitForms = [new("\u23CE"), new("\u3042"), new("\u30A2")];

    // Alternates popup; popupKey is null while it is closed.
    Key? popupKey;
    KeyAlternate[] popupAlternates = [];
    int popupIndex;
    bool popupLeftward;

    // Delete slide: the pointer that holds Backspace (or -1), its key and row, how many
    // words there are to reach, how many are reached, where the finger was when the key
    // became a slider, and where it is.
    int deletePointer = -1;
    Key? deleteKey;
    // The row Backspace is on. The slider's lines are counted upwards from it.
    int deleteRowIndex;
    int deleteMax;
    int deleteIndex;
    // How many words a line holds, how many lines there are above Backspace's own, and
    // the one the finger is on. Line -1 is the row below, for the words after the cursor:
    // deleteLowest is -1 when there is one, and deleteIndex is negative on it.
    int deletePerLine;
    int deleteLines;
    int deleteLine;
    int deleteAfterMax;
    int deleteLowest;
    // Whether the font has the sign of the key that deletes forwards.
    bool? forwardDeleteSign;
    float deleteAnchorX;
    float deleteX;
    readonly RectF deleteTrack = new();
    readonly RectF deleteThumb = new();

    int layer;
    bool shifted;
    // Shift was tapped twice: it stays set until it is tapped again.
    bool shiftLocked;
    long shiftTapTime;
    bool japanese;
    bool learningDisabled;
    int bottomInset;

    public Action<Key>? KeyCommitted { get; set; }

    // Backspace was held. Answers how many words a slide from it can reach, before the
    // cursor and after it: 0 and 0 when there is nothing to slide over, and the key then
    // stays an ordinary key.
    public Func<(int Before, int After)>? DeleteSlideStarted { get; set; }

    // The slide now reaches this many words before the cursor, or, when negative, that
    // many after it; 0 is none.
    public Action<int>? DeleteSlideMoved { get; set; }

    // The slide is over: true deletes what it reached, false leaves it.
    public Action<bool>? DeleteSlideEnded { get; set; }

    // One step of the space-bar slide: (-1, 0) left, (1, 0) right, (0, -1) up, (0, 1) down.
    public Action<int, int>? CursorMoved { get; set; }

    // The space-bar slide reached an edge of the keyboard: -1 the start of the line, 1 its end.
    public Action<int>? LineEdgeReached { get; set; }

    // Enter was held. Answers whether something is composed that could go in as kana;
    // if not, the key stays an ordinary key.
    public Func<bool>? KanaCommitOffered { get; set; }

    // Chosen from the popup over Enter: the composition goes in as hiragana (false) or as
    // katakana (true).
    public Action<bool>? KanaCommitRequested { get; set; }

    // Sideways swipe on the space bar.
    public Action? ModeSwitchRequested { get; set; }

    // Downward swipe anywhere on the keyboard.
    public Action? DismissRequested { get; set; }

    // The symbols key was held.
    public Action? ClipboardRequested { get; set; }

    // Height taken by the navigation bar below the last row.
    public int BottomInset => bottomInset;

    // compact lowers the rows; split cuts the keyboard into two halves.
    public QwertyView(Context context, KeyboardTheme theme, bool compact = false, bool split = false) : base(context)
    {
        this.theme = theme;
        this.split = split;
        numberRowHeightDp = compact ? CompactNumberRowHeightDp : NumberRowHeightDp;
        rowHeightDp = compact ? CompactRowHeightDp : RowHeightDp;
        slideMarkPaint.Color = theme.OnAccent;
        density = context.Resources!.DisplayMetrics!.Density;
        if (theme.KeyShadow.A > 0) keyPaint.SetShadowLayer(ShadowBlurDp * density, 0f, ShadowOffsetDp * density, theme.KeyShadow);
        textPaint.TextSize = 20f * density;
        chevronPaint.SetStyle(Paint.Style.Stroke);
        chevronPaint.StrokeWidth = 1.5f * density;
        hintIconPaint.StrokeWidth = density;
        smallTextPaint.TextSize = 15f * density;
        hintPaint.TextSize = 10f * density;
        layers = CreateLayers();
        holdAction = OnHold;
    }

    Key[][] Rows => layers[layer];

    Key[][][] CreateLayers()
    {
        static Key[] Characters(string characters) => [.. characters.Select(c => new Key(KeyKind.Character, c.ToString()))];
        static Key Backspace() => new(KeyKind.Backspace, "\u232B", 1.5f);
        static Key Layer(string label, int target) => new(KeyKind.Layer, label, 1.5f) { TargetLayer = target };

        // Typed as they are, bypassing the conversion engine, so half-width in Japanese mode too.
        static Key[] Symbols(string characters) => [.. characters.Select(c => new Key(KeyKind.Character, c.ToString()) { Direct = true })];
        // The number row of the symbol layers: the same digits, without the long-press.
        Key[] Digits() => Halves(6, Characters(Shared("12345", '6', "7890")));

        // The keys of a row. Split, the one at the cut is on both halves.
        string Shared(string left, char shared, string right) =>
            split ? left + shared + shared + right : left + shared + right;

        // Marks the keys from the given index on as the right-hand half of the split layout.
        static Key[] Halves(int leftCount, Key[] row)
        {
            for (var i = leftCount; i < row.Length; i++) row[i].Right = true;
            return row;
        }

        // One space bar or, split, one for each thumb. The left one names the mode.
        Key[] SpaceBars() => split
            ? [new Key(KeyKind.Space, "", 3f), new Key(KeyKind.Space, "", 1.5f) { Blank = true }]
            : [new Key(KeyKind.Space, "", 3f)];

        // The letters' bottom row with its punctuation half-width and nothing on long-press.
        Key[] SymbolBottomRow() => Halves(4,
        [
            Layer("ABC", LayerLetters),
            .. Symbols(",!"),
            .. SpaceBars(),
            .. Symbols("?."),
            new Key(KeyKind.Enter, "\u23CE", 1.5f),
        ]);

        // Always visible. Holding a digit gives the symbol above it on a US keyboard,
        // half-width in both modes.
        Key[] NumberRow() => Halves(6,
        [
            .. Shared("12345", '6', "7890").Zip(Shared("!@#$%", '^', "&*()"), (digit, symbol) =>
                new Key(KeyKind.Character, digit.ToString()) { Alternates = [new(symbol.ToString(), symbol.ToString(), true)] }),
        ]);

        // The letters' bottom row. Holding its layer key opens the clipboard history.
        Key[] BottomRow(string layerLabel, int targetLayer) => Halves(4,
        [
            new Key(KeyKind.Layer, layerLabel, 1.5f) { TargetLayer = targetLayer, OpensClipboard = true },
            new Key(KeyKind.Character, ",")
            {
                JapaneseLabel = "\u3001",
                Alternates = [new("-"), new(";"), new(":"), new("_")],
                // Corner brackets go out as they are; parentheses go through the conversion engine.
                JapaneseAlternates = [new("\u300C"), new("\u300D"), new("\uFF08", "("), new("\uFF09", ")")],
            },
            // Labelled the same in both modes: the full-width glyphs sit off-center.
            new Key(KeyKind.Character, "!"),
            .. SpaceBars(),
            new Key(KeyKind.Character, "?"),
            new Key(KeyKind.Character, ".")
            {
                JapaneseLabel = "\u3002",
                Alternates = [new("'"), new("\""), new("\u2026")],
                JapaneseAlternates = [new("\u2026"), new("\u30FB")],
            },
            new Key(KeyKind.Enter, "\u23CE", 1.5f),
        ]);

        return
        [
            // LayerLetters
            [
                NumberRow(),
                Halves(5, Characters("qwertyuiop")),
                Halves(5, Characters("asdfghjkl")),
                Halves(6, [shiftKey, .. Characters(Shared("zxcv", 'b', "nm")), Backspace()]),
                BottomRow(SymbolsLabel, LayerSymbols),
            ],
            // The symbol layers keep the letters' key positions (10, 9 and 7 keys), type
            // half-width in both modes and have no long-press.
            // LayerSymbols: laid out after a US keyboard. Under each digit is its shifted
            // symbol (the backquote, left of 1 on that keyboard, stands in for "!", which
            // has its own key below); then the keys right of the letters, each next to its
            // shifted symbol; then the brackets. "~" and "|" did not fit and are on the next page.
            [
                Digits(),
                Halves(5, Symbols("`@#$%^&*()")),
                Halves(5, Symbols("-_=+;:'\"/")),
                // Cut where no pair of brackets is separated.
                Halves(5, [Layer("1/2", LayerMoreSymbols), .. Symbols("<>[]{}\\"), Backspace()]),
                SymbolBottomRow(),
            ],
            // LayerMoreSymbols: what is not ASCII, with the brackets in the same row as on
            // the first page.
            [
                Digits(),
                Halves(5, Symbols("~|\u00A5\u20AC\u00A3\u00B0\u2026\u30FB\u203B\u3012")),
                Halves(5, Symbols("\u2190\u2193\u2191\u2192\u00D7\u00F7\u2022\u2606\u266A")),
                Halves(5, [Layer("2/2", LayerSymbols), .. Symbols("\u300C\u300D\u300E\u300F\u3010\u3011\u301C"), Backspace()]),
                SymbolBottomRow(),
            ],
        ];
    }

    // Changes the labels and what sits in shift's place; the service decides what keys do.
    public void SetJapanese(bool value)
    {
        if (japanese == value) return;
        japanese = value;
        if (shifted) SetShifted(false);
        layers[LayerLetters][ShiftRow][0] = value ? longVowelKey : shiftKey;
        Invalidate();
    }

    // Shown on the space bar, so it is visible that nothing typed here is remembered.
    public void SetLearningDisabled(bool value)
    {
        if (learningDisabled == value) return;
        learningDisabled = value;
        Invalidate();
    }

    // Back to the letters layer in lower case, e.g. when a new field gets focus.
    public void ResetLayer()
    {
        SetLayer(LayerLetters);
        if (!shifted) return;
        SetShifted(false);
        Invalidate();
    }

    void SetLayer(int value)
    {
        if (layer == value) return;
        layer = value;
        // A locked shift is still there after a visit to the symbols.
        if (shifted && !shiftLocked) SetShifted(false);
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = MeasureSpec.GetSize(widthMeasureSpec);
        var height = (int)((numberRowHeightDp + (RowCount - 1) * rowHeightDp) * density) + bottomInset;
        SetMeasuredDimension(width, height);
    }

    // A window that is already on screen (showing the physical keyboard's bar) does not
    // hand its insets to a view added later unless asked.
    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        RequestApplyInsets();
    }

    public override WindowInsets? OnApplyWindowInsets(WindowInsets? insets)
    {
        // Keep the last row clear of the navigation bar / gesture handle.
        var bottom = insets?.GetInsets(WindowInsets.Type.SystemBars()).Bottom ?? 0;
        if (bottom != bottomInset)
        {
            bottomInset = bottom;
            RequestLayout();
        }
        return base.OnApplyWindowInsets(insets);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);

        var side = SidePaddingDp * density;
        var gapX = KeyGapXDp * density;
        var gapY = KeyGapYDp * density;
        var usable = w - side * 2;
        // Split, the keys do not grow with the screen: what is left over is the gap
        // between the halves, by which the right half is moved.
        var unit = split ? Math.Min(SplitUnitDp * density, usable / (10f + SplitMinGapUnits)) : usable / 10f;
        var halfGap = usable - unit * 10f;
        // The number row is a little shorter than the others.
        var heightUnit = (h - bottomInset) / (numberRowHeightDp + (RowCount - 1) * rowHeightDp);

        foreach (var rows in layers)
        {
            var top = 0f;
            for (var r = 0; r < rows.Length; r++)
            {
                var row = rows[r];
                var rowHeight = (r == 0 ? numberRowHeightDp : rowHeightDp) * heightUnit;
                var totalWeight = row.Sum(k => k.Weight);
                var rightWeight = row.Sum(k => k.Right ? k.Weight : 0f);
                // Rows narrower than 10 units (the "asdf" row) are centered. A split row with
                // a key on both halves is wider than 10: the halves would overlap if they
                // were not apart.
                var inset = Math.Max(0f, (10f - totalWeight) * unit / 2f);
                var x = side + inset;
                // The right half ends where the row ends. Unsplit, that is right after the left half.
                var rightX = side + halfGap + (10f - rightWeight) * unit - inset;
                var inRightHalf = false;
                foreach (var key in row)
                {
                    if (key.Right && !inRightHalf)
                    {
                        inRightHalf = true;
                        x = rightX;
                    }
                    var keyWidth = key.Weight * unit;
                    key.Bounds.Set(x + gapX / 2, top + gapY / 2, x + keyWidth - gapX / 2, top + rowHeight - gapY / 2);
                    x += keyWidth;
                }
                top += rowHeight;
            }
        }

        // Shift and the long vowel mark share one place; only one of them was just laid out.
        var placed = layers[LayerLetters][ShiftRow][0];
        (placed == shiftKey ? longVowelKey : shiftKey).Bounds.Set(placed.Bounds);
    }

    protected override void OnDetachedFromWindow()
    {
        CancelAll();
        base.OnDetachedFromWindow();
    }

    protected override void OnDraw(Canvas canvas)
    {
        // No background fill here: the parent paints it. This view is not clipped to its
        // bounds (see DrawPopup), so filling the canvas would paint over the candidate strip.
        var radius = KeyRadiusDp * density;
        var textOffset = (textPaint.Descent() + textPaint.Ascent()) / 2f;
        var smallTextOffset = (smallTextPaint.Descent() + smallTextPaint.Ascent()) / 2f;
        var hintInset = 4f * density;

        // While sliding the keys do nothing; fade their labels to show it.
        var labelAlpha = Dimmed ? DimmedLabelAlpha : 255;
        SetColor(hintPaint, theme.Text, Dimmed ? DimmedLabelAlpha / 2 : SecondaryAlpha);

        for (var rowIndex = 0; rowIndex < Rows.Length; rowIndex++)
        {
            foreach (var key in Rows[rowIndex])
            {
                // The slider is in their place.
                if (InDeleteTrack(rowIndex)) continue;

                keyPaint.Color = ColorFor(key);
                canvas.DrawRoundRect(key.Bounds, radius, radius, keyPaint);

                if (key.Kind == KeyKind.Space)
                {
                    if (sliding)
                    {
                        // Only the bar under the finger is the slider.
                        if (key == holdKey) DrawSlideMarks(canvas, key.Bounds);
                    }
                    else if (!key.Blank)
                    {
                        DrawSpaceLabel(canvas, key.Bounds);
                    }
                    continue;
                }

                var label = DisplayLabel(key);
                var labelColor = key.Kind == KeyKind.Shift && shifted ? theme.OnAccent : theme.Text;
                if (label.Length > 1)
                {
                    SetColor(smallTextPaint, labelColor, labelAlpha);
                    canvas.DrawText(label, key.Bounds.CenterX(), key.Bounds.CenterY() - smallTextOffset, smallTextPaint);
                }
                else
                {
                    SetColor(textPaint, labelColor, labelAlpha);
                    canvas.DrawText(label, key.Bounds.CenterX(), key.Bounds.CenterY() - textOffset, textPaint);
                }
                if (key.Kind == KeyKind.Shift && shiftLocked) DrawShiftLock(canvas, key.Bounds);

                var alternates = AlternatesFor(key);
                if (alternates.Length > 0)
                {
                    canvas.DrawText(alternates[0].Label, key.Bounds.Right - hintInset, key.Bounds.Top + hintInset - hintPaint.Ascent(), hintPaint);
                }
                if (key.OpensClipboard) DrawClipboardHint(canvas, key.Bounds, hintInset);
            }
        }

        if (deletePointer >= 0) DrawDeleteSlide(canvas, radius, textOffset);
        if (sliding) DrawSlideEdges(canvas);
        if (popupKey is not null) DrawPopup(canvas, radius, textOffset);
    }

    // A slide is on, of the space bar or from Backspace: the keys do nothing meanwhile.
    bool Dimmed => sliding || deletePointer >= 0;

    // A bar under the arrow: shift is locked.
    void DrawShiftLock(Canvas canvas, RectF bounds)
    {
        var halfWidth = 6f * density;
        var top = bounds.CenterY() + 11f * density;
        flatPaint.Color = theme.OnAccent;
        canvas.DrawRoundRect(bounds.CenterX() - halfWidth, top, bounds.CenterX() + halfWidth, top + 2f * density, density, density, flatPaint);
    }

    // The rows the slider replaces: Backspace's own and the ones its lines are on. Split,
    // that is both halves and the gap between them: one half alone is too short a way.
    bool InDeleteTrack(int rowIndex) =>
        deletePointer >= 0 && rowIndex <= deleteRowIndex - deleteLowest && rowIndex >= deleteRowIndex - deleteLines;

    // The row a line of the slider is on.
    RectF DeleteLineBounds(int line) => Rows[deleteRowIndex - line][0].Bounds;

    // A track in place of each row, a mark for every word within reach, and Backspace
    // under the finger. The lines are read like text turned over: from the right, and
    // from Backspace's row upwards. The row below is apart from them: its marks are the
    // words after the cursor.
    void DrawDeleteSlide(Canvas canvas, float radius, float textOffset)
    {
        var key = deleteKey!;
        var step = DeleteSlideStepDp * density;
        // The key follows the finger as far as the track goes.
        var moved = deleteX - deleteAnchorX;
        var left = Math.Clamp(key.Bounds.Left + moved, deleteTrack.Left, key.Bounds.Left);
        var halfWidth = 0.75f * density;

        for (var line = deleteLowest; line <= deleteLines; line++)
        {
            var bounds = DeleteLineBounds(line);
            keyPaint.Color = theme.FunctionKey;
            canvas.DrawRoundRect(deleteTrack.Left, bounds.Top, deleteTrack.Right, bounds.Bottom, radius, radius, keyPaint);
            SetColor(flatPaint, theme.Accent, DeleteTrackAlpha);
            canvas.DrawRoundRect(deleteTrack.Left, bounds.Top, deleteTrack.Right, bounds.Bottom, radius, radius, flatPaint);
            // What the key has passed: all of the lines below its own.
            if (line == deleteLine || (line >= 0 && line < deleteLine))
            {
                SetColor(flatPaint, theme.Accent, DeleteSweptAlpha);
                canvas.DrawRoundRect(line < deleteLine ? deleteTrack.Left : left, bounds.Top, deleteTrack.Right, bounds.Bottom, radius, radius, flatPaint);
            }

            // A mark for every word: it is reached when the key's left edge gets there, so
            // the marks still in sight are the words left to reach.
            var words = line < 0 ? deleteAfterMax : Math.Min(deletePerLine, deleteMax - line * deletePerLine);
            var reached = line < 0 ? -deleteIndex : deleteIndex - line * deletePerLine;
            var cy = bounds.CenterY();
            for (var word = 1; word <= words; word++)
            {
                var x = key.Bounds.Left - word * step;
                var halfHeight = (word % 5 == 0 ? 7f : 4f) * density;
                if (word <= reached) SetColor(flatPaint, theme.Accent, 255);
                else SetColor(flatPaint, theme.Text, SecondaryAlpha);
                canvas.DrawRoundRect(x - halfWidth, cy - halfHeight, x + halfWidth, cy + halfHeight, halfWidth, halfWidth, flatPaint);
            }
        }

        var own = DeleteLineBounds(deleteLine);
        deleteThumb.Set(left, own.Top, left + key.Bounds.Width(), own.Bottom);
        keyPaint.Color = theme.Accent;
        canvas.DrawRoundRect(deleteThumb, radius, radius, keyPaint);
        SetColor(textPaint, theme.OnAccent, 255);
        // On the row below the key deletes forwards, and says so where the font can.
        var forwards = deleteLine < 0 && (forwardDeleteSign ??= textPaint.HasGlyph(ForwardDeleteSign));
        canvas.DrawText(forwards ? ForwardDeleteSign : key.Label, deleteThumb.CenterX(), deleteThumb.CenterY() - textOffset, textPaint);
    }

    const string ForwardDeleteSign = "\u2326";

    // The two edges of the keyboard, which the space-bar slide takes for the ends of the line.
    void DrawSlideEdges(Canvas canvas)
    {
        var width = SlideEdgeWidthDp * density;
        var top = Rows[0][0].Bounds.Top;
        var bottom = Rows[^1][0].Bounds.Bottom;
        SetColor(flatPaint, theme.Accent, slideEdge < 0 ? 255 : SlideEdgeAlpha);
        canvas.DrawRoundRect(0f, top, width, bottom, width / 2f, width / 2f, flatPaint);
        SetColor(flatPaint, theme.Accent, slideEdge > 0 ? 255 : SlideEdgeAlpha);
        canvas.DrawRoundRect(Width - width, top, Width, bottom, width / 2f, width / 2f, flatPaint);
    }

    // A tiny clipboard where the other keys show their long-press character.
    void DrawClipboardHint(Canvas canvas, RectF bounds, float inset)
    {
        var width = 7f * density;
        var height = 9f * density;
        var left = bounds.Right - inset - width;
        var top = bounds.Top + inset + density;
        var corner = 1.5f * density;

        SetColor(hintIconPaint, theme.Text, Dimmed ? DimmedLabelAlpha / 2 : SecondaryAlpha);
        hintIconPaint.SetStyle(Paint.Style.Stroke);
        canvas.DrawRoundRect(left, top + density, left + width, top + height, corner, corner, hintIconPaint);
        hintIconPaint.SetStyle(Paint.Style.Fill);
        canvas.DrawRoundRect(left + width / 2f - 1.8f * density, top, left + width / 2f + 1.8f * density, top + 2.2f * density, density * 0.8f, density * 0.8f, hintIconPaint);
    }

    // Alpha goes after the color: setting a color resets it.
    static void SetColor(Paint paint, Color color, int alpha)
    {
        paint.Color = color;
        paint.Alpha = alpha;
    }

    // The mode's name between two chevrons, which hint that a sideways swipe switches it.
    void DrawSpaceLabel(Canvas canvas, RectF bounds)
    {
        var label = SpaceLabel();
        SetColor(smallTextPaint, theme.Text, SecondaryAlpha);

        // With the no-learning suffix the label is wider than the bar: shrink it to fit.
        var fullSize = smallTextPaint.TextSize;
        var available = bounds.Width() - 2f * SpaceLabelInsetDp * density;
        var width = smallTextPaint.MeasureText(label);
        if (width > available)
        {
            smallTextPaint.TextSize = fullSize * available / width;
            width = available;
        }
        var baseline = bounds.CenterY() - (smallTextPaint.Descent() + smallTextPaint.Ascent()) / 2f;
        canvas.DrawText(label, bounds.CenterX(), baseline, smallTextPaint);
        smallTextPaint.TextSize = fullSize;

        var inset = ChevronInsetDp * density;
        var chevronWidth = ChevronWidthDp * density;
        var halfHeight = ChevronHalfHeightDp * density;
        // No room for them next to a long label.
        if (width / 2f + chevronWidth > bounds.Width() / 2f - inset - chevronWidth) return;

        var cy = bounds.CenterY();
        chevrons.Reset();
        chevrons.MoveTo(bounds.Left + inset + chevronWidth, cy - halfHeight);
        chevrons.LineTo(bounds.Left + inset, cy);
        chevrons.LineTo(bounds.Left + inset + chevronWidth, cy + halfHeight);
        chevrons.MoveTo(bounds.Right - inset - chevronWidth, cy - halfHeight);
        chevrons.LineTo(bounds.Right - inset, cy);
        chevrons.LineTo(bounds.Right - inset - chevronWidth, cy + halfHeight);
        SetColor(chevronPaint, theme.Text, SecondaryAlpha);
        canvas.DrawPath(chevrons, chevronPaint);
    }

    // Four arrowheads pointing outwards, in place of the space bar's label.
    void DrawSlideMarks(Canvas canvas, RectF bounds)
    {
        var size = 6f * density;
        // Closer together on the narrow bar of the split layout.
        var offset = Math.Min(28f * density, bounds.Width() / 2f - size - 8f * density);
        var cx = bounds.CenterX();
        var cy = bounds.CenterY();

        slideMark.Reset();
        slideMark.MoveTo(cx - offset - size, cy);
        slideMark.LineTo(cx - offset, cy - size);
        slideMark.LineTo(cx - offset, cy + size);
        slideMark.Close();
        slideMark.MoveTo(cx + offset + size, cy);
        slideMark.LineTo(cx + offset, cy - size);
        slideMark.LineTo(cx + offset, cy + size);
        slideMark.Close();

        var lineSize = 5f * density;
        var lineOffset = 9f * density;
        slideMark.MoveTo(cx, cy - lineOffset - lineSize);
        slideMark.LineTo(cx - lineSize, cy - lineOffset);
        slideMark.LineTo(cx + lineSize, cy - lineOffset);
        slideMark.Close();
        slideMark.MoveTo(cx, cy + lineOffset + lineSize);
        slideMark.LineTo(cx - lineSize, cy + lineOffset);
        slideMark.LineTo(cx + lineSize, cy + lineOffset);
        slideMark.Close();
        canvas.DrawPath(slideMark, slideMarkPaint);
    }

    // Drawn above the held key. For the top row that is outside this view, over the
    // candidate strip, which is why the parent must not clip its children.
    void DrawPopup(Canvas canvas, float radius, float textOffset)
    {
        keyPaint.Color = theme.Popup;
        canvas.DrawRoundRect(popupBounds, radius, radius, keyPaint);

        var cellWidth = popupBounds.Width() / popupAlternates.Length;
        for (var i = 0; i < popupAlternates.Length; i++)
        {
            var slot = popupLeftward ? popupAlternates.Length - 1 - i : i;
            var left = popupBounds.Left + slot * cellWidth;
            if (i == popupIndex)
            {
                flatPaint.Color = theme.Accent;
                popupCell.Set(left, popupBounds.Top, left + cellWidth, popupBounds.Bottom);
                canvas.DrawRoundRect(popupCell, radius, radius, flatPaint);
            }
            SetColor(textPaint, i == popupIndex ? theme.OnAccent : theme.Text, 255);
            canvas.DrawText(popupAlternates[i].Label, left + cellWidth / 2f, popupBounds.CenterY() - textOffset, textPaint);
        }
    }

    string SpaceLabel()
    {
        if (!japanese) return LatinName;
        return learningDisabled ? JapaneseName + LearningDisabledSuffix : JapaneseName;
    }

    string DisplayLabel(Key key)
    {
        if (japanese && key.JapaneseLabel is not null) return key.JapaneseLabel;
        return key.Kind == KeyKind.Character ? key.Output : key.Label;
    }

    KeyAlternate[] AlternatesFor(Key key) => japanese && key.JapaneseAlternates is not null ? key.JapaneseAlternates : key.Alternates;

    Color ColorFor(Key key)
    {
        if (sliding && key == holdKey) return theme.Accent;
        if (Array.IndexOf(pressed, key) >= 0) return theme.Pressed;
        if (key.Kind == KeyKind.Shift && shifted) return theme.Accent;
        return key.Kind is KeyKind.Character or KeyKind.Space ? theme.Key : theme.FunctionKey;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;

        var index = e.ActionIndex;
        var id = e.GetPointerId(index);

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
            case MotionEventActions.PointerDown:
                Perf.TouchDown(SystemClock.UptimeMillis() - e.EventTime);
                // A new finger landing commits whatever is still held, so fast
                // overlapping taps keep their order.
                CommitAll();
                if (id < MaxPointers)
                {
                    var x = e.GetX(index);
                    var key = FindKey(x, e.GetY(index));
                    pressed[id] = key;
                    downX[id] = x;
                    downY[id] = e.GetY(index);
                    downTime[id] = e.EventTime;
                    if (key is not null)
                    {
                        if (key.Kind is KeyKind.Space or KeyKind.Backspace || key.OpensClipboard || AlternatesFor(key).Length > 0 || OffersCommitForms(key)) ArmHold(id, key, x, downY[id]);
                    }
                }
                Invalidate();
                return true;

            case MotionEventActions.Move:
                for (var i = 0; i < e.PointerCount; i++)
                {
                    if (TrackMove(e.GetPointerId(i), e.GetX(i), e.GetY(i), e.EventTime)) break;
                }
                return true;

            case MotionEventActions.Up:
            case MotionEventActions.PointerUp:
                if (id < MaxPointers) Commit(id);
                Invalidate();
                return true;

            case MotionEventActions.Cancel:
                CancelAll();
                return true;
        }

        return true;
    }

    // Returns true when the move ended every touch (the keyboard is being dismissed).
    bool TrackMove(int id, float x, float y, long time)
    {
        if (id >= MaxPointers) return false;
        var key = pressed[id];
        if (key is null) return false;

        if (id == deletePointer)
        {
            TrackDeleteSlide(x, y);
            return false;
        }

        if (id == holdPointer)
        {
            if (sliding)
            {
                TrackSlide(x, y);
                return false;
            }
            if (popupKey is not null)
            {
                TrackPopup(x);
                return false;
            }
            // Where the slider starts counting from, should the hold complete.
            slideX = x;
            slideY = y;
        }

        var dx = x - downX[id];
        var dy = y - downY[id];

        if (dy >= DismissSwipeDp * density && dy > Math.Abs(dx) * 2f && time - downTime[id] <= DismissSwipeMs)
        {
            CancelAll();
            DismissRequested?.Invoke();
            return true;
        }

        if (key.Kind == KeyKind.Space && Math.Abs(dx) >= SwitchSwipeDp * density && Math.Abs(dx) > Math.Abs(dy) * 2f)
        {
            // The swipe replaces the space: releasing after it types nothing.
            pressed[id] = null;
            if (id == holdPointer) EndHold();
            ModeSwitchRequested?.Invoke();
            Invalidate();
        }

        return false;
    }

    // Backspace was held: its row becomes the slider, if there is something to slide over.
    void StartDeleteSlide(int pointerId, Key key, float x, float y)
    {
        var (max, after) = DeleteSlideStarted?.Invoke() ?? default;
        var rowIndex = Array.FindIndex(Rows, row => Array.IndexOf(row, key) >= 0);
        // The words after the cursor need a row below to be on.
        if (rowIndex + 1 >= Rows.Length) after = 0;
        if (max <= 0 && after <= 0) return;

        deletePointer = pointerId;
        deleteKey = key;
        deleteRowIndex = rowIndex;
        deleteMax = Math.Max(0, max);
        deleteIndex = 0;
        deleteLine = 0;
        deleteLines = 0;
        deleteLowest = 0;
        // Steps are counted from where the finger is now, not from where it landed.
        deleteAnchorX = x;

        // The track is as long as the row, from its first key to Backspace.
        var left = key.Bounds.Left;
        foreach (var other in Rows[deleteRowIndex]) left = Math.Min(left, other.Bounds.Left);
        deleteTrack.Set(left, key.Bounds.Top, key.Bounds.Right, key.Bounds.Bottom);

        // A line holds the words the key passes on its way to the end of the track. Words
        // beyond that are on the lines above, as far as there are rows for them.
        var step = DeleteSlideStepDp * density;
        deletePerLine = Math.Max(1, (int)((key.Bounds.Left - left - KeyRadiusDp * density) / step));
        deleteLines = deleteMax == 0 ? 0 : Math.Min(deleteRowIndex, (deleteMax - 1) / deletePerLine);
        // There is one row below at most, so after the cursor the slide has one line.
        deleteAfterMax = Math.Min(Math.Max(0, after), deletePerLine);
        deleteLowest = deleteAfterMax > 0 ? -1 : 0;
        TrackDeleteSlide(x, y);
    }

    // No word is reached where the slide starts, and none to the right of that. A line
    // above Backspace's own starts from all the words of the lines below it; the row below
    // counts the words after the cursor instead.
    void TrackDeleteSlide(float x, float y)
    {
        deleteX = x;
        var slack = DeleteLineSlackDp * density;
        while (deleteLine < deleteLines && y <= DeleteLineEdge(deleteLine + 1) - slack) deleteLine++;
        while (deleteLine > deleteLowest && y >= DeleteLineEdge(deleteLine) + slack) deleteLine--;

        var travelled = deleteAnchorX - x;
        var steps = travelled <= 0f ? 0 : Math.Min(deletePerLine, (int)(travelled / (DeleteSlideStepDp * density)));
        var index = deleteLine < 0 ? -Math.Min(deleteAfterMax, steps) : Math.Min(deleteMax, deleteLine * deletePerLine + steps);
        if (index != deleteIndex)
        {
            deleteIndex = index;
            DeleteSlideMoved?.Invoke(index);
        }
        Invalidate();
    }

    // Where a line meets the one below it: half way between the two rows.
    float DeleteLineEdge(int line) => (DeleteLineBounds(line).Bottom + DeleteLineBounds(line - 1).Top) / 2f;

    void EndDeleteSlide(bool apply)
    {
        if (deletePointer < 0) return;
        deletePointer = -1;
        deleteKey = null;
        deleteLines = 0;
        deleteLowest = 0;
        DeleteSlideEnded?.Invoke(apply);
        Invalidate();
    }

    void CommitAll()
    {
        for (var i = 0; i < MaxPointers; i++) Commit(i);
    }

    void Commit(int pointerId)
    {
        var key = pressed[pointerId];
        if (key is null) return;
        pressed[pointerId] = null;

        if (pointerId == deletePointer)
        {
            // The slide deletes what it reached. The key itself deletes nothing after it.
            EndDeleteSlide(true);
            return;
        }

        if (pointerId == holdPointer)
        {
            var slid = sliding;
            var alternate = popupKey is null ? null : (KeyAlternate?)popupAlternates[popupIndex];
            var index = popupIndex;
            EndHold();

            // A slide replaces the space: releasing after one types nothing.
            if (slid) return;
            if (alternate is not null && key.Kind == KeyKind.Enter)
            {
                // The first one is the key itself: it goes on as if it had been tapped.
                if (index > 0)
                {
                    KanaCommitRequested?.Invoke(index == 2);
                    return;
                }
            }
            else if (alternate is { } chosen)
            {
                KeyCommitted?.Invoke(new Key(KeyKind.Character, chosen.Output) { Direct = chosen.Direct });
                return;
            }
        }

        switch (key.Kind)
        {
            case KeyKind.Shift:
                TapShift();
                return;
            case KeyKind.Layer:
                SetLayer(key.TargetLayer);
                return;
        }

        KeyCommitted?.Invoke(key);

        // Shift is one-shot unless locked: it drops after the next letter.
        if (shifted && !shiftLocked && key.Kind == KeyKind.Character) SetShifted(false);
    }

    // One tap sets shift for the next letter, a second one right after it locks it, and a
    // tap on a shift that is set in either way clears it.
    void TapShift()
    {
        var now = SystemClock.UptimeMillis();
        if (shifted && !shiftLocked && now - shiftTapTime <= ShiftLockMs) shiftLocked = true;
        else SetShifted(!shifted);
        shiftTapTime = now;
    }

    // Drops every touch without typing anything.
    void CancelAll()
    {
        EndDeleteSlide(false);
        EndHold();
        Array.Clear(pressed);
        Invalidate();
    }

    void ArmHold(int pointerId, Key key, float x, float y)
    {
        EndHold();
        holdPointer = pointerId;
        holdKey = key;
        slideX = x;
        slideY = y;
        PostDelayed(holdAction, HoldMs);
    }

    void OnHold()
    {
        if (holdPointer < 0 || holdKey is null || sliding || popupKey is not null) return;

        if (holdKey.Kind == KeyKind.Backspace)
        {
            // The slide keeps track of its finger itself. With nothing to slide over the
            // key stays an ordinary key: releasing it deletes one character.
            var (pointer, key, x, y) = (holdPointer, holdKey, slideX, slideY);
            EndHold();
            StartDeleteSlide(pointer, key, x, y);
            return;
        }

        if (holdKey.OpensClipboard)
        {
            // The hold replaces the key: releasing after it does not switch the layer.
            pressed[holdPointer] = null;
            EndHold();
            ClipboardRequested?.Invoke();
            return;
        }

        if (holdKey.Kind == KeyKind.Space)
        {
            sliding = true;
            slideEdge = 0;
            // Steps are counted from where the finger is now, not from where it landed.
            slideAnchorX = slideX;
            slideAnchorY = slideY;
        }
        else if (holdKey.Kind == KeyKind.Enter)
        {
            if (KanaCommitOffered?.Invoke() == true) OpenPopup(holdKey, commitForms);
        }
        else
        {
            OpenPopup(holdKey, AlternatesFor(holdKey));
        }
        Invalidate();
    }

    // Only Japanese has kana to commit something as.
    bool OffersCommitForms(Key key) => japanese && key.Kind == KeyKind.Enter;

    void EndHold()
    {
        if (holdPointer < 0) return;
        holdPointer = -1;
        holdKey = null;
        sliding = false;
        popupKey = null;
        RemoveCallbacks(holdAction);
        Invalidate();
    }

    // The two axes are counted independently, so the finger can go around a corner.
    void TrackSlide(float x, float y)
    {
        // An edge of the keyboard is the end of the line, once for every time the finger
        // gets there. Nothing is counted sideways until it is well away from it again.
        var edge = SlideEdgeDp * density;
        var side = x <= edge ? -1 : x >= Width - edge ? 1 : 0;
        if (side != 0 && side != slideEdge)
        {
            slideEdge = side;
            LineEdgeReached?.Invoke(side);
            Invalidate();
        }
        else if (slideEdge != 0)
        {
            var slack = SlideEdgeSlackDp * density;
            if (x > edge + slack && x < Width - edge - slack)
            {
                slideEdge = 0;
                Invalidate();
            }
        }
        if (slideEdge != 0) slideAnchorX = x;

        var step = SlideStepDp * density;
        while (x - slideAnchorX >= step)
        {
            slideAnchorX += step;
            CursorMoved?.Invoke(1, 0);
        }
        while (slideAnchorX - x >= step)
        {
            slideAnchorX -= step;
            CursorMoved?.Invoke(-1, 0);
        }

        var lineStep = SlideLineStepDp * density;
        while (y - slideAnchorY >= lineStep)
        {
            slideAnchorY += lineStep;
            CursorMoved?.Invoke(0, 1);
        }
        while (slideAnchorY - y >= lineStep)
        {
            slideAnchorY -= lineStep;
            CursorMoved?.Invoke(0, -1);
        }
    }

    void OpenPopup(Key key, KeyAlternate[] alternates)
    {
        if (alternates.Length == 0) return;

        popupKey = key;
        popupAlternates = alternates;
        popupIndex = 0;

        var margin = SidePaddingDp * density;
        var cell = Math.Max(key.Bounds.Width(), PopupMinCellDp * density);
        var width = Math.Min(cell * alternates.Length, Width - margin * 2);
        var height = Math.Min(key.Bounds.Height(), PopupHeightDp * density);

        // The first alternate sits over the key; the rest extend toward the side with more room.
        popupLeftward = key.Bounds.CenterX() > Width / 2f;
        var left = popupLeftward ? key.Bounds.CenterX() + cell / 2f - width : key.Bounds.CenterX() - cell / 2f;
        left = Math.Clamp(left, margin, Width - margin - width);
        var bottom = key.Bounds.Top - 2f * density;
        popupBounds.Set(left, bottom - height, left + width, bottom);
    }

    void TrackPopup(float x)
    {
        var cellWidth = popupBounds.Width() / popupAlternates.Length;
        var slot = Math.Clamp((int)((x - popupBounds.Left) / cellWidth), 0, popupAlternates.Length - 1);
        var index = popupLeftward ? popupAlternates.Length - 1 - slot : slot;
        if (index == popupIndex) return;
        popupIndex = index;
        Invalidate();
    }

    void SetShifted(bool value)
    {
        shifted = value;
        if (!value) shiftLocked = false;
        foreach (var row in layers[LayerLetters])
        {
            foreach (var key in row)
            {
                if (key.Kind == KeyKind.Character && key.Label.Length == 1 && char.IsAsciiLetter(key.Label[0]))
                {
                    key.Output = value ? key.Label.ToUpperInvariant() : key.Label;
                }
            }
        }
    }

    Key? FindKey(float x, float y)
    {
        // Nearest key wins, so touches landing in the gaps still hit something.
        Key? nearest = null;
        var best = float.MaxValue;
        foreach (var row in Rows)
        {
            foreach (var key in row)
            {
                var dx = Math.Max(Math.Max(key.Bounds.Left - x, 0f), x - key.Bounds.Right);
                var dy = Math.Max(Math.Max(key.Bounds.Top - y, 0f), y - key.Bounds.Bottom);
                var distance = dx * dx + dy * dy;
                if (distance < best)
                {
                    best = distance;
                    nearest = key;
                }
            }
        }
        // Between the halves there is nothing to hit.
        var stray = SplitStrayDp * density;
        if (split && best > stray * stray) return null;
        return nearest;
    }
}
