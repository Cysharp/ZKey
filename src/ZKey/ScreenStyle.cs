using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using Path = Android.Graphics.Path;

namespace ZKey;

// The look of the app's own screens (setup, dictionaries): rows grouped on rounded cards, in
// the keyboard's colors. Everything is made in code, like the keyboard itself.
public sealed class ScreenStyle
{
    // Rows do not stretch across a tablet.
    const float MaxContentWidthDp = 640f;
    const int SecondaryAlpha = 150;

    readonly Context context;
    readonly KeyboardTheme theme;
    readonly float density;

    public ScreenStyle(Context context)
    {
        this.context = context;
        theme = KeyboardTheme.For(context);
        density = context.Resources!.DisplayMetrics!.Density;
        Secondary = Color.Argb(SecondaryAlpha, theme.Text.R, theme.Text.G, theme.Text.B);
        Danger = theme.IsLight ? Color.Rgb(215, 38, 30) : Color.Rgb(255, 105, 97);
        Positive = theme.IsLight ? Color.Rgb(40, 167, 69) : Color.Rgb(48, 209, 88);
        ToggleOff = theme.IsLight ? Color.Rgb(214, 214, 218) : Color.Rgb(72, 72, 76);
    }

    public bool IsLight => theme.IsLight;
    public Color Background => theme.Background;
    public Color Card => theme.FunctionKey;
    public Color Text => theme.Text;
    public Color Secondary { get; }
    public Color Divider => theme.Divider;
    public Color Pressed => theme.CandidatePressed;
    public Color Accent => theme.Accent;
    public Color OnAccent => theme.OnAccent;
    public Color Danger { get; }
    public Color Positive { get; }
    public Color ToggleOff { get; }

    public int Dp(float value) => (int)MathF.Round(value * density);

    // The width of the column of cards: the screen's, up to a limit.
    public int ContentWidth()
    {
        var limit = Dp(MaxContentWidthDp);
        return context.Resources!.DisplayMetrics!.WidthPixels > limit ? limit : ViewGroup.LayoutParams.MatchParent;
    }

    public TextView Label(string text, float sizeSp, Color color, bool medium = false)
    {
        var label = new TextView(context) { Text = text };
        label.SetTextSize(ComplexUnitType.Sp, sizeSp);
        label.SetTextColor(color);
        if (medium) label.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        return label;
    }

    // The small title over a card.
    public TextView SectionTitle(string text)
    {
        var title = Label(text, 13f, Secondary, medium: true);
        title.SetPadding(Dp(16), Dp(22), Dp(16), Dp(8));
        return title;
    }

    // A note under a card.
    public TextView Footnote(string text)
    {
        var note = Label(text, 12.5f, Secondary);
        note.SetPadding(Dp(16), Dp(8), Dp(16), 0);
        note.SetLineSpacing(Dp(2), 1f);
        return note;
    }

    // Text that is a button: in the accent color, with a touch of feedback behind it.
    public TextView TextButton(string text, Action clicked)
    {
        var button = Label(text, 14.5f, Accent, medium: true);
        button.Gravity = GravityFlags.Center;
        button.SetPadding(Dp(14), Dp(8), Dp(14), Dp(8));
        button.Background = Ripple(Dp(18));
        button.SetOnClickListener(new ClickListener(clicked));
        return button;
    }

    // The accent-colored button a screen has one of.
    public TextView FilledButton(string text, Action clicked)
    {
        var button = Label(text, 14.5f, OnAccent, medium: true);
        button.Gravity = GravityFlags.Center;
        button.SetPadding(Dp(18), 0, Dp(18), 0);
        var shape = new GradientDrawable();
        shape.SetColor(Accent);
        shape.SetCornerRadius(Dp(14));
        button.Background = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(60, 255, 255, 255)), shape, null);
        button.SetOnClickListener(new ClickListener(clicked));
        return button;
    }

    // An input field with nothing of its own drawn around it: its card is the frame.
    public EditText Field(string hint)
    {
        var field = new EditText(context) { Hint = hint, Background = null };
        field.SetTextSize(ComplexUnitType.Sp, 16f);
        field.SetTextColor(Text);
        field.SetHintTextColor(Secondary);
        field.SetPadding(Dp(16), Dp(12), Dp(16), Dp(12));
        return field;
    }

    // What a screen under the first one has at its top: the way back, its title, and
    // whatever else it offers at the far end.
    public LinearLayout TopBar(string title, Action back, View? trailing = null)
    {
        var bar = new LinearLayout(context) { Orientation = Android.Widget.Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(0, Dp(8), 0, Dp(12));

        var arrow = new BackView(context, this) { Background = Ripple(Dp(20)) };
        arrow.SetOnClickListener(new ClickListener(back));
        bar.AddView(arrow, new LinearLayout.LayoutParams(Dp(40), Dp(40)));

        var label = Label(title, 20f, Text, medium: true);
        label.SetSingleLine(true);
        label.Ellipsize = TextUtils.TruncateAt.End;
        bar.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { MarginStart = Dp(8) });

        if (trailing is not null) bar.AddView(trailing, new LinearLayout.LayoutParams(Dp(40), Dp(40)));
        return bar;
    }

    // Pressed feedback for something on a card. A radius rounds it; 0 fills the row.
    public Drawable Ripple(int radius = 0)
    {
        var mask = new GradientDrawable();
        mask.SetColor(Color.White);
        mask.SetCornerRadius(radius);
        return new RippleDrawable(ColorStateList.ValueOf(Pressed), null, mask);
    }
}

