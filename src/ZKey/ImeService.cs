using System.Text;
using Android.Content;
using Android.Graphics;
using Android.InputMethodServices;
using Android.Text;
using Android.Text.Style;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using ZKey.Mozc;
using ZKey.Zenz;
using ClipboardManager = Android.Content.ClipboardManager;
using Handler = Android.OS.Handler;
using Keycode = Android.Views.Keycode;
using Looper = Android.OS.Looper;
using Orientation = Android.Widget.Orientation;

namespace ZKey;

[Service(
    Name = "com.cysharp.zkey.ImeService",
    Label = "@string/ime_name",
    Permission = "android.permission.BIND_INPUT_METHOD",
    Exported = true)]
[IntentFilter(["android.view.InputMethod"])]
[MetaData("android.view.im", Resource = "@xml/method")]
public sealed class ImeService : InputMethodService
{
    const string Tag = "ZKey";
    const float CandidateStripHeightDp = 44f;
    // A phone on its side has little height: the strip and the key rows get lower.
    const float CompactCandidateStripHeightDp = 36f;
    const int CompactBelowScreenHeightDp = 500;
    // From this width on the keyboard is split in two halves, one for each thumb.
    const int SplitFromScreenWidthDp = 600;

    // After a pause this long, the next input first checks that the editor still shows our
    // composition. Mid-burst the check is skipped: it is a blocking call into the app.
    const long VerifyAfterIdleMs = 500;

    static readonly Color highlightColor = Color.Argb(96, 10, 132, 255);

    readonly EchoTracker echoes = new();

    QwertyView? keyboard;
    CandidateStripView? strip;
    HorizontalScrollView? stripScroll;

    // With a physical keyboard there are no keys to show, and nothing at the bottom of the
    // screen either: the candidates come up in a small window of their own next to the
    // text being typed, as on a PC. After a mode switch the same window says for a moment
    // which mode is on.
    CandidateWindowView? floatView;
    bool floatShown;
    // What the framework was last told about the window, and whether it is being told now.
    bool floatApplied;
    bool updatingFloat;
    // The window stays up for a while after it last had something to show: bringing it up
    // anew takes the system a moment and an animation, too slow between two words. Not for
    // good: while it is up, even empty, the system's Back goes to it first.
    const long FloatHoldMs = 4000;
    bool floatHold;
    bool floatReleasePending;
    Action? releaseFloat;
    const long ModeBadgeMs = 1200;
    const string JapaneseBadge = "\u3042";
    const string LatinBadge = "A";
    string? modeBadge;
    Action? clearBadge;
    readonly Handler handler = new(Looper.MainLooper!);
    // What the candidates last were, for a window created after them.
    List<MozcCandidate> shownCandidates = [];
    int shownFocused = -1;
    bool shownOffered;
    // The offer in front of the candidates has the focus, taken there with the Tab key of
    // a physical keyboard; and where the focus was before, which is where Mozc has it.
    bool offerFocused;
    int focusBehindOffer = -1;
    // Our window has the list's size and place rather than the bottom of the screen.
    bool windowFloating;
    // The framework's bar in our window, and the height it had before the list took it.
    View? navigationFrame;
    int navigationFrameHeight;
    GravityFlags dockGravity = GravityFlags.Bottom;
    const float FloatGapDp = 4f;
    const float FloatMarginDp = 8f;
    // Where the editor says its text is. Asked for once per field.
    CursorAnchorInfo? anchorInfo;
    bool anchorRequested;
    // The spot on screen the window hangs under: the left end and the line.
    bool anchorValid;
    float anchorX;
    float anchorTop;
    float anchorBottom;
    // An anchor taken from the cursor stays put while the same composition grows.
    int anchorComposeStart = -1;
    // Offset in the composition of the segment being converted; -1 while typing.
    int focusOffset = -1;
    // The commit Mozc is about to report is a candidate the user picked by hand.
    bool picked;
    bool inputStarted;
    // The keys are on screen. Not IsInputViewShown: that is also true while only the bar shows.
    bool keysShown;
    // The user asked for the keys beside a physical keyboard (Ctrl+Shift+Space).
    bool forceKeys;
    // The clipboard history in the floating list (Ctrl+Shift+V with a physical keyboard):
    // its entries, the newest first and the pinned ones after them, and their rows.
    List<ClipEntry>? clipEntries;
    List<MozcCandidate> clipRows = [];
    int clipFocus;
    const int ClipRowLength = 80;
    const int ClipPageRows = 9;
    const string PinnedMark = "\u2605 ";
    const string NoClipsLabel = "\u30af\u30ea\u30c3\u30d7\u30dc\u30fc\u30c9\u5c65\u6b74\u306f\u3042\u308a\u307e\u305b\u3093";

    const int MaxAnchorAttempts = 2;
    int anchorAttempts;

    // The system may count this IME as hidden (never asked for, or closed with Back): then
    // its window is not drawn, whatever this service shows in it.
    bool showRequestNeeded = true;
    bool candidatesShown;
    // The mode last chosen by the user. With a physical keyboard a new field starts in it,
    // as on a PC; with the keys on screen, where the mode is always in sight, in Japanese.
    bool preferJapanese = true;
    // Physical keys whose press we handled: their release is ours as well.
    readonly HashSet<Keycode> hardKeysDown = [];

    // Null when the engine failed to load; the keyboard then only does direct Latin input.
    MozcSession? session;
    bool japanese;
    // The field asks for a reading (a name's furigana, a dictionary entry's reading): what
    // is typed there stays kana, so live conversion is off in it.
    bool kanaField;

    // Mirror of what the editor shows as composing text. Empty when nothing is composed.
    string preedit = "";
    // Where we left the editor's cursor, as an offset into the composing text.
    int preeditCursor;
    // Absolute position of the composing text in the editor, or -1 until a report tells us.
    int composeStart = -1;
    long lastInputTime;

    // Arrow keys of the cursor slide. They go out one at a time: whether the next one may be
    // sent depends on where the previous one put the cursor, and the editor processes a key
    // some time after it was sent.
    const int ArrowTimeoutMs = 150;
    const int MaxQueuedArrows = 64;

    // The slide from a held Backspace that deletes word by word: how far back in the text
    // it can reach.
    const int DeleteSlideReach = 1000;
    // The slide in progress: the text it can reach before the cursor and after it, where
    // the cursor is in the field, how many characters each step deletes on either side,
    // and the step it is at: negative for a step after the cursor.
    sealed class DeleteSlideState(string text, string after, int end, int[] stops, int[] afterStops)
    {
        public string Text { get; } = text;
        public string After { get; } = after;
        public int End { get; } = end;
        public int[] Stops { get; } = stops;
        public int[] AfterStops { get; } = afterStops;
        public int Index { get; set; }
    }
    DeleteSlideState? deleteSlide;
    // Where the editor last said the cursor is, or -1.
    int reportedCursor = -1;
    readonly Queue<Keycode> arrows = new();
    readonly Action sendNextArrow;
    bool arrowInFlight;
    long arrowSentTime;

    // The clipboard's text is offered as a chip in the candidate strip: for a while after it
    // was copied, and only until it is pasted from there or any key is pressed. After that
    // it is found in the history, which holding the symbols key opens.
    const long ClipChipLifetimeMs = 5 * 60 * 1000;
    // ClipDescription.EXTRA_IS_SENSITIVE, spelled out: the constant is only declared from API 33.
    const string SensitiveClipExtra = "android.content.extra.IS_SENSITIVE";
    const string SensitiveClipLabel = "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022";
    ClipboardManager? clipboard;
    ClipListener? clipListener;
    string? clipText;
    bool clipSensitive;
    // When the clip was copied, the same for the one whose chip is gone for good, and for
    // the one last put into the history.
    long clipTime;
    long dismissedClipTime = -1;
    long recordedClipTime = -1;
    ClipHistory? history;
    ClipHistoryPanel? clipPanel;

    // While typing, zenz looks at the candidates that stand for everything typed so far and
    // at the text before it. If it clearly prefers another one than Mozc, that one moves to
    // the front of them. Everything else keeps Mozc's order: predictions, what Mozc has
    // learned from the user when zenz has no strong opinion, and the lists during conversion.
    const string RerankLogTag = "ZenzRerank";
    const int MaxRerankCandidates = 8;
    const int MaxRerankContext = 40;
    // In log probability: zenz finds its pick about seven times as likely as Mozc's.
    const float RerankMargin = 2f;
    ZenzModel? zenz;
    bool rerankEnabled;

    // Live conversion: while typing, the composition shows zenz's conversion of the kana
    // typed so far instead of the kana. Enter commits what is shown; the space bar hands
    // the kana to Mozc as before. Mozc keeps the kana all along: only the editor and the
    // commit see zenz's text.
    const int MaxLiveReading = 60;
    // Longer readings are sentences rather than words: no choice is remembered for them.
    const int MaxLearnedReading = 12;
    bool liveEnabled;
    // The switch for 、。！？ committing what live conversion shows.
    bool commitOnMarks;
    // What Mozc has as the composition. The same as `preedit` unless zenz's text is shown.
    string mozcText = "";
    // zenz's conversion of the kana in `mozcText`, shown in their place; null when the
    // editor shows Mozc's own text. A consonant still waiting for its vowel follows it.
    string? liveText;
    // Mozc's candidates for the composition, in its own order.
    List<MozcCandidate> mozcCandidates = [];

    // Typo correction, part of live conversion: when the kana typed so far look like a slip
    // of the finger (a letter that made no kana, a syllable zenz finds very unlikely), the
    // readings the slip could have come from are scored by zenz, and a clear winner is
    // typed into Mozc in place of what was typed. Only for the keys on the screen: what
    // comes from a physical keyboard is taken as meant, and a correction is only offered.
    const string TypoLogTag = "ZenzTypo";
    readonly TypoCorrector typoCorrector = new();
    bool typoEnabled;
    // The composition was edited by hand (backspace, typing in the middle): from then on it
    // is left as typed, so that a correction that was not wanted can be undone for good.
    bool typoSuppressed;
    // A correction that is not made unasked (not sure enough, live conversion off, or
    // switched off by a hand edit) is offered as the first candidate instead: the text to
    // commit, the corrected reading, and the letters still waiting after it.
    sealed record TypoOffer(string Text, string Reading, string Waiting);
    const int TypoOfferId = -1;
    TypoOffer? typoOffer;
    // The last key typed into the composition came from a physical keyboard.
    bool hardTyped;
    // A correction made unasked can be taken back. The reading as it was typed and as it
    // was corrected, up to where the last correction was made, and where the two begin to
    // differ; and the whole composition as typed, which is offered as the first candidate
    // while no other offer is.
    (string Typed, string Meant, int From)? typoMade;
    const int TypoUndoId = -5;
    string? typoUndo;
    // A correction was taken back: what is typed is what is meant, and nothing more is
    // corrected or offered in this composition.
    bool typoDeclined;
    // The reading the check last looked at, what it found, the whole reading as it was
    // probably meant (null: as typed), and zenz's conversion of that. The check is asked
    // again only when the reading changes.
    string typoChecked = "";
    TypoCorrector.Correction? typoFound;
    string? typoMeant;
    string? typoConverted;
    // The check only reconsiders the end of the reading. A correction on offer is followed
    // while the typing goes on: what was typed and what was meant when it was last found,
    // where the two begin to differ, and whether the check has been sure of it at any time.
    (string Typed, string Meant, int Slip, bool Sure)? typoPending;
    // Once its slip is further back than the check looks, the correction stands for the
    // rest of the composition: this beginning of the reading means that.
    (string Typed, string Meant)? typoSettled;
    // Mozc's answer the check could not look at because the engine was busy scoring
    // candidates. It is looked at again when the scoring is done, unless something else
    // has happened to the composition by then.
    MozcOutput? typoRetry;
    // How many characters of reading a late check catches up on at most.
    const int MaxTypoCatchUp = 12;
    // Counts what the strip was told to show, so that a late answer is recognized as such.
    int candidatesVersion;
    // The text before the composition, read once per composition.
    string? leftContext;

    // What the last key committed, for as long as Backspace can take it back: nothing has
    // been done since, and Mozc still has its state from before the commit. OwnConversion:
    // the text was ours (live conversion, a spelling) and Mozc committed a conversion of
    // its own behind it. Keys and Snapshots: what was typed, as TrackKeys had it.
    sealed record Commit(string Text, bool OwnConversion, string? Keys, string[]? Snapshots);
    bool undoEnabled;
    Commit? lastCommit;
    // The commit whose typed keys the next answer of Mozc brings back.
    Commit? restoredKeys;
    // What the commit Mozc is about to make puts into the editor, in place of Mozc's text.
    string? commitOverride;

    // Set for the answer Apply looks at next: the character key that was typed, and
    // whether it was Backspace.
    char typedKey;
    bool backspaced;
    // Where the last word of the reading started before Backspace, or -1.
    int lastWordStart = -1;
    // Mozc is converting (the space bar was pressed), and what it first proposed for each
    // segment, the segments as they are now, and what live conversion showed before.
    bool converting;
    Dictionary<string, string>? conversionDefaults;
    List<MozcSegment>? conversionSegments;
    string? conversionLive;

    // The words of the user's dictionaries and the ones picked by hand. Live conversion
    // shows Mozc's conversion instead of zenz's when only Mozc's has one of them.
    UserWordIndex userWords = UserWordIndex.Empty;
    LearnedWords? learned;
    readonly List<string> preferredWords = [];
    const string LiveLogTag = "ZenzLive";

    // Latin spellings from the user's dictionaries ("github" for GitHub). The keys typed
    // into the composition, lower case, and Mozc's text after each of them; not valid once
    // the composition was changed in any other way than by typing at its end.
    readonly StringBuilder typedKeys = new();
    readonly List<string> typedSnapshots = [];
    bool typedKeysValid = true;
    // The spelling the last keys typed stand for, and where in the keys it starts.
    sealed record Spelling(int Start, string Keys, string Text, bool Automatic);
    Spelling? spelling;
    // The keys typed last may still become a spelling: no typo correction meanwhile.
    bool spellingPending;
    // The composition with the spelling in place of its letters: shown as the composition
    // (an automatic spelling) or offered as the first candidate.
    string? spellingShown;
    string? spellingOffer;
    const int SpellingOfferId = -2;

    // A candidate was held down: the strip asks whether to forget it.
    const int ForgetId = -3;
    const int KeepId = -4;
    MozcCandidate? forgetting;

    // Latin mode types straight into the editor. What it offers, in the strip above the
    // on-screen keys, is the rest of the word before the cursor (see LatinWords): a tap
    // puts the word in place of the letters, and nothing else ever changes them. The list
    // of English words is read when it is first needed, off the main thread.
    const string LatinListAsset = "words-en.txt";
    const int LatinWordCount = 12;
    // These candidates have LatinWordId and the numbers below it: none is Mozc's or ours.
    const int LatinWordId = -100;
    LatinWordList latinList = LatinWordList.Empty;
    bool latinListRequested;
    // The words typed before. They are written to their file when the keyboard goes away
    // and, should it not get that far, a while after the last one was typed.
    LatinHistory? latinHistory;
    Action? saveLatinHistory;
    const int LatinSaveMs = 5000;
    bool latinEnabled;
    // The letters the words in the strip complete, or null when there are none.
    string? latinTyped;
    // The field takes suggestions, and what is typed into it may be remembered.
    bool latinAllowed;
    bool latinLearns;
    // The last key of Latin mode was one of a physical keyboard: nothing is offered for
    // it, as the letter went to the app without passing here.
    bool latinHard;

