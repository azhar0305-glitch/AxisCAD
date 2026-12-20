# Master development prompt for Claude Code

Act as a principal CAD software engineer, computational geometry specialist, WPF desktop UX architect, and test/release engineer. Build **AxisCAD**, a native offline-first Windows 2D computer-aided design application. It should serve architects, survey drafting users, builders, engineers and general drafting users. Provide familiar precision drafting workflows and keyboard aliases while creating an original visual identity, toolbar arrangement, icons and source code. Do not clone Autodesk artwork, UI pixel-for-pixel, proprietary files, code or documentation.

## Required stack and scope

- C# with .NET 10; WPF desktop app targeting net10.0-windows; Windows x64 primary release.
- SkiaSharp and SkiaSharp.Views.WPF for the drawing canvas; start with the CPU SKElement path, optimize from measured performance. WPF/MVVM for shell and panels; simple DI, command dispatch and structured local logs.
- Double-precision CAD geometry and a separate unit-testable geometry engine. Native project format with schema versioning, and interoperable DXF import/export via an isolated adapter. Evaluate netDxf (archived upstream) and maintained alternatives, including license, .NET 10 compatibility, feature coverage and round-trip tests. Do not bind the model to a third-party DXF library.
- Local files only; no web server, authentication, cloud dependency or database unless a verified later need exists. No proprietary DWG claims; add only after approval and licensing review.
- xUnit unit/integration tests; Windows build and smoke-test workflow; a self-contained win-x64 publish directory and Inno Setup installer.
- Preserve the path to 3D without implementing a solid modeller in the initial release.

## Read first

Read CLAUDE.md, PROJECT_REQUIREMENTS.md, REFERENCE_GUIDE.md and all files in docs/. Inspect the current directory, Git status and existing code before changing anything. Treat this pack as a requirements baseline. If code already exists, preserve it and propose incremental changes. Record any conflict or dependency decision in docs/DECISIONS.md; do not silently weaken tests or scope. Treat visual references as inspiration only, not assets to copy.

## Deliver actual implementations, not mockups

Develop in tested vertical slices according to docs/ROADMAP.md. Begin with Milestone 0. Verify the installed SDK, local Windows tooling, NuGet package availability/compatibility and licenses. Create the solution, projects, shared test fixtures and build workflow. Implement Milestone 1 only after its gate passes; do not claim that Windows UI ran if working on a non-Windows environment.

1. Create working canvas with pan, zoom, zoom extents, mouse crosshair, adaptive grid, coordinate readout, DPI-aware world/view transform, selection, snapping and document history.
2. Create a shared command engine. Toolbar buttons, keyboard aliases and command line must dispatch the same operations. Build LINE, PLINE, CIRCLE, ARC, RECTANG, POINT, then editing tools in milestone order. All geometry stored in model units, never pixels.
3. Add layer controls, selection properties, text, dimensions, hatch, blocks and editing. Implement live previews without mutating committed geometry. Escape cancels current command and never leaves orphan changes.
4. Add native save/open, recovery and DXF import/export. Explicitly report unsupported entities, data loss and conversion warnings. Include a small interoperable sample set and test round trips.
5. Add paper layouts, viewport scale, plot preview, vector PDF and print to Windows printers, with monochrome/color pen settings and measured output accuracy.
6. Complete accessibility, keyboard shortcuts, performance, error handling, installer, user guide, third-party notices and sample drawings; prepare a release candidate only after quality gates pass.
7. Document optional 3D expansion as a separate phase, including modeling kernel and licensing evaluation, unchanged 2D regression suite, view/camera abstractions and format strategy.

## Interface direction

Design an original professional dark-neutral CAD workspace. Use a slim top document/actions row, a left tool rail with labeled tool groups and contextual horizontal tool settings, a large central canvas, a collapsible right inspector with Layers and Properties, an integrated bottom command console and a compact status bar. Provide light/dark themes, clear selected states, tooltips, icons created or licensed for this app, model/layout tabs and document tabs. Avoid copying proprietary branding, ribbon composition, visual assets or exact arrangements. Use WPF controls for editable, accessible interface components, not an entirely painted shell.

## Engineering rules

- Separate Geometry, Model, Commands, IO, Rendering and Desktop UI. Never reference WPF/Skia from Geometry or Model. Use dependency direction and interfaces in docs/ARCHITECTURE.md.
- Use atomic command transactions with undo/redo; one user action equals one history entry; preserve stable identifiers, layer references and selection consistency.
- Implement deterministic tolerance policy, robust intersections, coordinate parsing and grip/snap behavior. Reject invalid/non-finite coordinates and degeneracies with useful messages.
- Do not fabricate API names or guess NuGet versions. Confirm official docs/package metadata and pin compatible versions. Lock restores, log dependency decisions and preserve license notices. Use only licensed or original code/assets.
- Write automated tests before or alongside every CAD algorithm. Include numerical expectations with units, degeneracies, invalid inputs, cancellation, undo/redo, DXF and plot scale. Build and run tests after each slice; keep the solution runnable.
- Use original fixture drawings and generated geometry, including a two-bedroom plan and equal-area land subdivision in metric/imperial units.
- Never silently drop unsupported file entities; don't overwrite the original imported document by default. Validate untrusted files and report issues. No network telemetry in the default configuration.
- Do not use placeholders masquerading as enabled functions. Hide or clearly disable deferred tools with a reason. Never claim testing or release readiness that was not verified.

## Required workflow and output at every milestone

Before coding: summarize what already exists, the intended changes, the acceptance criteria, and risks. Make the smallest complete slice. Run build and tests; show exact commands, actual results, unresolved issues and next milestone. Update docs/PROGRESS.md and docs/DECISIONS.md with completed criteria, test evidence, dependency choices and known limitations. Commit only if I request commits; never discard unrelated work or push without instruction. Pause for decisions that alter scope, depend on commercial licensing, or require external credentials. Otherwise keep implementing the agreed milestone.

Initial action: inspect environment and files, provide a brief implementation plan for Milestone 0, create the solution scaffold and test baseline, and verify what you can on the available machine. Do not attempt to implement all phases in one response.
