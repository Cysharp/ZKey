using System.Text;
using ZKey.Mozc;

namespace ZKey.Tests;

public class UserWordTest
{
    [Fact]
    public void AReadingInKatakanaOrFullWidthIsStoredAsMozcWantsIt()
    {
        UserDictionaryStore.Normalize("キョウ", "今日", 1, "")!.Value.Reading.ShouldBe("きょう");
        UserDictionaryStore.Normalize("ヴァイオリン", "バイオリン", 1, "")!.Value.Reading.ShouldBe("ゔぁいおりん");
        UserDictionaryStore.Normalize("ａｂｃ１２３", "x", 1, "")!.Value.Reading.ShouldBe("abc123");
        UserDictionaryStore.Normalize("らーめん", "ラーメン", 1, "")!.Value.Reading.ShouldBe("らーめん");
    }

    [Fact]
    public void TheFieldsAreTrimmedAndKeptOnOneLine()
    {
        var word = UserDictionaryStore.Normalize(" きょう ", " 今日\tは ", 1, "一行目\r\n二行目")!.Value;

        word.ShouldBe(new UserWord("きょう", "今日 は", 1, "一行目  二行目"));
    }

    [Theory]
    [InlineData("", "今日")]
    [InlineData("きょう", "")]
    [InlineData("   ", "今日")]
    // Kanji, a space or half-width katakana in the reading: Mozc would refuse the word.
    [InlineData("今日", "今日")]
    [InlineData("きょ う", "今日")]
    [InlineData("ｷｮｳ", "今日")]
    public void AWordMozcWouldRefuseIsNotStored(string reading, string word)
    {
        UserDictionaryStore.Normalize(reading, word, 1, "").ShouldBeNull();
    }

    [Fact]
    public void AFieldMayNotBeTooLong()
    {
        // 300 bytes of UTF-8 are the limit: a hundred kana.
        UserDictionaryStore.Normalize(new string('あ', 100), "x", 1, "").ShouldNotBeNull();
        UserDictionaryStore.Normalize(new string('あ', 101), "x", 1, "").ShouldBeNull();
        UserDictionaryStore.Normalize("あ", new string('語', 101), 1, "").ShouldBeNull();

        // A comment is cut instead.
        UserDictionaryStore.Normalize("あ", "x", 1, new string('c', 400))!.Value.Comment.Length.ShouldBe(300);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(44, 44)]
    [InlineData(45, 1)]
    [InlineData(-1, 1)]
    [InlineData(99, 1)]
    public void AKindMozcDoesNotKnowBecomesANoun(int pos, int stored)
    {
        UserDictionaryStore.Normalize("きょう", "今日", pos, "")!.Value.Pos.ShouldBe(stored);
    }

    [Theory]
    [InlineData(UserDictionaryStore.PosSpelling)]
    [InlineData(UserDictionaryStore.PosSpellingAutomatic)]
    public void ASpellingIsLookedUpByTheLettersTyped(int pos)
    {
        UserDictionaryStore.Normalize("GitHub", "GitHub", pos, "")!.Value.ShouldBe(new UserWord("github", "GitHub", pos, ""));
        UserDictionaryStore.Normalize("ｇｉｔ", "Git", pos, "")!.Value.Reading.ShouldBe("git");

        // Not letters, or a single one, which would fire at every key.
        UserDictionaryStore.Normalize("ぎっと", "Git", pos, "").ShouldBeNull();
        UserDictionaryStore.Normalize("git2", "Git", pos, "").ShouldBeNull();
        UserDictionaryStore.Normalize("g", "Git", pos, "").ShouldBeNull();
    }