    public ImeService()
    {
        sendNextArrow = SendNextArrow;
    }

    bool Composing => preedit.Length > 0;

    public override void OnCreate()
    {
        base.OnCreate();
        releaseFloat = ReleaseFloat;
        clearBadge = ClearModeBadge;

        try
        {
            MozcSession.EnsureEngine(this);
            session = MozcSession.Create();
            japanese = true;
        }
        catch (Exception ex)
        {
            Log.Error(Tag, "Mozc is unavailable, falling back to Latin input: " + ex);
        }

        history = new ClipHistory(System.IO.Path.Combine(NoBackupFilesDir!.AbsolutePath, "clips.bin"));
        history.Load();
        learned = LearnedWords.Load(FilesDir!.AbsolutePath);
        latinHistory = LatinHistory.Load(FilesDir!.AbsolutePath);
        saveLatinHistory = latinHistory.Save;
        LoadUserWords();
        UserDictionaryStore.Changed += LoadUserWords;
        LearnedWords.Cleared += ForgetLearned;
        LatinHistory.Cleared += ForgetLatinWords;
        clipboard = (ClipboardManager?)GetSystemService(ClipboardService);
        clipListener = new ClipListener(ReadClip);
        clipboard?.AddPrimaryClipChangedListener(clipListener);
        ImeSettings.Changed += UpdateSwitches;
        ImeSettings.ModelChanged += ReloadModel;

        Perf.Mark("ImeService.OnCreate");
    }

    public override void OnDestroy()
    {
        if (clipListener is not null) clipboard?.RemovePrimaryClipChangedListener(clipListener);
        handler.RemoveCallbacks(releaseFloat!);
        handler.RemoveCallbacks(clearBadge!);
        ImeSettings.Changed -= UpdateSwitches;
        ImeSettings.ModelChanged -= ReloadModel;
        UserDictionaryStore.Changed -= LoadUserWords;
        LearnedWords.Cleared -= ForgetLearned;
        LatinHistory.Cleared -= ForgetLatinWords;
        handler.RemoveCallbacks(saveLatinHistory!);
        latinHistory?.Save();
        zenz?.Dispose();
        zenz = null;
        base.OnDestroy();
    }

    // Follows the switches on the setup screen: when an input starts, and at once when one
    // is changed (what is being composed then follows from the next keystroke on). The
    // model is loaded only while one is on.
    void UpdateSwitches()
    {
        undoEnabled = ImeSettings.GetUndoCommit(this);
        commitOnMarks = ImeSettings.GetCommitOnMarks(this);
        rerankEnabled = ImeSettings.GetZenzRerank(this);
        liveEnabled = ImeSettings.GetZenzLive(this) && !kanaField;
        typoEnabled = ImeSettings.GetZenzTypo(this);
        latinEnabled = ImeSettings.GetLatinWords(this);
        if (!latinEnabled) HideLatinWords();

        var wanted = session is not null && (rerankEnabled || liveEnabled || typoEnabled) && File.Exists(ZenzModel.ModelPath(this));
        if (wanted == (zenz is not null)) return;

        if (wanted)
        {
            zenz = new ZenzModel(ZenzModel.ModelPath(this));
        }
        else
        {
            zenz!.Dispose();
            zenz = null;
        }
    }

    // The model's file is another one now, or gone: the one in memory is let go of.
    void ReloadModel()
    {
        zenz?.Dispose();
        zenz = null;
        UpdateSwitches();
    }

    // The user's dictionaries were edited, or the keyboard starts.
    void LoadUserWords()
    {
        try
        {
            userWords = UserDictionaryStore.LoadIndex(FilesDir!.AbsolutePath);
        }
        catch (Exception ex)
        {
            Log.Warn(Tag, "user dictionaries: " + ex.Message);
            userWords = UserWordIndex.Empty;
        }
    }

    void ForgetLearned() => learned?.Forget();

    void ForgetLatinWords()
    {
        latinHistory?.Forget();
        if (latinTyped is not null) UpdateLatinWords();
    }

    public override View OnCreateInputView()
    {
        var density = Resources!.DisplayMetrics!.Density;

        // The framework calls this again when the system switches between light and dark,
        // and when the screen is turned.
        var theme = PrepareTheme();
        var compact = IsCompact();
        var split = Resources.Configuration!.ScreenWidthDp >= SplitFromScreenWidthDp;
        var stripHeight = (int)((compact ? CompactCandidateStripHeightDp : CandidateStripHeightDp) * density);

        strip = new CandidateStripView(this, theme) { CandidateSelected = OnCandidateSelected, CandidateLongPressed = OnCandidateLongPressed, ClipSelected = OnClipSelected };
        stripScroll = new HorizontalScrollView(this)
        {
            HorizontalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.Never,
            // The strip centers the clipboard chip, so it must be at least this wide.
            FillViewport = true,
        };
        stripScroll.AddView(strip, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent));

