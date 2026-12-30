namespace ZKey.Tests;

public sealed class ClipHistoryTest : IDisposable
{
    readonly TestFolder folder = new();
    readonly TestClock clock = new();

    public void Dispose() => folder.Dispose();

    ClipHistory Open()
    {
        var history = new ClipHistory(folder.File("clips.bin"), clock);
        history.Load();
        return history;
    }

    // Copies a text "now" and lets a second pass, as copies do not come at the same instant.
    void Copy(ClipHistory history, string text)
    {
        history.Add(text, clock.UnixMilliseconds);
        clock.Advance(TimeSpan.FromSeconds(1));
    }

    static string[] Texts(ClipHistory history) => history.Entries.Select(e => e.Text).ToArray();

    [Fact]
    public void TheNewestIsFirst()
    {
        var history = Open();
        Copy(history, "one");
        Copy(history, "two");
        Copy(history, "three");

        Texts(history).ShouldBe(["three", "two", "one"]);
    }

    [Fact]
    public void ATextCopiedAgainMovesToTheTop()
    {
        var history = Open();
        Copy(history, "one");
        Copy(history, "two");
        Copy(history, "one");

        Texts(history).ShouldBe(["one", "two"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t")]
    public void NothingToSeeIsNotKept(string text)
    {
        var history = Open();
        Copy(history, text);

        history.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void AVeryLongTextIsNotKept()
    {
        var history = Open();
        Copy(history, new string('a', 10000));
        Copy(history, new string('b', 10001));

        Texts(history).ShouldBe([new string('a', 10000)]);
    }

    [Fact]
    public void TwentyAreKept()
    {
        var history = Open();
        for (var i = 1; i <= 25; i++) Copy(history, "text " + i);

        history.Entries.Count.ShouldBe(20);
        history.Entries[0].Text.ShouldBe("text 25");
        history.Entries[^1].Text.ShouldBe("text 6");
    }

    [Fact]
    public void PinnedOnesComeFirstInTheOrderTheyWerePinned()
    {
        var history = Open();
        Copy(history, "one");
        Copy(history, "two");
        Copy(history, "three");

        history.TogglePin(history.Entries.Single(e => e.Text == "two"));
        clock.Advance(TimeSpan.FromSeconds(1));
        history.TogglePin(history.Entries.Single(e => e.Text == "three"));

        Texts(history).ShouldBe(["two", "three", "one"]);
        history.Entries.Select(e => e.Pinned).ShouldBe([true, true, false]);
    }

    [Fact]
    public void PinnedOnesAreNotCounted()
    {
        var history = Open();
        Copy(history, "kept");
        history.TogglePin(history.Entries[0]);
        for (var i = 1; i <= 25; i++) Copy(history, "text " + i);

        history.Entries.Count.ShouldBe(21);
        history.Entries[0].Text.ShouldBe("kept");
    }

    [Fact]
    public void CopyingAPinnedTextAgainChangesNothing()
    {
        var history = Open();
        Copy(history, "kept");
        history.TogglePin(history.Entries[0]);
        Copy(history, "other");
        Copy(history, "kept");

        Texts(history).ShouldBe(["kept", "other"]);
        history.Entries[0].Pinned.ShouldBeTrue();
    }

    [Fact]
    public void AfterADayTheOnesNotPinnedAreGone()
    {
        var history = Open();
        Copy(history, "old");
        Copy(history, "kept");
        history.TogglePin(history.Entries.Single(e => e.Text == "kept"));

        clock.Advance(TimeSpan.FromHours(23));
        Copy(history, "new");
        history.Prune().ShouldBeFalse();
        Texts(history).ShouldBe(["kept", "new", "old"]);

        clock.Advance(TimeSpan.FromHours(2));
        history.Prune().ShouldBeTrue();
        Texts(history).ShouldBe(["kept", "new"]);

        clock.Advance(TimeSpan.FromDays(30));
        history.Prune().ShouldBeTrue();
        Texts(history).ShouldBe(["kept"]);
        history.Prune().ShouldBeFalse();
    }

    [Fact]
    public void UnpinningStartsTheDayOver()
    {
        var history = Open();
        Copy(history, "kept");
        history.TogglePin(history.Entries[0]);
        clock.Advance(TimeSpan.FromDays(30));

        history.TogglePin(history.Entries[0]);
        history.Prune().ShouldBeFalse();
        Texts(history).ShouldBe(["kept"]);

        clock.Advance(TimeSpan.FromHours(25));
        history.Prune().ShouldBeTrue();
        history.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void RemoveAndClear()
    {
        var history = Open();
        Copy(history, "one");
        Copy(history, "two");
        Copy(history, "three");
        history.TogglePin(history.Entries.Single(e => e.Text == "two"));

        history.Remove(history.Entries.Single(e => e.Text == "three"));
        Texts(history).ShouldBe(["two", "one"]);

        history.ClearUnpinned();
        Texts(history).ShouldBe(["two"]);
    }

    [Fact]
    public void ItIsAllThereAfterTheKeyboardWasRestarted()
    {
        var history = Open();
        Copy(history, "one");
        Copy(history, "二つ目\nの行");
        Copy(history, "three");
        history.TogglePin(history.Entries.Single(e => e.Text == "one"));
        history.Remove(history.Entries.Single(e => e.Text == "three"));

        var again = Open();

        Texts(again).ShouldBe(["one", "二つ目\nの行"]);
        again.Entries[0].Pinned.ShouldBeTrue();
        again.Entries[1].Pinned.ShouldBeFalse();
        again.Entries[1].Time.ShouldBe(history.Entries[1].Time);
    }

    [Fact]
    public void WhatExpiredWhileTheKeyboardWasGoneIsNotLoaded()
    {
        var history = Open();
        Copy(history, "old");

        clock.Advance(TimeSpan.FromHours(25));

        Open().Entries.ShouldBeEmpty();
    }

    [Fact]
    public void WithoutAFileItIsEmpty()
    {
        Open().Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(new byte[0])]
    // Another version of the format.
    [InlineData(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0 })]
    // One entry announced, cut off in the middle of it.
    [InlineData(new byte[] { 1, 0, 0, 0, 1, 0, 0, 0, 0, 1, 2 })]
    // A count that is not one.
    [InlineData(new byte[] { 1, 0, 0, 0, 255, 255, 255, 255 })]
    [InlineData(new byte[] { 1, 0, 0, 0, 255, 255, 255, 127, 0 })]
    public void ADamagedFileOnlyCostsTheHistory(byte[] content)
    {
        File.WriteAllBytes(folder.File("clips.bin"), content);

        var history = Open();
        history.Entries.ShouldBeEmpty();

        // And the next copy writes a good one.
        Copy(history, "one");
        Texts(Open()).ShouldBe(["one"]);
    }
}