    [Fact]
    public void TheKindsHaveMozcsNames()
    {
        UserDictionaryStore.PosName(1).ShouldBe("名詞");
        UserDictionaryStore.PosName(5).ShouldBe("人名");
        UserDictionaryStore.PosName(44).ShouldBe("抑制単語");
        UserDictionaryStore.PosName(UserDictionaryStore.PosSpelling).ShouldBe("英字表記");
        UserDictionaryStore.PosName(UserDictionaryStore.PosSpellingAutomatic).ShouldBe("英字表記（自動）");
        UserDictionaryStore.PosName(45).ShouldBe("名詞");
        UserDictionaryStore.PosName(-1).ShouldBe("名詞");

        // Every kind that can be chosen on the screen has a name of its own.
        UserDictionaryStore.CommonPos.Select(UserDictionaryStore.PosName).Distinct().Count().ShouldBe(UserDictionaryStore.CommonPos.Length);
    }
}

public class UserDictionaryImportTest
{
    static (ImportResult Result, UserDictionary Dictionary) Import(byte[] data, UserDictionary? into = null)
    {
        var dictionary = into ?? new UserDictionary(1, "test");
        return (UserDictionaryStore.Import(new MemoryStream(data), dictionary), dictionary);
    }

    static (ImportResult Result, UserDictionary Dictionary) Import(string text, UserDictionary? into = null) => Import(new UTF8Encoding(false).GetBytes(text), into);

    [Fact]
    public void MozcsText()
    {
        var (result, dictionary) = Import("きょう\t今日\t名詞\tコメント\nなかの\t中野\t姓\nぐーぐる\tGoogle\t組織\t\n");

        result.ShouldBe(new ImportResult(3, 0, 0));
        dictionary.Words.ShouldBe(
        [
            new UserWord("きょう", "今日", 1, "コメント"),
            new UserWord("なかの", "中野", 6, ""),
            new UserWord("ぐーぐる", "Google", 8, ""),
        ]);
    }

    [Fact]
    public void FewerColumnsMakeANoun()
    {
        var (result, dictionary) = Import("きょう\t今日\nあした\t明日\t\n");

        result.ShouldBe(new ImportResult(2, 0, 0));
        dictionary.Words.ShouldAllBe(w => w.Pos == 1 && w.Comment == "");
    }

    [Fact]
    public void WindowsLineEndingsAndEmptyLines()
    {
        var (result, dictionary) = Import("きょう\t今日\t名詞\r\n\r\nあした\t明日\t名詞\r\n");

        result.ShouldBe(new ImportResult(2, 0, 0));
        dictionary.Words[1].ShouldBe(new UserWord("あした", "明日", 1, ""));
    }

    [Fact]
    public void WhatIsThereAlreadyOrTwiceIsCountedAndNotAdded()
    {
        var dictionary = new UserDictionary(1, "test");
        dictionary.Words.Add(new UserWord("きょう", "今日", 1, "mine"));

        var (result, _) = Import("きょう\t今日\t名詞\tanother comment\nきょう\t京\t名詞\nきょう\t京\t名詞\nきょう\t今日\t人名\n", dictionary);

        // The same reading and word as another kind is another word.
        result.ShouldBe(new ImportResult(2, 2, 0));
        dictionary.Words.Count.ShouldBe(3);
        dictionary.Words[0].Comment.ShouldBe("mine");
    }

    [Fact]
    public void LinesThatAreNoWordAreCounted()
    {
        var (result, dictionary) = Import("# a comment\nno tab here\n今日\t今日\t名詞\n\tword\nきょう\t今日\t名詞\n");

        result.ShouldBe(new ImportResult(1, 0, 3));
        dictionary.Words.Count.ShouldBe(1);
    }

    [Fact]
    public void MicrosoftImesExport()
    {
        var text = "!Microsoft IME Dictionary Tool\r\n!Version:\r\n!Format:WORDLIST\r\n!User Dictionary Name:\r\n!Output File Name:\r\n!DateTime: 2026/12/30 12:00:00\r\n\r\n"
            + "きょう\t今日\t名詞\r\nなかの\t中野\t人名\tコメント\r\nわら\t(笑)\t顔文字\r\nめーる\tmail@example.com\t短縮よみ\r\n";
        // It is UTF-16 with a byte order mark.
        var data = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();

        var (result, dictionary) = Import(data);

        result.ShouldBe(new ImportResult(4, 0, 0));
        dictionary.Words.Select(w => w.Pos).ShouldBe([1, 5, 15, 2]);
        dictionary.Words[1].ShouldBe(new UserWord("なかの", "中野", 5, "コメント"));
    }

