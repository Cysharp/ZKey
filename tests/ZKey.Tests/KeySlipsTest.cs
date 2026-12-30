namespace ZKey.Tests;

public class KeySlipsTest
{
    static string[] Edits(string keys) => KeySlips.Edits(keys, 0, keys.Length).ToArray();

    // A single key has nothing to insert next to and nothing to swap with: what comes back
    // with one letter are the keys next to it.
    static string Neighbours(char key) => string.Concat(Edits(key.ToString()).Where(e => e.Length == 1).Order());

    [Theory]
    // The row of A is set in by half a key: A sits below Q and W.
    [InlineData('a', "qsw")]
    [InlineData('g', "fhtvy")]
    [InlineData('p', "lo")]
    // Z sits right below S on this keyboard, not below A.
    [InlineData('z', "sx")]
    [InlineData('s', "adewz")]
    [InlineData('m', "kn")]
    public void TheNeighboursAreTheKeysAFingerCanHitInstead(char key, string neighbours)
    {
        Neighbours(key).ShouldBe(neighbours);
    }

    [Fact]
    public void ANeighbouringKeyHitInstead()
    {
        Edits("kyiu").ShouldContain("kyou");
    }

    [Fact]
    public void AKeyThatDidNotRegister()
    {
        Edits("tytto").ShouldContain("tyotto");
        // At the very end too.
        Edits("kyo").ShouldContain("kyou");
    }

    [Fact]
    public void AKeyHitTwiceOrBrushedInPassing()
    {
        Edits("kyoou").ShouldContain("kyou");
        Edits("kyopu").ShouldContain("kyou");
    }

    [Fact]
    public void TwoKeysInTheWrongOrder()
    {
        Edits("kyuo").ShouldContain("kyou");
    }

    [Fact]
    public void WhatWasTypedIsNotAmongThem()
    {
        foreach (var keys in new[] { "kyou", "gakkou", "aa", "n" }) Edits(keys).ShouldNotContain(keys);
    }

    [Fact]
    public void OnlyTheGivenPartIsReconsidered()
    {
        // The slip is somewhere in the last two keys: the first three stay, except that the
        // key before the part may have changed places with the first one of it.
        foreach (var edited in KeySlips.Edits("kyouha", 4, 6))
        {
            if (edited == "kyohua") continue;
            edited.ShouldStartWith("kyou");
        }
    }

    [Fact]
    public void AnEmptyPartOnlyHasAKeyAddedThere()
    {
        var edits = KeySlips.Edits("ka", 2, 2).ToArray();

        edits.ShouldAllBe(e => e.Length == 3 && e.StartsWith("ka"));
        edits.ShouldContain("kan");
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("きょうは", 0)]
    [InlineData("あいうえおかき", 0)]
    // The last seven characters.
    [InlineData("あいうえおかきく", 1)]
    [InlineData("きょうはいいてんきです", 4)]
    public void TheWindowIsTheEndOfTheReading(string reading, int start)
    {
        KeySlips.WindowStart(reading).ShouldBe(start);
    }

    [Theory]
    // Not between き and ょ.
    [InlineData("あいきょうはいいてん", 2)]
    // Not after っ, whose keys are those of what follows.
    [InlineData("あいっかきくけこさし", 2)]
    // Not at ん or ー, which belong to what is before them.
    [InlineData("あいかんきくけこさし", 2)]
    [InlineData("あいらーめきくけこさ", 2)]
    // Not next to a letter that made no kana.
    [InlineData("あいうkえおかきくけ", 2)]
    public void TheWindowDoesNotBeginInsideASyllable(string reading, int start)
    {
        KeySlips.WindowStart(reading).ShouldBe(start);
    }
}
