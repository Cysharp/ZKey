using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace ZKey;

// The user's dictionaries: pick one, turn it on and off, and add, change and delete its words.
[Activity(
    Name = "com.cysharp.zkey.DictionaryActivity",
    Label = "@string/dictionary_title",
    Exported = false,
    Theme = "@style/AppTheme",
    WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class DictionaryActivity : Activity
{
    const int ImportRequest = 1;
    const int ExportRequest = 2;
    const string CurrentKey = "dictionary";

    // Indexes into current.Words of the words the filter lets through, in their order.
    readonly List<int> filtered = [];

    UserDictionaryStore store = null!;
    UserDictionary? current;
    // The dictionary an import or export was asked for, while the file picker is open.
    UserDictionary? transferTarget;
    string filter = "";
    bool importing;

    ScreenStyle style = null!;
    SettingRow selector = null!;
    SettingRow toggle = null!;
    ListView list = null!;
    WordAdapter adapter = null!;
    TextView empty = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        style = new ScreenStyle(this);
        store = UserDictionaryStore.Load(FilesDir!.AbsolutePath);
        // The one that was shown when the screen is made again, as after turning the device.
        var id = savedInstanceState?.GetLong(CurrentKey, 0) ?? 0;
        current = store.Dictionaries.Find(d => d.Id == id) ?? (store.Dictionaries.Count > 0 ? store.Dictionaries[0] : CreateDefault());

        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        layout.SetPadding(style.Dp(16), style.Dp(8), style.Dp(16), style.Dp(16));
        // Takes the first focus, or the search box would and the keyboard would cover the list.
        layout.Focusable = true;
        layout.FocusableInTouchMode = true;
        // Holds the focus only to keep the keyboard closed: no highlight over the whole screen.
        layout.DefaultFocusHighlightEnabled = false;

        var more = new MoreView(this, style) { Background = style.Ripple(style.Dp(20)) };
        more.SetOnClickListener(new ClickListener(ShowMore));
        layout.AddView(style.TopBar(GetString(Resource.String.dictionary_title), Finish, more));

        var card = new CardView(this, style);
        selector = new SettingRow(this, style, "", " ").WithChevron().OnClick(ChooseDictionary);
        card.AddRow(selector);
        toggle = new SettingRow(this, style, GetString(Resource.String.dict_enabled)).WithToggle(false).OnClick(ToggleEnabled);
        card.AddRow(toggle);
        layout.AddView(card);

        var tools = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var searchCard = new CardView(this, style);
        var search = style.Field(GetString(Resource.String.dict_search_hint));
        search.SetSingleLine(true);
        search.AddTextChangedListener(new FilterWatcher(() => SetFilter(search.Text ?? "")));
        searchCard.AddView(search, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        tools.AddView(searchCard, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var add = style.FilledButton(GetString(Resource.String.dict_add), () => EditWord(-1));
        tools.AddView(add, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent) { MarginStart = style.Dp(10) });
        layout.AddView(tools, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = style.Dp(14) });

        adapter = new WordAdapter(this);
        list = new ListView(this)
        {
            Adapter = adapter,
            FastScrollEnabled = true,
            OnItemClickListener = new ItemClickListener(OnWordTapped),
            Divider = new Android.Graphics.Drawables.ColorDrawable(style.Divider),
            DividerHeight = Math.Max(1, style.Dp(0.5f)),
        };
        empty = style.Label(GetString(Resource.String.dict_empty), 14f, style.Secondary);
        empty.Gravity = GravityFlags.Center;
        var words = new CardView(this, style);
        var frame = new FrameLayout(this);
        frame.AddView(list);
        frame.AddView(empty, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        words.AddView(frame, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        layout.AddView(words, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f) { TopMargin = style.Dp(14) });

        // The insets go to a frame of their own: on the layout itself they would replace
        // its padding.
        var root = new FrameLayout(this);
        root.SetFitsSystemWindows(true);
        root.AddView(layout, new FrameLayout.LayoutParams(style.ContentWidth(), ViewGroup.LayoutParams.MatchParent) { Gravity = GravityFlags.CenterHorizontal });
        SetContentView(root);
        Refresh();
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (current is not null) outState.PutLong(CurrentKey, current.Id);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        // No target when the screen was made again while the picker was open.
        var dictionary = transferTarget ?? current;
        transferTarget = null;
        if (resultCode != Result.Ok || data?.Data is not { } uri || dictionary is null) return;

        if (requestCode == ImportRequest) Import(dictionary, uri);
        else if (requestCode == ExportRequest) Export(dictionary, uri);
    }

    UserDictionary CreateDefault()
    {
        var dictionary = store.Create(GetString(Resource.String.dict_default_name));
        try
        {
            store.Save(dictionary);
        }
        catch (Exception ex)
        {
            Tell(ex.Message);
        }
        return dictionary;
    }

    // Every change ends here: the dictionary's file, then Mozc and the keyboard, then this
    // screen. Without a dictionary when one was deleted, which has no file to write.
    void Commit(UserDictionary? changed)
    {
        try
        {
            if (changed is not null) store.Save(changed);
            // Loads the native engine when it was not yet, which can fail.
            store.Publish(this);
        }
        catch (Exception ex)
        {
            Tell(ex.Message);
        }
        Refresh();
    }

    // The filtered words again, and the texts of the buttons.
    void Refresh()
    {
        var dictionary = current!;
        var words = dictionary.Words;
        filtered.Clear();
        // The keyboard may have written the reading in katakana.
        var reading = string.Create(filter.Length, filter, (span, source) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = source[i] is >= '\u30A1' and <= '\u30F6' ? (char)(source[i] - 96) : source[i];
        });
        for (var i = 0; i < words.Count; i++)
        {
            if (filter.Length == 0
                || words[i].Reading.StartsWith(reading, StringComparison.Ordinal)
                || words[i].Word.Contains(filter, StringComparison.Ordinal))
            {
                filtered.Add(i);
            }
        }

        selector.SetTitle(dictionary.Name);
        selector.SetSummary(string.Format(GetString(Resource.String.dict_count_format), dictionary.Words.Count));
        toggle.Toggle!.SetChecked(dictionary.Enabled, animate: true);
        empty.Visibility = filtered.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
        adapter.NotifyDataSetChanged();
    }

    void SetFilter(string text)
    {
        filter = text;
        // Not while an import adds words on its own thread: it refreshes when it is done.
        if (!importing) Refresh();
    }

    void Show(UserDictionary dictionary)
    {
        current = dictionary;
        Refresh();
        list.SetSelection(0);
    }

    void ToggleEnabled()
    {
        if (importing) return;
        var dictionary = current!;
        dictionary.Enabled = !dictionary.Enabled;
        Commit(dictionary);
    }

    void OnWordTapped(int position)
    {
        if (importing || position < 0 || position >= filtered.Count) return;
        EditWord(filtered[position]);
    }

    void ChooseDictionary()
    {
        if (importing) return;
        var dictionaries = store.Dictionaries;
        var items = new string[dictionaries.Count + 1];
        for (var i = 0; i < dictionaries.Count; i++) items[i] = Describe(dictionaries[i]);
        items[^1] = GetString(Resource.String.dict_new);

        new AlertDialog.Builder(this)
            .SetItems(items, new DialogItemListener(which =>
            {
                if (which < items.Length - 1)
                {
                    Show(dictionaries[which]);
                    return;
                }
                AskName(GetString(Resource.String.dict_new_title), "", name =>
                {
                    var dictionary = store.Create(name);
                    Show(dictionary);
                    Commit(dictionary);
                });
            }))!
            .Show();
    }

    void ShowMore()
    {
        if (importing) return;
        var dictionary = current!;
        string[] items = [GetString(Resource.String.dict_rename), GetString(Resource.String.dict_import), GetString(Resource.String.dict_export), GetString(Resource.String.dict_delete)];
        new AlertDialog.Builder(this)
            .SetItems(items, new DialogItemListener(which =>
            {
                switch (which)
                {
                    case 0:
                        AskName(GetString(Resource.String.dict_rename), dictionary.Name, name =>
                        {
                            dictionary.Name = name;
                            Commit(dictionary);
                        });
                        break;
                    case 1:
                        PickFile(dictionary, ImportRequest);
                        break;
                    case 2:
                        PickFile(dictionary, ExportRequest);
                        break;
                    case 3:
                        ConfirmDelete(dictionary);
                        break;
                }
            }))!
            .Show();
    }

    void AskName(string title, string initial, Action<string> accept)
    {
        var name = Field(GetString(Resource.String.dict_name_hint), initial);
        new AlertDialog.Builder(this)
            .SetTitle(title)!
            .SetView(DialogBody(name))!
            .SetNegativeButton(GetString(Resource.String.cancel), new DialogClickListener(() => { }))!
            .SetPositiveButton(GetString(Resource.String.ok), new DialogClickListener(() =>
            {
                // The name is one field of the tab-separated first line of the dictionary's file.
                var text = (name.Text ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (text.Length > 0) accept(text);
            }))!
            .Show();
    }

    void ConfirmDelete(UserDictionary dictionary) => new AlertDialog.Builder(this)
        .SetMessage(string.Format(GetString(Resource.String.dict_delete_message), dictionary.Name, dictionary.Words.Count))!
        .SetNegativeButton(GetString(Resource.String.cancel), new DialogClickListener(() => { }))!
        .SetPositiveButton(GetString(Resource.String.delete), new DialogClickListener(() =>
        {
            try
            {
                store.Delete(dictionary);
            }
            catch (Exception ex)
            {
                Tell(ex.Message);
            }
            current = store.Dictionaries.Count > 0 ? store.Dictionaries[0] : CreateDefault();
            Commit(null);
            list.SetSelection(0);
        }))!
        .Show();

    // Adds a word, or changes the one at the index in the current dictionary's words.
    void EditWord(int index)
    {
        if (importing) return;
        var dictionary = current!;
        var existing = index >= 0 ? dictionary.Words[index] : (UserWord?)null;

        var reading = Field(GetString(Resource.String.word_reading_hint), existing?.Reading, phonetic: true);
        var word = Field(GetString(Resource.String.word_hint), existing?.Word);
        var comment = Field(GetString(Resource.String.word_comment_hint), existing?.Comment);

        var pos = existing?.Pos ?? UserDictionaryStore.PosNoun;
        var kind = new Button(this) { Text = UserDictionaryStore.PosName(pos) };
        kind.Click += (_, _) => ChooseKind(chosen =>
        {
            pos = chosen;
            kind.Text = UserDictionaryStore.PosName(chosen);
        });

        var builder = new AlertDialog.Builder(this)
            .SetTitle(GetString(index < 0 ? Resource.String.dict_add : Resource.String.word_edit))!
            .SetView(DialogBody(reading, word, kind, comment))!
            .SetNegativeButton(GetString(Resource.String.cancel), new DialogClickListener(() => { }))!
            .SetPositiveButton(GetString(Resource.String.save), new DialogClickListener(() =>
            {
                if (UserDictionaryStore.Normalize(reading.Text ?? "", word.Text ?? "", pos, comment.Text ?? "") is not { } entry)
                {
                    Tell(GetString(Resource.String.word_invalid));
                    return;
                }

                if (index < 0) dictionary.Words.Add(entry);
                else dictionary.Words[index] = entry;
                Commit(dictionary);

                // A new word is the last one: bring it into sight when the filter lets it through.
                if (index < 0 && filtered.Count > 0 && filtered[^1] == dictionary.Words.Count - 1) list.SetSelection(filtered.Count - 1);
            }))!;
        if (index >= 0)
        {
            builder.SetNeutralButton(GetString(Resource.String.delete), new DialogClickListener(() =>
            {
                dictionary.Words.RemoveAt(index);
                Commit(dictionary);
            }));
        }
        builder.Show();
    }

    void ChooseKind(Action<int> chosen)
    {
        var kinds = UserDictionaryStore.CommonPos;
        var names = new string[kinds.Length];
        for (var i = 0; i < kinds.Length; i++) names[i] = UserDictionaryStore.PosName(kinds[i]);

        new AlertDialog.Builder(this)
            .SetItems(names, new DialogItemListener(which => chosen(kinds[which])))!
            .Show();
    }

    // Opens the system's file picker; the answer comes to OnActivityResult.
    void PickFile(UserDictionary dictionary, int request)
    {
        var intent = new Intent(request == ImportRequest ? Intent.ActionOpenDocument : Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        if (request == ImportRequest)
        {
            // Dictionary files come with any type, or none.
            intent.SetType("*/*");
        }
        else
        {
            intent.SetType("text/plain");
            intent.PutExtra(Intent.ExtraTitle, dictionary.Name + ".txt");
        }

        transferTarget = dictionary;
        try
        {
            StartActivityForResult(intent, request);
        }
        catch (ActivityNotFoundException)
        {
            transferTarget = null;
            Tell(GetString(Resource.String.no_file_picker));
        }
    }

    // Off the UI thread: a file can hold tens of thousands of words.
    void Import(UserDictionary dictionary, Android.Net.Uri uri)
    {
        SetBusy(true);
        new Thread(() =>
        {
            try
            {
                ImportResult result;
                using (var stream = ContentResolver!.OpenInputStream(uri))
                {
                    result = UserDictionaryStore.Import(stream!, dictionary);
                }
                store.Save(dictionary);

                RunOnUiThread(() =>
                {
                    SetBusy(false);
                    Commit(null);
                    Tell(string.Format(GetString(Resource.String.import_result), result.Added, result.Duplicates, result.Invalid));
                });
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("UserDictionary", ex.ToString());
                RunOnUiThread(() =>
                {
                    SetBusy(false);
                    Refresh();
                    Tell(ex.Message);
                });
            }
        }).Start();
    }

    void Export(UserDictionary dictionary, Android.Net.Uri uri)
    {
        try
        {
            // "wt": a file that was picked to be written over is cut down to the new text.
            using var stream = ContentResolver!.OpenOutputStream(uri, "wt");
            UserDictionaryStore.Export(dictionary, stream!);
            Tell(string.Format(GetString(Resource.String.export_result), dictionary.Words.Count));
        }
        catch (Exception ex)
        {
            Tell(ex.Message);
        }
    }

    // Nothing may change the words while an import adds to them on its thread.
    void SetBusy(bool busy)
    {
        importing = busy;
        selector.SetDimmed(busy);
        toggle.SetDimmed(busy);
        if (busy) selector.SetSummary(GetString(Resource.String.dict_importing));
    }

    EditText Field(string hint, string? text, bool phonetic = false)
    {
        var field = new EditText(this) { Hint = hint, Text = text ?? "" };
        field.SetSingleLine(true);
        // A reading: keyboards leave what is typed there as kana.
        if (phonetic) field.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPhonetic;
        return field;
    }

    View DialogBody(params View[] views)
    {
        var padding = Dp(16);
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        body.SetPadding(padding, padding / 2, padding, 0);
        foreach (var view in views) body.AddView(view);

        // Scrolls when the keyboard leaves the dialog less room than its fields need.
        var scroll = new ScrollView(this);
        scroll.AddView(body);
        return scroll;
    }

    void Tell(string message) => Toast.MakeText(this, message, ToastLength.Long)!.Show();

    int Dp(int value) => (int)(value * Resources!.DisplayMetrics!.Density);

    string Describe(UserDictionary dictionary) => string.Format(GetString(Resource.String.dict_describe_format), dictionary.Name, dictionary.Words.Count);

    // The rows are made for what is on the screen only, and used again while scrolling:
    // a dictionary can hold tens of thousands of words.
    sealed class WordAdapter(DictionaryActivity owner) : BaseAdapter
    {
        public override int Count => owner.filtered.Count;

        public override Java.Lang.Object? GetItem(int position) => null;

        public override long GetItemId(int position) => position;

        public override View? GetView(int position, View? convertView, ViewGroup? parent)
        {
            var row = convertView;
            if (row?.Tag is not RowViews views)
            {
                var layout = new LinearLayout(owner) { Orientation = Orientation.Vertical };
                layout.SetPadding(owner.Dp(16), owner.Dp(10), owner.Dp(16), owner.Dp(10));
                var detailLabel = owner.style.Label("", 12.5f, owner.style.Secondary);
                detailLabel.SetPadding(0, owner.Dp(2), 0, 0);
                views = new RowViews(owner.style.Label("", 16f, owner.style.Text), detailLabel);
                layout.AddView(views.Word);
                layout.AddView(views.Detail);
                layout.Tag = views;
                row = layout;
            }

            var words = owner.current!.Words;
            if (position < owner.filtered.Count && owner.filtered[position] < words.Count)
            {
                var word = words[owner.filtered[position]];
                var detail = word.Reading + " · " + UserDictionaryStore.PosName(word.Pos);
                if (word.Comment.Length > 0) detail += " · " + word.Comment;
                views.Word.Text = word.Word;
                views.Detail.Text = detail;
            }
            return row;
        }
    }

    // Kept as the row's tag, so that a row used again needs no search for its two texts.
    sealed class RowViews(TextView word, TextView detail) : Java.Lang.Object
    {
        public TextView Word => word;
        public TextView Detail => detail;
    }

    // The EventHandler overloads of AlertDialog.Builder and the C# events of the views crash
    // under NativeAOT: the Java side of the binding's own listener class is missing from the
    // app (ClassNotFoundException). Hence these listeners of our own.
    sealed class DialogClickListener(Action action) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which) => action();
    }

    // For the items of a dialog's list: which is the index of the one picked.
    sealed class DialogItemListener(Action<int> action) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which) => action(which);
    }

    sealed class ItemClickListener(Action<int> action) : Java.Lang.Object, AdapterView.IOnItemClickListener
    {
        public void OnItemClick(AdapterView? parent, View? view, int position, long id) => action(position);
    }

    sealed class FilterWatcher(Action changed) : Java.Lang.Object, ITextWatcher
    {
        public void AfterTextChanged(IEditable? s) => changed();

        public void BeforeTextChanged(Java.Lang.ICharSequence? s, int start, int count, int after)
        {
        }

        public void OnTextChanged(Java.Lang.ICharSequence? s, int start, int before, int count)
        {
        }
    }
}

