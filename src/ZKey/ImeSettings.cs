using Android.Content;

namespace ZKey;

// The few switches of the keyboard. The setup screen writes them; the keyboard reads them
// when an input starts and whenever one is changed.
public static class ImeSettings
{
    const string FileName = "settings";

    // A switch was changed. The setup screen and the keyboard live in the same process
    // and on the same thread, so the keyboard hears of it at once.
    public static event Action? Changed;

    // The zenz model's file was put in place, replaced or deleted.
    public static event Action? ModelChanged;

    public static void NotifyModelChanged() => ModelChanged?.Invoke();
    const string ZenzRerankKey = "zenz_rerank";

    // Whether zenz may move its pick among Mozc's candidates to the front.
    public static bool GetZenzRerank(Context context) => Open(context).GetBoolean(ZenzRerankKey, true);

    public static void SetZenzRerank(Context context, bool value) => Set(context, ZenzRerankKey, value);

    // Whether the composition shows zenz's conversion of what is typed instead of the kana.
    const string ZenzLiveKey = "zenz_live";

    public static bool GetZenzLive(Context context) => Open(context).GetBoolean(ZenzLiveKey, true);

    public static void SetZenzLive(Context context, bool value) => Set(context, ZenzLiveKey, value);

    // Whether slips of the finger in what is typed are put right, with zenz as the judge.
    const string ZenzTypoKey = "zenz_typo";

    public static bool GetZenzTypo(Context context) => Open(context).GetBoolean(ZenzTypoKey, true);

    public static void SetZenzTypo(Context context, bool value) => Set(context, ZenzTypoKey, value);

    // Whether 、。！？ commit the live conversion they end, without a further key.
    const string CommitOnMarksKey = "commit_on_marks";

    public static bool GetCommitOnMarks(Context context) => Open(context).GetBoolean(CommitOnMarksKey, true);

    public static void SetCommitOnMarks(Context context, bool value) => Set(context, CommitOnMarksKey, value);

    // Whether Backspace right after a commit takes the commit back instead of deleting a
    // character: the text is composed again as it was. Off unless asked for: it takes away
    // committing a word to delete its end (宜しく, Backspace twice, for 宜).
    const string UndoCommitKey = "undo_commit";

    public static bool GetUndoCommit(Context context) => Open(context).GetBoolean(UndoCommitKey, false);

    public static void SetUndoCommit(Context context, bool value) => Set(context, UndoCommitKey, value);

    // Whether Latin mode offers the words that begin with the letters typed.
    const string LatinWordsKey = "latin_words";

    public static bool GetLatinWords(Context context) => Open(context).GetBoolean(LatinWordsKey, true);

    public static void SetLatinWords(Context context, bool value) => Set(context, LatinWordsKey, value);

    static void Set(Context context, string key, bool value)
    {
        // Apply() changes what the getters see right away; only the write to disk is late.
        Open(context).Edit()!.PutBoolean(key, value)!.Apply();
        Changed?.Invoke();
    }

    static ISharedPreferences Open(Context context) => context.GetSharedPreferences(FileName, FileCreationMode.Private)!;
}
