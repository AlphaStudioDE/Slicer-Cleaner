# User preset recovery scope

This work is scoped to the 34 desktop slicers listed as fully qualified in the earlier catalog matrix. Those results concern cleanup. Native profile import needs its own validation.

| Status | Products | Basis |
| --- | --- | --- |
| ZIP/JSON preview implemented | Snapmaker Orca, OrcaSlicer, Bambu Studio, QIDI Studio, ElegooSlicer | The pinned importer sources accept ordinary ZIP files and load individual JSON presets. The preview is limited to the scoped Roaming data layout and saved user presets. |
| Conditional ZIP/JSON preview | Anycubic Slicer Next, Creality Print, Orca-Flashforge, Flash Studio Desktop | Only approved Roaming data in a product catalog namespace with a recognized user JSON layout is eligible. An optional dotted numeric version directory is supported. Accounts and versions get separate sets. Shared or unrecognized locations are not claimed. Shipped paths and native import remain unverified. |
| INI bundle preview implemented | PrusaSlicer, SuperSlicer, QIDI Slicer, FLSUN Slicer | Import the generated INI using Import Config Bundle in the same slicer. Native import remains unverified. |
| Conditional Cura recovery preview | UltiMaker Cura, Creality Slicer, BCN3D Stratos, Cura LulzBot Edition, QIDI Print | Recognized configuration files and compatible quality changes only. |
| Additional INI preview | Slic3r | Recognized printer, print and filament INIs. Test import in the matching version. |
| Manual file recovery | 15 products below | Recognized originals only. Coverage depends on actual storage. |

## Preview behavior

For recognized products and preset locations in the approved cleanup scope, the Cleaner first tries the current Windows Desktop known folder. If a foreground backup write or verification fails, it reports the error and lets the user select another permanent folder. An unsuccessful retry or cancelled folder selection stops the cleanup before model relocation, uninstall or removal. An unattended restart job runs the same backup guard and stops with a report if it cannot complete the backup.

A backup contains originals for local recovery reference, primary ZIP files preserving inheritance, and rescue and individual ZIP files when the source inheritance chain can be resolved. Each account or recognized local bundle has its own set. The native import ZIPs exclude known printer connection fields. Originals are byte-for-byte local backup files and can retain private settings. Use the import ZIP for the same slicer. Missing or ambiguous bases are reported. Vendor source review and simulation are distinct from a real importer round trip.

## INI recovery

The preview reads approved Roaming printer, print, filament, sla_print and sla_material INI files. It keeps original bytes and reviewed vendor INIs in a private ZIP. Import 01 first. For a missing base, try 02 or a numbered individual INI listed in Read me.txt. These alternatives merge explicit settings along a single resolvable parent chain. Missing, cyclic, quoted and multiple parents are reported without an independent rescue copy. Built-in defaults can vary by version. Physical printer connections are outside this workflow. Keep the entire backup private.

## Cura family recovery

Within approved Roaming data, Originals.zip keeps recognized configuration, material and profile files with relative paths. Keep this archive private. It can include machine connection settings. It is not a complete installation backup.

Individual numbered .curaprofile files are ZIP containers with the original global and matching extruder settings. Groups are separated by source folder, name, definition, quality, intent and version metadata. A missing global record, repeated position or duplicate ID prevents that group from being offered. Malformed files may be retained only as originals. The report maps numbers to profiles. Install the matching printer, materials and factory quality definitions before importing in the same slicer. There is no independent flattened rescue profile or universal all-profiles import. Check extrusion settings before printing.

The archive convention was checked in the UltiMaker and BCN3D writers. For Creality Slicer, QIDI Print and Cura LulzBot Edition it is a conditional compatibility assumption. Simulations exercise the common layout for all five. Native import remains unverified for every product.

- https://github.com/Ultimaker/Cura/blob/HEAD/plugins/CuraProfileWriter/CuraProfileWriter.py
- https://github.com/BCN3D/Stratos/blob/HEAD/plugins/CuraProfileWriter/CuraProfileWriter.py
- https://github.com/BCN3D/Stratos-2/blob/HEAD/plugins/CuraProfileWriter/CuraProfileWriter.py

