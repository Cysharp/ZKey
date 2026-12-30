using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace ZKey;

// Takes the keyboard's place while open: a header with two tabs, and under it the texts of
// the chosen tab in a scrolling list. The history tab has what was copied lately, the
// pinned tab what was pinned from there. Tap a text to paste it; hold it for its buttons.
public sealed class ClipHistoryPanel : LinearLayout
{
    const string HistoryEmptyLabel = "\u30B3\u30D4\u30FC\u3057\u305F\u6587\u5B57\u304C\u3053\u3053\u306B\u4E26\u3073\u307E\u3059"; // "Copied text is listed here"
    const string PinnedEmptyLabel = "\u5C65\u6B74\u306E\u884C\u3092\u9577\u62BC\u3057\u3059\u308B\u3068\u56FA\u5B9A\u3067\u304D\u307E\u3059"; // "Hold a row of the history to pin it"

    readonly ClipHeaderView header;
    readonly ClipListView list;
    readonly ScrollView scroll;
    readonly List<ClipEntry> shown = [];
    IReadOnlyList<ClipEntry> all = [];
    int bottomInset;
    bool pinnedTab;

    public ClipHistoryPanel(Context context, KeyboardTheme theme, int headerHeight) : base(context)
    {
        Orientation = Orientation.Vertical;

        header = new ClipHeaderView(context, theme)
        {
            BackRequested = () => Closed?.Invoke(),
            ClearRequested = () => Cleared?.Invoke(),
            TabRequested = SelectTab,
        };
        list = new ClipListView(context, theme)
        {
            EntrySelected = entry => EntrySelected?.Invoke(entry),
            PinToggled = entry => PinToggled?.Invoke(entry),
            Removed = entry => Removed?.Invoke(entry),
        };
        scroll = new ScrollView(context) { VerticalScrollBarEnabled = false, OverScrollMode = OverScrollMode.Never };
        scroll.AddView(list, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        AddView(header, new LayoutParams(ViewGroup.LayoutParams.MatchParent, headerHeight));
        AddView(scroll, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    public Action? Closed { get; set; }
    public Action? Cleared { get; set; }
    public Action<ClipEntry>? EntrySelected { get; set; }
    public Action<ClipEntry>? PinToggled { get; set; }
    public Action<ClipEntry>? Removed { get; set; }

    // Shows the history tab from its top; called each time the panel opens.
    // bottomInset keeps the last entry clear of the navigation bar.
    public void Open(IReadOnlyList<ClipEntry> entries, int inset)
    {
        pinnedTab = false;
        header.SetPinnedSelected(false);
        SetEntries(entries, inset, true);
    }

    // After a change to the entries: the tab stays.
    public void SetEntries(IReadOnlyList<ClipEntry> entries, int inset, bool scrollToTop)
    {
        all = entries;
        bottomInset = inset;
        ShowTab(scrollToTop);
    }

    void SelectTab(bool pinned)
    {
        if (pinnedTab == pinned) return;
        pinnedTab = pinned;
        header.SetPinnedSelected(pinned);
        ShowTab(true);
    }

    void ShowTab(bool scrollToTop)
    {
        shown.Clear();
        foreach (var entry in all)
        {
            if (entry.Pinned == pinnedTab) shown.Add(entry);
        }
        list.SetEntries(shown, bottomInset, pinnedTab ? PinnedEmptyLabel : HistoryEmptyLabel);
        if (scrollToTop) scroll.ScrollTo(0, 0);
    }
}

// The entries, one rounded row each, as tall as it needs to be; the ScrollView around it
// does the scrolling. Holding a row puts two buttons on it, pin (or unpin) and delete.
sealed class ClipListView : View
{
    const string PinLabel = "\u56FA\u5B9A"; // "Pin"
    const string UnpinLabel = "\u56FA\u5B9A\u89E3\u9664"; // "Unpin"
    const string DeleteLabel = "\u524A\u9664"; // "Delete"

    const float SideMarginDp = 6f;
    const float RowGapDp = 6f;
    const float RowPaddingXDp = 16f;
    const float RowPaddingYDp = 11f;
    const float RowRadiusDp = 8f;
    const float ButtonHeightDp = 30f;
    const float ButtonPaddingDp = 12f;
    const float ButtonGapDp = 6f;
    const float EmptyHeightDp = 120f;
    const int MaxLines = 2;
    // Enough for two lines on any screen; laying out a whole long text would be wasted work.
    const int MaxLabelLength = 300;
    const int HoldMs = 350;
    const int SecondaryAlpha = 100;

    const int ButtonNone = 0;
    const int ButtonPin = 1;
    const int ButtonDelete = 2;

    readonly float density;
    readonly KeyboardTheme theme;
    readonly TextPaint textPaint = new(PaintFlags.AntiAlias);
    readonly Paint buttonTextPaint = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    readonly Paint rowPaint = new(PaintFlags.AntiAlias);
    readonly Paint fillPaint = new(PaintFlags.AntiAlias);
    readonly RectF rect = new();
    readonly RectF pinButton = new();
    readonly RectF deleteButton = new();
    readonly Action holdAction;

    IReadOnlyList<ClipEntry> entries = [];
    string emptyLabel = "";
    StaticLayout[] layouts = [];
    // Top of each row, plus the bottom of the last one.
    float[] tops = new float[1];
    int layoutWidth = -1;
    int bottomInset;

    int pressed = -1;
    int pressedButton;
    // The row showing its buttons, or -1.
    int actionRow = -1;
    // Set when a hold opened the buttons, so that the release after it does nothing.
    bool held;

    public Action<ClipEntry>? EntrySelected { get; set; }
    public Action<ClipEntry>? PinToggled { get; set; }
    public Action<ClipEntry>? Removed { get; set; }

    public ClipListView(Context context, KeyboardTheme theme) : base(context)
    {
        this.theme = theme;
        density = context.Resources!.DisplayMetrics!.Density;
        textPaint.TextSize = 15f * density;
        textPaint.Color = theme.Text;
        buttonTextPaint.TextSize = 13f * density;
        buttonTextPaint.Color = theme.Text;
        if (theme.KeyShadow.A > 0) rowPaint.SetShadowLayer(1.5f * density, 0f, density, theme.KeyShadow);
        holdAction = OnHold;
    }

    // emptyLabel is shown in place of the rows when there are none.
    public void SetEntries(IReadOnlyList<ClipEntry> items, int inset, string emptyLabel)
    {
        entries = items;
        this.emptyLabel = emptyLabel;
        bottomInset = inset;
        pressed = -1;
        actionRow = -1;
        layoutWidth = -1;
        RemoveCallbacks(holdAction);
        RequestLayout();
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = MeasureSpec.GetSize(widthMeasureSpec);
        if (width != layoutWidth) BuildLayouts(width);

        var height = entries.Count == 0 ? EmptyHeightDp * density : tops[entries.Count] + RowGapDp * density;
        SetMeasuredDimension(width, (int)MathF.Ceiling(height) + bottomInset);
    }

    void BuildLayouts(int width)
    {
        layoutWidth = width;
        var textWidth = Math.Max(1, width - (int)((SideMarginDp + RowPaddingXDp) * 2 * density));
        var gap = RowGapDp * density;
        var paddingY = RowPaddingYDp * density;

        layouts = new StaticLayout[entries.Count];
        if (tops.Length < entries.Count + 1) tops = new float[entries.Count + 1];

        var y = gap;
        for (var i = 0; i < entries.Count; i++)
        {
            var text = entries[i].Text.Trim();
            if (text.Length > MaxLabelLength) text = text[..MaxLabelLength];
            layouts[i] = StaticLayout.Builder.Obtain(text, 0, text.Length, textPaint, textWidth)!
                .SetMaxLines(MaxLines)!
                .SetEllipsize(TextUtils.TruncateAt.End)!
                .Build()!;
            tops[i] = y;
            y += layouts[i].Height + paddingY * 2 + gap;
        }
        // The bottom of the last row: the loop left y one gap below it.
        tops[entries.Count] = y - gap;
    }

    float RowBottom(int index) => tops[index] + layouts[index].Height + RowPaddingYDp * density * 2;

    protected override void OnDraw(Canvas canvas)
    {
        if (entries.Count == 0)
        {
            textPaint.TextAlign = Paint.Align.Center;
            textPaint.Alpha = SecondaryAlpha;
            canvas.DrawText(emptyLabel, Width / 2f, EmptyHeightDp * density / 2f, textPaint);
            textPaint.TextAlign = Paint.Align.Left;
            textPaint.Alpha = 255;
            return;
        }

        var side = SideMarginDp * density;
        var radius = RowRadiusDp * density;
        var paddingX = RowPaddingXDp * density;
        var paddingY = RowPaddingYDp * density;

        for (var i = 0; i < entries.Count; i++)
        {
            rect.Set(side, tops[i], Width - side, RowBottom(i));
            rowPaint.Color = i == pressed && pressedButton == ButtonNone ? theme.Pressed : theme.Key;
            canvas.DrawRoundRect(rect, radius, radius, rowPaint);

            var textRight = i == actionRow ? LayOutButtons(i) - ButtonGapDp * density : Width - side;
            canvas.Save();
            // The row's buttons cover the end of its text.
            canvas.ClipRect(side, rect.Top, textRight, rect.Bottom);
            canvas.Translate(side + paddingX, tops[i] + paddingY);
            layouts[i].Draw(canvas);
            canvas.Restore();

            if (i == actionRow) DrawButtons(canvas, entries[i]);
        }
    }

    // Places the two buttons at the right end of a row; returns where they start.
    float LayOutButtons(int index)
    {
        var padding = ButtonPaddingDp * density;
        var gap = ButtonGapDp * density;
        var halfHeight = ButtonHeightDp * density / 2f;
        var centerY = (tops[index] + RowBottom(index)) / 2f;
        var right = Width - SideMarginDp * density - gap * 1.5f;

        var deleteWidth = buttonTextPaint.MeasureText(DeleteLabel) + padding * 2;
        deleteButton.Set(right - deleteWidth, centerY - halfHeight, right, centerY + halfHeight);
        right = deleteButton.Left - gap;

        var pinWidth = buttonTextPaint.MeasureText(entries[index].Pinned ? UnpinLabel : PinLabel) + padding * 2;
        pinButton.Set(right - pinWidth, centerY - halfHeight, right, centerY + halfHeight);
        return pinButton.Left;
    }

    void DrawButtons(Canvas canvas, ClipEntry entry)
    {
        var radius = ButtonHeightDp * density / 2f;
        var textOffset = (buttonTextPaint.Descent() + buttonTextPaint.Ascent()) / 2f;

        fillPaint.Color = pressedButton == ButtonPin ? theme.Pressed : theme.CandidatePressed;
        canvas.DrawRoundRect(pinButton, radius, radius, fillPaint);
        canvas.DrawText(entry.Pinned ? UnpinLabel : PinLabel, pinButton.CenterX(), pinButton.CenterY() - textOffset, buttonTextPaint);

        fillPaint.Color = pressedButton == ButtonDelete ? theme.Pressed : theme.CandidatePressed;
        canvas.DrawRoundRect(deleteButton, radius, radius, fillPaint);
        canvas.DrawText(DeleteLabel, deleteButton.CenterX(), deleteButton.CenterY() - textOffset, buttonTextPaint);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                held = false;
                pressed = RowAt(e.GetY());
                pressedButton = ButtonAt(pressed, e.GetX(), e.GetY());
                // Holding a row opens its buttons; one that already shows them has nothing more to open.
                if (pressed >= 0 && pressed != actionRow) PostDelayed(holdAction, HoldMs);
                Invalidate();
                break;

            case MotionEventActions.Up:
                RemoveCallbacks(holdAction);
                var row = pressed;
                var button = pressedButton;
                pressed = -1;
                pressedButton = ButtonNone;
                Invalidate();
                if (held) break;
                Release(row, button, e.GetX(), e.GetY());
                break;

            // The scroll view takes the gesture over once it becomes a drag.
            case MotionEventActions.Cancel:
                RemoveCallbacks(holdAction);
                pressed = -1;
                pressedButton = ButtonNone;
                Invalidate();
                break;
        }
        return true;
    }

    void Release(int row, int button, float x, float y)
    {
        if (actionRow >= 0)
        {
            var entry = entries[actionRow];
            // A tap anywhere but on a button puts the buttons away, and does nothing else.
            var hit = row == actionRow && button != ButtonNone && button == ButtonAt(row, x, y);
            actionRow = -1;
            Invalidate();
            if (!hit) return;

            if (button == ButtonPin) PinToggled?.Invoke(entry);
            else Removed?.Invoke(entry);
            return;
        }

        if (row >= 0 && row == RowAt(y)) EntrySelected?.Invoke(entries[row]);
    }

    void OnHold()
    {
        if (pressed < 0) return;
        actionRow = pressed;
        pressed = -1;
        held = true;
        // The scroll view must not turn the rest of this touch into a scroll.
        Parent?.RequestDisallowInterceptTouchEvent(true);
        Invalidate();
    }

    int RowAt(float y)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (y >= tops[i] && y < RowBottom(i)) return i;
        }
        return -1;
    }

    int ButtonAt(int row, float x, float y)
    {
        if (row < 0 || row != actionRow) return ButtonNone;
        LayOutButtons(row);
        if (pinButton.Contains(x, y)) return ButtonPin;
        if (deleteButton.Contains(x, y)) return ButtonDelete;
        return ButtonNone;
    }
}
