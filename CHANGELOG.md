# Changes

## 2.6.2 RC3

### Recover your presets before a fresh install

A clean reinstall can cost you months of tuning. RC3 saves recognized presets before cleanup and groups bundled slicer resources separately so your own projects are easier to find.

- **19 slicers** have rules for preparing same-slicer import files where the saved layout permits it. These include ZIP, INI and Cura profiles.
- **15 more** have manual recovery rules for matching original files. Some rely on folder and filename hints.
- Backups start on the Desktop. If writing or verification fails, choose another folder. A failed retry stops cleanup.
- The resource index contains 16,196 signatures. Matching bundled files remain protected.

Read the recovery notes in your backup. Keep originals private. Export database, browser and cloud presets separately. Native import compatibility and installer lifecycle testing remain pending.

**Windows 10/11 x64 test release.** The installer is unsigned. Check its SHA-256 against SHA256SUMS.txt. Both isolated configurations passed 915 RAM scenarios and 15 GUI cases each.

## 2.6.2 RC2 - utility filtering and Cleaner storage protection

- Exclude slicer cleaner, cleanup and uninstaller utilities from unknown-slicer
  discovery, while retaining their registrations for foreign ownership checks.
- Block cleanup roots overlapping Cleaner's running application, local recovery/
  logs or shared continuation storage, including ancestors and descendants.
- Apply the same exclusion to MSI/MSIX payload scopes and external model paths
  before a Windows package operation can begin.
- Add nine isolated regression scenarios; 875 RAM scenarios / 10318 assertions
  and 15 GUI cases / 2193 assertions pass per isolated configuration.
- Publish six owner-run Snapmaker Orca screenshots with private paths redacted.
  The owner reports Windows 11 25H2; slicer version and saved-file openability
  were not recorded. This earlier run is not a native validation of RC2.

Unsigned test candidate; native Windows and installer lifecycle acceptance remain
pending. The earlier incorrect inventory row is visible in the unaltered evidence.

## 2.6.2 RC1 - public test candidate

- Guided Choose / Review / Protect / Confirm workflow and separate final consent.
- 73 desktop policies and 5 informational entries; incomplete testing is marked.
- Default safeguarding, verified hashes and mandatory MSI/MSIX recovery staging.
- Late ownership/version checks carried through residue and restart plans.
- Scoped handling, no recursive cleanup, one-shot consented restart continuation.
- Gray interface with selectable hue and visible original-author credit.
- Guarded source build and NSIS setup recipe with desktop shortcut.
- Custom MIT-derived license with mandatory visible fork attribution.

Unsigned test candidate. Current-source native Windows and installer lifecycle
acceptance remain pending; no stable release or physical U1 test is implied.