The [Cura writer](https://github.com/Ultimaker/Cura/blob/main/plugins/CuraProfileWriter/CuraProfileWriter.py) and [Stratos writer](https://github.com/BCN3D/Stratos/blob/HEAD/plugins/CuraProfileWriter/CuraProfileWriter.py) use ZIP members named by profile ID. [LulzBot documents profile import](https://lulzbot.com/learn/cura-lulzbot-edition-whats-new). Exact importer compatibility for LulzBot, Creality Slicer and QIDI Print remains conditional. All five simulations use synthetic Cura layouts. Actual import remains pending for all five.

## Checked sources

- Snapmaker Orca 2.4.1. https://github.com/Snapmaker/OrcaSlicer/blob/bac6fd5c1e1c23ddf057cf6471ba4ed7ed621c4c/src/libslic3r/PresetBundle.cpp#L935-L1111
- OrcaSlicer 2.4.2. https://github.com/OrcaSlicer/OrcaSlicer/blob/v2.4.2/src/libslic3r/PresetBundle.cpp
- Bambu Studio 2.09.01.70. https://github.com/bambulab/BambuStudio/blob/v02.09.01.70/src/libslic3r/PresetBundle.cpp
- QIDI Studio 2.07.02.73. https://github.com/QIDITECH/QIDIStudio/blob/v2.07.02.73/src/libslic3r/PresetBundle.cpp
- ElegooSlicer 1.5.3.5. https://github.com/elegooofficial/ElegooSlicer/blob/v1.5.3.5/src/libslic3r/PresetBundle.cpp
- PrusaSlicer import/export. https://help.prusa3d.com/article/how-to-import-and-export-custom-profiles-in-prusaslicer_382766
- SuperSlicer. https://github.com/supermerill/SuperSlicer/blob/2.7.61.10/src/slic3r/GUI/MainFrame.cpp
- QIDI Slicer. https://github.com/QIDITECH/QIDISlicer/blob/V1.2.5/src/slic3r/GUI/MainFrame.cpp
- FLSUN Slicer. https://github.com/Flsun3d/FlsunSlicer/blob/2.0.6/src/slic3r/GUI/MainFrame.cpp
- Cura profile manager. https://support.ultimaker.com/articles/Knowledge/1667411286867
- ideaMaker template import. https://support.raise3d.com/ideaMaker/5-1-6-import-template-15-448.html


## Additional products and manual recovery

[Slic3r configuration](https://manual.slic3r.org/configuration-organization/configuration-organization) uses INI presets. The preview applies the INI workflow above to recognized files in approved Roaming folders. Native import remains pending.

The following 15 rules preserve files in selected application data roots. Originals.zip retains relative paths and Read me.txt identifies each source location. Extract privately and use the same product. Import an existing vendor export where supported. Otherwise compare files with fresh defaults before restoring individual settings. No automatic conversion or independent factory bundle is available here.

| Product | Files considered and evidence limits |
| --- | --- |
| [FlashPrint](https://www.flashforge.com/a/docs/flashprint/import-profile) | FCFG and FPROFILE candidates |
| [FlashDLPrint](https://after-support.flashforge.jp/flashdlprint/profile/setting/) | FSS candidates |
| [ideaMaker](https://support.raise3d.com/ideaMaker/5-1-6-import-template-15-448.html) | DATA and profile-related BIN templates |
| [KISSlicer](https://www.kisslicer.com/uploads/1/5/3/8/15381852/kisslicer_manual_en_201015.pdf) | INI files, including top-level INIs in selected installation roots |
| [MatterControl](https://github.com/MatterHackers/MatterControl) | PRINTER files |
| [Snapmaker Luban](https://github.com/Snapmaker/Luban) | DEF.JSON definitions |
| CHITUBOX | CFGX and CFGD candidates. Shared Basic locations remain subject to ownership checks. |
| Lychee Slicer | LYP and LYR exports |
| [PreForm](https://developer.formlabs.com/core-concepts/print-settings/) | FPS files |
| [MakerBot Print](https://support.makerbot.com/s/article/Replicator-Series-Custom-print-settings) | Named profile files. Additional makerbotprofile suffix is tentative. |
| [Kiri:Moto](https://app.grid.space/kiri/) | Existing KM candidates only where present. Export browser settings separately. |
| HALOT BOX | Named settings files only |
| HeyGears Blueprint Studio | Named settings files only |
| SprintRay RayWare | Named settings files only |
| NovaMaker | Named settings files only |

All 15 also use conservative filename and folder hints for common configuration extensions. These can include factory files or unrelated preferences. Vendor-specific storage remains unconfirmed for the final six. Browser storage, databases, cloud settings and exports outside reviewed locations require separate manual handling. A successful archive verifies bytes of matched files only. The confirmation screen warns about manual recovery or zero matches. Treat archives as private.

Synthetic fixtures exercise one candidate layout per product, cache exclusion, model preservation, and shared CHITUBOX rejection. They do not establish actual vendor storage or native import compatibility.
