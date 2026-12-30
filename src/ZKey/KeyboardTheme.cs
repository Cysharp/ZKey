using Android.Content;
using Android.Content.Res;
using Android.Graphics;

namespace ZKey;

// Colors of the keyboard and the candidate strip. Follows the system's light/dark setting.
public sealed class KeyboardTheme
{
    public static readonly KeyboardTheme Dark = new()
    {
        IsLight = false,
        Background = Color.Rgb(28, 28, 30),
        Key = Color.Rgb(58, 58, 60),
        FunctionKey = Color.Rgb(44, 44, 46),
        Pressed = Color.Rgb(99, 99, 102),
        Popup = Color.Rgb(84, 84, 88),
        Text = Color.White,
        Divider = Color.Rgb(58, 58, 60),
        CandidatePressed = Color.Rgb(72, 72, 74),
        // A shadow would not show on the dark background.
        KeyShadow = Color.Transparent,
    };

    // Measured from SwiftKey's light theme, which the user likes: a neutral pale background,
    // every key white (function keys included), a faint shadow under each key and text that
    // is dark grey rather than black.
    public static readonly KeyboardTheme Light = new()
    {
        IsLight = true,
        Background = Color.Rgb(241, 241, 242),
        Key = Color.Rgb(255, 255, 255),
        FunctionKey = Color.Rgb(255, 255, 255),
        Pressed = Color.Rgb(214, 216, 220),
        Popup = Color.Rgb(255, 255, 255),
        Text = Color.Rgb(44, 44, 46),
        Divider = Color.Rgb(214, 214, 216),
        CandidatePressed = Color.Rgb(226, 226, 228),
        KeyShadow = Color.Argb(40, 0, 0, 0),
    };

    public bool IsLight { get; private init; }
    public Color Background { get; private init; }
    public Color Key { get; private init; }
    // Layer switch, shift, backspace, enter.
    public Color FunctionKey { get; private init; }
    public Color Pressed { get; private init; }
    // Background of the long-press popup.
    public Color Popup { get; private init; }
    public Color Text { get; private init; }
    public Color Divider { get; private init; }
    public Color CandidatePressed { get; private init; }
    // Fully transparent means no shadow.
    public Color KeyShadow { get; private init; }

    // Active shift, the sliding space bar, the chosen popup cell, the focused candidate.
    public Color Accent { get; } = Color.Rgb(10, 132, 255);
    public Color OnAccent { get; } = Color.White;

    public static KeyboardTheme For(Context context)
    {
        var night = context.Resources!.Configuration!.UiMode & UiMode.NightMask;
        return night == UiMode.NightYes ? Dark : Light;
    }
}
