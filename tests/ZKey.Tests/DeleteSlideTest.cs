namespace ZKey.Tests;

public class DeleteSlideTest
{
    // What each step of the slide leaves of the text. words is the text cut into words, as
    // the break iterator of the phone would cut it.
    static string[] Left(params string[] words)
    {
        var text = string.Concat(words);
        var breaks = new List<int>();
        var position = 0;
        foreach (var word in words)
        {
            breaks.Add(position);
            position += word.Length;
        }
        breaks.Add(position);
        return [.. DeleteSlide.Stops(text, breaks).Select(count => text[..^count])];
    }

    // The same for a slide over the text after the cursor.
    static string[] LeftAfter(params string[] words)
    {
        var text = string.Concat(words);
        var breaks = new List<int>();
        var position = 0;
        foreach (var word in words)
        {
            breaks.Add(position);
            position += word.Length;
        }
        breaks.Add(position);
        return [.. DeleteSlide.StopsAfter(text, breaks).Select(count => text[count..])];
    }

    [Fact]
    public void EveryStepTakesAWordWithTheBlankBeforeIt()
    {
        Left("See", " ", "you", " ", "Friday", " ", "after", " ", "work")
            .ShouldBe(["See you Friday after work", "See you Friday after", "See you Friday", "See you", "See", ""]);
    }

    [Fact]
    public void BlanksAtTheEndAreAStepOfTheirOwn()
    {
        Left("after", " ", "work", "  ").ShouldBe(["after work  ", "after work", "after", ""]);
        // The full-width blank too.
        Left("今日", "\u3000").ShouldBe(["今日\u3000", "今日", ""]);
    }

    [Fact]
    public void JapaneseGoesWordByWord()
    {
        Left("今日", "は", "いい", "天気", "です", "ね", "。")
            .ShouldBe(["今日はいい天気ですね。", "今日はいい天気ですね", "今日はいい天気です", "今日はいい天気", "今日はいい", "今日は", "今日", ""]);
    }

    [Fact]
    public void ALineBreakIsAWordOfItsOwn()
    {
        Left("one", "\n", "\n", "two").ShouldBe(["one\n\ntwo", "one\n\n", "one\n", "one", ""]);
    }

    [Fact]
    public void PunctuationIsAWordOfItsOwn()
    {
        Left("Hello", ",", " ", "world", "!").ShouldBe(["Hello, world!", "Hello, world", "Hello,", "Hello", ""]);
    }

    [Fact]
    public void TheEndsOfTheTextNeedNotBeAmongTheBreaks()
    {
        DeleteSlide.Stops("after work", [5, 6]).ShouldBe([0, 5, 10]);
        DeleteSlide.Stops("after work", [0, 5, 6, 10]).ShouldBe([0, 5, 10]);
    }

    [Fact]
    public void NothingToDeleteInAnEmptyText()
    {
        DeleteSlide.Stops("", [0]).ShouldBe([0]);
    }

    [Fact]
    public void ABreakInsideACharacterIsNotAStop()
    {
        // The thumbs-up is two UTF-16 units.
        DeleteSlide.Stops("ok\U0001F44D", [0, 2, 3, 4]).ShouldBe([0, 2, 4]);
    }

    [Fact]
    public void ForwardsEveryStepTakesAWordWithTheBlankAfterIt()
    {
        LeftAfter("See", " ", "you", " ", "Friday", "?", "a", "=", "1")
            .ShouldBe(["See you Friday?a=1", "you Friday?a=1", "Friday?a=1", "?a=1", "a=1", "=1", "1", ""]);
    }

    [Fact]
    public void ForwardsBlanksAtTheStartAreAStepOfTheirOwn()
    {
        LeftAfter("  ", "after", " ", "work").ShouldBe(["  after work", "after work", "work", ""]);
        LeftAfter("\u3000", "今日", "は").ShouldBe(["\u3000今日は", "今日は", "は", ""]);
    }

    [Fact]
    public void ForwardsTheEndsOfTheTextNeedNotBeAmongTheBreaks()
    {
        DeleteSlide.StopsAfter("after work", [5, 6]).ShouldBe([0, 6, 10]);
        DeleteSlide.StopsAfter("after work", [0, 5, 6, 10]).ShouldBe([0, 6, 10]);
        DeleteSlide.StopsAfter("", [0]).ShouldBe([0]);
    }

    [Fact]
    public void ForwardsNoStepEndsInsideACharacter()
    {
        // A break in the middle of a surrogate pair is not a place to stop.
        DeleteSlide.StopsAfter("a\U0001F600b", [0, 1, 2, 3, 4]).ShouldBe([0, 1, 3, 4]);
    }
}
