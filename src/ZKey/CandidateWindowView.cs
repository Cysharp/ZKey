using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using ZKey.Mozc;

namespace ZKey;

// The candidates of the physical-keyboard mode: a short list, one candidate a row, in a
// window of its own next to the text being typed, as on a PC. The view is exactly as large
// as the list; the service gives the window that size and puts it by the cursor.
//
// With nothing to list it can show the input mode for a moment after a switch.
public sealed class CandidateWindowView : View
{
    // While only suggesting, and while the conversion is going through its candidates.
    const int SuggestionRows = 6;
    const int ConversionRows = 9;
    // On a low screen there is less room than that above or below the text.
    const int FewestRows = 3;

    const float RowHeightDp = 34f;
    const float TextSizeDp = 15f;
    const float HorizontalPaddingDp = 14f;
    const float VerticalPaddingDp = 5f;
    const float CornerDp = 10f;
    const float RowInsetDp = 4f;
    const float RowCornerDp = 7f;
    const float MinWidthDp = 96f;
    const float MaxWidthDp = 360f;
    const float CountHeightDp = 20f;
    const float CountTextSizeDp = 11f;
    const float BadgeSizeDp = 40f;
    const float BadgeTextSizeDp = 17f;
    const int OtherAlpha = 190;
    const int CountAlpha = 130;
    const float OfferLineGapDp = 4f;
    const float OfferLineWidthDp = 1.5f;
    const int LongPressMs = 400;

    readonly float density;
    readonly KeyboardTheme theme;
    readonly TextPaint textPaint = new(PaintFlags.AntiAlias);
    readonly Paint fillPaint = new(PaintFlags.AntiAlias);
    readonly Paint borderPaint = new(PaintFlags.AntiAlias);
    readonly RectF bounds = new();
    readonly Action longPress;

    List<MozcCandidate> candidates = [];
    // The rows on screen: candidates[first .. first + rows.Length], cut to the width.
    string[] rows = [];
    int first;
    int focused = -1;
    int pressed = -1;
    bool offered;
    bool longPressed;
    // "3/42" under the rows while the conversion has more candidates than rows.
    string? count;
    string? badge;
    int maxRows = ConversionRows;

    public Action<MozcCandidate>? CandidateSelected { get; set; }

    // A candidate was held down. The touch that did it selects nothing.
    public Action<MozcCandidate>? CandidateLongPressed { get; set; }

    // The size the window should have; both are 0 with nothing to show.
    public int DesiredWidth { get; private set; }
    public int DesiredHeight { get; private set; }

    public bool HasContent => rows.Length > 0 || badge is not null;

    // The height of a full page of candidates.
    public int FullHeight => (int)MathF.Ceiling((VerticalPaddingDp * 2 + RowHeightDp * ConversionRows + CountHeightDp) * density);

    // How far in from the left edge the candidates' text begins.
    public float TextInset => HorizontalPaddingDp * density;

    public CandidateWindowView(Context context, KeyboardTheme theme) : base(context)
    {
        this.theme = theme;
        longPress = OnLongPress;
        density = context.Resources!.DisplayMetrics!.Density;
        borderPaint.SetStyle(Paint.Style.Stroke);
        borderPaint.StrokeWidth = Math.Max(1f, density * 0.75f);
        borderPaint.Color = theme.Divider;
    }

    public void SetCandidates(List<MozcCandidate> items, int focusedIndex, bool firstIsOffer = false)
    {
        candidates = items;
        focused = focusedIndex >= 0 && focusedIndex < items.Count ? focusedIndex : -1;
        offered = firstIsOffer && items.Count > 0;
        pressed = -1;
        RemoveCallbacks(longPress);

        // The page the focused candidate is on; the first rows while nothing has the focus.
        var size = Math.Min(maxRows, focused >= 0 ? ConversionRows : SuggestionRows);
        first = focused >= 0 ? focused / size * size : 0;
        var shown = Math.Min(size, items.Count - first);
        count = focused >= 0 && items.Count > size ? $"{focused + 1}/{items.Count}" : null;

        textPaint.TextSize = TextSizeDp * density;
        var padding = HorizontalPaddingDp * density;
        var maxText = Math.Min(MaxWidthDp * density, Resources!.DisplayMetrics!.WidthPixels * 0.8f) - padding * 2;
        var widest = 0f;
        rows = new string[Math.Max(0, shown)];
        for (var i = 0; i < rows.Length; i++)
        {
            var value = items[first + i].Value;
            var width = textPaint.MeasureText(value);
            if (width > maxText)
            {
                value = TextUtils.Ellipsize(value, textPaint, maxText, TextUtils.TruncateAt.End) ?? value;
                width = textPaint.MeasureText(value);
            }
            rows[i] = value;
            widest = Math.Max(widest, width);
        }

        Resize(widest + padding * 2);
    }

    // Keeps the list within this height (in pixels), by showing fewer rows a page.
    public void FitInto(int height)
    {
        var fitting = (int)((height / density - VerticalPaddingDp * 2 - CountHeightDp) / RowHeightDp);
        var value = Math.Clamp(fitting, FewestRows, ConversionRows);
        if (value == maxRows) return;
        maxRows = value;
        SetCandidates(candidates, focused, offered);
    }

