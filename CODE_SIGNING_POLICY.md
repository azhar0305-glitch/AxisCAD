# Code signing policy

AxisCAD has applied for free code signing for open source projects from [SignPath.io](https://signpath.io), with a certificate by [SignPath Foundation](https://signpath.org). Until that is approved, releases are **unsigned**, and Windows may warn when you run the installer. This page will say "Free code signing provided by SignPath.io, certificate by SignPath Foundation" once signing is in place.

## What is signed

Only files built from this repository's source code by its automated build (GitHub Actions, `.github/workflows/release.yml`) are submitted for signing:

- `AxisCAD.exe` and the AxisCAD libraries (`AxisCAD.*.dll`)
- the installer, `AxisCAD-<version>-win-x64-setup.exe`

Third-party libraries included in the packages (listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)) are open source and are shipped as their publishers released them; AxisCAD does not sign them as its own.

## Team roles

| Role | Who |
|---|---|
| Authors (committers) | [azhar0305-glitch](https://github.com/azhar0305-glitch), maintainer |
| Reviewers | [azhar0305-glitch](https://github.com/azhar0305-glitch), maintainer |
| Approvers (each release is approved by hand before it is signed) | [azhar0305-glitch](https://github.com/azhar0305-glitch), maintainer |

AxisCAD currently has one maintainer, who holds all three roles. Every change from someone outside the team is reviewed before it is merged. Team members use multi-factor authentication for GitHub and SignPath.

## Privacy

See [PRIVACY.md](PRIVACY.md): this program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.