    [Fact]
    public void AtoksExport()
    {
        var text = "!!ATOK_TANGO_TEXT_HEADER_1\r\n!!一覧出力\r\n!!対象辞書;ATOK.DIC\r\n\r\nなかの\t中野\t固有人名*\r\nとうきょう\t東京\t固有地名*\r\nさいしさ\t再試査\tサ変名詞\r\n";
        var data = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();

        var (result, dictionary) = Import(data);

        result.ShouldBe(new ImportResult(3, 0, 0));
        dictionary.Words.Select(w => w.Pos).ShouldBe([5, 9, 10]);
    }

    [Fact]
    public void GboardsPersonalDictionary()
    {
        // Shortcut, word, language: the third column is no part of speech and no comment follows.
        var (result, dictionary) = Import("# Gboard Dictionary version:1\n\nめーる\tmail@example.com\tja-JP\nじゅうしょ\t東京都千代田区\tja-JP\textra\n");

        result.ShouldBe(new ImportResult(2, 0, 0));
        dictionary.Words.ShouldBe(
        [
            new UserWord("めーる", "mail@example.com", 1, ""),
            new UserWord("じゅうしょ", "東京都千代田区", 1, ""),
        ]);
    }

    [Theory]
    [InlineData("utf-8 with a mark")]
    [InlineData("utf-16 big endian")]
    [InlineData("shift_jis")]
    public void OtherEncodings(string encoding)
    {
        const string Text = "きょう\t今日\t名詞\nにほんご\t日本語\t名詞\tコメント\n";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var data = encoding switch
        {
            "utf-8 with a mark" => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(Text)).ToArray(),
            "utf-16 big endian" => Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(Text)).ToArray(),
            _ => Encoding.GetEncoding(932).GetBytes(Text),
        };

        var (result, dictionary) = Import(data);

        result.ShouldBe(new ImportResult(2, 0, 0));
        dictionary.Words[1].ShouldBe(new UserWord("にほんご", "日本語", 1, "コメント"));
    }

    [Theory]
    // Mozc's own names.
    [InlineData("名詞", 1)]
    [InlineData("短縮よみ", 2)]
    [InlineData("固有名詞", 4)]
    [InlineData("人名", 5)]
    [InlineData("姓", 6)]
    [InlineData("名", 7)]
    [InlineData("組織", 8)]
    [InlineData("地名", 9)]
    [InlineData("名詞サ変", 10)]
    [InlineData("顔文字", 15)]
    [InlineData("形容詞", 40)]
    [InlineData("独立語", 43)]
    [InlineData("抑制単語", 44)]
    // The number, as the app's own files have it.
    [InlineData("5", 5)]
    [InlineData("999", 1)]
    // The names of other input methods, by the nearest kind.
    [InlineData("固有人名", 5)]
    [InlineData("固有地名", 9)]
    [InlineData("固有組織", 8)]
    [InlineData("固有一般", 4)]
    [InlineData("サ変名詞", 10)]
    [InlineData("さ変名詞", 10)]
    [InlineData("形動名詞", 11)]
    [InlineData("短縮読み", 2)]
    [InlineData("抑制", 44)]
    // Nothing that fits.
    [InlineData("なにか", 1)]
    [InlineData("", 1)]
    public void ThePartOfSpeechIsReadByNameOrByTheNearestOne(string name, int pos)
    {
        var (result, dictionary) = Import($"きょう\t今日\t{name}\n");

        result.Added.ShouldBe(1);
        dictionary.Words[0].Pos.ShouldBe(pos);
    }

    [Fact]
    public void ExportedWordsComeBackAsTheyWere()
    {
        var dictionary = new UserDictionary(1, "test");
        dictionary.Words.AddRange(
        [
            new UserWord("きょう", "今日", 1, ""),
            new UserWord("なかの", "中野", 6, "コメント"),
            new UserWord("わら", "(笑)", 15, ""),
            new UserWord("あれ", "アレ", 44, ""),
            new UserWord("github", "GitHub", UserDictionaryStore.PosSpelling, ""),
            new UserWord("zkey", "ZKey", UserDictionaryStore.PosSpellingAutomatic, "auto"),
        ]);
        var exported = new MemoryStream();
        UserDictionaryStore.Export(dictionary, exported);
        var data = exported.ToArray();

        // What Mozc's dictionary tool reads: the name of the kind, no byte order mark.
        Encoding.UTF8.GetString(data).ShouldStartWith("きょう\t今日\t名詞\nなかの\t中野\t姓\tコメント\n");

        var (result, imported) = Import(data);

        result.ShouldBe(new ImportResult(6, 0, 0));
        imported.Words.ShouldBe(dictionary.Words);
    }
}

