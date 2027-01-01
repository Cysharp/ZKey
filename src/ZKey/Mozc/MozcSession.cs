using Android.Content;
using Com.Google.Android.Apps.Inputmethod.Libs.Mozc.Session;

namespace ZKey.Mozc;

// commands.KeyEvent.SpecialKey
public enum MozcSpecialKey
{
    Space = 4,
    Enter = 5,
    Left = 6,
    Right = 7,
    Up = 8,
    Down = 9,
    Escape = 10,
    Delete = 11,
    Backspace = 12,
    Henkan = 13,
    Muhenkan = 14,
    Home = 16,
    End = 17,
    Tab = 18,
    // F2 to F12 follow, one apart.
    F1 = 19,
    // The composition, or the focused segment, as hiragana and as katakana.
    F6 = 24,
    F7 = 25,
    PageUp = 31,
    PageDown = 32,
    // Software-keyboard arrows. In the mobile keymap they move the cursor inside the
    // composition, or shrink/expand the focused segment during conversion.
    VirtualLeft = 72,
    VirtualRight = 73,
}

// commands.KeyEvent.ModifierKey, the ones a physical keyboard sends along with a key.
[Flags]
public enum MozcModifiers
{
    None = 0,
    Ctrl = 1,
    Shift = 4,
}

// Key is the reading the segment stands for; empty when Mozc did not say.
public readonly record struct MozcSegment(string Value, bool Highlighted, string Key = "");

// Key is the reading the candidate stands for when that is not what Mozc looked up: a part
// of the composition, or, for a prediction, more than was typed. Empty otherwise.
// FromHistory: Mozc has it from what the user committed before, and can forget it again.
public readonly record struct MozcCandidate(int Id, string Value, string Key, bool FromHistory = false, bool FromUserDictionary = false);

public sealed class MozcOutput
{
    public ulong SessionId { get; set; }

    // False when Mozc did not handle the key and the editor should get it instead.
    public bool Consumed { get; set; }

    // Text to commit to the editor.
    public string? Result { get; set; }

    public List<MozcSegment> Preedit { get; } = [];

    // Cursor position inside the preedit, counted in Unicode code points.
    public int PreeditCursor { get; set; }

    public List<MozcCandidate> Candidates { get; } = [];
    public int FocusedCandidate { get; set; } = -1;
}

// Thin wrapper over libmozc.so. One process-wide engine, one session per instance.
// Field numbers come from mozc/src/protocol/{commands,candidate_window,config}.proto.
public sealed class MozcSession
{
    const string DataAssetName = "mozc.data";

    // commands.Input.CommandType
    const int InputCreateSession = 1;
    const int InputSendKey = 3;
    const int InputSendCommand = 5;
    const int InputSetConfig = 7;
    const int InputSyncData = 8;
    const int InputReload = 10;
    const int InputClearUserHistory = 11;
    const int InputClearUserPrediction = 12;
    const int InputSetRequest = 17;

    // commands.SessionCommand.CommandType
    const int CommandSubmit = 2;
    const int CommandSubmitCandidate = 7;
    const int CommandUndo = 9;
    const int CommandResetContext = 10;
    const int CommandDeleteCandidateFromHistory = 24;

    static bool engineReady;

    readonly ulong id;

    MozcSession(ulong id) => this.id = id;

    // When set, Mozc still uses what it has learned but learns nothing from this input.
    public bool LearningDisabled { get; set; }

    public static string DataVersion => MozcJni.DataVersion ?? "";

