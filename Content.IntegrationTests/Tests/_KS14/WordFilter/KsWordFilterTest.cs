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
    [TestCase("qw op", true)]
    [TestCase("qwo p", true)]
    [TestCase("q wop", true)]
    [TestCase("i said qw op!", true)]
    [TestCase("qw oppy", false)]
    [TestCase("a qwoppy day", false)]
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
}