[Collection(ProcessWide.Name)]
public sealed class UserDictionaryStoreTest : IDisposable
{
    readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    UserDictionary Saved(UserDictionaryStore store, string name, params UserWord[] words)
    {
        var dictionary = store.Create(name);
        dictionary.Words.AddRange(words);
        store.Save(dictionary);
        return dictionary;
    }

    [Fact]
    public void BeforeAnythingWasSavedThereIsNothing()
    {
        UserDictionaryStore.Load(folder.Path).Dictionaries.ShouldBeEmpty();
        UserDictionaryStore.LoadIndex(folder.Path).HasWords.ShouldBeFalse();
    }

    [Fact]
    public void DictionariesComeBackAsTheyWereSaved()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        var first = Saved(store, "My words", new UserWord("きょう", "今日", 1, ""), new UserWord("なかの", "中野", 6, "コメント"));
        var second = Saved(store, "二つ目", new UserWord("github", "GitHub", UserDictionaryStore.PosSpelling, ""));
        second.Enabled = false;
        store.Save(second);

        var again = UserDictionaryStore.Load(folder.Path);

        again.Dictionaries.Count.ShouldBe(2);
        again.Dictionaries[0].Id.ShouldBe(first.Id);
        again.Dictionaries[0].Name.ShouldBe("My words");
        again.Dictionaries[0].Enabled.ShouldBeTrue();
        again.Dictionaries[0].Words.ShouldBe(first.Words);
        again.Dictionaries[1].Id.ShouldBe(second.Id);
        again.Dictionaries[1].Name.ShouldBe("二つ目");
        again.Dictionaries[1].Enabled.ShouldBeFalse();
        again.Dictionaries[1].Words.ShouldBe(second.Words);
    }

    [Fact]
    public void EachDictionaryGetsANumberOfItsOwn()
    {
        var store = UserDictionaryStore.Load(folder.Path);

        var ids = Enumerable.Range(0, 20).Select(i => store.Create("d" + i).Id).ToArray();

        ids.Distinct().Count().ShouldBe(20);
    }

    [Fact]
    public void ADeletedDictionaryIsGone()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        var kept = Saved(store, "kept");
        var deleted = Saved(store, "deleted");

        store.Delete(deleted);

        store.Dictionaries.ShouldBe([kept]);
        UserDictionaryStore.Load(folder.Path).Dictionaries.Select(d => d.Name).ShouldBe(["kept"]);
    }

    [Fact]
    public void FilesThatAreNoDictionaryAreLeftAlone()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        Saved(store, "real", new UserWord("きょう", "今日", 1, ""));
        var directory = folder.File("dictionaries");
        File.WriteAllText(Path.Combine(directory, "notes.tsv"), "# ZKey user dictionary\t1\tnot numbered\n");
        File.WriteAllText(Path.Combine(directory, "5.tsv"), "something else\n");
        File.WriteAllText(Path.Combine(directory, "6.tsv"), "");
        File.WriteAllText(Path.Combine(directory, "7.txt"), "# ZKey user dictionary\t1\tnot a tsv\n");

        UserDictionaryStore.Load(folder.Path).Dictionaries.Select(d => d.Name).ShouldBe(["real"]);
    }

    [Fact]
    public void ALineThatIsNoWordIsSkipped()
    {
        var directory = Directory.CreateDirectory(folder.File("dictionaries")).FullName;
        File.WriteAllText(Path.Combine(directory, "5.tsv"), "# ZKey user dictionary\t1\thand made\nきょう\t今日\t1\nbroken\nあした\t明日\tnoun\nなかの\t中野\t6\tコメント\n");

        var dictionary = UserDictionaryStore.Load(folder.Path).Dictionaries.Single();

        dictionary.Id.ShouldBe(5);
        dictionary.Words.ShouldBe([new UserWord("きょう", "今日", 1, ""), new UserWord("なかの", "中野", 6, "コメント")]);
    }

    [Fact]
    public void ADictionaryThatCannotBeReadIsReportedAndTheOthersAreLoaded()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        var held = Saved(store, "held");
        Thread.Sleep(2);
        Saved(store, "free");
        var reported = new List<string>();
        CoreLog.Sink = (tag, message) => reported.Add(tag);
        try
        {
            using var other = new FileStream(Path.Combine(folder.File("dictionaries"), held.Id + ".tsv"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            UserDictionaryStore.Load(folder.Path).Dictionaries.Select(d => d.Name).ShouldBe(["free"]);
        }
        finally
        {
            CoreLog.Sink = null;
        }

        reported.ShouldBe(["UserDictionary"]);
    }

    [Fact]
    public void ADictionaryThatCannotBeReadDoesNotCostTheKeyboardTheOthers()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        // The one that cannot be read comes first among the files.
        var held = Saved(store, "held", new UserWord("あした", "明日", 1, ""));
        Thread.Sleep(2);
        Saved(store, "free", new UserWord("きょう", "今日", 1, ""));
        var reported = new List<string>();
        CoreLog.Sink = (tag, message) => reported.Add(tag);
        try
        {
            using var other = new FileStream(Path.Combine(folder.File("dictionaries"), held.Id + ".tsv"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var index = UserDictionaryStore.LoadIndex(folder.Path);

            var found = new List<string>();
            index.Collect("きょうとあした", found);
            found.ShouldBe(["今日"]);
        }
        finally
        {
            CoreLog.Sink = null;
        }

        reported.ShouldBe(["UserDictionary"]);
    }

    [Fact]
    public void TheKeyboardsIndexHasTheEnabledDictionaries()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        Saved(store, "on", new UserWord("きょう", "今日", 1, ""), new UserWord("github", "GitHub", UserDictionaryStore.PosSpelling, ""), new UserWord("あれ", "アレ", UserDictionaryStore.PosSuppression, ""));
        var off = Saved(store, "off", new UserWord("あした", "明日", 1, ""), new UserWord("zkey", "ZKey", UserDictionaryStore.PosSpelling, ""));
        off.Enabled = false;
        store.Save(off);

        var index = UserDictionaryStore.LoadIndex(folder.Path);

        var found = new List<string>();
        index.Collect("きょうとあしたとあれ", found);
        // Not the word of the dictionary that is off, and not the one Mozc is told to hold back.
        found.ShouldBe(["今日"]);
        index.TryGetSpelling("github", out var spelling, out _).ShouldBeTrue();
        spelling.ShouldBe("GitHub");
        index.TryGetSpelling("zkey", out _, out _).ShouldBeFalse();
    }

    [Fact]
    public void ABigImportedDictionaryOnlyGivesItsSpellingsToTheIndex()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        var small = store.Create("small");
        for (var i = 0; i < UserDictionaryStore.MaxIndexedWords; i++) small.Words.Add(new UserWord("よみ" + i, "小" + i, 1, ""));
        store.Save(small);
        var big = store.Create("big");
        big.Words.Add(new UserWord("github", "GitHub", UserDictionaryStore.PosSpelling, ""));
        for (var i = 0; i <= UserDictionaryStore.MaxIndexedWords; i++) big.Words.Add(new UserWord("おお" + i, "大" + i, 1, ""));
        big.Words.Add(new UserWord("zkey", "ZKey", UserDictionaryStore.PosSpellingAutomatic, ""));
        store.Save(big);

        var index = UserDictionaryStore.LoadIndex(folder.Path);

        var found = new List<string>();
        index.Collect("よみ0", found);
        index.Collect("おお0", found);
        index.Collect("おお5000", found);
        found.ShouldBe(["小0"]);
        index.TryGetSpelling("github", out _, out _).ShouldBeTrue();
        index.TryGetSpelling("zkey", out _, out var automatic).ShouldBeTrue();
        automatic.ShouldBeTrue();
    }

    [Fact]
    public void MozcGetsTheEnabledDictionariesWithoutTheSpellings()
    {
        var store = UserDictionaryStore.Load(folder.Path);
        var on = Saved(store, "on", new UserWord("きょう", "今日", 1, ""), new UserWord("github", "GitHub", UserDictionaryStore.PosSpelling, ""), new UserWord("なかの", "中野", 6, "コメント"));
        var off = Saved(store, "off", new UserWord("あした", "明日", 1, ""));
        off.Enabled = false;

        store.WriteForMozc();

        // user_dictionary.UserDictionaryStorage { repeated UserDictionary dictionaries = 2; }
        // UserDictionary { id = 1; name = 3; repeated Entry entries = 4; }
        // Entry { key = 1; value = 2; comment = 4; pos = 5; }
        var storage = new ProtoReader(File.ReadAllBytes(Path.Combine(folder.Path, "mozc", "user_dictionary.db")));
        storage.Next().ShouldBeTrue();
        storage.Field.ShouldBe(2);
        var dictionary = new ProtoReader(storage.ReadBytes());
        storage.Next().ShouldBeFalse();

        var entries = new List<(string Key, string Value, string Comment, ulong Pos)>();
        var id = 0UL;
        var name = "";
        while (dictionary.Next())
        {
            switch (dictionary.Field)
            {
                case 1: id = dictionary.ReadVarint(); break;
                case 3: name = dictionary.ReadString(); break;
                case 4:
                    var entry = new ProtoReader(dictionary.ReadBytes());
                    (string Key, string Value, string Comment, ulong Pos) read = ("", "", "", 0);
                    while (entry.Next())
                    {
                        switch (entry.Field)
                        {
                            case 1: read.Key = entry.ReadString(); break;
                            case 2: read.Value = entry.ReadString(); break;
                            case 4: read.Comment = entry.ReadString(); break;
                            case 5: read.Pos = entry.ReadVarint(); break;
                            default: entry.Skip(); break;
                        }
                    }
                    entries.Add(read);
                    break;
                default: dictionary.Skip(); break;
            }
        }

        id.ShouldBe((ulong)on.Id);
        name.ShouldBe("on");
        entries.ShouldBe([("きょう", "今日", "", 1UL), ("なかの", "中野", "コメント", 6UL)]);
    }

    [Fact]
    public void WithNothingEnabledMozcGetsAnEmptyFile()
    {
        var store = UserDictionaryStore.Load(folder.Path);

        store.WriteForMozc();

        File.ReadAllBytes(Path.Combine(folder.Path, "mozc", "user_dictionary.db")).ShouldBeEmpty();
    }

    [Fact]
    public void TheKeyboardIsToldOfAChange()
    {
        var told = 0;
        void OnChanged() => told++;

        UserDictionaryStore.Changed += OnChanged;
        try
        {
            UserDictionaryStore.NotifyChanged();
        }
        finally
        {
            UserDictionaryStore.Changed -= OnChanged;
        }

        told.ShouldBe(1);
    }
}

