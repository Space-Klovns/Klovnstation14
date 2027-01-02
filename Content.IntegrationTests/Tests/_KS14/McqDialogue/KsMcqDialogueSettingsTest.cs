#nullable enable
using System;
using System.Reflection;
using Content.Shared._KS14.McqDialogue;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.McqDialogue;

[TestFixture]
[TestOf(typeof(McqDialogueSettings))]
public sealed class KsMcqDialogueSettingsTest
{
    [Test]
    public void AskingAnotherPromptKeepsEveryOtherSetting()
    {
        var fields = typeof(McqDialogueSettings).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var untouched = new McqDialogueSettings();
        var original = new McqDialogueSettings();

        // Every field is set to something a new instance doesn't have, fields added later included.
        foreach (var field in fields)
        {
            var type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            field.SetValue(original, type == typeof(bool) ? true : Activator.CreateInstance(type));
            Assert.That(field.GetValue(original), Is.Not.EqualTo(field.GetValue(untouched)),
                $"precondition: this test needs a value for {field.Name} that differs from its default");
        }

        LocId prompt = "ks-mcqdialogue-default-prompt";
        var copy = original.WithPrompt(prompt);

        Assert.Multiple(() =>
        {
            Assert.That(copy.Prompt, Is.EqualTo(prompt));
            foreach (var field in fields)
            {
                if (field.Name != nameof(McqDialogueSettings.Prompt))
                    Assert.That(field.GetValue(copy), Is.EqualTo(field.GetValue(original)), $"{field.Name} was dropped");
            }
        });
    }
}