// The arrow that leaves a screen.
public sealed class BackView : View
{
    readonly Android.Graphics.Paint paint = new(Android.Graphics.PaintFlags.AntiAlias);
    readonly Android.Graphics.Path path = new();

    public BackView(Context context, ScreenStyle style) : base(context)
    {
        paint.SetStyle(Android.Graphics.Paint.Style.Stroke);
        paint.StrokeWidth = style.Dp(2f);
        paint.StrokeCap = Android.Graphics.Paint.Cap.Round;
        paint.StrokeJoin = Android.Graphics.Paint.Join.Round;
        paint.Color = style.Text;
    }

    protected override void OnDraw(Android.Graphics.Canvas canvas)
    {
        path.Reset();
        path.MoveTo(Width * 0.56f, Height * 0.3f);
        path.LineTo(Width * 0.36f, Height * 0.5f);
        path.LineTo(Width * 0.56f, Height * 0.7f);
        canvas.DrawPath(path, paint);
    }
}

// Three dots: what else can be done with what is shown.
public sealed class MoreView : View
{
    readonly Android.Graphics.Paint paint = new(Android.Graphics.PaintFlags.AntiAlias);
    readonly float radius;

    public MoreView(Context context, ScreenStyle style) : base(context)
    {
        paint.Color = style.Text;
        radius = style.Dp(2f);
    }

    protected override void OnDraw(Android.Graphics.Canvas canvas)
    {
        for (var i = -1; i <= 1; i++) canvas.DrawCircle(Width / 2f, Height / 2f + i * radius * 3.2f, radius, paint);
    }
}
