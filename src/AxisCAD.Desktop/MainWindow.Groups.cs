using AxisCAD.Commands;
using AxisCAD.Model;

namespace AxisCAD.Desktop;

public partial class MainWindow
{
    /// <summary>Picking an object in a group picks the whole group (D-066); OPTIONS or Ctrl+Shift+A changes it.</summary>
    private bool _selectGroups = true;

    /// <summary>The picked objects and, when group selection is on, the other selectable members of their groups in this space.</summary>
    private IReadOnlyList<EntityId> WithGroups(DrawingState state, IReadOnlyCollection<EntityId> ids)
    {
        if (!_selectGroups || state.Groups.IsEmpty)
        {
            return [.. ids];
        }

        var expanded = Grouping.Expand(state, ids);
        if (expanded.Count == ids.Count)
        {
            return expanded;
        }

        var space = state.ActiveOrder.ToHashSet();
        return [.. expanded.Where(id => space.Contains(id) && SelectionSet.IsSelectable(state, state.Entities[id]))];
    }

    private void ToggleGroupSelection()
    {
        _selectGroups = !_selectGroups;
        SavePreferences();
        SetStatus(_selectGroups ? "Group selection on: picking an object in a group picks the whole group." : "Group selection off: objects in groups are picked one at a time.");
    }
}
