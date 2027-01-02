namespace ZKey.Tests;

public sealed class LatinWordsTest
{
    // In the order of the keys, as the real list is.
    static readonly LatinWordList List = LatinWordList.Parse(
        "app\t90\napple\t100\napply\t95\ncan't\t120\ndon't\t130\nhello\t110\nI\t196\nI'm\t116\nimage\t112\n"
        + "Monday\t111\nmonitor\t105\nPolish\t80\npolish\t70\nthe\t222\nthere\t180\nthey\t190\nwe're\t115\nwere\t185\n");

    static List<string> Complete(string typed, LatinHistory? history = null, UserWordIndex? user = null, int max = 12) =>
        LatinWords.Complete(typed, List, history, user, max);

    [Theory]
    [InlineData("hello", "hello")]
    [InlineData("say hel", "hel")]
    [InlineData("", "")]
    [InlineData("hello ", "")]
    [InlineData("hello.", "")]
    // Kana and kanji end a word like a space does.
    [InlineData("日本語abc", "abc")]
    [InlineData("name@exam", "exam")]
    // Apostrophes belong to the word, an opening quote does not.
    [InlineData("I don't", "don't")]
    [InlineData("I don'", "don'")]
    [InlineData("said 'hel", "hel")]
    [InlineData("'", "")]
    // Part of a number or of a name in code.
    [InlineData("the 3rd", "")]
    [InlineData("my_name", "")]
    [InlineData("écol", "")]
    [InlineData("abcdefghijklmnopqrstuvwxyz", "")]
    public void TheWordBeforeTheCursorIsItsLettersAndApostrophes(string text, string word)
    {
        LatinWords.WordAtEnd(text).ShouldBe(word);
    }

    [Fact]
    public void TheLikeliestWordsComeFirst()
    {
        Complete("ap").ShouldBe(["apple", "apply", "app"]);
        Complete("th").ShouldBe(["the", "they", "there"]);
    }

    [Fact]
    public void WhatIsTypedIsNotOffered()
    {
        Complete("app").ShouldBe(["apple", "apply"]);
        Complete("apple").ShouldBeEmpty();
        Complete("xyz").ShouldBeEmpty();
        Complete("").ShouldBeEmpty();
        Complete("'").ShouldBeEmpty();
    }

    [Fact]
    public void TheWordsAreWrittenTheWayTheyAreBeingTyped()
    {
        Complete("Ap").ShouldBe(["Apple", "Apply", "App"]);
        Complete("AP").ShouldBe(["APPLE", "APPLY", "APP"]);
        // One capital alone is the capital of a sentence's first word.
        Complete("T").ShouldBe(["The", "They", "There"]);
        // A word with its own capital keeps it.
        Complete("mon").ShouldBe(["Monday", "monitor"]);
        Complete("Mon").ShouldBe(["Monday", "Monitor"]);
        // Neither one nor the other: as the list has them.
        Complete("aP").ShouldBe(["apple", "apply", "app"]);
    }

    [Fact]
    public void ApostrophesNeedNotBeTyped()
    {
        Complete("dont").ShouldBe(["don't"]);
        Complete("don'").ShouldBe(["don't"]);
        Complete("cant").ShouldBe(["can't"]);
        Complete("Cant").ShouldBe(["Can't"]);
    }

    [Fact]
    public void TheWordWrittenWithTheLettersTypedComesFirst()
    {
        // "i" and "im" are no words: they are waiting to become these.
        Complete("i").ShouldBe(["I", "I'm", "image"]);
        Complete("im").ShouldBe(["I'm", "image"]);
        Complete("monday").ShouldBe(["Monday"]);
        // "were" is a word as it stands: the other one is only as likely as it is.
        Complete("were").ShouldBe(["we're"]);
        Complete("we").ShouldBe(["were", "we're"]);
    }

    [Fact]
    public void AWordIsNotOfferedTwice()
    {
        Complete("pol").ShouldBe(["Polish", "polish"]);
        Complete("Pol").ShouldBe(["Polish"]);
        Complete("POL").ShouldBe(["POLISH"]);
    }

    [Fact]
    public void NoMoreThanAskedFor()
    {
        Complete("a", max: 2).ShouldBe(["apple", "apply"]);
        Complete("i", max: 1).ShouldBe(["I"]);
    }