public class UserWordIndexTest
{
    static List<string> Collect(UserWordIndex index, string reading)
    {
        var found = new List<string>();
        index.Collect(reading, found);
        return found;
    }

    [Fact]
    public void AnEmptyIndexFindsNothing()
    {
        UserWordIndex.Empty.HasWords.ShouldBeFalse();
        UserWordIndex.Empty.HasSpellings.ShouldBeFalse();
        Collect(UserWordIndex.Empty, "きょう").ShouldBeEmpty();
        UserWordIndex.Empty.TryGetSpelling("github", out var spelling, out var automatic).ShouldBeFalse();
        spelling.ShouldBe("");
        automatic.ShouldBeFalse();
        UserWordIndex.Empty.ContinuesSpelling("git").ShouldBeFalse();
    }

    [Fact]
    public void WordsAreFoundWhereverTheirReadingOccurs()
    {
        var index = new UserWordIndex();
        index.Add(new UserWord("きょう", "今日", 1, ""));
        index.Add(new UserWord("きょう", "京", 4, ""));
        index.Add(new UserWord("きょう", "今日", 1, "twice"));
        index.Add(new UserWord("てんき", "天気", 1, ""));
        index.Add(new UserWord("きょうは", "今日は", 1, ""));

        index.HasWords.ShouldBeTrue();
        // From the left, the shorter reading first.
        Collect(index, "きょうはいいてんき").ShouldBe(["今日", "京", "今日は", "天気"]);
        Collect(index, "あしたはあめ").ShouldBeEmpty();
        Collect(index, "").ShouldBeEmpty();
    }

