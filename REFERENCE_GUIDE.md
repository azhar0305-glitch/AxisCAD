# Implementation references and visual direction

Use these as research starting points and verify current published docs, licenses, NuGet metadata and runtime behavior before choosing any version. No third-party artwork or UI should be copied. The links for WPF SDK, SkiaSharp and netDxf were checked while preparing this specification; other links are research entry points for Claude Code, not evidence of a completed integration.

## Technical references

| Topic | Link | Implementation use |
|---|---|---|
| .NET SDK / WPF project properties | https://learn.microsoft.com/en-us/dotnet/core/project-sdk/msbuild-props-desktop | SDK-style Windows target, UseWPF, build configuration. |
| .NET / Windows deployment | https://learn.microsoft.com/en-us/dotnet/core/deploying/ | Self-contained publishing, architecture and runtime settings. |
| WPF development | https://learn.microsoft.com/en-us/dotnet/desktop/wpf/ | MVVM-friendly data binding, input, DPI, UI and printing APIs. |
| SkiaSharp source | https://github.com/mono/SkiaSharp | WPF controls, native assets, disposal and rendering/PDF API. |
| SkiaSharp WPF sample | https://github.com/mono/SkiaSharp/tree/main/samples/Basic/WPF | API usage only; use own app layout and assets. |
| netDxf | https://github.com/haplokuon/netDxf | Archived upstream candidate, MIT license; DXF R2000–R2018 family reported by upstream. Evaluate maintained alternatives. |
| DXF specification | https://help.autodesk.com/ | Search official DXF Reference for group codes, entities, header variables, coordinate conventions and versions; implement from public specifications. |
| Windows printing | https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/printing-overview | PrintTicket, PrintCapabilities, XPS/print path; test driver behavior. |
| NuGet | https://www.nuget.org/ | Verify compatible packages and licenses; pin exact tested versions. |
| Inno Setup | https://jrsoftware.org/isinfo.php | Installer options and redistribution terms. |
| Claude Code | https://code.claude.com/docs/ | Current setup and project instruction behavior. |
| xUnit | https://xunit.net/ | Automated core tests and regression fixtures. |

Potential 3D kernel, graphics renderer and commercial DWG adapter must be separately evaluated with approved licensing. Do not install paid SDKs or include their binaries until approval.

## Original UX reference (not a reproduction)

Conceptual desktop composition:
```text
┌──────────────────────────────────────────────────────────────────────────┐
│ AxisCAD   File   Save   Undo/Redo      [Site Plan •] [Room Plan]          │
├───────────┬────────────────────────────────────────────┬─────────────────┤
│ DRAW      │ LINE  |  Absolute / Relative |  Options    │ INSPECTOR       │
│ Line      ├────────────────────────────────────────────┤ Properties      │
│ Polyline  │                                            │ Type: Line      │
│ Circle    │        Dark neutral model workspace         │ Layer: Walls    │
│ Rectangle │                   +                        │ Color: ByLayer  │
│ MODIFY    │           (crosshair and grid)             ├─────────────────┤
│ Move      │                                            │ LAYERS          │
│ Trim      │                                            │ 0               │
│ Offset    │                                            │ Walls           │
│ Annotate  │                                            │ Dimensions      │
├───────────┴────────────────────────────────────────────┴─────────────────┤
│ Model  |  Layout 1      Command: LINE — Specify next point…              │
│ X: 0  Y: 0     mm    Grid  Snap  Ortho  Polar   OSnap          Zoom 100%  │
└──────────────────────────────────────────────────────────────────────────┘
```
This is a functional schematic, not a prescribed pixel-perfect layout. Use distinct typography, iconography, spacing and tool grouping. WPF controls and keyboard workflows remain accessible.

### Proposed design tokens
Dark background #121820; canvas #10161D; panel #1D2631; border #33414D; primary text #E8EEF4; muted #A4B1BF; accent #27C1B4; selection #67A7FF; warning #F2B35D; error #F16A75. Provide equivalent high-contrast light palette. Normal text must have adequate contrast. Status toggles show text + icon/state, not color alone. Use a standard system UI font and original or redistributable symbols. Keep crosshair color and snap markers configurable. Avoid redundant decorative cards, badges, text or oversized chrome.

### User-owned reference files, if added later
Place authorized drawings, screenshots or UI sketches in references/ with a manifest stating source, license and permitted use. Treat screenshots of commercial software only as workflow inspiration; never recreate exact proprietary visuals. Keep personal property or customer drawings private. For QA, use original sample files (two-bedroom floor plan, equal-area property subdivision and mechanical plate) and independently created DXF fixtures. Do not copy company logos or undocumented sample files from the web.
