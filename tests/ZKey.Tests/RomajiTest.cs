namespace ZKey.Tests;

public class RomajiTest
{
    [Theory]
    [InlineData("kyouha", "きょうは")]
    [InlineData("gakkou", "がっこう")]
    [InlineData("tyotto", "ちょっと")]
    [InlineData("chotto", "ちょっと")]
    [InlineData("shinbun", "しんぶn")]
    [InlineData("sinbunn", "しんぶん")]
    [InlineData("konnnitiha", "こんにちは")]
    [InlineData("kon'ya", "こん'や")]
    [InlineData("ra-men", "らーめn")]
    [InlineData("fairu", "ふぁいる")]
    [InlineData("thi-", "てぃー")]
    [InlineData("xtu", "っ")]
    [InlineData("sou,desu.", "そう、です。")]
    [InlineData("", "")]
    public void ToKana(string keys, string kana)
    {
        Romaji.ToKana(keys).ShouldBe(kana);
    }

    // An n before a consonant is ん; one that may still get its vowel stays a letter, and so
    // does every other letter that made no kana, the way Mozc shows them.
    [Theory]
    [InlineData("kakunin", "かくにn")]
    [InlineData("kakuninn", "かくにん")]
    [InlineData("kantan", "かんたn")]
    [InlineData("n", "n")]
    [InlineData("nn", "ん")]
    [InlineData("ny", "ny")]
    [InlineData("ank", "あんk")]
    [InlineData("tyt", "tyt")]
    [InlineData("kyoq", "きょq")]
    public void ToKanaKeepsTheLettersThatMadeNoKana(string keys, string kana)
    {
        Romaji.ToKana(keys).ShouldBe(kana);
    }

    [Fact]
    public void ToKeysGivesOneSpellingWhenBothAgree()
    {
        var spellings = Romaji.ToKeys("かきくけこ");

        spellings.Length.ShouldBe(1);
        spellings[0].Keys.ShouldBe("kakikukeko");
    }

    [Theory]
    [InlineData("し", "shi", "si")]
    [InlineData("ちゃ", "cha", "tya")]
    [InlineData("つじ", "tsuji", "tuzi")]
    [InlineData("ふじさん", "fujisann", "huzisann")]
    [InlineData("じょうほう", "jouhou", "zyouhou")]
    public void ToKeysGivesHepburnThenKunrei(string kana, string hepburn, string kunrei)
    {
        var spellings = Romaji.ToKeys(kana);

        spellings.Length.ShouldBe(2);
        spellings[0].Keys.ShouldBe(hepburn);
        spellings[1].Keys.ShouldBe(kunrei);
    }

    [Theory]
    [InlineData("がっこう", "gakkou")]
    [InlineData("きって", "kitte")]
    [InlineData("あっ", "axtu")]
    [InlineData("あっあ", "axtua")]
    [InlineData("こんにちは", "konnnitiha")]
    [InlineData("らーめん", "ra-menn")]
    [InlineData("きょq", "kyoq")]
    public void ToKeys(string kana, string keys)
    {
        // The second spelling when there are two: the one without the letters of its own.
        Romaji.ToKeys(kana)[^1].Keys.ShouldBe(keys);
    }

    [Fact]
    public void ToKeysSaysWhereEachSyllableIs()
    {
        // きょ is one syllable of three keys; っ is the first k of the doubled one.
        var spelling = Romaji.ToKeys("きょっか")[0];

        spelling.Keys.ShouldBe("kyokka");
        spelling.Starts.ShouldBe([0, 0, 3, 4]);
        spelling.Ends.ShouldBe([3, 3, 4, 6]);
    }

    [Theory]
    [InlineData("漢字")]
    [InlineData("カタカナ")]
    [InlineData("あ漢")]
    public void ToKeysIsEmptyForWhatHasNoKeys(string text)
    {
        Romaji.ToKeys(text).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("きょうはいいてんきです")]
    [InlineData("わたしのなまえはなかのです")]
    [InlineData("ちょっとてつだってほしい")]
    [InlineData("しゃしんをとっておくります")]
    [InlineData("じゅうぶんにちゅういしてください")]
    [InlineData("ふぁいるをこぴーする")]
    [InlineData("らーめんがたべたい。")]
    public void TypingTheKeysGivesTheKanaBack(string kana)
    {
        var spellings = Romaji.ToKeys(kana);

        spellings.ShouldNotBeEmpty();
        foreach (var spelling in spellings) Romaji.ToKana(spelling.Keys).ShouldBe(kana);
    }
}
