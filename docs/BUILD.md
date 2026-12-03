# Build and verification

Requirements: Windows, .NET Framework 4.8, the Framework C# compiler and PowerShell.
No vendor installation is needed for isolated tests.

```powershell
.\build.ps1 -BuildName local-check-01
```

Use a fresh build name. Output goes under builds/<name>. The script compiles
SlicerCleaner.exe and SlicerCleaner-Simulator.exe but executes only ISOLATED_TESTS
and TESTER_BUILD harnesses. Native file/registry/package/privilege/task/restart
adapters throw before operating on the real system in these builds. A manifest
records input/output hashes, checked against concurrent source changes.

Current source passed 915 RAM scenarios / 10489 assertions and 15 GUI cases /
2193 assertions per isolated configuration, plus guided render checks. These are
not native Windows installation/removal or physical-printer results.

To build setup, install NSIS 3 Unicode separately, then run:

```powershell
.\build_installer.ps1 -BuildName local-check-01
```

Setup compilation requires a passing unchanged source build, validates hashes,
treats compiler warnings as errors, and uses zlib compression. It does not execute
setup, Cleaner or an uninstaller. The compiler is found in Program Files (x86)/
NSIS/makensis.exe or PATH. No dependencies are installed automatically.

Fresh native installer/Cleaner acceptance on isolated lawful Windows 10/11 systems
remains pending. Historical vendor results are version-specific. Do not run
destructive acceptance against personal files or installations. Use disposable
isolated environments for developer native regression testing.

The optional tools/build_app_icon.py requires Pillow installed separately. Normal
builds use the provided icon assets.
