# Third-party notices

AxisCAD itself is licensed under the MIT License; see LICENSE (D-058).

The application icon is original artwork drawn from code by `scripts/make-icon.ps1`; it uses no third-party images or fonts.

The self-contained Windows build redistributes the components below. The full licence texts are in the `licenses` folder, installed next to AxisCAD.exe. Verified 2026-12-17 from package metadata and files in the local NuGet cache, and from licence files downloaded from the upstream repositories at the version tag where one exists.

| Component (files shipped) | Version | Licence | Text in `licenses/` | Source of the text |
|---|---|---|---|---|
| .NET runtime (Microsoft.NETCore.App) | 10.0.16 | MIT, plus bundled third-party notices | dotnet-runtime-10.0.16-LICENSE.txt, dotnet-runtime-10.0.16-THIRD-PARTY-NOTICES.txt | runtime pack microsoft.netcore.app.runtime.win-x64 10.0.16 |
| Windows Desktop runtime (WPF, Microsoft.WindowsDesktop.App) | 10.0.16 | MIT | windowsdesktop-runtime-10.0.16-LICENSE.txt | runtime pack microsoft.windowsdesktop.app.runtime.win-x64 10.0.16 |
| SkiaSharp, SkiaSharp.Views.WPF, SkiaSharp.Views.Desktop.Common, libSkiaSharp.dll (Skia) | 4.159.0 | MIT. Skia and the code bundled with it use the licences in the notices file (BSD-3-Clause and others). | SkiaSharp-4.159.0-LICENSE.txt, SkiaSharp-4.159.0-THIRD-PARTY-NOTICES.txt | packages skiasharp and skiasharp.nativeassets.win32 4.159.0 |
| ACadSharp (DXF reading/writing, D-028) | 3.8.67 | MIT, © 2021 Albert Domenech | ACadSharp-3.8.67-LICENSE.txt | github.com/DomCR/ACadSharp, tag v3.8.67 |
| PdfPig (PDF import, D-042): UglyToad.PdfPig.dll and UglyToad.PdfPig.Core, .DocumentLayoutAnalysis, .Fonts, .Package, .Tokenization and .Tokens | 0.1.16 | Apache-2.0. Includes code derived from PDFBox/FontBox (BSD-style, © 2002-2007 www.pdfbox.org), Adobe font metrics (AFM) for the PDF core 14 fonts, Adobe CMaps (BSD-style, © 1990-2009 Adobe Systems Incorporated), and the Adobe Glyph List and Zapf Dingbats Glyph List (© Adobe Systems Incorporated); their terms are in the licence file. | PdfPig-0.1.16-LICENSE.txt, PdfPig-0.1.16-NOTICES.txt | github.com/UglyToad/PdfPig, tag v0.1.16 (LICENSE and NOTICES.txt) |
| C#/WinRT runtime (WinRT.Runtime.dll, referenced by SkiaSharp.dll) | 2.2.0.48161 | MIT, © Microsoft Corporation | CsWinRT-LICENSE.txt | The shipped file is byte-identical (SHA-256) to lib/net8.0/WinRT.Runtime.dll in Microsoft's MIT-licensed NuGet package Microsoft.Windows.CsWinRT 2.2.0, and the licence text is identical to that package's LICENSE (D-036). |

Not shipped: the Windows SDK .NET projection (Microsoft.Windows.SDK.NET.dll, Windows SDK licence terms). The windows10.0.19041 target framework would copy it next to the app, but nothing in AxisCAD references it, so the build leaves it out (D-036).

Not shipped: OpenTK 4.3.0, OpenTK.GLWpfControl 4.2.3 and GLFW (glfw3.dll). SkiaSharp.Views.WPF depends on them only for its OpenGL control, which AxisCAD does not use (it draws with the CPU control), so the build leaves them out (D-040).

Development-only dependencies (not redistributed):
- xUnit v3 4.0.4 (Apache-2.0).
- Microsoft.Testing.Platform.
- IxMilia.Dxf 0.8.4 (MIT), an independent DXF reader used by tests (D-028).
- PdfPig 0.1.16 is also used by tests: to read the plotter's PDFs back (D-030) and to write test pages for the PDF import (D-042). It ships with the application (table above).

Inno Setup is used only to build the installer. Nothing from it is added to AxisCAD apart from the setup and uninstall programs it generates. The PDF writer that ships is AxisCAD's own code; PdfPig is used only to read PDFs for PDFIMPORT.