    [Fact]
    public void CollectAddsToWhatWasFoundBefore()
    {
        var index = new UserWordIndex();
        index.Add("きょう", "今日");
        var found = new List<string> { "今日", "教" };

        index.Collect("きょう", found);

        found.ShouldBe(["今日", "教"]);
    }

    [Fact]
    public void AHeldBackWordIsNoCandidate()
    {
        var index = new UserWordIndex();
        index.Add(new UserWord("あれ", "アレ", UserDictionaryStore.PosSuppression, ""));

        index.HasWords.ShouldBeFalse();
        Collect(index, "あれ").ShouldBeEmpty();
    }

    [Fact]
    public void SpellingsAreLookedUpByTheKeys()
    {
        var index = new UserWordIndex();
        index.Add(new UserWord("github", "GitHub", UserDictionaryStore.PosSpelling, ""));
        index.Add(new UserWord("zkey", "ZKey", UserDictionaryStore.PosSpellingAutomatic, ""));

        index.HasSpellings.ShouldBeTrue();
        index.HasWords.ShouldBeFalse();
        index.MaxSpellingLength.ShouldBe(6);

        index.TryGetSpelling("github", out var spelling, out var automatic).ShouldBeTrue();
        spelling.ShouldBe("GitHub");
        automatic.ShouldBeFalse();

        index.TryGetSpelling("xxzkeyxx".AsSpan(2, 4), out spelling, out automatic).ShouldBeTrue();
        spelling.ShouldBe("ZKey");
        automatic.ShouldBeTrue();

        index.TryGetSpelling("git", out spelling, out _).ShouldBeFalse();
        spelling.ShouldBe("");

        // A spelling is no word for the kana.
        Collect(index, "github").ShouldBeEmpty();
    }

    [Fact]
    public void WhetherMoreKeysCouldStillMakeASpelling()
    {
        var index = new UserWordIndex();
        index.Add(new UserWord("git", "Git", UserDictionaryStore.PosSpelling, ""));
        index.Add(new UserWord("github", "GitHub", UserDictionaryStore.PosSpelling, ""));

        index.ContinuesSpelling("g").ShouldBeTrue();
        index.ContinuesSpelling("git").ShouldBeTrue();
        index.ContinuesSpelling("gith").ShouldBeTrue();
        index.ContinuesSpelling("github").ShouldBeFalse();
        index.ContinuesSpelling("gix").ShouldBeFalse();
        index.ContinuesSpelling("").ShouldBeTrue();
    }
}
