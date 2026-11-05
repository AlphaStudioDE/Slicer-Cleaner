# Owner-run Snapmaker Orca test

These six screenshots were supplied by the project owner after manually running
Slicer Cleaner against Snapmaker Orca on **Windows 11 25H2** on 5 November 2026.
The Snapmaker Orca version was not recorded. The captures show the early public
test candidate available at that time; they are not a validation of a later build.

Private local paths have been covered with opaque rectangles where needed.
No image generation was used. Original dimensions and every pixel outside those
rectangles were preserved and verified. The originals remain private and unchanged.
Screens without private paths retain their original pixels.

## Reported outcome

| Result displayed by the application | Count |
|---|---:|
| Files removed | 11,563 |
| Empty folders removed | 708 |
| Recognized model / backup files secured | 1,492 |
| Issues to review | 0 |

The reviewed non-model data estimate was **881.5 MB** across six selected locations.
These figures are application-reported counters visible in the captures. They
were not independently recomputed from the owner's private files or activity log.
Recognized model/backup files can include samples and vendor resources as well
as personal projects. No count of recovered personal projects is claimed.

The owner has not yet confirmed reopening secured 3MF/STL/projects. The screenshots
do not establish that an earlier crash was fixed, validate all slicer versions,
cover the full installer lifecycle on both Windows versions, or demonstrate a
physical Snapmaker U1 print. The owner owns a U1; Windows cleanup and printer
validation remain separate evidence.

## 1. Choose the slicer

![Snapmaker Orca selected among real installed applications](screenshots/owner-win11-01-choose.png)

The early candidate also listed Slicer Cleaner itself. This incorrect utility
classification was retained in the evidence rather than edited out. A subsequent
source correction excludes cleaner/uninstaller utilities and adds a separate
guard against cleanup scopes overlapping Cleaner's application and recovery data.
The original observation does not demonstrate that Cleaner could delete itself.

## 2. Review locations and file actions

![Review of Snapmaker Orca locations and disposable files](screenshots/owner-win11-02-review.png)

The application displays the proposed locations, non-model file actions and
recognized model/backup count before cleanup. Private path rows are redacted.

## 3. Choose a safe folder

![Safeguarding enabled with 1492 recognized model and backup files](screenshots/owner-win11-03-protect.png)

Safeguarding is enabled and a separate destination is selected. The private
destination path is redacted; the count and selected option are unchanged.

## 4. Give final consent

![Final summary and separate cleanup confirmation](screenshots/owner-win11-04-confirm.png)

The summary and confirmation are visible before removal. Only private path
lines have been redacted.

## 5. Follow the activity

![Real cleanup activity for Snapmaker Orca profile files](screenshots/owner-win11-05-activity.png)

The activity view records file removals from the selected installation.

## 6. Read the result

![Completed cleanup and model safeguard counters](screenshots/owner-win11-06-result.png)

The application reports completion and provides model-archive and activity-log
locations. Those private paths are redacted; all result counters are unchanged.

[Back to Slicer Cleaner](../README.md)
