using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace ZKey;

// The licenses of what the app is built from: a list of the parts, and the notice of the
// one that was tapped. The notices are the files under Assets/licenses.
[Activity(
    Name = "com.cysharp.zkey.LicensesActivity",
    Label = "@string/licenses_title",
    Exported = false,
    Theme = "@style/AppTheme")]
public sealed class LicensesActivity : Activity
{
    const string EntryKey = "entry";
    const string AssetFolder = "licenses/";

    // Included: false for what the app works with but does not carry.
    static readonly (string Name, string License, string Asset, bool Included)[] entries =
    [
        ("Mozc", "BSD 3-Clause", "mozc.txt", true),
        ("ZenzInfer", "MIT", "zenzinfer.txt", true),
        ("AOSP LatinIME English word list", "Apache 2.0", "aosp-latinime.txt", true),
        ("Zig standard library", "MIT", "zig.txt", true),
        (".NET Runtime", "MIT", "dotnet-runtime.txt", true),
        (".NET for Android", "MIT", "dotnet-android.txt", true),
        ("zenz-v3.5-xsmall", "CC BY-SA 4.0", "zenz-model.txt", false),
    ];

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var style = new ScreenStyle(this);

        var index = Intent?.GetIntExtra(EntryKey, -1) ?? -1;
        var shown = index >= 0 && index < entries.Length;

        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.SetPadding(style.Dp(16), style.Dp(8), style.Dp(16), style.Dp(24));
        column.AddView(style.TopBar(shown ? entries[index].Name : GetString(Resource.String.licenses_title), Finish));
        column.AddView(shown ? Notice(style, entries[index].Asset) : List(style));

        var scroll = new ScrollView(this);
        scroll.AddView(column, new FrameLayout.LayoutParams(style.ContentWidth(), ViewGroup.LayoutParams.WrapContent) { Gravity = GravityFlags.CenterHorizontal });

        // The insets go to a frame of their own: on the column they would replace its padding.
        var root = new FrameLayout(this);
        root.SetFitsSystemWindows(true);
        root.AddView(scroll);
        SetContentView(root);
    }

    View List(ScreenStyle style)
    {
        var card = new CardView(this, style);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var index = i;
            var license = entry.Included ? entry.License : string.Format(GetString(Resource.String.licenses_not_included), entry.License);
            card.AddRow(new SettingRow(this, style, entry.Name, license)
                .WithChevron()
                .OnClick(() => StartActivity(new Intent(this, typeof(LicensesActivity)).PutExtra(EntryKey, index))));
        }
        return card;
    }

    View Notice(ScreenStyle style, string asset)
    {
        string text;
        try
        {
            using var stream = Assets!.Open(AssetFolder + asset);
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("ZKey", "license notice: " + ex);
            text = string.Format(GetString(Resource.String.failed_format), ex.Message);
        }

        // The notices are laid out for a fixed-width font and lines of up to 80 letters.
        // Their lines stay whole: what does not fit is reached by scrolling sideways.
        var notice = style.Label(text, 10f, style.Text);
        notice.Typeface = Typeface.Monospace;
        notice.SetHorizontallyScrolling(true);
        notice.SetPadding(style.Dp(14), style.Dp(14), style.Dp(14), style.Dp(14));

        var sideways = new HorizontalScrollView(this);
        sideways.AddView(notice, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        var card = new CardView(this, style);
        card.AddView(sideways, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return card;
    }
}