    // The input mode, shown while there are no candidates. Null takes it away.
    public void SetBadge(string? text)
    {
        if (badge == text) return;
        badge = text;
        if (rows.Length == 0) Resize(0);
        else Invalidate();
    }

    void Resize(float rowsWidth)
    {
        if (rows.Length > 0)
        {
            DesiredWidth = (int)MathF.Ceiling(Math.Max(MinWidthDp * density, rowsWidth));
            DesiredHeight = (int)MathF.Ceiling((VerticalPaddingDp * 2 + RowHeightDp * rows.Length + (count is null ? 0 : CountHeightDp)) * density);
        }
        else if (badge is not null)
        {
            DesiredWidth = DesiredHeight = (int)(BadgeSizeDp * density);
        }
        else
        {
            DesiredWidth = DesiredHeight = 0;
        }

        RequestLayout();
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        => SetMeasuredDimension(Math.Max(1, DesiredWidth), Math.Max(1, DesiredHeight));

    protected override void OnDraw(Canvas canvas)
    {
        if (!HasContent) return;

        var inset = borderPaint.StrokeWidth / 2f;
        var corner = CornerDp * density;
        bounds.Set(inset, inset, DesiredWidth - inset, DesiredHeight - inset);
        fillPaint.Color = theme.Popup;
        canvas.DrawRoundRect(bounds, corner, corner, fillPaint);
        canvas.DrawRoundRect(bounds, corner, corner, borderPaint);

        if (rows.Length == 0)
        {
            textPaint.TextSize = BadgeTextSizeDp * density;
            textPaint.TextAlign = Paint.Align.Center;
            textPaint.Color = theme.Text;
            canvas.DrawText(badge!, DesiredWidth / 2f, DesiredHeight / 2f - (textPaint.Descent() + textPaint.Ascent()) / 2f, textPaint);
            return;
        }

        textPaint.TextSize = TextSizeDp * density;
        textPaint.TextAlign = Paint.Align.Left;
        var rowHeight = RowHeightDp * density;
        var top = VerticalPaddingDp * density;
        var padding = HorizontalPaddingDp * density;
        var rowInset = RowInsetDp * density;
        var rowCorner = RowCornerDp * density;
        var textOffset = rowHeight / 2f - (textPaint.Descent() + textPaint.Ascent()) / 2f;

        for (var i = 0; i < rows.Length; i++)
        {
            var index = first + i;
            var rowTop = top + rowHeight * i;

            if (index == pressed || index == focused)
            {
                fillPaint.Color = index == pressed ? theme.CandidatePressed : theme.Accent;
                bounds.Set(rowInset, rowTop + density, DesiredWidth - rowInset, rowTop + rowHeight - density);
                canvas.DrawRoundRect(bounds, rowCorner, rowCorner, fillPaint);
            }

            if (index == focused && index != pressed)
            {
                textPaint.Color = theme.OnAccent;
            }
            else
            {
                // Alpha goes after the color: setting a color resets it.
                textPaint.Color = theme.Text;
                // Toned down, except Mozc's first.
                if (index > (offered ? 1 : 0)) textPaint.Alpha = OtherAlpha;

                // A correction of what was typed, not one of Mozc's: over a line.
                if (offered && index == 0 && index != pressed)
                {
                    var lineY = rowTop + textOffset + OfferLineGapDp * density;
                    fillPaint.Color = theme.Accent;
                    canvas.DrawRect(padding, lineY, padding + textPaint.MeasureText(rows[i]), lineY + OfferLineWidthDp * density, fillPaint);
                }
            }
            canvas.DrawText(rows[i], padding, rowTop + textOffset, textPaint);
        }

        if (count is not null)
        {
            textPaint.TextSize = CountTextSizeDp * density;
            textPaint.TextAlign = Paint.Align.Right;
            textPaint.Color = theme.Text;
            textPaint.Alpha = CountAlpha;
            var countTop = top + rowHeight * rows.Length;
            canvas.DrawText(count, DesiredWidth - padding, countTop + CountHeightDp * density / 2f - (textPaint.Descent() + textPaint.Ascent()) / 2f, textPaint);
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;
        if (rows.Length == 0) return true;

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                pressed = IndexAt(e.GetY());
                longPressed = false;
                RemoveCallbacks(longPress);
                if (pressed >= 0 && CandidateLongPressed is not null) PostDelayed(longPress, LongPressMs);
                Invalidate();
                return true;

            case MotionEventActions.Up:
                var index = pressed;
                pressed = -1;
                RemoveCallbacks(longPress);
                Invalidate();
                if (!longPressed && index >= 0 && index == IndexAt(e.GetY())) CandidateSelected?.Invoke(candidates[index]);
                return true;

            case MotionEventActions.Cancel:
                pressed = -1;
                RemoveCallbacks(longPress);
                Invalidate();
                return true;
        }

        return true;
    }

    void OnLongPress()
    {
        if (pressed < 0 || pressed >= candidates.Count) return;

        var candidate = candidates[pressed];
        longPressed = true;
        pressed = -1;
        Invalidate();
        CandidateLongPressed?.Invoke(candidate);
    }

    // The candidate of the row at this height, or -1.
    int IndexAt(float y)
    {
        var row = (int)MathF.Floor((y - VerticalPaddingDp * density) / (RowHeightDp * density));
        return row >= 0 && row < rows.Length ? first + row : -1;
    }
}
