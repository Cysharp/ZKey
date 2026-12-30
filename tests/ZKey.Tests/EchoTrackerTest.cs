namespace ZKey.Tests;

public class EchoTrackerTest
{
    readonly TestClock clock = new();

    [Fact]
    public void TheAnswerToAnEditIsRecognizedOnce()
    {
        var echoes = new EchoTracker(clock);
        echoes.HasPending.ShouldBeFalse();

        echoes.Expect(3, 3);
        echoes.HasPending.ShouldBeTrue();

        echoes.TryConsume(3, 3).ShouldBeTrue();
        echoes.HasPending.ShouldBeFalse();
        echoes.TryConsume(3, 3).ShouldBeFalse();
    }

    [Fact]
    public void AReportOfAnotherShapeIsNotOurs()
    {
        var echoes = new EchoTracker(clock);
        echoes.Expect(3, 3);

        // The user moved the cursor inside the composition; the composition was dropped.
        echoes.TryConsume(3, 1).ShouldBeFalse();
        echoes.TryConsume(EchoTracker.NoComposition, 0).ShouldBeFalse();
        echoes.HasPending.ShouldBeTrue();
    }

    [Fact]
    public void AnAnswerTakesTheSkippedOnesBeforeItAlong()
    {
        var echoes = new EchoTracker(clock);
        echoes.Expect(1, 1);
        echoes.Expect(2, 2);
        echoes.Expect(3, 3);
        echoes.Expect(4, 4);

        // The editor merged the first three edits into one report.
        echoes.TryConsume(3, 3).ShouldBeTrue();
        echoes.TryConsume(1, 1).ShouldBeFalse();
        echoes.TryConsume(2, 2).ShouldBeFalse();
        echoes.TryConsume(4, 4).ShouldBeTrue();
        echoes.HasPending.ShouldBeFalse();
    }

    [Fact]
    public void TheSameShapeTwiceIsAnsweredTwice()
    {
        var echoes = new EchoTracker(clock);
        echoes.Expect(2, 2);
        echoes.Expect(2, 2);

        echoes.TryConsume(2, 2).ShouldBeTrue();
        echoes.TryConsume(2, 2).ShouldBeTrue();
        echoes.TryConsume(2, 2).ShouldBeFalse();
    }

    [Fact]
    public void AnAnswerThatNeverComesIsNotWaitedForForever()
    {
        var echoes = new EchoTracker(clock);
        echoes.Expect(3, 3);

        clock.Advance(TimeSpan.FromMilliseconds(900));
        echoes.HasPending.ShouldBeTrue();

        clock.Advance(TimeSpan.FromMilliseconds(200));
        echoes.HasPending.ShouldBeFalse();
        echoes.TryConsume(3, 3).ShouldBeFalse();
    }

    [Fact]
    public void OnlyTheOldOnesExpire()
    {
        var echoes = new EchoTracker(clock);
        echoes.Expect(1, 1);
        clock.Advance(TimeSpan.FromMilliseconds(800));
        echoes.Expect(2, 2);
        clock.Advance(TimeSpan.FromMilliseconds(400));

        echoes.TryConsume(1, 1).ShouldBeFalse();
        echoes.TryConsume(2, 2).ShouldBeTrue();
    }

    [Fact]
    public void NoMoreThanSixteenAreKept()
    {
        var echoes = new EchoTracker(clock);
        for (var i = 0; i < 17; i++) echoes.Expect(i, i);

        // The oldest made room for the newest.
        echoes.TryConsume(0, 0).ShouldBeFalse();
        echoes.TryConsume(16, 16).ShouldBeTrue();
    }

    [Fact]
    public void ClearForgetsThemAll()
    {
        var echoes = new EchoTracker(clock);
        echoes.Expect(1, 1);
        echoes.Expect(2, 2);

        echoes.Clear();

        echoes.HasPending.ShouldBeFalse();
        echoes.TryConsume(2, 2).ShouldBeFalse();
    }

    [Fact]
    public void WithoutAClockOfItsOwnItUsesTheSystems()
    {
        var echoes = new EchoTracker();
        echoes.Expect(1, 1);

        echoes.TryConsume(1, 1).ShouldBeTrue();
    }
}
