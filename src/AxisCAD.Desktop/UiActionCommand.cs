using AxisCAD.Commands;

namespace AxisCAD.Desktop;

/// <summary>
/// Registry entry for shell operations (NEW, OPEN, SAVE…) so toolbar, keyboard and command line share one
/// dispatch path. The action is posted to the dispatcher so it runs after the engine has finished the command.
/// </summary>
internal sealed class UiActionCommand(string name, Action action) : CadCommand
{
    public override string Name => name;

    public override Prompt Prompt => Prompt.Idle;

    public override void Start()
    {
        Finish();
        System.Windows.Application.Current.Dispatcher.BeginInvoke(action);
    }
}