// A rounded card holding rows, with a hairline between them.
public sealed class CardView : LinearLayout
{
    const float CornerDp = 14f;

    readonly ScreenStyle style;

    public CardView(Context context, ScreenStyle style) : base(context)
    {
        this.style = style;
        Orientation = Android.Widget.Orientation.Vertical;
        var shape = new GradientDrawable();
        shape.SetColor(style.Card);
        shape.SetCornerRadius(style.Dp(CornerDp));
        Background = shape;
        // The rows' pressed feedback stops at the rounded corners.
        ClipToOutline = true;
    }

    public void AddRow(View row)
    {
        if (ChildCount > 0)
        {
            var line = new View(Context);
            line.SetBackgroundColor(style.Divider);
            var layout = new LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, style.Dp(0.5f))) { MarginStart = style.Dp(16) };
            AddView(line, layout);
        }
        AddView(row, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }
}

// One row of a card: a title, a line of explanation under it, and something at the end
// (a switch, an arrow, a value).
public sealed class SettingRow : LinearLayout
{
    const float DimmedAlpha = 0.4f;

    readonly ScreenStyle style;
    readonly LinearLayout texts;
    readonly TextView title;
    readonly TextView summary;

    public ToggleView? Toggle { get; private set; }

    public SettingRow(Context context, ScreenStyle style, string titleText, string? summaryText = null) : base(context)
    {
        this.style = style;
        Orientation = Android.Widget.Orientation.Horizontal;
        SetGravity(GravityFlags.CenterVertical);
        SetMinimumHeight(style.Dp(56));
        SetPadding(style.Dp(16), style.Dp(10), style.Dp(16), style.Dp(10));

        texts = new LinearLayout(context) { Orientation = Android.Widget.Orientation.Vertical };
        title = style.Label(titleText, 16f, style.Text);
        summary = style.Label(summaryText ?? "", 13f, style.Secondary);
        summary.SetPadding(0, style.Dp(2), 0, 0);
        summary.Visibility = string.IsNullOrEmpty(summaryText) ? ViewStates.Gone : ViewStates.Visible;
        texts.AddView(title);
        texts.AddView(summary);
        AddView(texts, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
    }

    public SettingRow WithToggle(bool on)
    {
        Toggle = new ToggleView(Context!, style);
        Toggle.SetChecked(on, animate: false);
        return WithTrailing(Toggle);
    }

    public SettingRow WithChevron() => WithTrailing(new ChevronView(Context!, style));

    // A value, or the keys of a shortcut, at the end of the row.
    public SettingRow WithValue(string text) => WithTrailing(style.Label(text, 14f, style.Secondary));

    public SettingRow WithTrailing(View view)
    {
        AddView(view, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginStart = style.Dp(12) });
        return this;
    }

    public SettingRow WithLeading(View view)
    {
        AddView(view, 0, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = style.Dp(14) });
        return this;
    }

    public SettingRow WithTitleColor(Color color)
    {
        title.SetTextColor(color);
        return this;
    }

    public SettingRow OnClick(Action clicked)
    {
        Background = style.Ripple();
        SetOnClickListener(new ClickListener(clicked));
        return this;
    }

    public void SetTitle(string text) => title.Text = text;

    public void SetSummary(string? text)
    {
        summary.Text = text ?? "";
        summary.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
    }

    // A switch that has no effect while another one is off, or a step whose turn has not come.
    // The explanation stays readable when it says what to do about it.
    public void SetDimmed(bool dimmed, bool summaryToo = true)
    {
        var alpha = dimmed ? DimmedAlpha : 1f;
        title.Alpha = alpha;
        summary.Alpha = summaryToo ? alpha : 1f;
        if (Toggle is not null) Toggle.Alpha = alpha;
    }
}

// A switch. Drawn here rather than the system's: that one looks different on every device,
// and its change listener is one more Java class NativeAOT would need.
public sealed class ToggleView : View
{
    const float WidthDp = 48f;
    const float HeightDp = 28f;
    const float KnobInsetDp = 3f;
    const float SlideMs = 140f;