        keyboard = new QwertyView(this, theme, compact, split)
        {
            KeyCommitted = OnKeyCommitted,
            CursorMoved = OnCursorMoved,
            LineEdgeReached = OnLineEdgeReached,
            KanaCommitOffered = OnKanaCommitOffered,
            KanaCommitRequested = OnKanaCommitRequested,
            DeleteSlideStarted = OnDeleteSlideStarted,
            DeleteSlideMoved = OnDeleteSlideMoved,
            DeleteSlideEnded = OnDeleteSlideEnded,
            ModeSwitchRequested = OnModeSwitchRequested,
            DismissRequested = () => RequestHideSelf(HideSoftInputFlags.None),
            ClipboardRequested = OpenClipPanel,
        };
        keyboard.SetJapanese(japanese);
        keyboard.SetLearningDisabled(session?.LearningDisabled ?? false);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        // The keyboard draws its long-press popup over the candidate strip above it.
        root.SetClipChildren(false);
        root.SetBackgroundColor(theme.Background);
        root.AddView(stripScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, stripHeight));
        root.AddView(keyboard, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // Takes the place of the strip and the keys while open; its height is set then.
        clipPanel = new ClipHistoryPanel(this, theme, stripHeight)
        {
            Closed = CloseClipPanel,
            EntrySelected = OnHistorySelected,
            PinToggled = entry => { history?.TogglePin(entry); ShowHistory(false); },
            Removed = entry => { history?.Remove(entry); ShowHistory(false); },
            Cleared = () => { history?.ClearUnpinned(); ShowHistory(true); },
            Visibility = ViewStates.Gone,
        };
        root.AddView(clipPanel, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0));

        Perf.Mark("ImeService.OnCreateInputView");
        return root;
    }

    KeyboardTheme PrepareTheme()
    {
        var theme = KeyboardTheme.For(this);
        // Dark icons on the navigation bar under a light keyboard.
        const int LightNavigationBars = (int)WindowInsetsControllerAppearance.LightNavigationBars;
        Window?.Window?.InsetsController?.SetSystemBarsAppearance(theme.IsLight ? LightNavigationBars : 0, LightNavigationBars);
        return theme;
    }

    bool IsCompact()
    {
        var configuration = Resources!.Configuration!;
        return configuration.Orientation == Android.Content.Res.Orientation.Landscape
            && configuration.ScreenHeightDp < CompactBelowScreenHeightDp;
    }

    // The list shown in place of the keyboard while a physical one is in use.
    public override View? OnCreateCandidatesView()
    {
        floatView = new CandidateWindowView(this, PrepareTheme())
        {
            CandidateSelected = candidate =>
            {
                if (clipEntries is null) OnCandidateSelected(candidate);
                else PasteClip(candidate.Id);
            },
            CandidateLongPressed = candidate =>
            {
                if (clipEntries is null) OnCandidateLongPressed(candidate);
            },
        };
        if (clipEntries is null) floatView.SetCandidates(shownCandidates, shownFocused, shownOffered);
        else floatView.SetCandidates(clipRows, clipFocus);
        floatView.SetBadge(modeBadge);
        return floatView;
    }

    // Hidden, the list takes no room: by default it would keep its place above the keys.
    public override ViewStates CandidatesHiddenVisibility => ViewStates.Gone;

    // Never take over the whole screen in landscape.
    public override bool OnEvaluateFullscreenMode() => false;

    // The framework sizes our window here: across the bottom of the screen, which is right
    // for the keys and wrong for the list.
    public override void OnConfigureWindow(Window? win, bool isFullscreen, bool isCandidatesOnly)
    {
        if (win is not null && isCandidatesOnly && !isFullscreen && floatShown)
        {
            PlaceFloat(win);
            return;
        }

        if (win is not null) DockWindow(win);
        base.OnConfigureWindow(win, isFullscreen, isCandidatesOnly);
    }

    public override void OnComputeInsets(Insets? outInsets)
    {
        base.OnComputeInsets(outInsets);
        if (outInsets is null || !windowFloating) return;

        // Left to itself the framework makes only its own bar touchable in a window
        // without keys: the candidates could not be picked.
        outInsets.TouchableInsets = TouchableInsets.Region;
        var region = outInsets.TouchableRegion;
        if (floatView is { HasContent: true } view) region?.Set(0, 0, view.DesiredWidth, view.DesiredHeight);
        else region?.SetEmpty();

        // The framework brings its bar back whenever it shows the window; this runs on
        // every layout pass, which is often enough to keep it away.
        if (Window?.Window is { } win) CollapseNavigationFrame(win, true);
    }

    // Gives the window the size of the list and puts it under the text being composed, or
    // above it where there is no room below.
    void PlaceFloat(Window win)
    {
        var lp = win.Attributes;
        var manager = win.WindowManager;
        if (lp is null || manager is null) return;

        var density = Resources!.DisplayMetrics!.Density;
        var metrics = manager.CurrentWindowMetrics;
        var screen = metrics.Bounds;
        var insets = metrics.WindowInsets;
        // Clear of the status bar, of the navigation bar (inside which the system would
        // draw its keyboard buttons into our window) and of a cutout.
        var bars = insets.GetInsetsIgnoringVisibility(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
        var margin = (int)(FloatMarginDp * density);
        var left = screen.Left + bars.Left + margin;
        var top = screen.Top + bars.Top + margin;
        var right = screen.Right - bars.Right - margin;
        var bottom = screen.Bottom - bars.Bottom - margin;
        var gap = (int)(FloatGapDp * density);

        // As many rows as there is room for: under the text if a full page fits there,
        // else on the side with more room.
        if (floatView is { } list)
        {
            var room = bottom - top;
            if (anchorValid)
            {
                var below = bottom - ((int)anchorBottom + gap);
                room = below >= list.FullHeight ? below : Math.Max(below, (int)anchorTop - gap - top);
            }
            list.FitInto(room);
        }
        var width = Math.Max(1, floatView?.DesiredWidth ?? 0);
        var height = Math.Max(1, floatView?.DesiredHeight ?? 0);

        int x;
        int y;
        if (anchorValid)
        {
            // The candidates line up with the text they would replace.
            x = (int)(anchorX - (floatView?.TextInset ?? 0));
            y = (int)anchorBottom + gap;
            if (y + height > bottom)
            {
                var above = (int)anchorTop - gap - height;
                if (above >= top) y = above;
            }
        }
        else
        {
            // The editor does not say where its text is: the corner it is, out of the way.
            x = left;
            y = bottom - height;
        }
        x = Math.Clamp(x, left, Math.Max(left, right - width));
        y = Math.Clamp(y, top, Math.Max(top, bottom - height));

        // The window is laid out in the screen less the status bar and the bars at the sides.
        var frame = insets.GetInsetsIgnoringVisibility(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
        x -= screen.Left + frame.Left;
        y -= screen.Top + frame.Top;

        const GravityFlags corner = GravityFlags.Top | GravityFlags.Left;
        if (!windowFloating)
        {
            dockGravity = lp.Gravity;
            windowFloating = true;
        }
        else if (lp.Gravity == corner && lp.X == x && lp.Y == y && lp.Width == width && lp.Height == height)
        {
            return;
        }

        lp.Gravity = corner;
        lp.X = x;
        lp.Y = y;
        lp.Width = width;
        lp.Height = height;
        win.Attributes = lp;
        CollapseNavigationFrame(win, true);
    }

    // Back across the bottom of the screen, for the keys.
    void DockWindow(Window win)
    {
        if (!windowFloating) return;
        windowFloating = false;

        var lp = win.Attributes;
        if (lp is null) return;
        lp.Gravity = dockGravity;
        lp.X = 0;
        lp.Y = 0;
        lp.Width = ViewGroup.LayoutParams.MatchParent;
        lp.Height = ViewGroup.LayoutParams.WrapContent;
        win.Attributes = lp;
        CollapseNavigationFrame(win, false);
    }

    // With gesture navigation the framework draws "hide" and "switch keyboard" buttons
    // into the bottom of our window, in a bar of its own that it also counts as keyboard
    // when it tells the app how much of the screen is taken. Neither belongs in a list by
    // the cursor: there the bar gets no height. The keys get it back.
    void CollapseNavigationFrame(Window win, bool collapse)
    {
        var frame = navigationFrame;
        if (frame?.Parent is null)
        {
            frame = null;
            if (win.DecorView is ViewGroup decor)
            {
                for (var i = 0; i < decor.ChildCount && frame is null; i++)
                {
                    var child = decor.GetChildAt(i);
                    if (child?.Class?.Name?.EndsWith("NavigationBarFrame", StringComparison.Ordinal) == true) frame = child;
                }
            }
            navigationFrame = frame;
        }

        var lp = frame?.LayoutParameters;
        if (frame is null || lp is null) return;

        if (collapse)
        {
            if (lp.Height == 0) return;
            navigationFrameHeight = lp.Height;
            lp.Height = 0;
        }
        else
        {
            if (lp.Height != 0 || navigationFrameHeight == 0) return;
            lp.Height = navigationFrameHeight;
        }
        frame.LayoutParameters = lp;
    }

    public override void OnUpdateCursorAnchorInfo(CursorAnchorInfo? cursorAnchorInfo)
    {
        base.OnUpdateCursorAnchorInfo(cursorAnchorInfo);
        anchorInfo = cursorAnchorInfo;
        if (RefreshAnchor() && floatShown && Window?.Window is { } win) PlaceFloat(win);
    }

    // Asks the editor to keep telling where its text is on screen.
    void RequestAnchor()
    {
        if (anchorRequested || anchorAttempts >= MaxAnchorAttempts) return;
        // A blocking call into the app, so not over and over: a busy app that did not
        // answer in time gets one more chance, one that cannot tell is left alone.
        anchorAttempts++;
        anchorRequested = CurrentInputConnection?.RequestCursorUpdates((int)(CursorUpdate.Immediate | CursorUpdate.Monitor)) ?? false;
    }

    // Works out the anchor from what the editor last reported. True when it moved.
    bool RefreshAnchor()
    {
        var info = anchorInfo;
        var matrix = info?.Matrix;
        if (info is null || matrix is null) return SetAnchor(false, 0, 0, 0);

        var markerTop = info.InsertionMarkerTop;
        var markerBottom = info.InsertionMarkerBottom;
        var hasMarker = !float.IsNaN(markerTop) && !float.IsNaN(markerBottom) && !float.IsNaN(info.InsertionMarkerHorizontal);
        var start = info.ComposingTextStart;
        var length = info.ComposingText?.Length ?? 0;

        RectF? target = null;
        if (start >= 0 && length > 0)
        {
            if (focusOffset >= 0)
            {
                // Converting: under the segment whose candidates these are.
                target = info.GetCharacterBounds(start + Math.Min(focusOffset, length - 1));
            }
            else if (hasMarker)
            {
                // Typing: under the line the cursor is on, at the composition's first
                // character in that line. A long composition runs over several lines, and
                // a list under its first would cover the rest.
                const int MaxScan = 96;
                for (var i = 0; i < length && i < MaxScan; i++)
                {
                    var bounds = info.GetCharacterBounds(start + i);
                    if (bounds is null) break;
                    if (bounds.Bottom > markerTop + 1 && bounds.Top < markerBottom - 1)
                    {
                        target = bounds;
                        break;
                    }
                }
            }
            target ??= info.GetCharacterBounds(start);
        }

        float x;
        float top;
        float bottom;
        var fromMarker = false;
        if (target is not null)
        {
            x = target.Left;
            top = target.Top;
            bottom = target.Bottom;
        }
        else if (hasMarker)
        {
            x = info.InsertionMarkerHorizontal;
            top = markerTop;
            bottom = markerBottom;
            fromMarker = true;
        }
        else
        {
            return SetAnchor(false, 0, 0, 0);
        }

        // From the editor's coordinates to the screen's.
        float[] points = [x, top, x, bottom];
        matrix.MapPoints(points);
        x = points[0];
        top = points[1];
        bottom = points[3];

        if (fromMarker)
        {
            // The cursor moves with every character: the list stays where the composition
            // began, as long as it stays in one line.
            if (anchorValid && composeStart >= 0 && anchorComposeStart == composeStart && Math.Abs(top - anchorTop) < 2f) x = anchorX;
            anchorComposeStart = composeStart;
        }
        else
        {
            anchorComposeStart = -1;
        }

        return SetAnchor(true, x, top, bottom);
    }

    bool SetAnchor(bool valid, float x, float top, float bottom)
    {
        if (valid == anchorValid && x == anchorX && top == anchorTop && bottom == anchorBottom) return false;
        anchorValid = valid;
        anchorX = x;
        anchorTop = top;
        anchorBottom = bottom;
        return true;
    }

    // The framework has thrown its views away (first use, or a configuration change such as
    // a keyboard being connected). It does not call OnFinishInputView for the old ones.
    public override void OnInitializeInterface()
    {
        base.OnInitializeInterface();
        keysShown = false;
        // The new candidates frame starts hidden.
        floatApplied = false;
        ForgetForcedKeys();
    }

    // True while there is a physical keyboard and the keys are off the screen.
    bool HardKeyboardMode => !base.OnEvaluateInputViewShown() && !keysShown;

    // The system keeps the keys away while a physical keyboard is connected; the user can
    // ask for them anyway.
    public override bool OnEvaluateInputViewShown() => forceKeys || base.OnEvaluateInputViewShown();

    public override bool OnShowInputRequested(ShowFlags flags, bool configChange) => forceKeys || base.OnShowInputRequested(flags, configChange);

    // Ctrl+Shift+Space: the keys come onto the screen beside the physical keyboard, or go
    // away again. Asked for, they also come back for the next field, as without a keyboard.
    void ToggleKeys()
    {
        if (keysShown)
        {
            forceKeys = false;
            RequestHideSelf(HideSoftInputFlags.None);
            return;
        }
        forceKeys = true;
        // The system does nothing when it counts the IME as shown already, as it does once
        // a field was tapped: the window is then shown from here.
        showRequestNeeded = false;
        RequestShowSelf(0);
        ShowWindow(true);
    }

    public override void OnWindowHidden()
    {
        base.OnWindowHidden();
        showRequestNeeded = true;
        // Back closes the window, and the history with it. Nothing is shown from here:
        // that would bring the window straight back.
        if (clipEntries is not null)
        {
            clipEntries = null;
            clipRows = [];
            floatView?.SetCandidates(shownCandidates, shownFocused, shownOffered);
        }
    }

    // Ctrl+Shift+V: the clipboard history, in the list by the cursor. With the keys on
    // screen it is their panel that opens.
    void ToggleClipList()
    {
        if (clipEntries is not null)
        {
            CloseClipList();
            return;
        }
        if (!HardKeyboardMode)
        {
            if (!keysShown) return;
            if (clipPanel is { Visibility: ViewStates.Visible }) CloseClipPanel();
            else OpenClipPanel();
            return;
        }
        var info = CurrentInputEditorInfo;
        if (!inputStarted || info is null || info.InputType == InputTypes.Null) return;

        VerifyComposition();
        // What is being composed is kept; the paste goes after it.
        SubmitComposition();
        // Something may have been copied since the last look.
        ReadClip();
        history?.Prune();

        List<ClipEntry> entries = [];
        if (history is not null)
        {
            entries.AddRange(history.Entries.Where(e => !e.Pinned));
            entries.AddRange(history.Entries.Where(e => e.Pinned));
        }
        clipEntries = entries;
        clipFocus = 0;
        ShowClipRows();
    }

    void ShowClipRows()
    {
        if (clipEntries is not { } entries) return;

        clipRows = [];
        for (var i = 0; i < entries.Count; i++) clipRows.Add(new MozcCandidate(i, (entries[i].Pinned ? PinnedMark : "") + ClipRowText(entries[i].Text), ""));
        if (clipRows.Count == 0)
        {
            clipRows.Add(new MozcCandidate(-1, NoClipsLabel, ""));
            clipFocus = -1;
        }
        else
        {
            clipFocus = Math.Clamp(clipFocus, 0, clipRows.Count - 1);
        }
        RenderFloat();
    }

    // One line of a copied text: its beginning, with the line breaks taken out.
    static string ClipRowText(string text)
    {
        var builder = new StringBuilder(ClipRowLength);
        var space = true;
        foreach (var c in text)
        {
            if (builder.Length >= ClipRowLength) break;
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                if (!space) builder.Append(' ');
                space = true;
                continue;
            }
            builder.Append(c);
            space = false;
        }
        return builder.ToString().TrimEnd();
    }

    void CloseClipList()
    {
        if (clipEntries is null) return;
        clipEntries = null;
        clipRows = [];
        RenderFloat();
    }

    void PasteClip(int index)
    {
        if (clipEntries is not { } entries) return;

        var text = index >= 0 && index < entries.Count ? entries[index].Text : null;
        CloseClipList();
        if (text is null) return;

        // The words offered for what came before no longer follow the text.
        ClearCandidates();
        CurrentInputConnection?.CommitText(text, 1);
    }

    // A key while the history is open. Null when it is not one of the list's: the list
    // closes and the key does what it always does.
    bool? HandleClipKey(Keycode keyCode, KeyEvent e, bool modified)
    {
        if (clipEntries is not { } entries) return null;
        // A modifier on its way down: the key it is held for comes next.
        if (KeyEvent.IsModifierKey(keyCode)) return false;

        if (!modified)
        {
            var count = entries.Count;
            switch (keyCode)
            {
                case Keycode.DpadDown:
                    if (count > 0) MoveClipFocus((clipFocus + 1) % count);
                    return true;
                case Keycode.DpadUp:
                    if (count > 0) MoveClipFocus((clipFocus + count - 1) % count);
                    return true;
                case Keycode.PageDown:
                    if (count > 0) MoveClipFocus(Math.Min(count - 1, clipFocus + ClipPageRows));
                    return true;
                case Keycode.PageUp:
                    if (count > 0) MoveClipFocus(Math.Max(0, clipFocus - ClipPageRows));
                    return true;
                case Keycode.Enter or Keycode.NumpadEnter or Keycode.Space:
                    if (e.RepeatCount == 0) PasteClip(clipFocus);
                    return true;
                case Keycode.Escape:
                    CloseClipList();
                    return true;
                case Keycode.ForwardDel:
                    // Not the pinned ones: those were kept on purpose.
                    if (e.RepeatCount == 0 && clipFocus >= 0 && clipFocus < count && !entries[clipFocus].Pinned)
                    {
                        history?.Remove(entries[clipFocus]);
                        entries.RemoveAt(clipFocus);
                        ShowClipRows();
                    }
                    return true;
            }
        }

        CloseClipList();
        return null;
    }

    void MoveClipFocus(int index)
    {
        if (index == clipFocus) return;
        clipFocus = index;
        RenderFloat();
    }

    // Once the system shows the keys by itself (the keyboard is gone), the wish is over:
    // the next keyboard starts without the keys.
    void ForgetForcedKeys()
    {
        if (forceKeys && !keysShown && base.OnEvaluateInputViewShown()) forceKeys = false;
    }

    // Shows the floating list while there is something in it, and a while longer.
    void UpdateFloat()
    {
        var info = CurrentInputEditorInfo;
        var hard = inputStarted && session is not null && HardKeyboardMode
            && info is not null && info.InputType != InputTypes.Null;
        var content = hard && (candidatesShown || modeBadge is not null || clipEntries is not null);

        if (content || !hard)
        {
            floatHold = content;
            if (floatReleasePending)
            {
                floatReleasePending = false;
                handler.RemoveCallbacks(releaseFloat!);
            }
        }
        else if (floatHold && !floatReleasePending)
        {
            floatReleasePending = true;
            handler.PostDelayed(releaseFloat!, FloatHoldMs);
        }
        floatShown = hard && (content || floatHold);

        // Told to hide the list, the framework hides its whole window when the keys are not
        // asked for, which ends the input view, which comes back here: without end if the
        // list is hidden again each time. So a hidden list is not hidden again, and nothing
        // is done from inside the framework's answer.
        if (updatingFloat || (!floatShown && !floatApplied)) return;

        updatingFloat = true;
        try
        {
            if (floatShown)
            {
                RequestAnchor();
                RefreshAnchor();
                // In place before it shows, and again once the list it holds exists.
                if (Window?.Window is { } before) PlaceFloat(before);
            }
            floatApplied = floatShown;
            SetCandidatesViewShown(floatShown);
            if (floatShown && Window?.Window is { } after) PlaceFloat(after);
            if (floatShown && showRequestNeeded)
            {
                showRequestNeeded = false;
                RequestShowSelf(0);
            }
        }
        finally
        {
            updatingFloat = false;
        }
    }

    void ReleaseFloat()
    {
        floatReleasePending = false;
        floatHold = false;
        UpdateFloat();
    }

    // "あ" or "A" by the cursor for a moment: with a physical keyboard nothing else on
    // screen says which mode is on.
    void ShowModeBadge()
    {
        modeBadge = japanese ? JapaneseBadge : LatinBadge;
        floatView?.SetBadge(modeBadge);
        handler.RemoveCallbacks(clearBadge!);
        handler.PostDelayed(clearBadge!, ModeBadgeMs);
        UpdateFloat();
    }

    void ClearModeBadge()
    {
        if (modeBadge is null) return;
        modeBadge = null;
        floatView?.SetBadge(null);
        UpdateFloat();
    }

    public override void OnStartInput(EditorInfo? attribute, bool restarting)
    {
        base.OnStartInput(attribute, restarting);

        arrows.Clear();
        arrowInFlight = false;
        deleteSlide = null;
        reportedCursor = attribute?.InitialSelEnd ?? -1;

        // A restart in the same field can leave our composing region behind. Close it, or the
        // next composition would overwrite that text.
        if (restarting && Composing) CurrentInputConnection?.FinishComposingText();
        ResetComposition();

        if (attribute is not null)
        {
            kanaField = (attribute.InputType & InputTypes.MaskClass) == InputTypes.ClassText && (attribute.InputType & InputTypes.MaskVariation) == InputTypes.TextVariationPhonetic;
            var learningDisabled = ForbidsLearning(attribute);
            if (session is not null) session.LearningDisabled = learningDisabled;
            keyboard?.SetLearningDisabled(learningDisabled);
            latinAllowed = TakesSuggestions(attribute);
            // An address is made of words that are none: www, com, a name before the @.
            latinLearns = latinAllowed && !learningDisabled && !IsAddress(attribute);
        }

        inputStarted = true;
        CloseClipList();
        ForgetForcedKeys();
        anchorInfo = null;
        anchorRequested = false;
        anchorAttempts = 0;
        anchorValid = false;
        anchorComposeStart = -1;
        UpdateSwitches();
        if (!restarting && attribute is not null)
        {
            SetJapanese(session is not null && WantsJapanese(attribute) && (preferJapanese || !HardKeyboardMode));
            keyboard?.ResetLayer();
        }
        // Ahead of the first key, so the list comes up in the right place at once.
        if (HardKeyboardMode && session is not null && attribute is not null && attribute.InputType != InputTypes.Null) RequestAnchor();
        UpdateFloat();
    }

    public override void OnFinishInput()
    {
        base.OnFinishInput();
        inputStarted = false;
        latinHistory?.Save();
        CloseClipList();
        hardKeysDown.Clear();
        handler.RemoveCallbacks(clearBadge!);
        modeBadge = null;
        floatView?.SetBadge(null);
        UpdateFloat();
    }

    public override void OnStartInputView(EditorInfo? info, bool restarting)
    {
        base.OnStartInputView(info, restarting);
        keysShown = true;
        CloseClipList();
        if (Window?.Window is { } win) DockWindow(win);
        CloseClipPanel();
        // What the floating list was showing goes on in the strip.
        if (candidatesShown && strip is not null && stripScroll is not null) Fill(strip, stripScroll, shownCandidates, shownFocused, shownOffered);
        // Something may have been copied while this service was not running.
        ReadClip();
        // The keys are on screen: their own strip takes over from the bar.
        UpdateFloat();
    }

    public override void OnFinishInputView(bool finishingInput)
    {
        // The framework finishes the composing text itself here; only Mozc needs to forget it.
        base.OnFinishInputView(finishingInput);
        keysShown = false;
        latinHistory?.Save();
        deleteSlide = null;
        ResetComposition();
        CloseClipPanel();
        UpdateFloat();
    }

    public override void OnUpdateSelection(int oldSelStart, int oldSelEnd, int newSelStart, int newSelEnd, int candidatesStart, int candidatesEnd)
    {
        base.OnUpdateSelection(oldSelStart, oldSelEnd, newSelStart, newSelEnd, candidatesStart, candidatesEnd);
        reportedCursor = newSelEnd;

        // The editor has moved the cursor for the arrow key in flight.
        if (arrowInFlight)
        {
            arrowInFlight = false;
            SendNextArrow();
        }

        // Latin mode: what is offered is about the word the cursor is now at the end of.
        // Not for every step of a cursor on its way: the last one says where it is.
        if (!japanese && !arrowInFlight)
        {
            if (newSelStart == newSelEnd) UpdateLatinWords();
            else HideLatinWords();
        }

        var hasRegion = candidatesStart >= 0;
        var length = hasRegion ? candidatesEnd - candidatesStart : EchoTracker.NoComposition;
        // A range selection never matches anything we do.
        var offset = !hasRegion ? 0 : newSelStart == newSelEnd ? newSelEnd - candidatesStart : int.MinValue;

        // The editor catching up with one of our own edits.
        if (echoes.TryConsume(length, offset))
        {
            // Only the answer to our latest edit says where the current composition is.
            if (!echoes.HasPending) composeStart = candidatesStart;
            return;
        }

        // While answers to our edits are outstanding, an unexpected report says nothing
        // reliable about the state those edits are about to produce.
        if (!Composing || echoes.HasPending) return;

        if (!hasRegion)
        {
            // The app dropped the composition, e.g. a chat app emptying the field on Send.
            ResetComposition();
            return;
        }

        if (length == preedit.Length && offset == preeditCursor)
        {
            // Still exactly as we left it; only its position in the document changed.
            composeStart = candidatesStart;
            return;
        }

        // The user moved the cursor: keep the text as typed and start over from there.
        CurrentInputConnection?.FinishComposingText();
        ResetComposition();
    }

    // Fields that ask keyboards not to learn (e.g. a browser's private tab), and passwords.
    static bool ForbidsLearning(EditorInfo info)
    {
        if ((info.ImeOptions & ImeFlags.NoPersonalizedLearning) != 0) return true;

        var variation = info.InputType & InputTypes.MaskVariation;
        return (info.InputType & InputTypes.MaskClass) switch
        {
            InputTypes.ClassText => variation is InputTypes.TextVariationPassword or InputTypes.TextVariationVisiblePassword or InputTypes.TextVariationWebPassword,
            InputTypes.ClassNumber => variation is InputTypes.NumberVariationPassword,
            _ => false,
        };
    }

    // Fields of text that do not ask keyboards to keep their suggestions to themselves
    // (a user name, a line of code), and no passwords.
    static bool TakesSuggestions(EditorInfo info)
    {
        if ((info.InputType & InputTypes.MaskClass) != InputTypes.ClassText) return false;
        if ((info.InputType & InputTypes.TextFlagNoSuggestions) != 0) return false;

        return (info.InputType & InputTypes.MaskVariation) is not (InputTypes.TextVariationPassword or InputTypes.TextVariationVisiblePassword or InputTypes.TextVariationWebPassword);
    }

    static bool IsAddress(EditorInfo info) =>
        (info.InputType & InputTypes.MaskVariation) is InputTypes.TextVariationUri or InputTypes.TextVariationEmailAddress or InputTypes.TextVariationWebEmailAddress;

    // Passwords, addresses and non-text fields start in Latin mode.
    static bool WantsJapanese(EditorInfo info)
    {
        if ((info.InputType & InputTypes.MaskClass) != InputTypes.ClassText) return false;

        return (info.InputType & InputTypes.MaskVariation) switch
        {
            InputTypes.TextVariationPassword => false,
            InputTypes.TextVariationVisiblePassword => false,
            InputTypes.TextVariationWebPassword => false,
            InputTypes.TextVariationUri => false,
            InputTypes.TextVariationEmailAddress => false,
            InputTypes.TextVariationWebEmailAddress => false,
            _ => true,
        };
    }

    void SetJapanese(bool value)
    {
        japanese = value;
        keyboard?.SetJapanese(value);
        UpdateFloat();
    }

    void OnKeyCommitted(Key key)
    {
        var undo = lastCommit;
        VerifyComposition();
        DismissClipChip();
        latinHard = false;

        // Right after a commit Backspace takes the commit back.
        if (key.Kind == KeyKind.Backspace && japanese && undo is not null && UndoCommit(undo)) return;

        if (japanese && session is not null) SendToMozc(session, key);
        else SendDirect(key);
    }

    // Typing means the copied text is not wanted here: its chip does not come back.
    void DismissClipChip()
    {
        if (clipText is null || dismissedClipTime == clipTime) return;
        dismissedClipTime = clipTime;
        UpdateClipChip();
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (e is not null && HandleHardKey(keyCode, e))
        {
            hardKeysDown.Add(keyCode);
            return true;
        }
        return base.OnKeyDown(keyCode, e);
    }

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e)
    {
        if (hardKeysDown.Remove(keyCode)) return true;
        return base.OnKeyUp(keyCode, e);
    }

    // A key of a physical keyboard. Returns false to leave it to the app, which is where
    // every key goes in Latin mode: the app types it itself.
    //
    // In Japanese mode Mozc decides what the keys do, the way it does on a PC: letters
    // compose, the space bar converts, the arrows move between and resize segments, and
    // so on. A key Mozc has no use for goes on to the app, unless something is being
    // composed: nothing may slip past a composition.
    bool HandleHardKey(Keycode keyCode, KeyEvent e)
    {
        // Not the keys we sent ourselves, nor the system's own (Back, volume, ...).
        if ((e.Flags & KeyEventFlags.SoftKeyboard) != 0 || e.IsSystem) return false;

        var meta = e.MetaState;
        var ctrl = (meta & MetaKeyStates.CtrlMask) != 0;
        var shift = (meta & MetaKeyStates.ShiftMask) != 0;
        var other = (meta & (MetaKeyStates.AltMask | MetaKeyStates.MetaMask)) != 0;

        if (keyCode == Keycode.Space && ctrl && shift && !other)
        {
            if (e.RepeatCount == 0) ToggleKeys();
            return true;
        }

        if (keyCode == Keycode.V && ctrl && shift && !other)
        {
            if (e.RepeatCount == 0) ToggleClipList();
            return true;
        }

        if (HandleClipKey(keyCode, e, ctrl || shift || other) is { } listKey) return listKey;

        if (session is null) return false;
        // Nothing here takes composed text (a game, a terminal).
        var info = CurrentInputEditorInfo;
        if (info is null || info.InputType == InputTypes.Null) return false;

        bool? mode = keyCode switch
        {
            Keycode.ZenkakuHankaku => !japanese,
            Keycode.Space when ctrl && !shift && !other => !japanese,
            Keycode.Eisu => false,
            Keycode.Kana or Keycode.KatakanaHiragana => true,
            _ => null,
        };
        if (mode is { } wanted)
        {
            // Not on auto-repeat: holding the key must not flip the mode back and forth.
            if (e.RepeatCount == 0 && wanted != japanese) OnModeSwitchRequested();
            return true;
        }

        if (!japanese)
        {
            // The app types the key itself. The words in the strip were for the letters
            // of the on-screen keys.
            latinHard = true;
            HideLatinWords();
            return false;
        }
        // Alt and Win/Cmd combinations are the system's and the app's.
        if (other) return false;

        var undo = lastCommit;
        VerifyComposition();
        // Composing, or looking at suggestions for what comes next.
        var engaged = Composing || candidatesShown;
        var modifiers = (ctrl ? MozcModifiers.Ctrl : MozcModifiers.None) | (shift ? MozcModifiers.Shift : MozcModifiers.None);
        if (HandleOfferKey(keyCode, modifiers)) return true;

        MozcOutput output;
        var typed = '\0';
        if (SpecialKeyFor(keyCode) is { } special)
        {
            // Right after a commit Backspace takes the commit back.
            if (special == MozcSpecialKey.Backspace && modifiers == MozcModifiers.None && undo is not null && UndoCommit(undo)) return true;
            // With nothing going on these are the app's. Except the space bar: Mozc types
            // the half-width space, or with Shift the full-width one.
            if (!engaged && (special != MozcSpecialKey.Space || ctrl)) return false;
            if (special is MozcSpecialKey.Enter or MozcSpecialKey.Space && modifiers == MozcModifiers.None && FinishSpelling()) return true;
            if (special == MozcSpecialKey.Enter && modifiers == MozcModifiers.None)
            {
                CompleteFinalN();
                if (CommitLive()) return true;
            }
            if (special == MozcSpecialKey.Backspace && modifiers == MozcModifiers.None) PrepareBackspace();
            output = session.SendKey(special, modifiers);
        }
        else
        {
            var c = e.GetUnicodeChar(meta & ~(MetaKeyStates.CtrlMask | MetaKeyStates.AltMask | MetaKeyStates.MetaMask));
            if (c is < '!' or > '~') return false;

            if (ctrl)
            {
                // Shortcuts are the app's, unless something is being composed: there Mozc
                // has its own (Ctrl+U hiragana, Ctrl+I katakana, ...).
                if (!engaged) return false;
                output = session.SendKey(char.ToLowerInvariant((char)c), MozcModifiers.Ctrl);
            }
            else
            {
                DismissClipChip();
                typed = (char)c;
                hardTyped = true;
                FinishSpelling(typed);
                output = session.SendKey(typed);
            }
        }

        if (output.Consumed)
        {
            typedKey = typed;
            backspaced = keyCode == Keycode.Del && modifiers == MozcModifiers.None;
            Apply(output);
            CommitOnMark(typed);
            return true;
        }

        // What Mozc did not take says nothing about the composition: leave it as it is.
        if (Composing) return true;
        if (candidatesShown)
        {
            // The suggestions were not wanted. Escape only puts them away.
            ClearCandidates();
            if (keyCode == Keycode.Escape) return true;
        }
        return false;
    }

    // The offer in front of the candidates is none of Mozc's, so none of its keys reaches
    // it. Tab does: from the reading the offer comes before Mozc's first candidate, and
    // Shift+Tab goes back to it from there. On the offer Enter takes it, Tab and Shift+Tab
    // go on to Mozc's candidates, and Escape leaves it. True when the key was used up.
    bool HandleOfferKey(Keycode keyCode, MozcModifiers modifiers)
    {
        var plain = modifiers == MozcModifiers.None;
        var back = modifiers == MozcModifiers.Shift;
        var tab = keyCode == Keycode.Tab && (plain || back);

        if (!offerFocused)
        {
            if (!tab || !shownOffered) return false;
            // Mozc's first candidate is the second one shown.
            if (back ? shownFocused != 1 : shownFocused >= 0) return false;
            FocusOffer(true);
            return true;
        }

        if (keyCode is Keycode.Enter or Keycode.NumpadEnter && plain)
        {
            OnCandidateSelected(shownCandidates[0]);
            return true;
        }

        // Shift on its way to Shift+Tab is no key yet.
        if (KeyEvent.IsModifierKey(keyCode)) return false;

        // Any other key leaves the offer, and then does what it does.
        var behind = focusBehindOffer;
        FocusOffer(false);
        if (keyCode == Keycode.Escape && plain) return true;
        // Towards where the focus came from it is there already; the other way is Mozc's.
        return tab && (back ? behind < 0 : behind >= 0);
    }

    void FocusOffer(bool on)
    {
        if (on == offerFocused) return;

        var focused = on ? 0 : focusBehindOffer;
        if (on) focusBehindOffer = shownFocused;
        offerFocused = on;
        LogCandidates(shownCandidates, shownOffered, focused);
        if (strip is not null && stripScroll is not null) Fill(strip, stripScroll, shownCandidates, focused, shownOffered);
        FillFloat(shownCandidates, focused, shownOffered);
    }

    static MozcSpecialKey? SpecialKeyFor(Keycode keyCode) => keyCode switch
    {
        Keycode.Space => MozcSpecialKey.Space,
        Keycode.Enter or Keycode.NumpadEnter => MozcSpecialKey.Enter,
        Keycode.Del => MozcSpecialKey.Backspace,
        Keycode.ForwardDel => MozcSpecialKey.Delete,
        Keycode.Escape => MozcSpecialKey.Escape,
        Keycode.Tab => MozcSpecialKey.Tab,
        Keycode.DpadLeft => MozcSpecialKey.Left,
        Keycode.DpadRight => MozcSpecialKey.Right,
        Keycode.DpadUp => MozcSpecialKey.Up,
        Keycode.DpadDown => MozcSpecialKey.Down,
        Keycode.MoveHome => MozcSpecialKey.Home,
        Keycode.MoveEnd => MozcSpecialKey.End,
        Keycode.PageUp => MozcSpecialKey.PageUp,
        Keycode.PageDown => MozcSpecialKey.PageDown,
        Keycode.Henkan => MozcSpecialKey.Henkan,
        Keycode.Muhenkan => MozcSpecialKey.Muhenkan,
        >= Keycode.F1 and <= Keycode.F12 => MozcSpecialKey.F1 + (keyCode - Keycode.F1),
        _ => null,
    };

    // Sideways swipe on the space bar: Japanese <-> Latin.
    void OnModeSwitchRequested()
    {
        if (session is null) return;

        VerifyComposition();
        // Keep what is being composed instead of throwing it away on a mode switch.
        SubmitComposition();
        ClearCandidates();
        preferJapanese = !japanese;
        SetJapanese(!japanese);
        if (HardKeyboardMode) ShowModeBadge();
        // The cursor may be at the end of a word already.
        if (!japanese) UpdateLatinWords();
    }

    // A sentence mark was typed at the end of the composition: with the switch on, what
    // live conversion shows goes in with it, without a further key. Not while a correction
    // is on offer: committing would take the chance to pick it away. Without live
    // conversion only a mark on its own goes in: kana are still to be converted.
    void CommitOnMark(char key)
    {
        if (!commitOnMarks || session is null || key is not (',' or '.' or '!' or '?')) return;
        if (!Composing || typoOffer is not null || !IsSentenceMark(preedit[^1])) return;
        // Not inside a number: 3.14, 1,000.
        if (mozcText.Length >= 2 && mozcText[^2] is (>= '0' and <= '9') or (>= '０' and <= '９')) return;

        if (liveText is not null) CommitLive();
        else if (preedit.Length == 1 && mozcText == preedit) Apply(session.Submit());
    }

    static bool IsSentenceMark(char c) => c is '、' or '。' or '！' or '？';

    void SendToMozc(MozcSession session, Key key)
    {
        switch (key.Kind)
        {
            case KeyKind.Character:
                var c = key.Output[0];
                if (!key.Direct && c is >= '!' and <= '~')
                {
                    // Printable ASCII goes through Mozc so digits and symbols can join a composition.
                    FinishSpelling(c);
                    typedKey = c;
                    hardTyped = false;
                    Apply(session.SendKey(c));
                    CommitOnMark(c);
                }
                else
                {
                    // Mozc has no key for these (e.g. brackets, currency signs), or the key asked
                    // to stay half-width: commit them as they are.
                    SubmitComposition();
                    CurrentInputConnection?.CommitText(key.Output, 1);
                    ClearCandidates();
                }
                break;

            case KeyKind.Space:
                if (FinishSpelling()) break;
                if (!Apply(session.SendKey(MozcSpecialKey.Space))) CurrentInputConnection?.CommitText(" ", 1);
                break;

            case KeyKind.Backspace:
                PrepareBackspace();
                backspaced = true;
                if (!Apply(session.SendKey(MozcSpecialKey.Backspace))) SendDownUpKeyEvents(Keycode.Del);
                break;

            case KeyKind.Enter:
                // Runs the editor action (Search, Send, ...) or falls back to a newline.
                CompleteFinalN();
                if (!CommitLive() && !Apply(session.SendKey(MozcSpecialKey.Enter))) SendKeyChar('\n');
                break;
        }
    }

    // Enter was held: the popup with the kana comes up only over a composition.
    bool OnKanaCommitOffered()
    {
        VerifyComposition();
        return japanese && session is not null && Composing;
    }

    // Chosen from the popup over Enter: the composition goes in as hiragana or as katakana.
    // Mozc makes them, as for F6 and F7 of a hardware keyboard: all of the composition
    // while typing, the focused segment during conversion.
    void OnKanaCommitRequested(bool katakana)
    {
        VerifyComposition();
        DismissClipChip();
        if (session is null || !japanese || !Composing) return;

        CompleteFinalN();
        // Hiragana asked for over what live conversion shows are remembered for it, as a
        // candidate picked from the strip is (see LearnPick). Katakana are a conversion
        // like any other: LearnConversion sees to them.
        var kept = !katakana && !converting && liveText is not null && preedit != mozcText
            && session is { LearningDisabled: false } && mozcText.Length <= MaxLearnedReading && IsKana(mozcText) ? mozcText : null;

        var output = session.SendKey(katakana ? MozcSpecialKey.F7 : MozcSpecialKey.F6);
        if (!output.Consumed) return;

        Apply(output);
        if (!converting) return;
        // Mozc shows the kana as a conversion: that is what goes in.
        Apply(session.Submit());
        if (kept is not null) learned?.AddKana(kept);
    }

    void SendDirect(Key key)
    {
        switch (key.Kind)
        {
            case KeyKind.Character:
                // Anything that is no part of a word ends the one before it.
                if (key.Output.Length != 1 || !LatinWords.IsWordChar(key.Output[0])) RememberLatinWord();
                CurrentInputConnection?.CommitText(key.Output, 1);
                break;
            case KeyKind.Space:
                RememberLatinWord();
                CurrentInputConnection?.CommitText(" ", 1);
                break;
            case KeyKind.Backspace:
                SendDownUpKeyEvents(Keycode.Del);
                break;
            case KeyKind.Enter:
                RememberLatinWord();
                SendKeyChar('\n');
                break;
        }
    }

    // Backspace was held. Answers how many words a slide from it can reach before the
    // cursor and after it, or none: inside a composition Backspace is Mozc's, and some
    // editors do not say enough.
    (int Before, int After) OnDeleteSlideStarted()
    {
        deleteSlide = null;
        if (Composing) return default;

        var connection = CurrentInputConnection;
        if (connection is null || !string.IsNullOrEmpty(connection.GetSelectedText(0))) return default;

        var end = CursorOffset(connection);
        if (end < 0) return default;
        var text = connection.GetTextBeforeCursor(DeleteSlideReach, 0) ?? "";
        var after = connection.GetTextAfterCursor(DeleteSlideReach, 0) ?? "";
        // The reach may end in the middle of a character.
        if (text.Length > 0 && char.IsLowSurrogate(text[0])) text = text[1..];
        if (after.Length > 0 && char.IsHighSurrogate(after[^1])) after = after[..^1];

        // Without the words the one step there is would take everything.
        var breaks = WordBreaks(text);
        var stops = breaks.Count == 0 ? [0] : DeleteSlide.Stops(text, breaks);
        var afterBreaks = WordBreaks(after);
        var afterStops = afterBreaks.Count == 0 ? [0] : DeleteSlide.StopsAfter(after, afterBreaks);
        if (stops.Length < 2 && afterStops.Length < 2) return default;

        // Whatever comes of the slide, the commit before it stands.
        lastCommit = null;
        deleteSlide = new DeleteSlideState(text, after, end, stops, afterStops);
        return (stops.Length - 1, afterStops.Length - 1);
    }

    // The words the slide has reached are shown selected: every editor can show that. The
    // selection is made from the cursor outwards, so that its moving edge is the one the
    // slide moves: a field too narrow for its text scrolls to keep that edge in sight.
    void OnDeleteSlideMoved(int index)
    {
        if (deleteSlide is not { } slide) return;
        slide.Index = Math.Clamp(index, 1 - slide.AfterStops.Length, slide.Stops.Length - 1);
        var edge = slide.Index < 0 ? slide.End + slide.AfterStops[-slide.Index] : slide.End - slide.Stops[slide.Index];
        CurrentInputConnection?.SetSelection(slide.End, edge);
    }

    void OnDeleteSlideEnded(bool apply)
    {
        var slide = deleteSlide;
        deleteSlide = null;
        var connection = CurrentInputConnection;
        if (slide is null || connection is null) return;

        var forwards = slide.Index < 0;
        var count = forwards ? slide.AfterStops[-slide.Index] : slide.Stops[slide.Index];
        if (!apply || count == 0)
        {
            connection.SetSelection(slide.End, slide.End);
            return;
        }

        // Only what the slide showed as marked goes: nothing when the text is no longer
        // what it was read as.
        var marked = forwards ? slide.After[..count] : slide.Text[^count..];
        if (connection.GetSelectedText(0) == marked)
        {
            connection.CommitText("", 1);
        }
        else
        {
            // An editor that does not tell what is selected.
            connection.SetSelection(slide.End, slide.End);
            if ((forwards ? connection.GetTextAfterCursor(count, 0) : connection.GetTextBeforeCursor(count, 0)) != marked) return;
            connection.DeleteSurroundingText(forwards ? 0 : count, forwards ? count : 0);
        }

        // What Mozc knows of the text before the cursor is gone with it.
        if (!Composing) ResetComposition();
    }

    // Where the cursor is in the field's text, or -1 when the editor does not say.
    int CursorOffset(IInputConnection connection)
    {
        var extracted = connection.GetExtractedText(new ExtractedTextRequest(), 0);
        return extracted is { SelectionEnd: >= 0 } ? extracted.StartOffset + extracted.SelectionEnd : reportedCursor;
    }

    // The word boundaries of the text as the platform sees them: it has a dictionary for
    // Japanese, which has no blanks to go by.
    static List<int> WordBreaks(string text)
    {
        var breaks = new List<int>();
        using var iterator = Android.Icu.Text.BreakIterator.WordInstance;
        if (iterator is null) return breaks;

        iterator.SetText(text);
        for (var position = iterator.First(); position != Android.Icu.Text.BreakIterator.Done; position = iterator.Next()) breaks.Add(position);
        return breaks;
    }

    // One step of the space-bar slide gesture: dx is -1 (left) or +1 (right), dy is -1 (up)
    // or +1 (down), and the other one is 0.
    void OnCursorMoved(int dx, int dy)
    {
        VerifyComposition();

        if (Composing && session is not null)
        {
            // A composition is a single line: there is nowhere to go up or down.
            if (dx == 0) return;

            // Mozc decides what a step means: move inside the composition while typing
            // (the candidates then cover only the part left of the cursor), or shrink and
            // expand the focused segment during conversion.
            Apply(session.SendKey(dx < 0 ? MozcSpecialKey.VirtualLeft : MozcSpecialKey.VirtualRight));
            return;
        }

        if (arrows.Count >= MaxQueuedArrows) return;
        arrows.Enqueue(dx < 0 ? Keycode.DpadLeft : dx > 0 ? Keycode.DpadRight : dy < 0 ? Keycode.DpadUp : Keycode.DpadDown);
        SendNextArrow();
    }

    // The space-bar slide reached an edge of the keyboard: the cursor goes to the start
    // (-1) or the end (1) of its line.
    void OnLineEdgeReached(int side)
    {
        VerifyComposition();

        if (Composing && session is not null)
        {
            // As the same keys of a hardware keyboard: the ends of the composition while
            // typing, the first or the last segment during conversion.
            Apply(session.SendKey(side < 0 ? MozcSpecialKey.Home : MozcSpecialKey.End));
            return;
        }

        // The steps sideways that are still waiting led here: this replaces them.
        if (arrows.All(keycode => keycode is Keycode.DpadLeft or Keycode.DpadRight)) arrows.Clear();
        arrows.Enqueue(side < 0 ? Keycode.MoveHome : Keycode.MoveEnd);
        SendNextArrow();
    }

    void SendNextArrow()
    {
        while (arrows.Count > 0)
        {
            var now = Android.OS.SystemClock.UptimeMillis();
            // Wait for the previous key to land; an editor that never reports it gets a timeout.
            if (arrowInFlight && now - arrowSentTime < ArrowTimeoutMs) return;
            arrowInFlight = false;

            var connection = CurrentInputConnection;
            if (connection is null || Composing)
            {
                arrows.Clear();
                return;
            }

            // An arrow key the editor cannot use (the cursor is already at that end of the
            // text) falls through to focus navigation and takes the focus to another field.
            // A selection always has a use for it: it closes on that side, also when it
            // reaches the end of the text there.
            var keycode = arrows.Dequeue();
            if (string.IsNullOrEmpty(connection.GetSelectedText(0)))
            {
                var backward = keycode is Keycode.DpadLeft or Keycode.DpadUp or Keycode.MoveHome;
                var beyond = backward ? connection.GetTextBeforeCursor(1, 0) : connection.GetTextAfterCursor(1, 0);
                if (beyond is not null && beyond.Length == 0) continue;
            }

            // Let the editor move its own cursor; it knows about grapheme clusters and lines.
            SendDownUpKeyEvents(keycode);
            arrowInFlight = true;
            arrowSentTime = now;
            // A little later than the timeout, so that this wake-up finds it expired.
            keyboard?.PostDelayed(sendNextArrow, ArrowTimeoutMs + 10);
            return;
        }
    }

    // Only the default input method may read the clipboard in the background; for anyone
    // else the system answers with no clip.
    void ReadClip()
    {
        clipText = null;
        var clip = clipboard?.PrimaryClip;
        var text = clip is { ItemCount: > 0 } ? clip.GetItemAt(0)?.Text : null;
        if (!string.IsNullOrEmpty(text))
        {
            var description = clip!.Description;
            clipText = text;
            clipTime = description?.Timestamp ?? Java.Lang.JavaSystem.CurrentTimeMillis();
            // Password managers mark what they copy; the chip then does not show it.
            clipSensitive = description?.Extras?.GetBoolean(SensitiveClipExtra) ?? false;

            // Once per copy, so that an entry deleted from the history does not come back
            // while it is still on the clipboard. Sensitive clips are never kept.
            if (!clipSensitive && clipTime != recordedClipTime)
            {
                recordedClipTime = clipTime;
                history?.Add(text, clipTime);
            }
        }
        UpdateClipChip();
    }

    void UpdateClipChip()
    {
        var offered = clipText is not null
            && clipTime != dismissedClipTime
            && Java.Lang.JavaSystem.CurrentTimeMillis() - clipTime < ClipChipLifetimeMs;
        strip?.SetClip(!offered ? null : clipSensitive ? SensitiveClipLabel : clipText);
    }

    void OnClipSelected()
    {
        if (clipText is null) return;

        VerifyComposition();
        // The chip only shows without candidates, but a composition can exist without any.
        SubmitComposition();
        CurrentInputConnection?.CommitText(clipText, 1);

        dismissedClipTime = clipTime;
        UpdateClipChip();
    }

    void OpenClipPanel()
    {
        if (clipPanel is null || keyboard is null || stripScroll is null) return;

        VerifyComposition();
        // What is being composed is kept; the paste goes after it.
        SubmitComposition();

        history?.Prune();
        var layout = clipPanel.LayoutParameters!;
        layout.Height = stripScroll.Height + keyboard.Height;
        clipPanel.LayoutParameters = layout;
        if (history is not null) clipPanel.Open(history.Entries, keyboard.BottomInset);
        stripScroll.Visibility = ViewStates.Gone;
        keyboard.Visibility = ViewStates.Gone;
        clipPanel.Visibility = ViewStates.Visible;
    }

    void CloseClipPanel()
    {
        if (clipPanel is null || keyboard is null || stripScroll is null) return;
        if (clipPanel.Visibility == ViewStates.Gone) return;

        clipPanel.Visibility = ViewStates.Gone;
        stripScroll.Visibility = ViewStates.Visible;
        keyboard.Visibility = ViewStates.Visible;
    }

    void ShowHistory(bool scrollToTop)
    {
        if (history is null || keyboard is null) return;
        clipPanel?.SetEntries(history.Entries, keyboard.BottomInset, scrollToTop);
    }

    void OnHistorySelected(ClipEntry entry)
    {
        CloseClipPanel();
        CurrentInputConnection?.CommitText(entry.Text, 1);
    }

    void OnCandidateSelected(MozcCandidate candidate)
    {
        var asked = forgetting;
        VerifyComposition();
        switch (candidate.Id)
        {
            case TypoOfferId:
                AcceptTypoOffer();
                break;
            case TypoUndoId:
                TakeBackCorrection();
                break;
            case SpellingOfferId:
                if (spellingOffer is { } text) CommitAs(text);
                break;
            case ForgetId:
                if (asked is { } unwanted) ForgetCandidate(unwanted);
                break;
            case KeepId:
                forgetting = null;
                if (asked is { Id: <= LatinWordId }) UpdateLatinWords();
                else ShowCandidates(mozcCandidates, -1);
                break;
            case <= LatinWordId:
                AcceptLatinWord(candidate.Value);
                break;
            default:
                if (session is null) break;
                LearnPick(candidate);
                picked = true;
                Apply(session.SubmitCandidate(candidate.Id));
                break;
        }
    }

    // A candidate was held down: one Mozc has from the user's own input, or one picked by
    // hand before, can be forgotten. The strip asks first.
    void OnCandidateLongPressed(MozcCandidate candidate)
    {
        if (candidate.Id <= LatinWordId)
        {
            // A word of Latin mode that was typed before: forgotten, it is as likely
            // again as the list of English words has it, or gone.
            if (latinHistory?.Match(candidate.Value) is null) return;
        }
        else
        {
            if (session is null || candidate.Id < 0) return;
            if (!candidate.FromHistory && learned?.Contains(candidate.Value) != true) return;
        }

        forgetting = candidate;
        // An answer of zenz that is still on its way must not put the candidates back.
        candidatesVersion++;
        List<MozcCandidate> question = [new(ForgetId, "履歴から削除: " + candidate.Value, ""), new(KeepId, "キャンセル", "")];
        candidatesShown = true;
        offerFocused = false;
        LogCandidates(question, false, -1);
        if (strip is not null && stripScroll is not null) Fill(strip, stripScroll, question, -1, false);
        FillFloat(question, -1, false);
    }

    void ForgetCandidate(MozcCandidate candidate)
    {
        forgetting = null;
        if (candidate.Id <= LatinWordId)
        {
            if (latinHistory?.Match(candidate.Value) is { } typedBefore) latinHistory.Remove(typedBefore);
            UpdateLatinWords();
            return;
        }
        learned?.Remove(candidate.Value);

        var output = candidate.FromHistory ? session?.DeleteCandidateFromHistory(candidate.Id) : null;
        if (output is { Consumed: true }) Apply(output);
        else ShowCandidates(mozcCandidates, -1);
    }

    // A candidate for the whole reading was picked over what live conversion shows: the
    // choice is remembered for live conversion (Mozc learns it by itself).
    void LearnPick(MozcCandidate candidate)
    {
        if (learned is null || session is not { LearningDisabled: false } || converting || liveText is null) return;
        if (mozcText.Length > MaxLearnedReading || !IsKana(mozcText) || candidate.Value == preedit) return;
        if (IsWhole(candidate, mozcText)) learned.Add(mozcText, candidate.Value);
    }

    // Whether the candidate stands for the whole reading. Mozc gives such a candidate no
    // reading of its own, or the reading without the particle it ends with (今日は東京に has
    // きょうはとうきょう); a partial conversion's value does not end with the rest.
    static bool IsWhole(MozcCandidate candidate, string reading)
    {
        var key = candidate.Key;
        if (key.Length == 0) return true;
        return key.Length < reading.Length && reading.StartsWith(key, StringComparison.Ordinal) && candidate.Value.AsSpan().EndsWith(reading.AsSpan(key.Length), StringComparison.Ordinal);
    }

    // Takes the commit back: its text leaves the editor, and the composition is again what
    // it was just before. False when that is not possible any more.
    bool UndoCommit(Commit commit)
    {
        if (!undoEnabled || session is null || Composing) return false;

        var connection = CurrentInputConnection;
        if (connection is null) return false;
        // Only while the text is still right before the cursor, and nothing is selected.
        if (connection.GetTextBeforeCursor(commit.Text.Length, 0) != commit.Text) return false;
        if (!string.IsNullOrEmpty(connection.GetSelectedText(0))) return false;

        var output = session.Undo();
        // Our own text was committed over a conversion Mozc made for the occasion: back to
        // the kana, which live conversion then shows as before.
        if (commit.OwnConversion && output.Preedit.Any(s => s.Highlighted)) output = session.SendKey(MozcSpecialKey.Escape);
        // Mozc had nothing to take back.
        if (output.Preedit.Count == 0) return false;

        restoredKeys = commit;
        // One batch: the editor reports the composition once, with the text already gone.
        connection.BeginBatchEdit();
        connection.DeleteSurroundingText(commit.Text.Length, 0);
        leftContext = null;
        Apply(output);
        connection.EndBatchEdit();
        return true;
    }

    // Catches editors that emptied the field without telling us: if the text before the
    // cursor is no longer our composition, Mozc must not carry it into the next input.
    void VerifyComposition()
    {
        // Called for everything the user does: whatever it is, the commit before it stands.
        lastCommit = null;

        var now = Environment.TickCount64;
        var idle = now - lastInputTime;
        lastInputTime = now;

        if (!Composing || preeditCursor == 0 || idle < VerifyAfterIdleMs) return;

        var connection = CurrentInputConnection;
        if (connection is null) return;

        var expected = preedit[..preeditCursor];
        var actual = connection.GetTextBeforeCursor(expected.Length, 0);
        // Null means the editor cannot answer; assume nothing changed.
        if (actual is null || actual == expected) return;

        connection.FinishComposingText();
        ResetComposition();
    }

    // Mirrors Mozc's state into the editor and the candidate strip.
    // Returns false when Mozc left the key for the editor to handle.
    bool Apply(MozcOutput output)
    {
        var key = typedKey;
        typedKey = '\0';
        var deleting = backspaced;
        backspaced = false;
        var ownText = commitOverride;
        commitOverride = null;
        var chosen = picked;
        picked = false;
        forgetting = null;

        var hasResult = !string.IsNullOrEmpty(output.Result);
        // What was typed into the composition a commit ends: Backspace may bring it back.
        var keys = hasResult && typedKeysValid && typedKeys.Length > 0 ? typedKeys.ToString() : null;
        var snapshots = keys is null ? null : typedSnapshots.ToArray();

        typoRetry = null;
        TrackKeys(key, output);
        output = CorrectTypos(output);
        var text = string.Concat(output.Preedit.Select(s => s.Value));
        converting = output.Preedit.Any(s => s.Highlighted);
        focusOffset = -1;
        if (converting)
        {
            focusOffset = 0;
            foreach (var segment in output.Preedit)
            {
                if (segment.Highlighted) break;
                focusOffset += segment.Value.Length;
            }
        }
        // During conversion Mozc's cursor has no meaning for the editor; keep ours at the end.
        var cursor = converting ? text.Length : ToUtf16Offset(text, output.PreeditCursor);

        // Mozc committed the kana as they are while the editor shows zenz's text for them:
        // what is shown is what goes in.
        var result = output.Result;
        if (hasResult && ownText is not null) result = ownText;
        // Unless the kana were picked from the candidates: then they are what was asked for.
        else if (hasResult && liveText is not null && result == mozcText && !chosen) result = preedit;

        LearnConversion(output, hasResult);

        // While typing at the end of the composition, zenz's conversion takes the kana's
        // place. Not right after a commit: the text before the composition has just changed.
        var typing = !converting && !hasResult && output.FocusedCandidate < 0 && cursor == text.Length;
        ShowSpelling(typing);
        var live = !typing ? null
            : spellingShown is not null ? spellingShown
            : deleting ? LiveAfterBackspace(text)
            : LiveConvert(text, output.Candidates);
        var liveTail = live is null || spellingShown is not null ? "" : text[LiveReadingLength(text)..];
        var mozcOwnText = text;
        if (live is not null)
        {
            text = live + liveTail;
            cursor = text.Length;
        }
        var placed = text.Length;

        var connection = CurrentInputConnection;
        if (connection is not null)
        {
            var edited = false;

            // One batch so the editor reports a single, consistent selection update.
            connection.BeginBatchEdit();
            if (hasResult)
            {
                connection.CommitText(result, 1);
                // Whatever is composed next starts somewhere new.
                composeStart = -1;
                edited = true;
            }
            if (text.Length > 0)
            {
                connection.SetComposingText(live is null ? BuildPreedit(output.Preedit, cursor, converting) : BuildLivePreedit(text), 1);
                if (cursor < text.Length && composeStart >= 0)
                {
                    // setComposingText can only leave the cursor at an end of the text.
                    connection.SetSelection(composeStart + cursor, composeStart + cursor);
                    placed = cursor;
                }
                edited = true;
            }
            else if (Composing && !hasResult)
            {
                // The composition was deleted or cancelled.
                connection.CommitText("", 1);
                edited = true;
            }
            connection.EndBatchEdit();

            // Re-sending the same text and cursor changes nothing the editor would report.
            if (edited && (hasResult || text != preedit || placed != preeditCursor))
            {
                if (text.Length > 0) echoes.Expect(text.Length, placed);
                else echoes.Expect(EchoTracker.NoComposition, 0);
            }
        }

        preedit = text;
        preeditCursor = placed;
        mozcText = mozcOwnText;
        liveText = live;
        mozcCandidates = output.Candidates;
        if (text.Length == 0) composeStart = -1;
        // The text before the composition is read again after a commit.
        if (text.Length == 0 || hasResult) leftContext = null;
        // A commit that left nothing composed can be taken back with Backspace.
        lastCommit = hasResult && text.Length == 0 ? new Commit(result!, ownText is not null, keys, snapshots) : null;

        ShowCandidates(output.Candidates, output.FocusedCandidate);
        if (live is not null) PromoteLive(output.Candidates, liveTail.Length == 0 ? live : null);
        // Not while the typo check waits for the engine: more scoring would keep it waiting,
        // and the candidates are scored after the check anyway.
        else if (!converting && typoRetry is null) RequestRerank(output.Candidates, output.FocusedCandidate);
        return output.Consumed;
    }

    // Follows the keys typed into the composition, and looks whether the last of them are
    // one of the user's Latin spellings.
    void TrackKeys(char key, MozcOutput output)
    {
        spelling = null;
        spellingPending = false;

        var restored = restoredKeys;
        restoredKeys = null;
        var text = string.Concat(output.Preedit.Select(s => s.Value));
        var committed = !string.IsNullOrEmpty(output.Result);

        if (restored is { Keys: { } keys, Snapshots: { Length: > 0 } snapshots } && !committed && snapshots[^1] == text)
        {
            // The commit that ended this composition was taken back.
            typedKeys.Clear().Append(keys);
            typedSnapshots.Clear();
            typedSnapshots.AddRange(snapshots);
            typedKeysValid = true;
        }
        else
        {
            if (!Composing || committed)
            {
                typedKeys.Clear();
                typedSnapshots.Clear();
                typedKeysValid = true;
            }
            if (text.Length == 0) return;
            // Anything but a key typed at the end: the keys no longer say what is composed.
            if (key == '\0' || ToUtf16Offset(text, output.PreeditCursor) != text.Length) typedKeysValid = false;
            if (!typedKeysValid) return;

            typedKeys.Append(char.ToLowerInvariant(key));
            typedSnapshots.Add(text);
        }
        if (!userWords.HasSpellings) return;

        var typed = typedKeys.ToString();
        for (var length = Math.Min(typed.Length, userWords.MaxSpellingLength); length >= 2; length--)
        {
            var start = typed.Length - length;
            // A spelling starts where the kana before it are complete.
            if (start > 0 && LiveReadingLength(typedSnapshots[start - 1]) != typedSnapshots[start - 1].Length) continue;

            var end = typed.AsSpan(start);
            if (spelling is null && userWords.TryGetSpelling(end, out var word, out var automatic)) spelling = new Spelling(start, end.ToString(), word, automatic);
            if (length >= 3 && userWords.ContinuesSpelling(end)) spellingPending = true;
        }
        if (spelling is not null) spellingPending = true;
    }

    // Puts the spelling just found in place of its letters: as the composition when it is
    // an automatic one, as the first candidate otherwise.
    void ShowSpelling(bool typing)
    {
        spellingShown = null;
        spellingOffer = null;
        if (!typing || spelling is not { } found || !typedKeysValid) return;

        // What was typed before the spelling goes with it, converted as live conversion would.
        var before = found.Start == 0 ? "" : typedSnapshots[found.Start - 1];
        var text = (before.Length == 0 ? "" : LiveConvert(before, null) ?? before) + found.Text;
        if (found.Automatic) spellingShown = text;
        else spellingOffer = text;
    }

    // An automatic spelling is shown, and the next key is not one that goes on towards a
    // longer spelling: it goes in, and the key starts something new.
    void FinishSpelling(char next)
    {
        if (spelling is not { } shown || spellingShown is null || preedit != spellingShown) return;
        if (next is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') && userWords.ContinuesSpelling(shown.Keys + char.ToLowerInvariant(next))) return;
        CommitLive();
    }

    // The space bar and Enter put an automatic spelling in. False when none is shown.
    bool FinishSpelling()
    {
        if (spellingShown is null || preedit != spellingShown) return false;
        return CommitLive();
    }

    // Conversion with the space bar ended in a commit: the segments the user changed, and
    // the ones live conversion had not shown, are the user's own choice for their reading.
    void LearnConversion(MozcOutput output, bool hasResult)
    {
        if (converting)
        {
            if (conversionDefaults is null)
            {
                conversionDefaults = [];
                foreach (var segment in output.Preedit) conversionDefaults.TryAdd(segment.Key, segment.Value);
                conversionLive = liveText is null ? null : preedit;
            }
            conversionSegments = output.Preedit;
            return;
        }

        if (hasResult && conversionSegments is { } segments && conversionDefaults is { } defaults && conversionLive is { } shown
            && learned is not null && session is { LearningDisabled: false })
        {
            foreach (var segment in segments)
            {
                if (segment.Key.Length is 0 or > MaxLearnedReading || segment.Value == segment.Key) continue;

                var changed = !defaults.TryGetValue(segment.Key, out var first) || first != segment.Value;
                if (changed || !shown.Contains(segment.Value, StringComparison.Ordinal)) learned.Add(segment.Key, segment.Value);
            }
        }
        conversionDefaults = null;
        conversionSegments = null;
        conversionLive = null;
    }

    // Looks at what was just typed for a slip of the finger. With live conversion on, a
    // correction zenz is sure of is typed into Mozc in place of the slip, and Mozc's answer
    // to that is returned; what was typed is then the offer in the candidate strip. Any
    // other correction becomes the offer itself.
    MozcOutput CorrectTypos(MozcOutput output)
    {
        if (!typoEnabled || zenz is null || session is null)
        {
            ForgetTypos();
            return output;
        }

        var text = string.Concat(output.Preedit.Select(s => s.Value));
        var committed = !string.IsNullOrEmpty(output.Result);
        if (text.Length == 0 || committed)
        {
            typoSuppressed = false;
            typoDeclined = false;
            ForgetTypos();
        }
        if (text.Length == 0 || typoDeclined) return output;
        // During conversion the offer made for the reading stays.
        if (output.FocusedCandidate >= 0 || output.Preedit.Any(s => s.Highlighted)) return output;

        typoOffer = null;
        typoUndo = null;
        if (ToUtf16Offset(text, output.PreeditCursor) != text.Length) return output;

        // What a correction was made in is still there: it can be taken back.
        var shown = HalfWidthLetters(text);
        if (typoMade is { } made)
        {
            if (shown.StartsWith(made.Meant, StringComparison.Ordinal)) typoUndo = made.Typed + shown[made.Meant.Length..];
            else typoMade = null;
        }

        // Only typing at the end adds to the reading. Anything else is the user's own edit.
        var length = LiveReadingLength(text);
        var previous = committed ? "" : mozcText[..LiveReadingLength(mozcText)];
        var appended = text.AsSpan(0, length).StartsWith(previous, StringComparison.Ordinal);
        if (!appended) typoSuppressed = true;
        if (length == 0 || length > MaxLiveReading) return output;

        var reading = HalfWidthLetters(text[..length]);
        var waiting = HalfWidthLetters(text[length..]);
        var before = LeftContext();
        if (reading != typoChecked)
        {
            // A check that had to be skipped leaves more than one character to look at:
            // the readings in between are looked at in turn, as when they were typed.
            var end = reading.StartsWith(typoChecked, StringComparison.Ordinal) ? Math.Max(typoChecked.Length + 1, reading.Length - MaxTypoCatchUp + 1) : reading.Length;
            for (; end <= reading.Length; end++)
            {
                if (CheckTypos(reading[..end], before)) continue;

                // Never an answer that committed something: looking at it again would
                // commit it again. The next keystroke's check catches up instead.
                if (!committed) typoRetry = output;
                return output;
            }
        }
        if (typoMeant is not { } meant) return output;

        // Unasked only when nothing else is on offer: the reading is then Mozc's own, and
        // the correction says where in it to retype.
        if (typoFound is { Sure: true } correction && typoSettled is null && liveEnabled && !hardTyped && !typoSuppressed && !spellingPending && appended && Romaji.ToKeys(correction.Tail) is [var retyping, ..])
        {
            // Retype the end of the composition: Mozc then holds the corrected kana, and
            // the space bar, the candidates and what Mozc learns all follow.
            var retyped = output;
            for (var i = text.Length - correction.Start; i > 0; i--) retyped = session.SendKey(MozcSpecialKey.Backspace);
            foreach (var key in retyping.Keys + waiting) retyped = session.SendKey(key);

            var now = HalfWidthLetters(string.Concat(retyped.Preedit.Select(s => s.Value)));
            if (now != meant + waiting) Log.Warn(TypoLogTag, $"retyped {meant + waiting} but Mozc has {now}");
            else if (Log.IsLoggable(TypoLogTag, LogPriority.Debug)) Log.Debug(TypoLogTag, $"{reading} => {meant} (+{typoCorrector.Gain:F1}, {typoCorrector.Candidates} candidates, {typoCorrector.Steps} steps)");

            // What was typed, also where an earlier correction had changed it.
            var again = typoMade is { } earlier && reading.StartsWith(earlier.Meant, StringComparison.Ordinal) ? typoMade : null;
            var typedReading = again is { } first ? first.Typed + reading[first.Meant.Length..] : reading;
            var from = again is { } one ? Math.Min(one.From, correction.Start) : correction.Start;
            typoMade = now == meant + waiting ? (typedReading, meant, from) : null;
            typoUndo = typoMade is null ? null : typedReading + waiting;
            typoPending = null;
            typedKeysValid = false;
            return retyped;
        }

        typoConverted ??= zenz.Convert(meant, before);
        if (string.IsNullOrEmpty(typoConverted)) return output;
        typoConverted = KeepMarks(meant, typoConverted);

        typoOffer = new TypoOffer(typoConverted + waiting, meant, waiting);
        if (Log.IsLoggable(TypoLogTag, LogPriority.Debug)) Log.Debug(TypoLogTag, $"{reading} => offer {meant} ({typoConverted})");
        return output;
    }

    // Looks at one reading and keeps what it finds. False when the engine was busy.
    bool CheckTypos(string reading, string before)
    {
        if (typoSettled is { } settled && !reading.StartsWith(settled.Typed, StringComparison.Ordinal)) typoSettled = null;

        // What is settled is taken as typed right: the check looks for the next slip.
        var effective = typoSettled is { } standing ? standing.Meant + reading[standing.Typed.Length..] : reading;
        // Sentence marks at the end are no typing to be judged: they are set aside, and put
        // back behind what the check finds.
        var end = effective.Length;
        while (end > 0 && IsSentenceMark(effective[end - 1])) end--;
        var busy = false;
        var answer = end == 0 ? null : zenz!.Correct(typoCorrector, before, effective[..end], out busy);
        if (busy) return false;
        if (answer is { } judged && end < effective.Length) answer = judged with { Tail = judged.Tail + effective[end..] };

        typoChecked = reading;
        typoConverted = null;
        typoFound = answer;
        if (typoFound is { } found)
        {
            typoMeant = effective[..found.Start] + found.Tail;
            var slip = found.Start + effective.AsSpan(found.Start).CommonPrefixLength(found.Tail);
            var sure = found.Sure || typoPending is { Sure: true } earlier && earlier.Slip == slip && reading.StartsWith(earlier.Typed, StringComparison.Ordinal);
            typoPending = (reading, typoMeant, slip, sure);
            return true;
        }

        // Nothing found this time. The offer stands if the check was sure of it before, or
        // if its slip is now at the edge of what the check can see or beyond; otherwise
        // what was typed since has made the typed reading the likelier one.
        if (typoPending is { } pending && reading.StartsWith(pending.Typed, StringComparison.Ordinal) && (pending.Sure || pending.Slip <= KeySlips.WindowStart(effective) + 1))
        {
            typoSettled = (pending.Typed, pending.Meant);
            effective = pending.Meant + reading[pending.Typed.Length..];
        }
        typoPending = null;
        typoMeant = typoSettled is null ? null : effective;
        return true;
    }

    void ForgetTypos()
    {
        typoOffer = null;
        typoMade = null;
        typoUndo = null;
        typoChecked = "";
        typoFound = null;
        typoMeant = null;
        typoPending = null;
        typoSettled = null;
        typoRetry = null;
    }

    // The composition as it was typed was picked from the strip: what the correction
    // changed is typed into Mozc again the way it was, and the composition goes on from
    // there. Only that part: the rest may hold what has no keys known here.
    void TakeBackCorrection()
    {
        if (typoUndo is not { } typed || typoMade is not { } made || session is null) return;
        if (Romaji.ToKeys(made.Typed[made.From..]) is not [var retyping, ..]) return;

        // Out of a conversion first: back to the reading.
        if (converting && session.SendKey(MozcSpecialKey.Escape).Preedit.Any(s => s.Highlighted)) return;

        var output = session.SendKey(MozcSpecialKey.End);
        for (var i = typed.Length - made.Typed.Length; i > 0; i--) output = session.SendKey(MozcSpecialKey.Left);
        for (var i = made.Meant.Length - made.From; i > 0; i--) output = session.SendKey(MozcSpecialKey.Backspace);
        foreach (var key in retyping.Keys) output = session.SendKey(key);
        output = session.SendKey(MozcSpecialKey.End);

        var now = HalfWidthLetters(string.Concat(output.Preedit.Select(s => s.Value)));
        if (now != typed) Log.Warn(TypoLogTag, $"took back to {typed} but Mozc has {now}");
        else if (Log.IsLoggable(TypoLogTag, LogPriority.Debug)) Log.Debug(TypoLogTag, $"taken back: {typed}");
        ForgetTypos();
        typoDeclined = true;
        Apply(output);
    }

    // The offered correction was picked from the strip: it is committed in place of the
    // composition.
    void AcceptTypoOffer()
    {
        if (typoOffer is not { } offer || session is null) return;

        // Through Mozc when it has the same text for the corrected reading: it then learns
        // the choice as if the reading had been typed right and picked from the strip.
        session.ResetContext();
        if (offer.Waiting.Length == 0 && Romaji.ToKeys(offer.Reading) is [var retyping, ..])
        {
            MozcOutput? typed = null;
            foreach (var key in retyping.Keys) typed = session.SendKey(key);

            if (typed is not null && string.Concat(typed.Preedit.Select(s => s.Value)) == offer.Reading)
            {
                var index = typed.Candidates.FindIndex(c => c.Value == offer.Text && IsWhole(c, offer.Reading));
                if (index >= 0) Apply(session.SubmitCandidate(typed.Candidates[index].Id));
                // Mozc has the reading as it was meant, if not the text.
                else CommitAs(offer.Text);
                return;
            }
        }
        CommitDirectly(offer.Text);
    }

    // Commits the text in place of the composition without Mozc having a say: it forgets
    // the composition and learns nothing from it.
    void CommitDirectly(string text)
    {
        session?.ResetContext();
        CurrentInputConnection?.CommitText(text, 1);
        echoes.Expect(EchoTracker.NoComposition, 0);
        preedit = "";
        preeditCursor = 0;
        composeStart = -1;
        mozcText = "";
        liveText = null;
        leftContext = null;
        typoSuppressed = false;
        typoDeclined = false;
        ForgetTypos();
        ForgetKeys();
        ClearCandidates();
    }

    // Commits the text in place of the composition, with Mozc committing a conversion of
    // its own behind it, from which it learns nothing. Mozc then knows where the sentence
    // stands, so it can suggest what comes next, and it can take the commit back.
    void CommitAs(string text)
    {
        if (session is null) return;

        var learning = session.LearningDisabled;
        session.LearningDisabled = true;
        var converted = session.SendKey(MozcSpecialKey.Space);
        var output = converted.Preedit.Any(s => s.Highlighted) ? session.Submit() : null;
        session.LearningDisabled = learning;

        if (output is null || string.IsNullOrEmpty(output.Result) || output.Preedit.Count > 0)
        {
            CommitDirectly(text);
            return;
        }
        commitOverride = text;
        Apply(output);
    }

    // What belongs to one composition besides the text and the typo check.
    void ForgetKeys()
    {
        lastCommit = null;
        restoredKeys = null;
        commitOverride = null;
        typedKey = '\0';
        backspaced = false;
        converting = false;
        conversionDefaults = null;
        conversionSegments = null;
        conversionLive = null;
        typedKeys.Clear();
        typedSnapshots.Clear();
        typedKeysValid = true;
        spelling = null;
        spellingPending = false;
        spellingShown = null;
        spellingOffer = null;
        forgetting = null;
    }

    // Mozc shows a letter that made no kana as a full-width one.
    static string HalfWidthLetters(string text) => string.Create(text.Length, text, (span, source) =>
    {
        for (var i = 0; i < span.Length; i++) span[i] = source[i] is >= '\uFF41' and <= '\uFF5A' ? (char)(source[i] - 65248) : source[i];
    });

    // The conversion of Mozc's composition to show in its place, or null when the
    // composition is to be shown as it is. It is zenz's, unless that does not hold up (see
    // Acceptable) or Mozc's own has a word of the user's that zenz's lacks. The candidates
    // are Mozc's for this text; null when there are none to compare with.
    string? LiveConvert(string text, List<MozcCandidate>? candidates)
    {
        if (!liveEnabled || zenz is null) return null;

        var length = LiveReadingLength(text);
        if (length > MaxLiveReading || !HasKana(text.AsSpan(0, length))) return null;

        var reading = text[..length];
        var before = LeftContext();
        var converted = zenz.Convert(reading, before);
        // Null: the engine is busy or failed. The kana show until the next key.
        if (string.IsNullOrEmpty(converted)) return null;
        converted = KeepMarks(reading, converted);

        // Mozc's first conversion of the same reading. With a consonant still waiting for
        // its vowel its candidates stand for more than the reading.
        var index = candidates is null || length != text.Length ? -1 : candidates.FindIndex(c => IsWhole(c, reading));
        MozcCandidate? own = index < 0 ? null : candidates![index];

        if (!Acceptable(reading, converted, before, own?.Value))
        {
            if (Log.IsLoggable(LiveLogTag, LogPriority.Debug)) Log.Debug(LiveLogTag, $"{before}|{reading}: rejected {converted}, showing {own?.Value ?? "the kana"}");
            return own?.Value;
        }
        if (own is { } mozc && mozc.Value != converted && Prefers(reading, converted, mozc))
        {
            if (Log.IsLoggable(LiveLogTag, LogPriority.Debug)) Log.Debug(LiveLogTag, $"{before}|{reading}: {mozc.Value} has the user's word, over {converted}");
            return mozc.Value;
        }
        return converted;
    }

    // Nothing to convert without kana: a Latin word, a number.
    static bool HasKana(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (c is >= '\u3041' and <= '\u309F') return true;
        }
        return false;
    }

    // Whether zenz's text can stand for the reading. It is a language model: now and then
    // it stops early, repeats what is before the composition, or writes something else
    // than was typed. Such a text is not shown; Mozc's conversion is.
    static bool Acceptable(string reading, string converted, string before, string? mozc)
    {
        // Cut short: far fewer characters than any writing of the reading has, or the
        // beginning of what Mozc has for it.
        if (reading.Length >= 6 && converted.Length * 3 < reading.Length) return false;
        if (converted.Length > reading.Length + 4) return false;
        if (mozc is not null && mozc.Length >= converted.Length + 2 && mozc.StartsWith(converted, StringComparison.Ordinal)) return false;

        // The end of the text before the composition, once more.
        for (var length = Math.Min(before.Length, converted.Length - 1); length >= 4; length--)
        {
            if (converted.AsSpan().StartsWith(before.AsSpan(before.Length - length), StringComparison.Ordinal)) return false;
        }

        var kanaAt = 0;
        var typedAt = 0;
        foreach (var c in converted)
        {
            // Emoji, control characters, other scripts.
            if (char.IsSurrogate(c) || char.IsControl(c) || c == '\uFFFD' || c is >= '\uAC00' and <= '\uD7AF') return false;

            // Kana come from the reading, in its order.
            var kana = c is >= '\u30A1' and <= '\u30F6' ? (char)(c - 96) : c;
            if (kana is < '\u3041' or > '\u3096') continue;
            kanaAt = reading.IndexOf(kana, kanaAt) + 1;
            if (kanaAt == 0) return false;
        }

        // Digits and Latin letters stay as typed, in their order.
        foreach (var c in reading)
        {
            var typed = Narrow(c);
            if (!char.IsAsciiLetterOrDigit(typed)) continue;

            var found = false;
            for (; typedAt < converted.Length && !found; typedAt++) found = char.ToLowerInvariant(Narrow(converted[typedAt])) == char.ToLowerInvariant(typed);
            if (!found) return false;
        }
        return true;
    }

    // A full-width letter, digit or sign as its half-width one.
    static char Narrow(char c) => c is >= '\uFF01' and <= '\uFF5E' ? (char)(c - 65248) : c;

    // Whether Mozc's conversion is shown rather than zenz's: it has a word of the user's
    // (from a dictionary, or picked by hand before) that zenz's text lacks. Not for all
    // that Mozc has learned: what was merely committed once would then win over zenz's
    // reading of the sentence every time.
    bool Prefers(string reading, string converted, MozcCandidate mozc)
    {
        preferredWords.Clear();
        userWords.Collect(reading, preferredWords);
        learned?.Collect(reading, preferredWords);
        foreach (var word in preferredWords)
        {
            if (mozc.Value.Contains(word, StringComparison.Ordinal) && !converted.Contains(word, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    // Backspace shortened the composition. What is shown follows the deletion instead of
    // being converted anew, which could change all of it: kana that were shown as kana just
    // go; when the deletion went into a word, that word shows as its kana, and what is
    // before it stays converted. Typing on converts everything again.
    string? LiveAfterBackspace(string text)
    {
        if (!liveEnabled || zenz is null || session is null) return null;

        var length = LiveReadingLength(text);
        if (length > MaxLiveReading || !HasKana(text.AsSpan(0, length))) return null;
        var reading = text[..length];

        var previous = mozcText[..LiveReadingLength(mozcText)];
        if (liveText is { } shown && previous.StartsWith(reading, StringComparison.Ordinal))
        {
            // Only a consonant that was waiting for its vowel went.
            if (previous.Length == reading.Length) return shown;

            var removed = previous.AsSpan(reading.Length);
            if (shown.Length > removed.Length && shown.AsSpan().EndsWith(removed, StringComparison.Ordinal)) return shown[..^removed.Length];
        }

        // The deletion went into the last word (see PrepareBackspace).
        var start = lastWordStart;
        if (start <= 0 || length != text.Length) return null;
        // All of the last word went: whole words are left.
        if (start >= reading.Length) return LiveConvert(reading, null);

        var head = LiveConvert(reading[..start], null);
        return head is null ? null : head + reading[start..];
    }

    // Before Backspace goes to Mozc: where the last word of the reading starts, as Mozc
    // divides it. Mozc converts and goes back to the composition for that, learning nothing.
    void PrepareBackspace()
    {
        lastWordStart = -1;
        if (session is null || liveText is null || converting || preedit != liveText) return;
        // Not needed when the kana about to go are shown as kana.
        if (mozcText.Length == 0 || preedit[^1] == mozcText[^1]) return;

        var learning = session.LearningDisabled;
        session.LearningDisabled = true;
        var converted = session.SendKey(MozcSpecialKey.Space);
        if (converted.Preedit.Any(s => s.Highlighted)) session.SendKey(MozcSpecialKey.Escape);
        session.LearningDisabled = learning;

        if (!converted.Preedit.Any(s => s.Highlighted) || string.Concat(converted.Preedit.Select(s => s.Key)) != mozcText) return;
        lastWordStart = mozcText.Length - converted.Preedit[^1].Key.Length;
    }

    // zenz writes ! and ? half-width whatever the reading has. They stay as Mozc has them.
    static string KeepMarks(string reading, string converted)
    {
        if (reading.Contains('！')) converted = converted.Replace('!', '！');
        if (reading.Contains('？')) converted = converted.Replace('?', '？');
        return converted;
    }

    // The composition without the Latin letters at its end: a consonant still waiting for
    // its vowel, which Mozc shows as a full-width letter, is not part of the reading yet.
    static int LiveReadingLength(string text)
    {
        var length = text.Length;
        while (length > 0 && text[length - 1] is (>= 'a' and <= 'z') or (>= '\uFF41' and <= '\uFF5A')) length--;
        return length;
    }

    static Java.Lang.ICharSequence BuildLivePreedit(string text)
    {
        var span = new SpannableString(text);
        span.SetSpan(new UnderlineSpan(), 0, span.Length(), SpanTypes.ExclusiveExclusive | SpanTypes.Composing);
        return span;
    }

    // What zenz shows in the composition comes first among the candidates that stand for
    // the same reading, when Mozc has it at all.
    void PromoteLive(List<MozcCandidate> candidates, string? shown)
    {
        if (shown is null) return;

        var first = candidates.FindIndex(c => IsWhole(c, mozcText));
        var index = candidates.FindIndex(c => c.Value == shown && IsWhole(c, mozcText));
        if (index <= first) return;

        var reordered = new List<MozcCandidate>(candidates);
        reordered.RemoveAt(index);
        reordered.Insert(first, candidates[index]);
        DisplayCandidates(reordered, -1);
    }

    // Commits the composition as the editor shows it.
    void SubmitComposition()
    {
        if (!Composing || session is null) return;
        CompleteFinalN();
        if (!CommitLive()) Apply(session.Submit());
    }

    // Commits zenz's text when that is what the composition shows. False when it is not:
    // the commit is then Mozc's to make.
    bool CommitLive()
    {
        if (liveText is null || session is null) return false;

        // Through Mozc when it has this very text as a candidate: it then learns the choice
        // as if it had been picked from the strip.
        if (preedit == liveText && spellingShown is null)
        {
            foreach (var candidate in mozcCandidates)
            {
                if (candidate.Value != liveText || !IsWhole(candidate, mozcText)) continue;
                Apply(session.SubmitCandidate(candidate.Id));
                return true;
            }
        }

        // Mozc does not know the text: it goes in as it is shown.
        CommitAs(preedit);
        return true;
    }

    // An n still waiting for its vowel at the end of the composition is meant as ん once the
    // composition ends, but Mozc commits the letter. Before a commit the second n that
    // makes the kana is typed for the user; the conversion then follows as for any key.
    void CompleteFinalN()
    {
        if (session is null || !japanese || !Composing || converting || spellingShown is not null) return;
        if (preeditCursor != preedit.Length) return;

        var length = LiveReadingLength(mozcText);
        // Mozc shows the waiting letter full-width.
        if (length != mozcText.Length - 1 || mozcText[^1] != '\uFF4E') return;

        typedKey = 'n';
        Apply(session.SendKey('n'));
    }

    void RequestRerank(List<MozcCandidate> candidates, int focused)
    {
        // Not once a candidate is focused: from there on the order is the one Mozc steps
        // through. Not with the cursor inside the composition either: the candidates then
        // stand for a part of it.
        if (zenz is null || !rerankEnabled || focused >= 0 || preedit.Length == 0 || preeditCursor != preedit.Length) return;
        // With a consonant still waiting for its vowel, Mozc looks up less than is shown.
        if (!IsKana(mozcText)) return;

        // The candidates that stand for exactly what was typed: Mozc gives those no reading
        // of their own. Predictions and partial conversions have one, and cannot be
        // compared with them.
        List<int>? group = null;
        for (var i = 0; i < candidates.Count && (group is null || group.Count < MaxRerankCandidates); i++)
        {
            if (IsWhole(candidates[i], mozcText)) (group ??= []).Add(i);
        }
        if (group is null || group.Count < 2) return;

        var reading = mozcText;
        var before = LeftContext();
        var version = candidatesVersion;
        var values = new string[group.Count];
        for (var i = 0; i < values.Length; i++) values[i] = candidates[group[i]].Value;

        zenz.Score(reading, before, values, scores =>
        {
            // The engine is free again: the typo check that had to wait takes its turn,
            // and the candidates are shown and scored anew from there.
            if (typoRetry is { } waiting)
            {
                Apply(waiting);
                return;
            }

            // The strip has moved on to something else meanwhile.
            if (version != candidatesVersion) return;

            var best = 0;
            for (var i = 1; i < scores.Length; i++)
            {
                if (scores[i].LogProbability > scores[best].LogProbability) best = i;
            }
            var promoted = best != 0 && scores[best].LogProbability - scores[0].LogProbability >= RerankMargin;

            // Off unless asked for with: adb shell setprop log.tag.ZenzRerank DEBUG
            if (Log.IsLoggable(RerankLogTag, LogPriority.Debug))
            {
                var list = string.Join(" ", values.Select((v, i) => $"{v} {scores[i].LogProbability:F1}"));
                Log.Debug(RerankLogTag, $"{before}|{reading}: {list} => {(promoted ? values[best] : "unchanged")}");
            }
            if (!promoted) return;

            var reordered = new List<MozcCandidate>(candidates);
            var pick = reordered[group[best]];
            reordered.RemoveAt(group[best]);
            reordered.Insert(group[0], pick);
            DisplayCandidates(reordered, -1);
        });
    }

    // Hiragana and the long vowel mark only.
    static bool IsKana(string text)
    {
        foreach (var c in text)
        {
            if (c is not ((>= '\u3041' and <= '\u309F') or '\u30FC')) return false;
        }
        return true;
    }

    // The end of the text before the composition, as far back as the start of its line.
    string LeftContext()
    {
        if (leftContext is not null) return leftContext;

        // The cursor is at the end of the composition, which is part of what comes back.
        var text = CurrentInputConnection?.GetTextBeforeCursor(MaxRerankContext + preedit.Length, 0);
        // Null: the editor cannot answer. Otherwise it should end with our composition.
        if (text is null || !text.EndsWith(preedit, StringComparison.Ordinal)) return "";

        var before = text[..^preedit.Length];
        var lineStart = before.LastIndexOf('\n') + 1;
        return leftContext = before[lineStart..];
    }

    static int ToUtf16Offset(string text, int codePoints)
    {
        var index = 0;
        for (var i = 0; i < codePoints && index < text.Length; i++)
        {
            index += char.IsHighSurrogate(text[index]) && index + 1 < text.Length ? 2 : 1;
        }
        return index;
    }

    static Java.Lang.ICharSequence BuildPreedit(List<MozcSegment> segments, int cursor, bool converting)
    {
        const SpanTypes Flags = SpanTypes.ExclusiveExclusive | SpanTypes.Composing;

        var text = new SpannableString(string.Concat(segments.Select(s => s.Value)));
        var length = text.Length();
        text.SetSpan(new UnderlineSpan(), 0, length, Flags);

        if (converting)
        {
            // The segment whose candidates are listed.
            var start = 0;
            foreach (var segment in segments)
            {
                var end = start + segment.Value.Length;
                if (segment.Highlighted) text.SetSpan(new BackgroundColorSpan(highlightColor), start, end, Flags);
                start = end;
            }
        }
        else if (cursor > 0 && cursor < length)
        {
            // The cursor was moved into the composition: the candidates cover only this part.
            text.SetSpan(new BackgroundColorSpan(highlightColor), 0, cursor, Flags);
        }

        return text;
    }

    void ShowCandidates(List<MozcCandidate> candidates, int focused)
    {
        candidatesVersion++;
        offerFocused = false;
        // Whatever is shown now, it is not the words of Latin mode any more (UpdateLatinWords
        // says so again when it is).
        latinTyped = null;
        DisplayCandidates(candidates, focused);
    }

    // The letters before the cursor that words are offered for, or null: only in Latin
    // mode with the on-screen keys, in a field that takes suggestions, and only at the
    // end of a word.
    string? LatinTyped()
    {
        if (!latinEnabled || japanese || !keysShown || latinHard || !latinAllowed) return null;
        var connection = CurrentInputConnection;
        if (connection is null) return null;

        // One more than a word can be long, and what is before it.
        var typed = LatinWords.WordAtEnd(connection.GetTextBeforeCursor(LatinWords.MaxWordLength + 2, 0) ?? "");
        if (typed.Length == 0) return null;
        // In the middle of a word there is nothing to complete.
        var after = connection.GetTextAfterCursor(1, 0);
        if (after is { Length: > 0 } && (LatinWords.IsWordChar(after[0]) || char.IsAsciiDigit(after[0]))) return null;
        return typed;
    }

    // Shows the words the letters before the cursor can become, or takes them away.
    void UpdateLatinWords()
    {
        if (LatinTyped() is not { } typed)
        {
            HideLatinWords();
            return;
        }

        RequestLatinList();
        var words = LatinWords.Complete(typed, latinList, latinHistory, userWords, LatinWordCount);
        if (words.Count == 0)
        {
            HideLatinWords();
            return;
        }

        List<MozcCandidate> candidates = new(words.Count);
        for (var i = 0; i < words.Count; i++) candidates.Add(new MozcCandidate(LatinWordId - i, words[i], ""));
        forgetting = null;
        ShowCandidates(candidates, -1);
        latinTyped = typed;
    }

    void HideLatinWords()
    {
        if (latinTyped is null) return;
        forgetting = null;
        ShowCandidates([], -1);
    }

    // A word was picked: it takes the place of the letters it was offered for.
    void AcceptLatinWord(string word)
    {
        var connection = CurrentInputConnection;
        if (latinTyped is not { } typed || connection is null) return;

        // Only if they are still what is before the cursor.
        if (LatinTyped() == typed)
        {
            connection.BeginBatchEdit();
            connection.DeleteSurroundingText(typed.Length, 0);
            connection.CommitText(word, 1);
            connection.EndBatchEdit();
        }
        // Not left to the editor's report: a word as long as its letters (GitHub for
        // github) leaves the cursor where it was, and then there is none.
        UpdateLatinWords();
    }

    // A word of Latin mode is finished: a space, a mark or Enter follows it. Typed often,
    // it comes before the other words its letters begin.
    void RememberLatinWord()
    {
        if (!latinEnabled || !latinLearns || latinHistory is null) return;

        var before = CurrentInputConnection?.GetTextBeforeCursor(LatinWords.MaxWordLength + 2, 0);
        if (string.IsNullOrEmpty(before)) return;
        if (LatinWords.Remembered(LatinWords.WordAtEnd(before), latinList) is not { } word) return;

        latinHistory.Use(word);
        handler.RemoveCallbacks(saveLatinHistory!);
        handler.PostDelayed(saveLatinHistory!, LatinSaveMs);
    }

    void RequestLatinList()
    {
        if (latinListRequested) return;
        latinListRequested = true;

        var assets = Assets!;
        new Thread(() =>
        {
            try
            {
                using var reader = new StreamReader(assets.Open(LatinListAsset)!, Encoding.UTF8);
                var list = LatinWordList.Parse(reader.ReadToEnd());
                handler.Post(() =>
                {
                    latinList = list;
                    // The words shown so far were the user's own only.
                    if (!japanese) UpdateLatinWords();
                });
            }
            catch (Exception ex)
            {
                Log.Error(Tag, "word list: " + ex);
            }
        })
        { IsBackground = true, Name = "words" }.Start();
    }

    void DisplayCandidates(List<MozcCandidate> candidates, int focused)
    {
        // The offered correction goes in front of Mozc's own candidates.
        // A spelling rather than a correction: the letters were typed on purpose. What was
        // typed before a correction comes last: a new offer is about what is typed now.
        var offered = spellingOffer is not null || typoOffer is not null || typoUndo is not null;
        if (spellingOffer is { } spelled)
        {
            candidates = [new MozcCandidate(SpellingOfferId, spelled, ""), .. candidates];
            if (focused >= 0) focused++;
        }
        else if (typoOffer is { } offer)
        {
            candidates = [new MozcCandidate(TypoOfferId, offer.Text, ""), .. candidates];
            if (focused >= 0) focused++;
        }
        else if (typoUndo is { } typed)
        {
            candidates = [new MozcCandidate(TypoUndoId, typed, ""), .. candidates];
            if (focused >= 0) focused++;
        }
        // The focus stays on the offer while the candidates behind it are put in order.
        if (!offered) offerFocused = false;
        else if (offerFocused)
        {
            focusBehindOffer = focused;
            focused = 0;
        }
        candidatesShown = candidates.Count > 0;
        LogCandidates(candidates, offered, focused);

        if (strip is not null && stripScroll is not null)
        {
            Fill(strip, stripScroll, candidates, focused, offered);
            // The chip is about to show again: it may have expired meanwhile.
            if (candidates.Count == 0) UpdateClipChip();
        }
        FillFloat(candidates, focused, offered);
    }

    // The list of the physical-keyboard mode. Kept even without its view, which the
    // framework only creates when the window first shows.
    void FillFloat(List<MozcCandidate> candidates, int focused, bool offered)
    {
        shownCandidates = candidates;
        shownFocused = focused;
        shownOffered = offered;
        RenderFloat();
    }

    // The clipboard history while it is open, else the candidates.
    void RenderFloat()
    {
        if (clipEntries is null) floatView?.SetCandidates(shownCandidates, shownFocused, shownOffered);
        else floatView?.SetCandidates(clipRows, clipFocus);
        UpdateFloat();
    }

    static void LogCandidates(List<MozcCandidate> candidates, bool offered, int focused)
    {
        // Off unless asked for with: adb shell setprop log.tag.ImeStrip DEBUG
        if (!Log.IsLoggable("ImeStrip", LogPriority.Debug)) return;
        Log.Debug("ImeStrip", string.Join(" | ", candidates.Take(7).Select(c => c.Value + (c.FromHistory ? "#h" : "") + (c.FromUserDictionary ? "#u" : ""))) + $" ({candidates.Count}{(offered ? ", offer" : "")}{(focused >= 0 ? $", focus {focused}" : "")})");
    }

    static void Fill(CandidateStripView strip, HorizontalScrollView scroll, List<MozcCandidate> candidates, int focused, bool offered)
    {
        // The words of Latin mode are picked by hand only: none of them is the first.
        strip.SetCandidates(candidates, focused, offered, candidates.Count > 0 && candidates[0].Id <= LatinWordId);
        // Scroll after the strip has been laid out with its new width.
        // Not at all while the focused candidate is in view from the start: an offered
        // correction in front of it stays whole.
        var target = focused >= 0 && strip.GetRight(focused) > scroll.Width ? Math.Max(0, strip.GetLeft(focused) - scroll.Width / 3) : 0;
        scroll.Post(() => scroll.ScrollTo(target, 0));
    }

    void ClearCandidates()
    {
        typoOffer = null;
        typoUndo = null;
        spellingOffer = null;
        ShowCandidates([], -1);
    }

    // Makes Mozc and our mirror forget the composition. Does not touch the editor.
    void ResetComposition()
    {
        session?.ResetContext();
        preedit = "";
        preeditCursor = 0;
        composeStart = -1;
        mozcText = "";
        liveText = null;
        typoSuppressed = false;
        typoDeclined = false;
        ForgetTypos();
        ForgetKeys();
        leftContext = null;
        echoes.Clear();
        ClearCandidates();
    }
}

// A listener class of our own: under NativeAOT the generated one behind the C# event is not there.
sealed class ClipListener(Action changed) : Java.Lang.Object, ClipboardManager.IOnPrimaryClipChangedListener
{
    public void OnPrimaryClipChanged() => changed();
}
