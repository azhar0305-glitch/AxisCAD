# Privacy statement

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

In practice, AxisCAD makes no network connections at all: it has no telemetry, no crash reporting, no update check and no online account. It does not open web pages.

AxisCAD stores these files on your own PC only:

| What | Where |
|---|---|
| Preferences (theme, drafting aids, autosave interval) and the list of recent drawings | `%APPDATA%\AxisCAD\Preferences.json` |
| Plot profiles you save | `%APPDATA%\AxisCAD\PlotProfiles` |
| Autosaved copies of open drawings, for recovery after a crash | `%LOCALAPPDATA%\AxisCAD\Recovery` |
| A local log of errors, to help you report a problem | `%LOCALAPPDATA%\AxisCAD\logs` |

Your drawings stay where you save them, and uninstalling never touches them. When you uninstall from Settings, the uninstaller asks whether to remove the two AxisCAD folders above; a silent uninstall keeps them.

If you send a log or a drawing with a bug report, you choose what to share.
