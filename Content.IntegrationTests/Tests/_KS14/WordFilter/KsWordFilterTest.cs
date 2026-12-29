using System;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.WordFilter;
using Content.Shared.Paper;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.WordFilter;

/// <summary>
///     The matching engine: bypasses (spacing, punctuation, leetspeak, look-alike letters) are caught, and only
///         the matched span of the original message is replaced.
/// </summary>
[TestOf(typeof(WordFilterSystem))]
public sealed class KsWordFilterTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: wordFilter
  id: KsTestFilterLatin
  category: Normal
  matcher: (?i)\bz+o+r+b+l+e+\b
  replacement: friend

- type: wordFilter
  id: KsTestFilterCyrillic
  category: Normal
  matcher: (?i)\bщ+у+к+а+р+ь+\b
  replacement: друг

- type: wordFilter
  id: KsTestFilterProhibited
  category: Prohibited
  matcher: (?i)\bq+w+o+p+\b

- type: entity
  id: KsTestWordFilterPaper
  components:
  - type: Paper
";

    private readonly EntProtoId _paperPrototype = "KsTestWordFilterPaper";

    [Test]
    [TestCase("hello zorble!", "hello friend!")]
    [TestCase("Zorble, come here", "Friend, come here")]
    [TestCase("ZORBLE", "FRIEND")]
    [TestCase("z o r b l e is here", "friend is here")]
    [TestCase("z.o.r.b.l.e", "friend")]
    [TestCase("zo-rb_le.", "friend.")]
    [TestCase("z0rbl3 ok", "friend ok")]
    [TestCase("zzoorrbbllee", "friend")]
    [TestCase("zоrblе", "friend")] // Cyrillic о and е
    [TestCase("zo\u200Brble", "friend")] // zero-width space
    [TestCase("zórblé", "friend")]
    [TestCase("ну ты и щукарь", "ну ты и друг")]
    [TestCase("щ у к а р ь", "друг")]
    [TestCase("щykapь", "друг")] // Latin look-alikes
    [TestCase("Привет, как дела.", "Привет, как дела.")]
    [TestCase("zorbles and a zorbleman", "zorbles and a zorbleman")]
    [TestCase("a zor ble", "a zor ble")]
    [TestCase("zorbl e is here", "friend is here")]
    [TestCase("hey zo rble!", "hey friend!")]
    [TestCase("hello 😀", "hello 😀")]
    [TestCase("😀 zorble 😀", "😀 friend 😀")]
    [TestCase("zor😀ble", "friend")]
    [TestCase("𝐳𝐨𝐫𝐛𝐥𝐞, 𝐡𝐞𝐥𝐥𝐨", "friend, 𝐡𝐞𝐥𝐥𝐨")]
    [TestCase("no character \uFFFE", "no character \uFFFE")]
    public async Task FiltersAndKeepsTheRest(string input, string expected)
    {
        await Server.WaitAssertion(() =>
        {
            var message = input;
            var modified = Server.System<WordFilterSystem>().FilterAndReplaceString(ref message, WordFilterCategory.Normal);

            Assert.That(message, Is.EqualTo(expected));
            Assert.That(modified, Is.EqualTo(input != expected));
        });
    }

    /// <remarks>Not a test case: an attribute can't hold half of an emoji, and would pass on U+FFFD instead.</remarks>
    [Test]
    public async Task HalfAnEmojiIsLeftAlone()
    {
        await Server.WaitAssertion(() =>
        {
            foreach (var half in new[] { '\uD83D', '\uDE00' })
            {
                var message = half + " zorble " + half;
                Server.System<WordFilterSystem>().FilterAndReplaceString(ref message, WordFilterCategory.Normal);
                Assert.That(message, Is.EqualTo(half + " friend " + half));
            }
        });
    }

    [Test]
    [TestCase("say q w o p", true)]
    [TestCase("QW0P", true)]
    [TestCase("qwoppy", false)]
    [TestCase("qw op", true)]
    [TestCase("qwo p", true)]
    [TestCase("q wop", true)]
    [TestCase("i said qw op!", true)]
    [TestCase("qw oppy", false)]
    [TestCase("a qwoppy day", false)]
    [TestCase("a good day 😀", false)]
    [TestCase("qwop 😀", true)]
    public async Task Prohibited(string input, bool expected)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<WordFilterSystem>().AnyFilterMatches(input, WordFilterCategory.Prohibited),
                Is.EqualTo(expected));
        });
    }

    [Test]
    [TestOf(typeof(HumanoidCharacterProfile))]
    public async Task ProfileValidationReplacesProhibitedText()
    {
        await Server.WaitAssertion(() =>
        {
            var collection = Server.ResolveDependency<IDependencyCollection>();

            var prohibited = new HumanoidCharacterProfile()
                .WithName("Q W O P Smith")
                .WithFlavorText("i am a qw0p");
            prohibited.EnsureValid(ServerSession!, collection);
            // The replacement is a random name, which can itself be "... Smith", so check the prohibited part is gone
            Assert.That(prohibited.Name, Is.Not.EqualTo("Q W O P Smith"), "a prohibited name must be replaced");
            Assert.That(Server.System<WordFilterSystem>().AnyFilterMatches(prohibited.Name, WordFilterCategory.Prohibited),
                Is.False, "the replacement name must not be prohibited");
            Assert.That(prohibited.FlavorText, Is.Empty, "prohibited flavour text must be cleared");

            var allowed = new HumanoidCharacterProfile()
                .WithName("Qwoppy Smith")
                .WithFlavorText("i am fine");
            allowed.EnsureValid(ServerSession!, collection);
            Assert.That(allowed.Name, Is.EqualTo("Qwoppy Smith"));
            Assert.That(allowed.FlavorText, Is.EqualTo("i am fine"));

            var emoji = new HumanoidCharacterProfile().WithFlavorText("i am fine 😀");
            emoji.EnsureValid(ServerSession!, collection);
            Assert.That(emoji.FlavorText, Is.EqualTo("i am fine 😀"));
        });
    }

    [Test]
    [TestOf(typeof(PaperSystem))]
    public async Task PaperRejectsProhibitedText()
    {
        await Server.WaitAssertion(() =>
        {
            var paperUid = SEntMan.Spawn(_paperPrototype);
            var writerUid = SEntMan.Spawn();
            var paperComponent = SEntMan.GetComponent<PaperComponent>(paperUid);

            SEntMan.EventBus.RaiseLocalEvent(paperUid, new PaperComponent.PaperInputTextMessage("hello there") { Actor = writerUid });
            Assert.That(paperComponent.Content, Is.EqualTo("hello there"));

            SEntMan.EventBus.RaiseLocalEvent(paperUid, new PaperComponent.PaperInputTextMessage("hello q.w.o.p") { Actor = writerUid });
            Assert.That(paperComponent.Content, Is.EqualTo("hello there"), "prohibited text must not be written");
        });
    }

    /// <summary>
    ///     The filter's work grows with the text's length, not its square: a run of punctuation is no slower than words.
    /// </summary>
    [Test]
    public async Task LongPunctuationIsNotSlow()
    {
        await Server.WaitAssertion(() =>
        {
            var wordFilterSystem = Server.System<WordFilterSystem>();
            var words = TimeFilter(wordFilterSystem, string.Concat(Enumerable.Repeat("ab ", 20000)));
            var punctuation = TimeFilter(wordFilterSystem, "a" + new string('.', 60000) + "b");

            // Looking ahead from each full stop makes this hundreds of times slower.
            Assert.That(punctuation, Is.LessThan(words * 10 + TimeSpan.FromSeconds(1)));
        });
    }

    /// <summary>
    ///     No filter in the game takes long over the longest text a player can hand in, whichever letter it repeats.
    /// </summary>
    [Test]
    public async Task LongestInputIsReadQuickly()
    {
        await Server.WaitAssertion(() =>
        {
            var wordFilterSystem = Server.System<WordFilterSystem>();
            foreach (var letter in "abcdefghijklmnopqrstuvwxyzабвгдеёжзийклмнопрстуфхцчшщъыьэюя")
            {
                var elapsed = TimeFilter(wordFilterSystem, new string(letter, WordFilterSystem.MaxInputLength));
                TestContext.Out.WriteLine($"{letter}: {elapsed.TotalMilliseconds:F0} ms");
                Assert.That(elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), $"a text of only '{letter}'");
            }
        });
    }

    private static TimeSpan TimeFilter(WordFilterSystem wordFilterSystem, string text)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Assert.That(wordFilterSystem.AnyFilterMatches(text, WordFilterCategory.Prohibited), Is.False);
        return stopwatch.Elapsed;
    }

    [Test]
    public async Task RejectsTextTooLongToRead()
    {
        await Server.WaitAssertion(() =>
        {
            var wordFilterSystem = Server.System<WordFilterSystem>();
            Assert.That(wordFilterSystem.RejectProhibitedInput(null, new string('a', WordFilterSystem.MaxInputLength)), Is.False);
            Assert.That(wordFilterSystem.RejectProhibitedInput(null, "fine", new string('a', WordFilterSystem.MaxInputLength + 1)), Is.True);
        });
    }
}