    [Fact]
    public void AWordTypedTwiceComesBeforeTheOnesOfTheList()
    {
        using var folder = new TestFolder();
        var history = LatinHistory.Load(folder.Path);
        history.Use("there");

        // Once can be a slip of the finger, or a word that is not needed again.
        Complete("th", history).ShouldBe(["the", "they", "there"]);

        history.Use("there");
        Complete("th", history).ShouldBe(["there", "the", "they"]);

        // The more often, the further in front; among equals the one typed last.
        history.Use("they");
        history.Use("they");
        history.Use("they");
        history.Use("the");
        history.Use("the");
        Complete("t", history).ShouldBe(["they", "the", "there"]);
    }

    [Fact]
    public void AWordTheListDoesNotHaveIsOfferedOnceItWasTypedTwice()
    {
        using var folder = new TestFolder();
        var history = LatinHistory.Load(folder.Path);
        history.Use("apk");

        Complete("ap", history).ShouldBe(["apple", "apply", "app"]);

        history.Use("apk");
        Complete("ap", history).ShouldBe(["apk", "apple", "apply", "app"]);
        Complete("Ap", history).ShouldBe(["Apk", "Apple", "Apply", "App"]);
        Complete("apk", history).ShouldBeEmpty();
    }

    [Fact]
    public void TheUsersSpellingsComeBeforeTheRest()
    {
        using var folder = new TestFolder();
        var history = LatinHistory.Load(folder.Path);
        history.Use("apply");
        history.Use("apply");
        var user = new UserWordIndex();
        user.Add(new UserWord("appstore", "App Store", UserDictionaryStore.PosSpelling, ""));
        user.Add(new UserWord("ap", "AP通信", UserDictionaryStore.PosSpellingAutomatic, ""));
        user.Add(new UserWord("あぷり", "アプリ", UserDictionaryStore.PosNoun, ""));

        // By the keys they are registered with, the shortest first, and written as they are.
        Complete("ap", history, user).ShouldBe(["AP通信", "App Store", "apply", "apple", "app"]);
        Complete("AP", history, user).ShouldBe(["AP通信", "App Store", "APPLY", "APPLE", "APP"]);
        Complete("apps", history, user).ShouldBe(["App Store"]);
    }

    [Fact]
    public void ASpellingIsFoundByItsOwnLettersToo()
    {
        var user = new UserWordIndex();
        user.Add(new UserWord("gh", "GitHub", UserDictionaryStore.PosSpelling, ""));

        Complete("gith", user: user).ShouldBe(["GitHub"]);
        Complete("g", user: user).ShouldBe(["GitHub"]);
        Complete("GitHub", user: user).ShouldBeEmpty();
    }

    [Fact]
    public void ARegisteredWordWrittenInLatinLettersIsFoundByItsLetters()
    {
        var user = new UserWordIndex();
        user.Add(new UserWord("めっせーじぱっく", "MessagePack", UserDictionaryStore.PosNoun, ""));
        user.Add(new UserWord("めもりーぱっく", "MemoryPack", UserDictionaryStore.PosNoun, ""));
        user.Add(new UserWord("えむぱっく", "MessagePack", UserDictionaryStore.PosNoun, ""));
        user.Add(new UserWord("どっとねっと", ".NET", UserDictionaryStore.PosNoun, ""));
        user.Add(new UserWord("ねいてぃぶえーおーてぃー", "Native AOT", UserDictionaryStore.PosNoun, ""));
        user.Add(new UserWord("ゆにてぃどうじょう", "Unity道場", UserDictionaryStore.PosNoun, ""));
        user.Add(new UserWord("きしゃ", "貴社", UserDictionaryStore.PosNoun, ""));
        user.Add(new UserWord("めっせ", "Messe", UserDictionaryStore.PosSuppression, ""));

        // The shortest first, each once, and written as it is registered whatever is typed.
        Complete("me", user: user).ShouldBe(["MemoryPack", "MessagePack"]);
        Complete("ME", user: user).ShouldBe(["MemoryPack", "MessagePack"]);
        Complete("messagep", user: user).ShouldBe(["MessagePack"]);
        Complete("MessagePack", user: user).ShouldBeEmpty();
        Complete("nat", user: user).ShouldBe(["Native AOT"]);
        Complete("uni", user: user).ShouldBe(["Unity道場"]);
        // Not one that begins with something else.
        Complete("net", user: user).ShouldBeEmpty();
    }

