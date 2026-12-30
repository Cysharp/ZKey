using Android.Content;
using Android.Graphics;
using Android.Views;

namespace ZKey;

// The bar above the clipboard list: back on the left, the two tabs in the middle and, on
// the history tab only, "clear history" on the right.
sealed class ClipHeaderView : View
{
    const string HistoryLabel = "\u5C65\u6B74"; // "History"
    const string PinnedLabel = "\u56FA\u5B9A"; // "Pinned"
    const string ClearLabel = "\u5C65\u6B74\u3092\u6D88\u53BB"; // "Clear history"

    const int ZoneNone = 0;
    const int ZoneBack = 1;
    const int ZoneHistory = 2;
    const int ZonePinned = 3;
    const int ZoneClear = 4;

    const float BackZoneDp = 56f;
    const float SidePaddingDp = 16f;
    const float TabPaddingDp = 16f;
    const float TabGapDp = 4f;
    const float PillHeightDp = 32f;
    const int SecondaryAlpha = 100;

    readonly float density;
    readonly KeyboardTheme theme;
    readonly Paint textPaint = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    readonly Paint strokePaint = new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round, StrokeJoin = Paint.Join.Round };
    readonly Paint fillPaint = new(PaintFlags.AntiAlias);
    readonly Android.Graphics.Path arrow = new();
    readonly RectF pill = new();
    readonly RectF historyTab = new();
    readonly RectF pinnedTab = new();
    bool pinnedSelected;
    int pressedZone;

    public Action? BackRequested { get; set; }
    public Action? ClearRequested { get; set; }
    // The argument is true for the pinned tab.
    public Action<bool>? TabRequested { get; set; }

    public ClipHeaderView(Context context, KeyboardTheme theme) : base(context)
    {
        this.theme = theme;
        density = context.Resources!.DisplayMetrics!.Density;
        textPaint.TextSize = 14f * density;
        strokePaint.SetStyle(Paint.Style.Stroke);
        strokePaint.StrokeWidth = 1.8f * density;
        strokePaint.Color = theme.Text;
    }

    public void SetPinnedSelected(bool value)
    {
        if (pinnedSelected == value) return;
        pinnedSelected = value;
        Invalidate();
    }

    float ClearZoneWidth => textPaint.MeasureText(ClearLabel) + SidePaddingDp * density * 2;

    // The two tabs side by side, centered.
    void LayOutTabs()
    {
        var padding = TabPaddingDp * density;
        var gap = TabGapDp * density;
        var historyWidth = textPaint.MeasureText(HistoryLabel) + padding * 2;
        var pinnedWidth = textPaint.MeasureText(PinnedLabel) + padding * 2;
        var halfHeight = PillHeightDp * density / 2f;
        var centerY = Height / 2f;
        var left = (Width - historyWidth - gap - pinnedWidth) / 2f;

        historyTab.Set(left, centerY - halfHeight, left + historyWidth, centerY + halfHeight);
        pinnedTab.Set(historyTab.Right + gap, centerY - halfHeight, historyTab.Right + gap + pinnedWidth, centerY + halfHeight);
    }

    protected override void OnDraw(Canvas canvas)
    {
        var centerY = Height / 2f;
        var baseline = centerY - (textPaint.Descent() + textPaint.Ascent()) / 2f;
        var pillHalfHeight = PillHeightDp * density / 2f;
        var pillInset = 6f * density;

        // An arrow pointing left: a shaft and a head.
        var backZone = BackZoneDp * density;
        if (pressedZone == ZoneBack)
        {
            fillPaint.Color = theme.CandidatePressed;
            pill.Set(pillInset, centerY - pillHalfHeight, backZone - pillInset, centerY + pillHalfHeight);
            canvas.DrawRoundRect(pill, pillHalfHeight, pillHalfHeight, fillPaint);
        }
        var half = 7f * density;
        var cx = backZone / 2f;
        arrow.Reset();
        arrow.MoveTo(cx + half, centerY);
        arrow.LineTo(cx - half, centerY);
        arrow.MoveTo(cx - half + 5.5f * density, centerY - 5.5f * density);
        arrow.LineTo(cx - half, centerY);
        arrow.LineTo(cx - half + 5.5f * density, centerY + 5.5f * density);
        canvas.DrawPath(arrow, strokePaint);

        LayOutTabs();
        DrawTab(canvas, historyTab, HistoryLabel, !pinnedSelected, pressedZone == ZoneHistory, baseline);
        DrawTab(canvas, pinnedTab, PinnedLabel, pinnedSelected, pressedZone == ZonePinned, baseline);

        // Pinned entries are never cleared, so their tab does not offer it.
        if (pinnedSelected) return;

        var clearZone = ClearZoneWidth;
        if (pressedZone == ZoneClear)
        {
            fillPaint.Color = theme.CandidatePressed;
            pill.Set(Width - clearZone + pillInset, centerY - pillHalfHeight, Width - pillInset, centerY + pillHalfHeight);
            canvas.DrawRoundRect(pill, pillHalfHeight, pillHalfHeight, fillPaint);
        }
        textPaint.Color = theme.Text;
        canvas.DrawText(ClearLabel, Width - clearZone / 2f, baseline, textPaint);
    }

    // The selected tab sits in a pill; the other one is only toned-down text.
    void DrawTab(Canvas canvas, RectF bounds, string label, bool selected, bool pressed, float baseline)
    {
        if (selected || pressed)
        {
            fillPaint.Color = selected ? theme.CandidatePressed : theme.Divider;
            canvas.DrawRoundRect(bounds, bounds.Height() / 2f, bounds.Height() / 2f, fillPaint);
        }
        // Alpha goes after the color: setting a color resets it.
        textPaint.Color = theme.Text;
        if (!selected) textPaint.Alpha = SecondaryAlpha;
        canvas.DrawText(label, bounds.CenterX(), baseline, textPaint);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                pressedZone = ZoneAt(e.GetX());
                Invalidate();
                break;

            case MotionEventActions.Up:
                var zone = pressedZone;
                pressedZone = ZoneNone;
                Invalidate();
                if (zone != ZoneNone && zone == ZoneAt(e.GetX())) Activate(zone);
                break;

            case MotionEventActions.Cancel:
                pressedZone = ZoneNone;
                Invalidate();
                break;
        }
        return true;
    }

    void Activate(int zone)
    {
        switch (zone)
        {
            case ZoneBack:
                BackRequested?.Invoke();
                break;
            case ZoneHistory:
                TabRequested?.Invoke(false);
                break;
            case ZonePinned:
                TabRequested?.Invoke(true);
                break;
            case ZoneClear:
                ClearRequested?.Invoke();
                break;
        }
    }

    // The whole height of the bar counts, only the horizontal position decides.
    int ZoneAt(float x)
    {
        if (x < BackZoneDp * density) return ZoneBack;
        LayOutTabs();
        if (x >= historyTab.Left && x < historyTab.Right) return ZoneHistory;
        if (x >= pinnedTab.Left && x < pinnedTab.Right) return ZonePinned;
        if (!pinnedSelected && x > Width - ClearZoneWidth) return ZoneClear;
        return ZoneNone;
    }
}
