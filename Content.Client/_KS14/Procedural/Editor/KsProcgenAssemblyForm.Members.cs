using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenAssemblyForm
{
    private void AddMember(CoreRow core, KsProcgenThemeAssemblyMemberValues values, bool expanded = false)
    {
        KsProcgenAssemblyDetailRow<KsProcgenThemeAssemblyMemberValues> row = null!;
        row = new(values, value => value.Copy(), value => value.Id, "member", _detailSelection,
            (value, raw) => CreateMemberDetail(value, raw, () =>
            {
                core.ReadMembers.Remove(row.Read); core.Members.RemoveChild(row); Notify();
            }));
        core.ReadMembers.Add(row.Read); core.Members.AddChild(row);
        if (expanded) row.Expand();
    }

    private KsProcgenAssemblyDetailSession<KsProcgenThemeAssemblyMemberValues> CreateMemberDetail(
        KsProcgenThemeAssemblyMemberValues values, IReadOnlyDictionary<string, string> raw, Action removeRow)
    {
        var root = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 3 };
        var id = TextField(root, "member-id", values.Id);
        var entity = new KsProcgenEntityPicker { Text = values.Entity };
        _trackPicker(entity); Field(root, "entity", entity); entity.Changed += Notify;
        var useBinding = Flag(root, "use-binding", values.UseBinding);
        var binding = TextField(root, "binding", values.Binding);
        var minimum = NumberField(root, "minimum", values.Minimum, raw);
        var maximum = NumberField(root, "maximum", values.Maximum, raw);
        var role = Choice(root, "role", values.Role);
        var movement = Choice(root, "movement", values.Movement);
        var footprint = TextField(root, "footprint", values.Footprint);
        var turns = TextField(root, "turns", values.Turns);
        var rotation = Choice(root, "rotation", values.Rotation);
        var localTurn = NumberField(root, "local-turn", values.LocalTurn, raw);
        var approach = Flag(root, "requires-approach", values.RequiresApproach);
        var landing = TextField(root, "landing", values.Landing);
        KsProcgenThemeAssemblyMemberValues Read() => new()
        {
            Id = id.Text, Entity = entity.Text, UseBinding = useBinding.Pressed, Binding = binding.Text,
            Minimum = Integer(minimum), Maximum = Integer(maximum), Role = Selected<KsProcgenEntityRole>(role),
            Movement = Selected<KsProcgenMovementClass>(movement), Footprint = footprint.Text, Turns = turns.Text,
            Rotation = Selected<KsProcgenMemberRotation>(rotation), LocalTurn = Integer(localTurn),
            RequiresApproach = approach.Pressed, Landing = landing.Text,
        };
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-assembly-remove-member") };
        root.AddChild(remove);
        remove.OnPressed += _ => removeRow();
        return new(root, Read, () => new(StringComparer.Ordinal)
        {
            ["minimum"] = minimum.Text, ["maximum"] = maximum.Text, ["local-turn"] = localTurn.Text,
        });
    }

    private void AddRelation(CoreRow core, KsProcgenThemeAssemblyRelationValues values, bool expanded = false)
    {
        KsProcgenAssemblyDetailRow<KsProcgenThemeAssemblyRelationValues> row = null!;
        row = new(values, value => value.Copy(), value => value.Id, "relation", _detailSelection,
            (value, raw) => CreateRelationDetail(value, raw, () =>
            {
                core.ReadRelations.Remove(row.Read); core.Relations.RemoveChild(row); Notify();
            }));
        core.ReadRelations.Add(row.Read); core.Relations.AddChild(row);
        if (expanded) row.Expand();
    }

    private KsProcgenAssemblyDetailSession<KsProcgenThemeAssemblyRelationValues> CreateRelationDetail(
        KsProcgenThemeAssemblyRelationValues values, IReadOnlyDictionary<string, string> raw, Action removeRow)
    {
        var root = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 3 };
        var id = TextField(root, "relation-id", values.Id);
        var subject = TextField(root, "subject", values.Subject);
        var kind = Choice(root, "relation-kind", values.Kind);
        var target = TextField(root, "target", values.Target);
        var severity = Choice(root, "severity", values.Severity);
        var minimum = NumberField(root, "distance-min", values.MinimumDistance, raw);
        var maximum = NumberField(root, "distance-max", values.MaximumDistance, raw);
        var slot = TextField(root, "slot", values.Slot);
        var container = TextField(root, "container", values.Container);
        var approach = Choice(root, "approach-policy", values.Approach);
        KsProcgenThemeAssemblyRelationValues Read() => new()
        {
            Id = id.Text, Subject = subject.Text, Kind = Selected<KsProcgenRelationKind>(kind), Target = target.Text,
            Severity = Selected<KsProcgenRelationSeverity>(severity), MinimumDistance = Integer(minimum), MaximumDistance = Integer(maximum),
            Slot = slot.Text, Container = container.Text, Approach = Selected<KsProcgenApproachPolicy>(approach),
        };
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-assembly-remove-relation") };
        root.AddChild(remove);
        remove.OnPressed += _ => removeRow();
        return new(root, Read, () => new(StringComparer.Ordinal)
        {
            ["distance-min"] = minimum.Text, ["distance-max"] = maximum.Text,
        });
    }
}