    [Fact]
    public void TheUsersWordsLeaveRoomForTheOthers()
    {
        var user = new UserWordIndex();
        foreach (var word in new[] { "apa", "apb", "apc", "apd", "ape", "apf", "apg", "aph" }) user.Add(new UserWord("よみ", word, UserDictionaryStore.PosNoun, ""));

        Complete("ap", user: user, max: 6).ShouldBe(["apa", "apb", "apc", "apple", "apply", "app"]);
        Complete("ap", user: user, max: 1).ShouldBe(["apa"]);
    }

    [Fact]
    public void TheWordsOfADictionaryFileAreFound()
    {
        using var folder = new TestFolder();
        var store = UserDictionaryStore.Load(folder.Path);
        var dictionary = store.Create("mine");
        dictionary.Words.Add(UserDictionaryStore.Normalize("めっせーじぱっく", "MessagePack", UserDictionaryStore.PosNoun, "")!.Value);
        dictionary.Words.Add(UserDictionaryStore.Normalize("gh", "GitHub", UserDictionaryStore.PosSpelling, "")!.Value);
        store.Save(dictionary);

        var user = UserDictionaryStore.LoadIndex(folder.Path);

        Complete("mes", user: user).ShouldBe(["MessagePack"]);
        Complete("gi", user: user).ShouldBe(["GitHub"]);
    }

    [Theory]
    // The capital of a sentence's first word, and a word typed in capitals.
    [InlineData("Hello", "hello")]
    [InlineData("HELLO", "hello")]
    [InlineData("MONDAY", "Monday")]
    // As the list has them.
    [InlineData("hello", "hello")]
    [InlineData("Monday", "Monday")]
    [InlineData("don't", "don't")]
    [InlineData("Polish", "Polish")]
    // Not in the list: as typed.
    [InlineData("kubectl", "kubectl")]
    [InlineData("GitHub", "GitHub")]
    [InlineData("JSON", "JSON")]
    [InlineData("'hello'", "hello")]
    public void AWordIsRememberedWithoutTheCapitalsOfTheMoment(string typed, string remembered)
    {
        LatinWords.Remembered(typed, List).ShouldBe(remembered);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("'")]
    [InlineData("abc1")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    public void WhatIsNoWordIsNotRemembered(string typed)
    {
        LatinWords.Remembered(typed, List).ShouldBeNull();
    }

    [Fact]
    public void TheListKnowsAWordOnlyAsItIsWritten()
    {
        List.Count.ShouldBe(18);
        List.Contains("hello").ShouldBeTrue();
        List.Contains("Hello").ShouldBeFalse();
        List.Contains("hell").ShouldBeFalse();
        List.Contains("don't").ShouldBeTrue();
        List.Contains("dont").ShouldBeFalse();
        List.Contains("Polish").ShouldBeTrue();
        List.Contains("polish").ShouldBeTrue();
        List.Contains("").ShouldBeFalse();
        LatinWordList.Empty.Contains("hello").ShouldBeFalse();
        LatinWords.Complete("he", LatinWordList.Empty, null, null, 12).ShouldBeEmpty();
    }

    [Fact]
    public void LinesThatAreNotAWordAndANumberAreLeftOut()
    {
        var list = LatinWordList.Parse("apple\t100\r\nbroken\n\t5\ncherry\tmany\ndate\t999\nno newline\t1");

        list.Count.ShouldBe(2);
        list.Word(0).ShouldBe("apple");
        list.Frequency(0).ShouldBe(100);
        list.Word(1).ShouldBe("date");
        list.Frequency(1).ShouldBe(255);
    }

    [Fact]
    public void TheListThatShipsIsInTheOrderItIsSearchedBy()
    {
        var list = LatinWordList.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "words-en.txt")));

        list.Count.ShouldBeGreaterThan(50000);
        // A word out of its place would not be found.
        for (var i = 0; i < list.Count; i++)
        {
            if (!list.Contains(list.Word(i))) Assert.Fail("not found: " + list.Word(i));
        }

        LatinWords.Complete("impl", list, null, null, 3).ShouldBe(["implemented", "implementation", "implement"]);
        LatinWords.Complete("dont", list, null, null, 1).ShouldBe(["don't"]);
        LatinWords.Complete("i", list, null, null, 1).ShouldBe(["I"]);
        LatinWords.Complete("t", list, null, null, 12).Count.ShouldBe(12);
    }
}