    // Loads the engine once. The data set has to be a real file because Mozc maps it by path.
    public static void EnsureEngine(Context context)
    {
        if (engineReady) return;

        var filesDir = context.FilesDir!.AbsolutePath;
        var dataPath = Path.Combine(filesDir, DataAssetName);
        var profileDir = Path.Combine(filesDir, "mozc");
        Directory.CreateDirectory(profileDir);

        if (!File.Exists(dataPath))
        {
            var temporary = dataPath + ".tmp";
            using (var source = context.Assets!.Open(DataAssetName))
            using (var destination = File.Create(temporary))
            {
                source.CopyTo(destination);
            }
            File.Move(temporary, dataPath, overwrite: true);
        }

        if (!MozcJni.Initialize()) throw new InvalidOperationException("MozcJni.initialize failed.");
        if (!MozcJni.OnPostLoad(profileDir, dataPath)) throw new InvalidOperationException("MozcJni.onPostLoad failed.");

        // config.Config: the same values the retired official Android client imposed.
        var config = new ProtoWriter();
        config.WriteVarint(41, 4); // session_keymap = MOBILE
        config.WriteVarint(47, 2); // space_character_form = FUNDAMENTAL_HALF_WIDTH (default: full-width in kana mode)
        config.WriteVarint(52, 0); // selection_shortcut = NO_SHORTCUT
        config.WriteVarint(89, 1); // use_emoji_conversion

        // character_form_rules replaces Mozc's whole default table, so every group is listed.
        // Only digits differ from the defaults (config/config_handler.cc): they stay half-width.
        const int HalfWidth = 0;
        const int FullWidth = 1;
        const int LastForm = 2;
        WriteCharacterFormRule(config, "\u30A2", FullWidth, FullWidth); // katakana
        WriteCharacterFormRule(config, "A", FullWidth, LastForm);
        WriteCharacterFormRule(config, "0", HalfWidth, HalfWidth);
        WriteCharacterFormRule(config, "(){}[]", FullWidth, LastForm);
        WriteCharacterFormRule(config, ".,", FullWidth, LastForm);
        WriteCharacterFormRule(config, "\u3002\u3001", FullWidth, FullWidth);
        WriteCharacterFormRule(config, "\u30FB\u300C\u300D", FullWidth, FullWidth);
        WriteCharacterFormRule(config, "\"'", FullWidth, LastForm);
        WriteCharacterFormRule(config, ":;", FullWidth, LastForm);
        WriteCharacterFormRule(config, "#%&@$^_|`\\", FullWidth, LastForm);
        WriteCharacterFormRule(config, "~", FullWidth, LastForm);
        WriteCharacterFormRule(config, "<>=+-/*", FullWidth, LastForm);
        WriteCharacterFormRule(config, "?!", FullWidth, LastForm);

        var input = new ProtoWriter();
        input.WriteVarint(1, InputSetConfig);
        input.WriteMessage(5, config);
        Eval(input);

        engineReady = true;
    }

    // Forgets everything learned from the user's input: the suggestion history, which
    // candidates were picked, and how segments were resized. The engine must be loaded.
    public static void ClearLearning()
    {
        foreach (var type in (ReadOnlySpan<int>)[InputClearUserHistory, InputClearUserPrediction, InputSyncData])
        {
            var input = new ProtoWriter();
            input.WriteVarint(1, (ulong)type);
            Eval(input);
        }
    }

    // Has Mozc read the user dictionary file again, in the background. The engine must be loaded.
    public static void ReloadUserDictionary()
    {
        var input = new ProtoWriter();
        input.WriteVarint(1, InputReload);
        Eval(input);
    }

    // config.Config.CharacterFormRule = 54 { group = 1; preedit = 2; conversion = 3; }
    static void WriteCharacterFormRule(ProtoWriter config, string group, int preedit, int conversion)
    {
        var rule = new ProtoWriter();
        rule.WriteString(1, group);
        rule.WriteVarint(2, (ulong)preedit);
        rule.WriteVarint(3, (ulong)conversion);
        config.WriteMessage(54, rule);
    }

    // Creates a session set up for a software QWERTY keyboard.
    public static MozcSession Create()
    {
        var create = new ProtoWriter();
        create.WriteVarint(1, InputCreateSession);
        // commands.Capability { text_deletion = 1: DELETE_PRECEDING_TEXT }. Without it Mozc
        // refuses to undo a commit: it could not have the committed text taken back.
        var capability = new ProtoWriter();
        capability.WriteVarint(1, 1);
        create.WriteMessage(7, capability);
        var session = new MozcSession(Eval(create).SessionId);

        // commands.Request
        var request = new ProtoWriter();
        request.WriteVarint(1, 1);  // zero_query_suggestion
        request.WriteVarint(2, 1);  // mixed_conversion: predictions and conversions in one list
        request.WriteVarint(4, 20); // special_romanji_table = QWERTY_MOBILE_TO_HIRAGANA
        request.WriteVarint(8, 0);  // update_input_mode_from_surrounding_text
        request.WriteVarint(10, 1); // auto_partial_suggestion
        var input = new ProtoWriter();
        input.WriteVarint(1, InputSetRequest);
        input.WriteVarint(2, session.id);
        input.WriteMessage(9, request);
        Eval(input);

        return session;
    }

