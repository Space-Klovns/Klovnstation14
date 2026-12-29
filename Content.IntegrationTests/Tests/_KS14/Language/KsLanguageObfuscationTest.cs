#nullable enable
using System.Collections.Generic;
using Content.Shared._KS14.Language;

namespace Content.IntegrationTests.Tests._KS14.Language;

/// <summary>
///     How a language scrambles what someone does not understand. The methods are plain objects, so this needs no server.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSyllableObfuscation))]
public sealed class KsLanguageObfuscationTest
{
    [Test]
    public void SyllableObfuscationDeterministicAndShapePreserving()
    {
        var method = new KsSyllableObfuscation
        {
            Syllables = new() { "ka", "ri", "zek", "tal" },
            MinSyllables = 1,
            MaxSyllables = 3,
        };

        var first = method.Obfuscate("Help me, the Bomb is armed!", 7, 13);
        var second = method.Obfuscate("Help me, the Bomb is armed!", 7, 13);

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.EqualTo(first), "same message, round and language must scramble identically");
            Assert.That(first, Does.Contain(", "), "punctuation and whitespace must survive verbatim");
            Assert.That(first, Does.EndWith("!"));
            Assert.That(char.IsUpper(first[0]), "a capitalized word must keep a leading capital");
            Assert.That(first, Does.Not.Contain("Help"), "no clear word may survive");
            Assert.That(first, Does.Not.Contain("Bomb"));
        });

        var wordA = method.Obfuscate("bomb", 7, 13);
        var wordB = method.Obfuscate("bomb bomb", 7, 13);
        Assert.That(wordB, Is.EqualTo(wordA + " " + wordA), "word scramble must be position-independent");
    }

    [Test]
    public void SyllableObfuscationVariesByRoundAndLanguage()
    {
        var method = new KsSyllableObfuscation
        {
            Syllables = new() { "ka", "ri", "zek", "tal", "mor", "dun", "vex", "sol" },
            MinSyllables = 2,
            MaxSyllables = 4,
        };

        var baseline = method.Obfuscate("the quick brown fox jumps over the lazy dog", 1, 13);
        var nextRound = method.Obfuscate("the quick brown fox jumps over the lazy dog", 2, 13);
        var otherLanguage = method.Obfuscate("the quick brown fox jumps over the lazy dog", 1, 14);

        Assert.Multiple(() =>
        {
            Assert.That(nextRound, Is.Not.EqualTo(baseline), "a new round must re-roll the scramble");
            Assert.That(otherLanguage, Is.Not.EqualTo(baseline), "different languages must scramble the same word differently");
        });
    }

    [Test]
    public void ElasticLexemeObfuscationMatchesWordLengths()
    {
        var method = new KsElasticLexemeObfuscation
        {
            Lexemes = new() { new KsElasticLexeme { Prefix = "h", Stretch = "o", Suffix = "nk" } },
        };

        // A single lexeme makes the transform purely structural, so exact-string asserts hold.
        var scrambled = method.Obfuscate("Meet me in maintenance near the bar at nine, the captain suspects nothing.", 7, 13);
        Assert.That(scrambled, Is.EqualTo("Honk ho ho hoooooooonk honk hon hon ho honk, hon hoooonk hooooonk hoooonk."));

        Assert.Multiple(() =>
        {
            Assert.That(method.Obfuscate("HELP ME", 7, 13), Is.EqualTo("HONK HO"), "all-caps shouting must survive");
            Assert.That(method.Obfuscate("bomb bomb", 7, 13), Is.EqualTo(method.Obfuscate("bomb", 7, 13) + " " + method.Obfuscate("bomb", 7, 13)),
                "word scramble must be position-independent");
        });
    }

    [Test]
    public void ElasticLexemeObfuscationClampsStretchAndRerollsLexeme()
    {
        var method = new KsElasticLexemeObfuscation
        {
            Lexemes = new()
            {
                new KsElasticLexeme { Prefix = "h", Stretch = "o", Suffix = "nk" },
                new KsElasticLexeme { Prefix = "bw", Stretch = "a", Suffix = "p" },
            },
            MaxStretch = 4,
        };

        var longWord = method.Obfuscate("Kolossalifragilistisch", 7, 13);
        Assert.That(longWord, Has.Length.EqualTo(7), "stretch must clamp at MaxStretch plus prefix and suffix");

        var single = method.Obfuscate("maintenance", 7, 13);
        Assert.That(method.Obfuscate("maintenance maintenance", 7, 13), Is.EqualTo(single + " " + single),
            "the lexeme pick must be word-stable, not positional");

        // The lexeme pick is keyed on (word, round, language); across many rounds it must vary.
        var outputs = new HashSet<string>();
        for (var round = 0; round < 32; round++)
            outputs.Add(method.Obfuscate("maintenance", round, 13));

        Assert.That(outputs, Has.Count.GreaterThan(1), "a new round must be able to re-roll the lexeme pick");

        var zeroCap = new KsElasticLexemeObfuscation
        {
            Lexemes = new() { new KsElasticLexeme { Stretch = "o" } },
            MaxStretch = 0,
        };
        Assert.That(zeroCap.Obfuscate("bomb", 7, 13), Is.EqualTo("o"),
            "the cap must never cut below one full stretch segment");
    }

    [Test]
    public void WordObfuscationScramblesLookalikeAlphabets()
    {
        var method = new KsSyllableObfuscation
        {
            Syllables = new() { "ka", "ri" },
        };

        Assert.Multiple(() =>
        {
            Assert.That(method.Obfuscate("the 𝐛𝐨𝐦𝐛 is armed", 7, 13), Does.Not.Contain("𝐛𝐨𝐦𝐛"),
                "mathematical-alphabet lookalikes must never pass through clear");
            Assert.That(method.Obfuscate("ⓑⓞⓜⓑ", 7, 13), Does.Not.Contain("ⓑⓞⓜⓑ"),
                "circled-letter lookalikes must never pass through clear");
            Assert.That(method.Obfuscate("hello, world!", 7, 13), Does.Contain(", "),
                "real punctuation must still survive verbatim");
            Assert.That(method.Obfuscate("hello, world!", 7, 13), Does.EndWith("!"));
        });
    }
}
