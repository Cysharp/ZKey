using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using ZKey.Mozc;

namespace ZKey;

// One row of candidates drawn on a Canvas. It is as wide as its content (at least as wide as
// the HorizontalScrollView it sits in, which provides the scrolling and fling). While there
// are no candidates it can offer the clipboard's text as a chip instead, or show a label.
public sealed class CandidateStripView : View
{
    const float HorizontalPaddingDp = 16f;
    const float TextSizeDp = 15f;
    // Behind the focused or pressed candidate, and the clipboard chip's shape.
    const float PillHeightDp = 32f;
    const float PillInsetDp = 4f;
    // Every candidate but the first is toned down.
    const int OtherAlpha = 165;

    const float ChipMaxTextWidthDp = 200f;
    const float ChipPaddingDp = 14f;
    const float ChipIconWidthDp = 11f;
    const float ChipIconHeightDp = 14f;
    const float ChipIconGapDp = 7f;
    const int MaxClipLabelLength = 200;

    readonly float density;
    readonly KeyboardTheme theme;
    readonly TextPaint textPaint = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    readonly Paint fillPaint = new(PaintFlags.AntiAlias);
    readonly Paint iconPaint = new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round, StrokeJoin = Paint.Join.Round };
    readonly Rect clip = new();
    readonly RectF pill = new();
    readonly RectF chipBounds = new();

    List<MozcCandidate> candidates = [];
    // Left edge of each candidate, plus the right edge of the last one.
    float[] edges = new float[1];
    int focused = -1;
    int pressed = -1;
    // The first candidate is a correction of what was typed, not one of Mozc's: it is
    // written like Mozc's first, over a line in the accent color.
    bool offered;
    // None of the candidates is the one the next key would take: they are written alike.
    bool alike;
    const float OfferLineGapDp = 4f;
    const float OfferLineWidthDp = 1.5f;

    // Shortened to fit the chip; null when there is nothing to offer.
    string? clipLabel;
    bool chipPressed;
    // Shown toned down at the left while there is nothing else to show.
    string? idleLabel;
    const int IdleAlpha = 100;

    public Action<MozcCandidate>? CandidateSelected { get; set; }

    // A candidate was held down. The touch that did it selects nothing.
    public Action<MozcCandidate>? CandidateLongPressed { get; set; }
    const int LongPressMs = 400;
    readonly Action longPress;
    bool longPressed;
    public Action? ClipSelected { get; set; }

    public CandidateStripView(Context context, KeyboardTheme theme) : base(context)
    {
        this.theme = theme;
        longPress = OnLongPress;
        density = context.Resources!.DisplayMetrics!.Density;
        textPaint.TextSize = TextSizeDp * density;
        iconPaint.StrokeWidth = 1.4f * density;
    }

    public void SetCandidates(List<MozcCandidate> items, int focusedIndex, bool firstIsOffer = false, bool allAlike = false)
    {
        candidates = items;
        focused = focusedIndex;
        offered = firstIsOffer && items.Count > 0;
        alike = allAlike;
        pressed = -1;
        RemoveCallbacks(longPress);
        chipPressed = false;

        if (edges.Length < items.Count + 1) edges = new float[items.Count + 1];
        var padding = HorizontalPaddingDp * density;
        var x = 0f;
        for (var i = 0; i < items.Count; i++)
        {
            edges[i] = x;
            x += textPaint.MeasureText(items[i].Value) + padding * 2;
        }
        edges[items.Count] = x;

        RequestLayout();
        Invalidate();
    }

    // The clipboard's text, offered while there are no candidates. Null takes the chip away.
    public void SetClip(string? text)
    {
        string? label = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            var line = text.Length > MaxClipLabelLength ? text[..MaxClipLabelLength] : text;
            line = line.ReplaceLineEndings(" ").Trim();
            label = TextUtils.Ellipsize(line, textPaint, ChipMaxTextWidthDp * density, TextUtils.TruncateAt.End);
        }

        if (label == clipLabel) return;
        clipLabel = label;
        chipPressed = false;
        Invalidate();
    }

    public void SetIdleLabel(string? text)
    {
        if (idleLabel == text) return;
        idleLabel = text;
        Invalidate();
    }

    // Left edge of a candidate, for scrolling it into view.
    public int GetLeft(int index) => index >= 0 && index < candidates.Count ? (int)edges[index] : 0;

    public int GetRight(int index) => index >= 0 && index < candidates.Count ? (int)MathF.Ceiling(edges[index + 1]) : 0;

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = (int)MathF.Ceiling(edges[candidates.Count]);
        // The scroll view asks for exactly its own width when the content is narrower.
        if (MeasureSpec.GetMode(widthMeasureSpec) == MeasureSpecMode.Exactly) width = Math.Max(width, MeasureSpec.GetSize(widthMeasureSpec));
        SetMeasuredDimension(width, GetDefaultSize(SuggestedMinimumHeight, heightMeasureSpec));
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (candidates.Count == 0)
        {
            if (clipLabel is not null)
            {
                DrawChip(canvas, clipLabel);
            }
            else if (idleLabel is not null)
            {
                textPaint.Color = theme.Text;
                textPaint.Alpha = IdleAlpha;
                var x = HorizontalPaddingDp * density + textPaint.MeasureText(idleLabel) / 2f;
                canvas.DrawText(idleLabel, x, Height / 2f - (textPaint.Descent() + textPaint.Ascent()) / 2f, textPaint);
            }
            return;
        }

        canvas.GetClipBounds(clip);

        var centerY = Height / 2f;
        var baseline = centerY - (textPaint.Descent() + textPaint.Ascent()) / 2f;
        var pillHalfHeight = PillHeightDp * density / 2f;
        var pillInset = PillInsetDp * density;

        for (var i = 0; i < candidates.Count; i++)
        {
            var left = edges[i];
            var right = edges[i + 1];
            if (right < clip.Left) continue;
            if (left > clip.Right) break;

            if (i == pressed || i == focused)
            {
                fillPaint.Color = i == pressed ? theme.CandidatePressed : theme.Accent;
                pill.Set(left + pillInset, centerY - pillHalfHeight, right - pillInset, centerY + pillHalfHeight);
                canvas.DrawRoundRect(pill, pillHalfHeight, pillHalfHeight, fillPaint);
            }

            if (i == focused && i != pressed)
            {
                textPaint.Color = theme.OnAccent;
            }
            else
            {
                // Alpha goes after the color: setting a color resets it.
                var offer = offered && i == 0;
                textPaint.Color = theme.Text;
                // Toned down, except Mozc's first.
                if (i > (offered ? 1 : 0) && !alike) textPaint.Alpha = OtherAlpha;

                if (offer && i != pressed)
                {
                    var padding = HorizontalPaddingDp * density;
                    var lineY = baseline + OfferLineGapDp * density;
                    fillPaint.Color = theme.Accent;
                    canvas.DrawRect(left + padding, lineY, right - padding, lineY + OfferLineWidthDp * density, fillPaint);
                }
            }
            canvas.DrawText(candidates[i].Value, (left + right) / 2f, baseline, textPaint);
        }
    }

    // A clipboard icon and the text, in a pill in the middle of the strip. Without
    // candidates the strip is exactly as wide as the scroll view, so its middle is the
    // middle of the screen.
    void DrawChip(Canvas canvas, string label)
    {
        var padding = ChipPaddingDp * density;
        var iconWidth = ChipIconWidthDp * density;
        var iconHeight = ChipIconHeightDp * density;
        var gap = ChipIconGapDp * density;
        var textWidth = textPaint.MeasureText(label);
        var width = padding + iconWidth + gap + textWidth + padding;
        var halfHeight = PillHeightDp * density / 2f;
        var centerY = Height / 2f;
        var left = (Width - width) / 2f;

        chipBounds.Set(left, centerY - halfHeight, left + width, centerY + halfHeight);
        fillPaint.Color = chipPressed ? theme.Pressed : theme.CandidatePressed;
        canvas.DrawRoundRect(chipBounds, halfHeight, halfHeight, fillPaint);

        // The board, its clip on the top edge, and two lines of writing.
        var iconLeft = left + padding;
        var iconTop = centerY - iconHeight / 2f;
        var corner = 2f * density;
        iconPaint.Color = theme.Text;
        iconPaint.SetStyle(Paint.Style.Stroke);
        pill.Set(iconLeft, iconTop + 1.5f * density, iconLeft + iconWidth, iconTop + iconHeight);
        canvas.DrawRoundRect(pill, corner, corner, iconPaint);
        var lineInset = 3f * density;
        canvas.DrawLine(iconLeft + lineInset, centerY + 0.5f * density, iconLeft + iconWidth - lineInset, centerY + 0.5f * density, iconPaint);
        canvas.DrawLine(iconLeft + lineInset, centerY + 3.5f * density, iconLeft + iconWidth - lineInset, centerY + 3.5f * density, iconPaint);
        iconPaint.SetStyle(Paint.Style.Fill);
        var clipHalfWidth = 2.5f * density;
        pill.Set(iconLeft + iconWidth / 2f - clipHalfWidth, iconTop, iconLeft + iconWidth / 2f + clipHalfWidth, iconTop + 3f * density);
        canvas.DrawRoundRect(pill, density, density, iconPaint);

        textPaint.Color = theme.Text;
        var baseline = centerY - (textPaint.Descent() + textPaint.Ascent()) / 2f;
        canvas.DrawText(label, iconLeft + iconWidth + gap + textWidth / 2f, baseline, textPaint);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;

        if (candidates.Count == 0)
        {
            TrackChip(e);
            return true;
        }

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                pressed = IndexAt(e.GetX());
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
                if (!longPressed && index >= 0 && index == IndexAt(e.GetX())) CandidateSelected?.Invoke(candidates[index]);
                return true;

            // The scroll view takes the gesture over once it becomes a drag.
            case MotionEventActions.Cancel:
                pressed = -1;
                RemoveCallbacks(longPress);
                Invalidate();
                return true;
        }

        return true;
    }

    void TrackChip(MotionEvent e)
    {
        var inside = clipLabel is not null && chipBounds.Contains(e.GetX(), e.GetY());

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                chipPressed = inside;
                Invalidate();
                break;

            case MotionEventActions.Up:
                var selected = chipPressed && inside;
                chipPressed = false;
                Invalidate();
                if (selected) ClipSelected?.Invoke();
                break;

            case MotionEventActions.Cancel:
                chipPressed = false;
                Invalidate();
                break;
        }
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

    int IndexAt(float x)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            if (x >= edges[i] && x < edges[i + 1]) return i;
        }
        return -1;
    }
}