    // A printable character. Shift is already part of it ('A', '!'), so it is not a modifier here.
    public MozcOutput SendKey(char key, MozcModifiers modifiers = MozcModifiers.None)
    {
        var keyEvent = new ProtoWriter();
        keyEvent.WriteVarint(1, key);
        WriteModifiers(keyEvent, modifiers);
        return SendKey(keyEvent);
    }

    public MozcOutput SendKey(MozcSpecialKey key, MozcModifiers modifiers = MozcModifiers.None)
    {
        var keyEvent = new ProtoWriter();
        keyEvent.WriteVarint(3, (ulong)key);
        WriteModifiers(keyEvent, modifiers);
        return SendKey(keyEvent);
    }

    // modifier_keys = 4, repeated: one entry for each key held.
    static void WriteModifiers(ProtoWriter keyEvent, MozcModifiers modifiers)
    {
        if ((modifiers & MozcModifiers.Ctrl) != 0) keyEvent.WriteVarint(4, (ulong)MozcModifiers.Ctrl);
        if ((modifiers & MozcModifiers.Shift) != 0) keyEvent.WriteVarint(4, (ulong)MozcModifiers.Shift);
    }

    // Commits the candidate the user picked from the list.
    public MozcOutput SubmitCandidate(int candidateId)
    {
        var command = new ProtoWriter();
        command.WriteVarint(1, CommandSubmitCandidate);
        command.WriteVarint(2, (ulong)(long)candidateId);
        return SendCommand(command);
    }

    // Commits the current composition as it is shown.
    public MozcOutput Submit()
    {
        var command = new ProtoWriter();
        command.WriteVarint(1, CommandSubmit);
        return SendCommand(command);
    }

    // Takes the last commit back: the session is again as it was just before it, and what
    // was learned from the commit is forgotten. Removing the committed text from the editor
    // is up to the caller. An empty composition comes back when there is nothing to undo.
    public MozcOutput Undo()
    {
        var command = new ProtoWriter();
        command.WriteVarint(1, CommandUndo);
        return SendCommand(command);
    }

    // Removes the candidate from what Mozc has learned. Only for one marked FromHistory.
    public MozcOutput DeleteCandidateFromHistory(int candidateId)
    {
        var command = new ProtoWriter();
        command.WriteVarint(1, CommandDeleteCandidateFromHistory);
        command.WriteVarint(2, (ulong)(long)candidateId);
        return SendCommand(command);
    }

    // Drops the composition and the context, e.g. when the cursor moved or the field changed.
    public MozcOutput ResetContext()
    {
        var command = new ProtoWriter();
        command.WriteVarint(1, CommandResetContext);
        return SendCommand(command);
    }

    MozcOutput SendKey(ProtoWriter keyEvent)
    {
        var input = new ProtoWriter();
        input.WriteVarint(1, InputSendKey);
        input.WriteVarint(2, id);
        input.WriteMessage(3, keyEvent);
        WriteContext(input);
        return Eval(input);
    }

    MozcOutput SendCommand(ProtoWriter command)
    {
        var input = new ProtoWriter();
        input.WriteVarint(1, InputSendCommand);
        input.WriteVarint(2, id);
        input.WriteMessage(4, command);
        WriteContext(input);
        return Eval(input);
    }

    // commands.Context = 6 { history_learning_level = 6 }. Mozc reads it from every input
    // rather than remembering it, so it goes out with each key and command.
    void WriteContext(ProtoWriter input)
    {
        const int ReadOnly = 1;

        if (!LearningDisabled) return;
        var context = new ProtoWriter();
        context.WriteVarint(6, ReadOnly);
        input.WriteMessage(6, context);
    }