[Collection(ProcessWide.Name)]
public sealed class LatinHistoryTest : IDisposable
{
    readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void TheyAreStillThereAfterTheKeyboardWasRestarted()
    {
        var history = LatinHistory.Load(folder.Path);
        history.Use("kubectl");
        history.Use("kubectl");
        history.Use("dotnet");

        // Nothing is written until the keyboard goes away.
        File.Exists(folder.File("latin.tsv")).ShouldBeFalse();
        history.Save();

        var again = LatinHistory.Load(folder.Path);
        again.Count("kubectl").ShouldBe(2);
        again.Count("dotnet").ShouldBe(1);
        again.Count("Kubectl").ShouldBe(0);

        // The order of typing goes on from where it was.
        again.Use("dotnet");
        again.WordsFor("").ShouldBe(["dotnet", "kubectl"]);
    }

    [Fact]
    public void AForgottenWordIsGoneAtOnce()
    {
        var history = LatinHistory.Load(folder.Path);
        history.Use("kubectl");
        history.Use("dotnet");
        history.Save();

        history.Remove("kubectl").ShouldBeTrue();
        history.Remove("kubectl").ShouldBeFalse();

        var again = LatinHistory.Load(folder.Path);
        again.Count("kubectl").ShouldBe(0);
        again.Count("dotnet").ShouldBe(1);

        // The last one takes the file with it.
        again.Remove("dotnet").ShouldBeTrue();
        File.Exists(folder.File("latin.tsv")).ShouldBeFalse();
    }

    [Fact]
    public void TwoThousandAreKeptAndTheOnesNotTypedForLongestGoFirst()
    {
        var history = LatinHistory.Load(folder.Path);
        for (var i = 0; i < 2000; i++) history.Use("word" + Letters(i));
        // Typed again: no longer among the oldest.
        history.Use("word" + Letters(0));
        history.Use("onemore");

        history.Count("word" + Letters(0)).ShouldBe(2);
        history.Count("word" + Letters(1)).ShouldBe(0);
        history.Count("word" + Letters(200)).ShouldBe(0);
        history.Count("word" + Letters(201)).ShouldBe(1);
        history.Count("onemore").ShouldBe(1);
    }

    static string Letters(int number) => string.Concat(number.ToString("0000").Select(digit => (char)('a' + digit - '0')));

    [Fact]
    public void LinesThatAreNotAWordAndItsNumbersAreSkipped()
    {
        File.WriteAllText(folder.File("latin.tsv"), "kubectl\t2\t1\nbroken\n\t3\t2\ndotnet\tmany\t3\nzero\t0\t4\nabcdefghijklmnopqrstuvwxyz\t2\t5\ncargo\t3\t6\n");

        var history = LatinHistory.Load(folder.Path);

        history.WordsFor("").ShouldBe(["cargo", "kubectl"]);
    }

    [Fact]
    public void ClearDeletesTheFileAndTellsTheKeyboard()
    {
        var history = LatinHistory.Load(folder.Path);
        history.Use("kubectl");
        history.Save();
        var told = 0;
        void OnCleared() => told++;

        LatinHistory.Cleared += OnCleared;
        try
        {
            LatinHistory.Clear(folder.Path);
        }
        finally
        {
            LatinHistory.Cleared -= OnCleared;
        }

        told.ShouldBe(1);
        File.Exists(folder.File("latin.tsv")).ShouldBeFalse();

        // The keyboard then forgets what it holds in memory, and writes none of it back.
        history.Use("dotnet");
        history.Forget();
        history.Save();
        history.Count("kubectl").ShouldBe(0);
        File.Exists(folder.File("latin.tsv")).ShouldBeFalse();
    }
}