    readonly ScreenStyle style;
    readonly Paint paint = new(PaintFlags.AntiAlias);
    readonly RectF track = new();
    bool isChecked;
    // 0 is off, 1 is on; in between while the knob slides.
    float position;
    long lastFrame;

    public ToggleView(Context context, ScreenStyle style) : base(context)
    {
        this.style = style;
    }

    public bool Checked => isChecked;

    public void SetChecked(bool value, bool animate)
    {
        isChecked = value;
        if (!animate) position = value ? 1f : 0f;
        lastFrame = 0;
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        => SetMeasuredDimension(style.Dp(WidthDp), style.Dp(HeightDp));

    protected override void OnDraw(Canvas canvas)
    {
        var target = isChecked ? 1f : 0f;
        if (position != target)
        {
            var now = Java.Lang.JavaSystem.CurrentTimeMillis();
            var step = lastFrame == 0 ? 0f : (now - lastFrame) / SlideMs;
            lastFrame = now;
            position = target > position ? Math.Min(target, position + step) : Math.Max(target, position - step);
            PostInvalidateOnAnimation();
        }

        var off = style.ToggleOff;
        var on = style.Accent;
        paint.Color = Color.Rgb(
            (int)(off.R + (on.R - off.R) * position),
            (int)(off.G + (on.G - off.G) * position),
            (int)(off.B + (on.B - off.B) * position));
        track.Set(0, 0, Width, Height);
        canvas.DrawRoundRect(track, Height / 2f, Height / 2f, paint);

        var radius = Height / 2f - style.Dp(KnobInsetDp);
        var left = Height / 2f;
        var right = Width - Height / 2f;
        paint.Color = Color.White;
        canvas.DrawCircle(left + (right - left) * position, Height / 2f, radius, paint);
    }
}

// The arrow at the end of a row that leads somewhere.
public sealed class ChevronView : View
{
    const float SizeDp = 16f;

    readonly ScreenStyle style;
    readonly Paint paint = new(PaintFlags.AntiAlias);
    readonly Path path = new();

    public ChevronView(Context context, ScreenStyle style) : base(context)
    {
        this.style = style;
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = style.Dp(1.75f);
        paint.StrokeCap = Paint.Cap.Round;
        paint.StrokeJoin = Paint.Join.Round;
        paint.Color = style.Secondary;
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        => SetMeasuredDimension(style.Dp(SizeDp), style.Dp(SizeDp));

    protected override void OnDraw(Canvas canvas)
    {
        path.Reset();
        path.MoveTo(Width * 0.36f, Height * 0.2f);
        path.LineTo(Width * 0.68f, Height * 0.5f);
        path.LineTo(Width * 0.36f, Height * 0.8f);
        canvas.DrawPath(path, paint);
    }
}

// The number of a setup step, or a check mark once the step is done.
public sealed class StepBadge : View
{
    const float SizeDp = 28f;

    readonly ScreenStyle style;
    readonly string number;
    readonly Paint paint = new(PaintFlags.AntiAlias);
    readonly Path path = new();
    bool done;

    public StepBadge(Context context, ScreenStyle style, int number) : base(context)
    {
        this.style = style;
        this.number = number.ToString();
        paint.TextAlign = Paint.Align.Center;
        paint.TextSize = style.Dp(14f);
        paint.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal));
    }

    public void SetDone(bool value)
    {
        if (done == value) return;
        done = value;
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        => SetMeasuredDimension(style.Dp(SizeDp), style.Dp(SizeDp));

    protected override void OnDraw(Canvas canvas)
    {
        var center = Width / 2f;
        paint.SetStyle(Paint.Style.Fill);
        paint.Color = done ? style.Positive : style.Accent;
        canvas.DrawCircle(center, center, center, paint);

        paint.Color = Color.White;
        if (!done)
        {
            canvas.DrawText(number, center, center - (paint.Descent() + paint.Ascent()) / 2f, paint);
            return;
        }

        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = style.Dp(2.25f);
        paint.StrokeCap = Paint.Cap.Round;
        paint.StrokeJoin = Paint.Join.Round;
        path.Reset();
        path.MoveTo(Width * 0.29f, Height * 0.52f);
        path.LineTo(Width * 0.44f, Height * 0.67f);
        path.LineTo(Width * 0.72f, Height * 0.36f);
        canvas.DrawPath(path, paint);
    }
}

// The C# events of the views need the binding's own listener classes on the Java side, which
// a NativeAOT app does not always have. This one is ours.
public sealed class ClickListener(Action action) : Java.Lang.Object, View.IOnClickListener
{
    public void OnClick(View? v) => action();
}