    static MozcOutput Eval(ProtoWriter input)
    {
        var command = new ProtoWriter();
        command.WriteMessage(1, input);

        var response = MozcJni.EvalCommand(command.ToArray()) ?? [];
        var output = new MozcOutput();

        var reader = new ProtoReader(response);
        while (reader.Next())
        {
            if (reader.Field == 2) ReadOutput(reader.ReadBytes(), output);
            else reader.Skip();
        }
        return output;
    }

    // commands.Output
    static void ReadOutput(ReadOnlySpan<byte> data, MozcOutput output)
    {
        var reader = new ProtoReader(data);
        while (reader.Next())
        {
            switch (reader.Field)
            {
                case 1: output.SessionId = reader.ReadVarint(); break;
                case 3: output.Consumed = reader.ReadVarint() != 0; break;
                case 4: output.Result = ReadStringField(reader.ReadBytes(), 2); break;
                case 5: ReadPreedit(reader.ReadBytes(), output); break;
                case 14: ReadCandidateList(reader.ReadBytes(), output); break;
                default: reader.Skip(); break;
            }
        }
    }

    // commands.Preedit: cursor = 1; repeated group Segment = 2 { annotation = 3; value = 4; key = 6; }
    static void ReadPreedit(ReadOnlySpan<byte> data, MozcOutput output)
    {
        const int AnnotationHighlight = 2;

        var reader = new ProtoReader(data);
        while (reader.Next())
        {
            if (reader.Field == 1)
            {
                output.PreeditCursor = (int)reader.ReadVarint();
                continue;
            }

            if (reader.Field != 2 || reader.WireType != 3)
            {
                reader.Skip();
                continue;
            }

            var segment = new ProtoReader(reader.ReadGroup());
            var value = "";
            var key = "";
            var highlighted = false;
            while (segment.Next())
            {
                switch (segment.Field)
                {
                    case 3: highlighted = segment.ReadVarint() == AnnotationHighlight; break;
                    case 4: value = segment.ReadString(); break;
                    case 6: key = segment.ReadString(); break;
                    default: segment.Skip(); break;
                }
            }
            output.Preedit.Add(new MozcSegment(value, highlighted, key));
        }
    }

    // commands.CandidateList: focused_index = 1; repeated CandidateWord candidates = 2
    // { id = 1; key = 3; value = 4; repeated CandidateAttribute attributes = 6; }
    static void ReadCandidateList(ReadOnlySpan<byte> data, MozcOutput output)
    {
        // commands.CandidateAttribute
        const ulong AttributeUserDictionary = 1;
        const ulong AttributeUserHistory = 2;
        const ulong AttributeDeletable = 5;

        var reader = new ProtoReader(data);
        while (reader.Next())
        {
            switch (reader.Field)
            {
                case 1:
                    output.FocusedCandidate = (int)reader.ReadVarint();
                    break;
                case 2:
                    var word = new ProtoReader(reader.ReadBytes());
                    var id = 0;
                    var value = "";
                    var key = "";
                    var fromHistory = false;
                    var fromUserDictionary = false;
                    while (word.Next())
                    {
                        switch (word.Field)
                        {
                            case 1: id = (int)(long)word.ReadVarint(); break;
                            case 3: key = word.ReadString(); break;
                            case 4: value = word.ReadString(); break;
                            // One entry for each attribute; not packed.
                            case 6 when word.WireType == 0:
                                switch (word.ReadVarint())
                                {
                                    case AttributeUserDictionary: fromUserDictionary = true; break;
                                    case AttributeUserHistory or AttributeDeletable: fromHistory = true; break;
                                }
                                break;
                            default: word.Skip(); break;
                        }
                    }
                    output.Candidates.Add(new MozcCandidate(id, value, key, fromHistory, fromUserDictionary));
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }
    }

    static string? ReadStringField(ReadOnlySpan<byte> data, int field)
    {
        var reader = new ProtoReader(data);
        while (reader.Next())
        {
            if (reader.Field == field) return reader.ReadString();
            reader.Skip();
        }
        return null;
    }
}
