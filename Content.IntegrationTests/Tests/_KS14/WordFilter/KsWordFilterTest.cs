using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.WordFilter;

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
";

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

    [Test]
    [TestCase("say q w o p", true)]
    [TestCase("QW0P", true)]
    [TestCase("qwoppy", false)]
    public async Task Prohibited(string input, bool expected)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<WordFilterSystem>().AnyFilterMatches(input, WordFilterCategory.Prohibited),
                Is.EqualTo(expected));
        });
    }
}
