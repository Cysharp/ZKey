namespace ZKey.Tests;

// The tests that listen to what the library tells the whole process do not run side by side.
[CollectionDefinition(Name)]
public sealed class ProcessWide
{
    public const string Name = "process-wide";
}

[Collection(ProcessWide.Name)]
public sealed class LearnedWordsTest : IDisposable
{
    readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    List<string> Collect(LearnedWords learned, string reading)
    {
        var found = new List<string>();
        learned.Collect(reading, found);
        return found;
    }

    [Fact]
    public void AChosenWordIsFoundByItsReading()
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.Add("きしゃ", "貴社");

        learned.Contains("貴社").ShouldBeTrue();
        learned.Contains("記者").ShouldBeFalse();
        Collect(learned, "きしゃ").ShouldBe(["貴社"]);
        // Anywhere in what is being typed.
        Collect(learned, "あしたきしゃにいく").ShouldBe(["貴社"]);
        Collect(learned, "きし").ShouldBeEmpty();
    }

    [Fact]
    public void TheLatestChoiceForAReadingReplacesTheEarlierOne()
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.Add("きしゃ", "貴社");
        learned.Add("きしゃ", "記者");

        learned.Contains("貴社").ShouldBeFalse();
        Collect(learned, "きしゃ").ShouldBe(["記者"]);
    }

    [Theory]
    [InlineData("", "貴社")]
    [InlineData("きしゃ", "")]
    // Choosing the kana itself teaches nothing.
    [InlineData("きしゃ", "きしゃ")]
    public void WhatSaysNothingIsNotLearned(string reading, string word)
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.Add(reading, word);

        Collect(learned, "きしゃ").ShouldBeEmpty();
        File.Exists(folder.File("learned.tsv")).ShouldBeFalse();
    }

    [Fact]
    public void KanaAskedForAsTheyAreAreTheWordForTheirReading()
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.AddKana("ひと");

        learned.Contains("ひと").ShouldBeTrue();
        Collect(learned, "あのひとは").ShouldBe(["ひと"]);
        LearnedWords.Load(folder.Path).Contains("ひと").ShouldBeTrue();

        // Until another word is chosen for the reading.
        learned.Add("ひと", "人");
        Collect(learned, "あのひとは").ShouldBe(["人"]);
    }

    [Theory]
    [InlineData("")]
    // It would be found in every other reading.
    [InlineData("は")]
    public void KanaTooShortToSayAnythingAreNotLearned(string reading)
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.AddKana(reading);

        Collect(learned, "きょうははれ").ShouldBeEmpty();
        File.Exists(folder.File("learned.tsv")).ShouldBeFalse();
    }

    [Fact]
    public void CollectDoesNotListAWordTwice()
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.Add("はし", "橋");
        learned.Add("はしを", "橋");
        var found = new List<string> { "箸" };

        learned.Collect("はしをわたる", found);

        found.ShouldBe(["箸", "橋"]);
    }

    [Fact]
    public void ThreeHundredAreKeptAndTheOldestGoFirst()
    {
        var learned = LearnedWords.Load(folder.Path);
        for (var i = 0; i < 305; i++) learned.Add("よみ" + i + "。", "語" + i);

        learned.Contains("語4").ShouldBeFalse();
        learned.Contains("語5").ShouldBeTrue();
        learned.Contains("語304").ShouldBeTrue();
    }

    [Fact]
    public void TheyAreStillThereAfterTheKeyboardWasRestarted()
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.Add("きしゃ", "貴社");
        learned.Add("はし", "橋");
        learned.Remove("橋").ShouldBeTrue();
        learned.Remove("橋").ShouldBeFalse();

        var again = LearnedWords.Load(folder.Path);

        again.Contains("貴社").ShouldBeTrue();
        again.Contains("橋").ShouldBeFalse();
    }

    [Fact]
    public void LinesThatAreNotAPairAreSkipped()
    {
        File.WriteAllText(folder.File("learned.tsv"), "きしゃ\t貴社\nbroken\n\tword\nreading\t\nはし\t橋\textra\nあめ\t飴\n");

        var learned = LearnedWords.Load(folder.Path);

        learned.Contains("貴社").ShouldBeTrue();
        learned.Contains("飴").ShouldBeTrue();
        learned.Contains("橋").ShouldBeFalse();
        learned.Contains("word").ShouldBeFalse();
    }

    [Fact]
    public void ClearDeletesTheFileAndTellsTheKeyboard()
    {
        var learned = LearnedWords.Load(folder.Path);
        learned.Add("きしゃ", "貴社");
        var told = 0;
        void OnCleared() => told++;

        LearnedWords.Cleared += OnCleared;
        try
        {
            LearnedWords.Clear(folder.Path);
        }
        finally
        {
            LearnedWords.Cleared -= OnCleared;
        }

        told.ShouldBe(1);
        File.Exists(folder.File("learned.tsv")).ShouldBeFalse();
        LearnedWords.Load(folder.Path).Contains("貴社").ShouldBeFalse();

        // The keyboard then forgets what it holds in memory.
        learned.Forget();
        learned.Contains("貴社").ShouldBeFalse();
    }

    [Fact]
    public void AFileThatCannotBeReadIsReportedAndCostsOnlyTheWords()
    {
        File.WriteAllText(folder.File("learned.tsv"), "きしゃ\t貴社\n");
        var reported = new List<string>();
        CoreLog.Sink = (tag, message) => reported.Add(tag);
        try
        {
            // Somebody else has the file open and shares it with nobody.
            using var held = new FileStream(folder.File("learned.tsv"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var learned = LearnedWords.Load(folder.Path);
            learned.Contains("貴社").ShouldBeFalse();
        }
        finally
        {
            CoreLog.Sink = null;
        }

        reported.ShouldBe(["LearnedWords"]);
    }
}
