<p align="center"><img src="assets/SlicerCleaner.svg" width="100" alt="Print layers and a cleaning brush"></p>
<h1 align="center">Slicer Cleaner</h1>
<p align="center"><strong>Fix slicer problems when a normal uninstall and reinstall is not enough.</strong></p>
<p align="center">A fresh start for your slicer. A safer place for your projects.</p>
<p align="center"><a href="https://github.com/AlphaStudioDE/Slicer-Cleaner/releases">Test installer</a> · <a href="docs/SLICERS.md">Slicer catalog</a> · <a href="docs/SAFETY.md">Model protection</a> · <a href="docs/BUILD.md">Build from source</a></p>

Slicer Cleaner helps remove settings, caches, temporary files and old-version
leftovers that a normal uninstaller can leave behind. When the same broken state
survives a reinstall, a reviewed cleanup can give the slicer a fresh start.
It can also find supported leftovers after the slicer itself has already gone.

**Created by Damian Brokowski ([AlphaStudioDE](https://github.com/AlphaStudioDE)).**
Free to use, modify and redistribute under the
[custom MIT-derived attribution license](LICENSE.txt). Distributed forks must
visibly credit the original project and author. This is not standard MIT.

> **Test release:** this is an unsigned development candidate. Current code has
> passed isolated RAM/GUI tests; fresh native Windows and installer lifecycle
> acceptance remain pending. Historical vendor testing is version-specific.

![Owner-run Snapmaker Orca cleanup result on Windows 11](docs/screenshots/owner-win11-06-result.png)
*Actual owner-run Snapmaker Orca workflow on Windows 11 25H2. The application
reports 11,563 files and 708 empty folders removed, 1,492 model/backup files
secured and 0 issues. Private paths are redacted; the UI counters are unchanged.
[See all six captures and the evidence limits →](docs/REAL-WORLD-TEST.md)*

## Recover your presets before a fresh install

A clean reinstall can cost you months of tuning. RC3 saves recognized presets before cleanup and groups bundled slicer resources separately so your own projects are easier to find.

- **19 slicers** have rules for preparing same-slicer import files where the saved layout permits it. These include ZIP, INI and Cura profiles.
- **15 more** have manual recovery rules for matching original files. Some rely on folder and filename hints.
- Backups start on the Desktop. If writing or verification fails, choose another folder. A failed retry stops cleanup.
- The resource index contains 16,196 signatures. Matching bundled files remain protected.

Read the recovery notes in your backup. Keep originals private. Export database, browser and cloud presets separately. Native import compatibility and installer lifecycle testing remain pending.

**Windows 10/11 x64 test release.** The installer is unsigned. Check its SHA-256 against SHA256SUMS.txt. Both isolated configurations passed 915 RAM scenarios and 15 GUI cases each.

[Profile recovery by slicer](docs/PRESET-RECOVERY-SCOPE.md)

## When it helps

- **A slicer still crashes after reinstalling.** Review and clear supported
  leftover settings/cache that may be carrying the broken state forward.
- **You want a complete reset.** Remove the selected application and reviewed
  non-model data, with a separate final confirmation.
- **Old versions left clutter behind.** Find supported remnants even when the
  original uninstall entry is missing.
- **A forgotten project may exist only in the slicer's folders.** Secure recognized
  model/project/backup files before cleanup. This may preserve an overlooked
  remaining copy; it cannot recover files that are already lost.

## A simple four-step workflow

| Step | What you do |
|---|---|
| **1 · Choose** | Find supported slicers and leftovers, then choose the product. |
| **2 · Review** | Check the locations and file actions. Exclude anything to keep. |
| **3 · Protect** | Leave safeguarding enabled and choose a separate model folder. |
| **4 · Confirm** | Check the summary, explicitly approve, then read the result. |

Next and Back guide the review. They do not perform cleanup. The final action has
its own consent and confirmation. A hue slider lets you choose the interface accent.

## Projects deserve protection

Safeguarding is **enabled by default**. Recognized files are copied into the chosen
safe folder and checked by content hash before eligible originals are relocated.
The policy recognizes **262 model, project, CAD, print-job and backup filename
tokens**, including 3MF, STL, STEP/STP and compound backup names.

MSI/MSIX removal requires additional verified recovery copies for recognized
models and explicitly kept files within discovered scopes. Read-only payload files,
restoration conflicts and restart cases can retain copies in Recovery, with a
path/hash record explaining where the copies are.

**The boundary matters:** recognition follows known filenames and compound names.
Opaque caches, databases and sessions can contain embedded or renamed projects
that are still treated as disposable data. This is not universal content recovery.
Keep an independent backup and read the proposed actions.

[Read the protection rules →](docs/SAFETY.md)

## Slicer coverage

The catalog contains **73 desktop cleanup policies** plus **5 web/informational
entries**. It includes OrcaSlicer, Snapmaker Orca, Bambu Studio, PrusaSlicer,
SuperSlicer, Cura, Creality Print, QIDI products, CHITUBOX, Lychee and many more.
Explicit product aliases and named forks are listed with each policy.

| Coverage group | Entries | Meaning |
|---|---:|---|
| Recorded full vendor tests | **34** | Particular distributions tested on Windows 10/11 using earlier source snapshots. |
| With an asterisk **\*** | **39** | Incomplete validation; scoped rules remain available. |
| Web / informational | **5** | Reference entries with no local Windows cleanup target. |

These numbers do not certify every version or fork. Current-source native
acceptance is separate from the historical vendor results.

**[Complete product and alias list →](docs/SLICERS.md)**

## Real-world Snapmaker Orca workflow

The owner supplied six genuine captures of a manual run on **Windows 11 25H2**.
The Snapmaker Orca version was not recorded. The result above reports recognized
model/backup files secured, which may include bundled samples and vendor files;
it is not a claim that 1,492 personal projects were recovered. Reopening saved
projects has not yet been confirmed, and no physical U1 print test is inferred.

**[Choose → Review → Protect → Confirm → Activity → Result](docs/REAL-WORLD-TEST.md)**

## Simulator screenshots

These are genuine captures of the isolated simulator. Displayed files and removal
results are synthetic RAM fixtures.

![Choose a slicer in the memory-only simulator](docs/screenshots/01-choose-slicer.png)

<details>
<summary><strong>Review exactly what will go</strong></summary>

![Review locations and protected-file actions](docs/screenshots/02-review-locations.png)

</details>

<details>
<summary><strong>Choose where models will be secured</strong></summary>

![Model protection enabled by default](docs/screenshots/03-protect-models.png)

</details>

<details>
<summary><strong>Confirm the final scope</strong></summary>

![Separate final confirmation](docs/screenshots/04-confirm-cleanup.png)

</details>

<details>
<summary><strong>See removal and safeguard results</strong></summary>

![Removed files and secured models in RAM](docs/screenshots/05-simulation-result.png)

</details>

| Violet accent | Amber accent |
|---|---|
| ![Violet](docs/screenshots/06-hue-violet.png) | ![Amber](docs/screenshots/07-hue-amber.png) |

## Try the test release

[Download the Windows test installer](https://github.com/AlphaStudioDE/Slicer-Cleaner/releases/download/v2.6.2-rc3/SlicerCleaner-2.6.2-rc3-test-Setup.exe)
from [Releases](https://github.com/AlphaStudioDE/Slicer-Cleaner/releases).
The package targets 64-bit Windows 10/11 with .NET Framework 4.8 or later.
It requests administrator approval, installs the app, creates a desktop shortcut
and adds Start menu entries for Cleaner, its simulator and uninstall.

Setup does not clean a slicer or automatically launch Cleaner. The actual Cleaner
EXE requests elevation when started. The package is unsigned and offered for
explicit testing, not as a validated stable release. Installer install/start/
upgrade/uninstall acceptance is pending. Verify the published SHA256SUMS.txt.

The included **memory-only simulator** lets you explore the workflow without
accessing real installations or files.

## Local by design

No account or login is required. Cleaner has no application telemetry client;
its own discovery, review, safeguarding and cleanup logic runs locally. Local
reports can contain account names and paths. Windows Installer/custom actions
may have their own source/network requirements. [Privacy details →](docs/PRIVACY.md)

## Build and contribute

This repository contains the source, catalog, original icon, guarded tests and
installer recipe needed to rebuild the project. It contains no private workspace,
VM images, vendor binaries, credentials or personal projects.

```powershell
.\build.ps1 -BuildName local-check-01
```

The build compiles the native candidate and runs only isolated tests.
[Build and verification details →](docs/BUILD.md)

Reports should include the slicer version, Windows version and redacted behavior.
Do not attach personal projects, credentials or unredacted local reports.
[Contribution guide →](CONTRIBUTING.md)

## Credit and license

Original project: **Slicer Cleaner** by **Damian Brokowski (AlphaStudioDE)**.
The [Slicer Cleaner Attribution License 1.0](LICENSE.txt) is MIT-derived and permits
free use, modification and redistribution, including commercial use, subject to
its conditions. It adds mandatory visible attribution for distributed forks and
substantial derivatives. [Required credit placement →](ATTRIBUTION.md)

Third-party components retain their own terms; see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and [NSIS notices](licenses/NSIS.txt).
No vendor or Snapmaker endorsement is claimed.
