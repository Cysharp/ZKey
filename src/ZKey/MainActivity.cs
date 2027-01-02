using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using ZKey.Zenz;

namespace ZKey;

// The app's screen: the steps that put the keyboard to use, its settings, and a field to
// try it in. The keyboard follows a change at once.
[Activity(
    Name = "com.cysharp.zkey.MainActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    Exported = true,
    Theme = "@style/AppTheme",
    WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class MainActivity : Activity
{
    const int ModelRequest = 1;
    // The Hugging Face repository the model file is published in.
    const string ModelSource = "Miwa-Keita/zenz-v3.5-xsmall-gguf";
    const string ShortcutMode = "Ctrl + Space";
    const string ShortcutKeys = "Ctrl + Shift + Space";
    const string ShortcutClipboard = "Ctrl + Shift + V";

    ScreenStyle style = null!;
    SettingRow enableRow = null!;
    SettingRow selectRow = null!;
    StepBadge enableBadge = null!;
    StepBadge selectBadge = null!;
    SettingRow modelStepRow = null!;
    StepBadge modelBadge = null!;
    SettingRow typoRow = null!;
    SettingRow marksRow = null!;
    SettingRow modelRow = null!;
    // The switches that do nothing without the zenz model, with what each says of itself.
    readonly List<(SettingRow Row, int Summary, Func<Context, bool> Get)> zenzRows = [];
    View diagnostics = null!;
    TextView diagnosticsOutput = null!;
    bool importingModel;
    bool benchmarkRunning;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        style = new ScreenStyle(this);

        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.SetPadding(style.Dp(16), style.Dp(8), style.Dp(16), style.Dp(40));
        // Takes the first focus, or the field would and the keyboard would open with the screen.
        column.Focusable = true;
        column.FocusableInTouchMode = true;
        // Holds the focus only to keep the keyboard closed: no highlight over the whole screen.
        column.DefaultFocusHighlightEnabled = false;

        column.AddView(Header());

        column.AddView(style.SectionTitle(GetString(Resource.String.section_setup)));
        column.AddView(SetupCard());

        column.AddView(style.SectionTitle(GetString(Resource.String.section_conversion)));
        column.AddView(ConversionCard());

        column.AddView(style.SectionTitle(GetString(Resource.String.section_model)));
        column.AddView(ModelCard());
        column.AddView(style.Footnote(string.Format(GetString(Resource.String.model_footer), ZenzModel.ModelFileName, ModelSource)));

        column.AddView(style.SectionTitle(GetString(Resource.String.section_dictionary)));
        column.AddView(DictionaryCard());

        // Neither card sets anything: they say what the keyboard does that it does not show.
        column.AddView(style.SectionTitle(GetString(Resource.String.section_touch)));
        column.AddView(GestureCard());

        column.AddView(style.SectionTitle(GetString(Resource.String.section_hardware)));
        column.AddView(ShortcutCard());

        // Below the settings: a change made above is tried here with the keyboard open.
        column.AddView(style.SectionTitle(GetString(Resource.String.section_try)));
        column.AddView(TryCard());

        column.AddView(style.SectionTitle(GetString(Resource.String.section_about)));
        column.AddView(AboutCard());
        diagnostics = DiagnosticsTools();
        diagnostics.Visibility = ViewStates.Gone;
        column.AddView(diagnostics, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = style.Dp(12) });

        var scroll = new ScrollView(this);
        scroll.AddView(column, new FrameLayout.LayoutParams(style.ContentWidth(), ViewGroup.LayoutParams.WrapContent) { Gravity = GravityFlags.CenterHorizontal });

        // The insets go to a frame of their own: on the column they would replace its padding.
        var root = new FrameLayout(this);
        root.SetFitsSystemWindows(true);
        root.AddView(scroll);
        SetContentView(root);

        ShowSetup();
        ShowModel();

        // For tests: adb shell am start ... --ez mozc_smoke true
        if (Intent?.GetBooleanExtra("mozc_smoke", false) == true)
        {
            diagnostics.Visibility = ViewStates.Visible;
            diagnosticsOutput.Text = Mozc.MozcSmokeTest.Run(this);
        }
        if (Intent?.GetBooleanExtra("zenz_bench", false) == true)
        {
            diagnostics.Visibility = ViewStates.Visible;
            RunZenzBenchmark();
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        ShowSetup();
        ShowModel();
    }

    // The keyboard picker is a dialog over this screen: it closing is not a resume.
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) ShowSetup();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == ModelRequest && resultCode == Result.Ok && data?.Data is { } uri) ImportModel(uri);
    }

    View Header()
    {
        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(style.Dp(4), style.Dp(20), style.Dp(4), style.Dp(4));

        var icon = new ImageView(this);
        icon.SetImageResource(Resource.Mipmap.ic_launcher);
        header.AddView(icon, new LinearLayout.LayoutParams(style.Dp(60), style.Dp(60)) { MarginEnd = style.Dp(16) });

        var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
        texts.AddView(style.Label(GetString(Resource.String.app_name), 26f, style.Text, medium: true));
        var version = PackageManager?.GetPackageInfo(PackageName!, 0)?.VersionName ?? "";
        texts.AddView(style.Label(GetString(Resource.String.app_tagline) + " · " + string.Format(GetString(Resource.String.version_format), version), 13f, style.Secondary));
        header.AddView(texts);
        return header;
    }

    View SetupCard()
    {
        var card = new CardView(this, style);

        enableBadge = new StepBadge(this, style, 1);
        enableRow = new SettingRow(this, style, GetString(Resource.String.setup_enable_title))
            .WithLeading(enableBadge)
            .WithChevron()
            .OnClick(() => StartActivity(new Intent(Settings.ActionInputMethodSettings)));
        card.AddRow(enableRow);

        selectBadge = new StepBadge(this, style, 2);
        selectRow = new SettingRow(this, style, GetString(Resource.String.setup_select_title))
            .WithLeading(selectBadge)
            .WithChevron()
            .OnClick(() => ((InputMethodManager)GetSystemService(InputMethodService)!).ShowInputMethodPicker());
        card.AddRow(selectRow);

        // Not needed to type: the keyboard converts with Mozc alone.
        modelBadge = new StepBadge(this, style, 3);
        modelStepRow = new SettingRow(this, style, GetString(Resource.String.setup_model_title), " ")
            .WithLeading(modelBadge)
            .WithChevron()
            .OnClick(() =>
            {
                if (ModelInstalled) OnModelTapped();
                else AskForModel();
            });
        card.AddRow(modelStepRow);
        return card;
    }

    View TryCard()
    {
        var card = new CardView(this, style);

        var field = style.Field(GetString(Resource.String.try_hint));
        field.SetMinLines(3);
        field.Gravity = GravityFlags.Top | GravityFlags.Start;
        card.AddView(field, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // Empties the field behind the keyboard's back, the way a chat app's Send button does.
        var clear = style.TextButton(GetString(Resource.String.try_clear), () => field.EditableText?.Clear());
        card.AddView(clear, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.End,
            MarginEnd = style.Dp(6),
            BottomMargin = style.Dp(6),
        });
        return card;
    }

    View ConversionCard()
    {
        var card = new CardView(this, style);
        card.AddRow(ToggleRow(Resource.String.live_title, Resource.String.live_summary, ImeSettings.GetZenzLive, ImeSettings.SetZenzLive, needsModel: true));
        // These two are parts of live conversion.
        typoRow = ToggleRow(Resource.String.typo_title, Resource.String.typo_summary, ImeSettings.GetZenzTypo, ImeSettings.SetZenzTypo, needsModel: true);
        card.AddRow(typoRow);
        marksRow = ToggleRow(Resource.String.marks_title, Resource.String.marks_summary, ImeSettings.GetCommitOnMarks, ImeSettings.SetCommitOnMarks, needsModel: true);
        card.AddRow(marksRow);
        card.AddRow(ToggleRow(Resource.String.rerank_title, Resource.String.rerank_summary, ImeSettings.GetZenzRerank, ImeSettings.SetZenzRerank, needsModel: true));
        card.AddRow(ToggleRow(Resource.String.undo_title, Resource.String.undo_summary, ImeSettings.GetUndoCommit, ImeSettings.SetUndoCommit));
        card.AddRow(ToggleRow(Resource.String.latin_title, Resource.String.latin_summary, ImeSettings.GetLatinWords, ImeSettings.SetLatinWords));
        return card;
    }

    SettingRow ToggleRow(int title, int summary, Func<Context, bool> get, Action<Context, bool> set, bool needsModel = false)
    {
        var row = new SettingRow(this, style, GetString(title), GetString(summary)).WithToggle(get(this));
        row.OnClick(() =>
        {
            // Without the model the switch would only look on: the tap leads to the model.
            if (needsModel && !ModelInstalled)
            {
                AskForModel();
                return;
            }

            var value = !get(this);
            set(this, value);
            row.Toggle!.SetChecked(value, animate: true);
            ShowConversion();
        });
        if (needsModel) zenzRows.Add((row, summary, get));
        return row;
    }

    View ModelCard()
    {
        var card = new CardView(this, style);
        modelRow = new SettingRow(this, style, System.IO.Path.GetFileNameWithoutExtension(ZenzModel.ModelFileName), " ").OnClick(OnModelTapped);
        card.AddRow(modelRow);
        return card;
    }

    View DictionaryCard()
    {
        var card = new CardView(this, style);
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.dictionary_title), GetString(Resource.String.dictionary_summary))
            .WithChevron()
            .OnClick(() => StartActivity(new Intent(this, typeof(DictionaryActivity)))));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.forget_title), GetString(Resource.String.forget_summary))
            .WithTitleColor(style.Danger)
            .OnClick(ConfirmClearLearning));
        return card;
    }

    View GestureCard()
    {
        var card = new CardView(this, style);
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_cursor)).WithValue(GetString(Resource.String.touch_hold_space)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_line_ends)).WithValue(GetString(Resource.String.touch_slide_space_edge)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_mode)).WithValue(GetString(Resource.String.touch_swipe_space)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_kana)).WithValue(GetString(Resource.String.touch_hold_enter)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_clipboard)).WithValue(GetString(Resource.String.touch_hold_symbols)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_caps)).WithValue(GetString(Resource.String.touch_double_shift)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_delete_words)).WithValue(GetString(Resource.String.touch_slide_backspace)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_close)).WithValue(GetString(Resource.String.touch_swipe_down)));
        return card;
    }

    View ShortcutCard()
    {
        var card = new CardView(this, style);
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_mode)).WithValue(ShortcutMode));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_keys)).WithValue(ShortcutKeys));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.shortcut_clipboard)).WithValue(ShortcutClipboard));
        return card;
    }

    View AboutCard()
    {
        var card = new CardView(this, style);
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.licenses_title), GetString(Resource.String.licenses_summary))
            .WithChevron()
            .OnClick(() => StartActivity(new Intent(this, typeof(LicensesActivity)))));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.diagnostics_title), GetString(Resource.String.diagnostics_summary))
            .OnClick(() => diagnostics.Visibility = diagnostics.Visibility == ViewStates.Visible ? ViewStates.Gone : ViewStates.Visible));
        return card;
    }

    // Out of sight until asked for: nothing here is needed to use the keyboard.
    View DiagnosticsTools()
    {
        var card = new CardView(this, style);
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.diag_mozc)).OnClick(() => diagnosticsOutput.Text = Mozc.MozcSmokeTest.Run(this)));
        card.AddRow(new SettingRow(this, style, GetString(Resource.String.diag_zenz)).OnClick(RunZenzBenchmark));

        // Asks the keyboard not to learn, the way a browser's private tab does.
        var privateField = style.Field(GetString(Resource.String.diag_private_hint));
        privateField.SetSingleLine(true);
        privateField.ImeOptions = ImeAction.None | (ImeAction)ImeFlags.NoPersonalizedLearning;
        card.AddRow(privateField);

        diagnosticsOutput = style.Label("", 11f, style.Text);
        diagnosticsOutput.Typeface = Typeface.Monospace;
        diagnosticsOutput.SetTextIsSelectable(true);
        diagnosticsOutput.SetPadding(style.Dp(16), style.Dp(12), style.Dp(16), style.Dp(12));
        card.AddRow(diagnosticsOutput);
        return card;
    }

    // Which of the first two steps are done. Asked again whenever the screen comes back:
    // both are done somewhere else. The third one is ShowModel's.
    void ShowSetup()
    {
        var manager = (InputMethodManager)GetSystemService(InputMethodService)!;
        var enabled = manager.EnabledInputMethodList?.Any(method => method.PackageName == PackageName) ?? false;
        var current = Settings.Secure.GetString(ContentResolver, Settings.Secure.DefaultInputMethod);
        var selected = enabled && current is not null && current.StartsWith(PackageName + "/", StringComparison.Ordinal);

        enableBadge.SetDone(enabled);
        enableRow.SetSummary(GetString(enabled ? Resource.String.setup_enable_done : Resource.String.setup_enable_summary));
        selectBadge.SetDone(selected);
        selectRow.SetSummary(GetString(selected ? Resource.String.setup_select_done : Resource.String.setup_select_summary));
        // Nothing to pick before the first step.
        selectRow.SetDimmed(!enabled);
    }

    bool ModelInstalled => File.Exists(ZenzModel.ModelPath(this));

    // The switches that need the model show what was chosen only while the model is there.
    // Without it they are off, whatever was chosen, and say what they are waiting for.
    void ShowConversion()
    {
        var installed = ModelInstalled;
        var live = ImeSettings.GetZenzLive(this);
        foreach (var (row, summary, get) in zenzRows)
        {
            var on = installed && get(this);
            if (row.Toggle!.Checked != on) row.Toggle.SetChecked(on, animate: false);
            row.SetSummary(GetString(installed ? summary : Resource.String.model_required));

            if (!installed) row.SetDimmed(true, summaryToo: false);
            else row.SetDimmed(!live && (row == typoRow || row == marksRow));
        }
    }

    void ShowModel()
    {
        var path = ZenzModel.ModelPath(this);
        var installed = File.Exists(path);
        modelRow.SetSummary(importingModel ? GetString(Resource.String.model_importing)
            : installed ? string.Format(GetString(Resource.String.model_installed), $"{new FileInfo(path).Length / 1048576.0:0.0} MB")
            : GetString(Resource.String.model_missing));

        modelBadge.SetDone(installed);
        modelStepRow.SetSummary(GetString(importingModel ? Resource.String.model_importing
            : installed ? Resource.String.setup_model_done
            : Resource.String.setup_model_summary));
        ShowConversion();
    }

    // Says where the model comes from before the file picker opens: whoever taps a switch
    // that needs it may not have the file yet.
    void AskForModel()
    {
        if (importingModel) return;
        new AlertDialog.Builder(this)
            .SetTitle(GetString(Resource.String.setup_model_title))!
            .SetMessage(string.Format(GetString(Resource.String.model_dialog_message), ZenzModel.ModelFileName))!
            .SetNegativeButton(GetString(Resource.String.cancel), new DialogClickListener(() => { }))!
            .SetPositiveButton(GetString(Resource.String.model_choose), new DialogClickListener(PickModel))!
            .Show();
    }

    void OnModelTapped()
    {
        if (importingModel) return;
        if (!File.Exists(ZenzModel.ModelPath(this)))
        {
            PickModel();
            return;
        }

        string[] items = [GetString(Resource.String.model_replace), GetString(Resource.String.delete)];
        new AlertDialog.Builder(this)
            .SetItems(items, new DialogItemListener(which =>
            {
                if (which == 0) PickModel();
                else ConfirmDeleteModel();
            }))!
            .Show();
    }

    void PickModel()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        // Model files come with any type, or none.
        intent.SetType("*/*");
        try
        {
            StartActivityForResult(intent, ModelRequest);
        }
        catch (ActivityNotFoundException)
        {
            Tell(GetString(Resource.String.no_file_picker));
        }
    }

    // Copies the picked file to where the keyboard reads the model. Off the UI thread: it
    // is tens of megabytes.
    void ImportModel(Android.Net.Uri uri)
    {
        importingModel = true;
        ShowModel();

        var path = ZenzModel.ModelPath(this);
        var temporary = path + ".tmp";
        new Thread(() =>
        {
            string? error = null;
            try
            {
                using (var input = ContentResolver!.OpenInputStream(uri)!)
                using (var output = File.Create(temporary))
                {
                    var buffer = new byte[65536];
                    var total = 0L;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        // Every GGUF file begins with these four letters.
                        if (total == 0 && !(read >= 4 && buffer[0] == 'G' && buffer[1] == 'G' && buffer[2] == 'U' && buffer[3] == 'F'))
                        {
                            error = GetString(Resource.String.model_invalid);
                            break;
                        }
                        output.Write(buffer, 0, read);
                        total += read;
                    }
                    if (total == 0) error ??= GetString(Resource.String.model_invalid);
                }

                if (error is null) File.Move(temporary, path, true);
                else File.Delete(temporary);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("ZKey", "model import: " + ex);
                error = string.Format(GetString(Resource.String.failed_format), ex.Message);
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                }
            }

            RunOnUiThread(() =>
            {
                importingModel = false;
                if (error is null) ImeSettings.NotifyModelChanged();
                Tell(error ?? GetString(Resource.String.model_done));
                ShowModel();
            });
        }).Start();
    }

    void ConfirmDeleteModel() => new AlertDialog.Builder(this)
        .SetMessage(GetString(Resource.String.model_delete_message))!
        .SetNegativeButton(GetString(Resource.String.cancel), new DialogClickListener(() => { }))!
        .SetPositiveButton(GetString(Resource.String.delete), new DialogClickListener(() =>
        {
            try
            {
                File.Delete(ZenzModel.ModelPath(this));
                ImeSettings.NotifyModelChanged();
                Tell(GetString(Resource.String.model_deleted));
            }
            catch (Exception ex)
            {
                Tell(string.Format(GetString(Resource.String.failed_format), ex.Message));
            }
            ShowModel();
        }))!
        .Show();

    // Off the UI thread: it takes a while.
    void RunZenzBenchmark()
    {
        if (benchmarkRunning) return;
        benchmarkRunning = true;
        diagnosticsOutput.Text = "";
        new Thread(() =>
        {
            try
            {
                ZenzBenchmark.Run(this, line => RunOnUiThread(() => diagnosticsOutput.Append(line + "\n")));
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("ZenzBench", ex.ToString());
                RunOnUiThread(() => diagnosticsOutput.Append("FAILED: " + ex + "\n"));
            }
            RunOnUiThread(() => benchmarkRunning = false);
        }).Start();
    }

    void ConfirmClearLearning() => new AlertDialog.Builder(this)
        .SetMessage(GetString(Resource.String.forget_message))!
        .SetNegativeButton(GetString(Resource.String.cancel), new DialogClickListener(() => { }))!
        .SetPositiveButton(GetString(Resource.String.delete), new DialogClickListener(ClearLearning))!
        .Show();

    void ClearLearning()
    {
        try
        {
            Mozc.MozcSession.EnsureEngine(this);
            Mozc.MozcSession.ClearLearning();
            LearnedWords.Clear(FilesDir!.AbsolutePath);
            LatinHistory.Clear(FilesDir!.AbsolutePath);
            Tell(GetString(Resource.String.forget_done));
        }
        catch (Exception ex)
        {
            Tell(string.Format(GetString(Resource.String.failed_format), ex.Message));
        }
    }

    void Tell(string message) => Toast.MakeText(this, message, ToastLength.Long)!.Show();

    // The EventHandler overloads of AlertDialog.Builder crash under NativeAOT: the Java side
    // of the binding's own listener class is missing from the app (ClassNotFoundException).
    sealed class DialogClickListener(Action action) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which) => action();
    }

    // For the items of a dialog's list: which is the index of the one picked.
    sealed class DialogItemListener(Action<int> action) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which) => action(which);
    }
}
