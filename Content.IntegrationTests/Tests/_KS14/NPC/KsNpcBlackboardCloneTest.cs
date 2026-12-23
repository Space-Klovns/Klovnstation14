using System.Linq;
using Content.Server.NPC;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     <see cref="NPCBlackboard.ShallowClone"/> shares its dictionary until a write, so no write may be seen by another.
/// </summary>
[TestFixture]
public sealed class KsNpcBlackboardCloneTest
{
    private static string Contents(NPCBlackboard blackboard)
    {
        return string.Join(", ", blackboard.Select(pair => $"{pair.Key}={pair.Value}"));
    }

    private static NPCBlackboard Filled()
    {
        var blackboard = new NPCBlackboard();
        blackboard.SetValue("a", 1);
        blackboard.SetValue("b", 2);
        return blackboard;
    }

    [Test]
    public void TestWritesStayOnTheirSide()
    {
        var original = Filled();
        var clone = original.ShallowClone();
        var cloneOfClone = clone.ShallowClone();
        Assert.That(Contents(clone), Is.EqualTo("a=1, b=2"));

        clone.SetValue("a", 3);
        Assert.That(Contents(original), Is.EqualTo("a=1, b=2"), "a write to a clone reached the original");
        Assert.That(Contents(cloneOfClone), Is.EqualTo("a=1, b=2"), "a write to a clone reached its clone");

        original.Remove<int>("b");
        Assert.That(Contents(clone), Is.EqualTo("a=3, b=2"), "a removal from the original reached a clone");
        Assert.That(Contents(cloneOfClone), Is.EqualTo("a=1, b=2"));

        cloneOfClone.Clear();
        Assert.That(Contents(original), Is.EqualTo("a=1"));
        Assert.That(Contents(clone), Is.EqualTo("a=3, b=2"), "clearing a clone reached another");
        Assert.That(Contents(cloneOfClone), Is.Empty);
    }

    [Test]
    public void TestWritesToTheOriginalAfterCloning()
    {
        var original = Filled();
        var clone = original.ShallowClone();

        original.SetValue("c", 4);
        Assert.That(Contents(clone), Is.EqualTo("a=1, b=2"), "a write to the original reached a clone");

        var second = original.ShallowClone();
        original.Clear();
        Assert.That(Contents(second), Is.EqualTo("a=1, b=2, c=4"), "clearing the original reached a clone");
        Assert.That(clone.Remove<int>("missing"), Is.False);
    }

    /// <summary>
    ///     A clone of a blackboard that was not to be written is writable.
    /// </summary>
    [Test]
    public void TestCloneIsWritable()
    {
        var original = Filled();
        original.ReadOnly = true;

        var clone = original.ShallowClone();

        Assert.That(clone.ReadOnly, Is.False);
    }
}
