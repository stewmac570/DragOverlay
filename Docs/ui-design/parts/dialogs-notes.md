# Dialogs mock-up: checklist and notes

Everything below comes from `MiniLoggerDialogs.cs`, `MainForm.cs`,
`MainFormPresenter.cs`, `IMainView.cs` and the Services they call. File Open and
Save dialogs are not drawn, per the brief.

## 1. The four Mini Logger / Castle windows

### MiniLoggerLookingForm (small transient status window)

| In the C# | Where it appears |
|---|---|
| Title "Mini Logger" / "Logger" / "Castle Link" (constructor arg) | Body heading in each Looking frame ("Logger", "Castle Link") |
| Message "Looking for the Mini Logger..." | First Looking frame ("Looking for the logger...") |
| Message "Looking for the logger..." (SetMiniLoggerSearchState) | First Looking frame |
| Message "Connecting to the Castle Link..." (SetCastleLinkBusy) | Second Looking frame |
| Message "Downloading session 12..." (SetCastleLinkBusy) | Third Looking frame |
| No control box, no buttons | Kept: no footer, no buttons |

Notes: the one form is reused for the logger search and both Castle Link
messages, so all three messages share one "Looking" h3. The form has no
progress bar in the C#, so none is drawn. The C# titles "Mini Logger", "Logger"
and "Castle Link" all appear as the body heading.

### MiniLoggerRunSelectionForm

| In the C# | Where it appears |
|---|---|
| Title "Runs on {loggerName}" | Band title "Runs on Mini Logger" / "Runs on Big logger" |
| Checked list of runs, nothing ticked | Checkbox list in both frames, all unticked |
| Run text "Run 5  (48 KB)" (Mini Logger ToString) | First frame list |
| Run text "Run 5  (3.2 s, pack 7.40 V)" (Big logger ToString) | Second frame list |
| Cancel button | Footer, plain |
| Download button (accept button) | Footer, gold |

Notes: the WinForms checkbox list becomes the design system's gold-ticked
checkboxes in a bordered list. The identity line ("Mini Logger · 6 runs") is a
design addition, not in the C#.

### CastleSessionSelectionForm

| In the C# | Where it appears |
|---|---|
| Title "Logs on the ESC" | Band title |
| Checked list, newest ticked (index 0) | Checkbox list, "Session 12 (8.5 KB)" ticked |
| Session text "Session 12  (8.5 KB)" | List |
| Cancel button | Footer, plain |
| Download button (accept button) | Footer, gold |

### MiniLoggerDownloadForm

| In the C# | Where it appears |
|---|---|
| Title "Download from {loggerName}" | Body heading in each Download frame |
| Run label "Preparing 3 runs..." | Preparing frame |
| Run label "Downloading Run 42 · 2 of 12" (C# writes an em dash) | Downloading frames, the em dash replaced with a middle dot ("Downloading Run 5 · 2 of 3") |
| Amount label "1,234 of about 3,000 rows" (Big logger) | Downloading rows frame |
| Amount label "24 KB of about 48 KB" (Mini Logger) | Downloading KB frame |
| Progress bar | Drawn as the gold bar in every Download frame |
| Cancel button | Footer of the window |
| Cancel becomes "Cancelling..." and disabled | Last Download frame, disabled button |

Notes: the C# run label joins run number and "N of M" with an em dash; the
mock-up uses a middle dot because em dashes are banned. "Done" is not drawn as
a window state because `Complete()` closes the form; the done outcome is shown
by the information message boxes instead.

## 2. Message boxes

Every stock `MessageBox` call maps to `StewMacMessage`. Buttons: a single OK
became one gold Close (Pattern B says the notice footer has one Close). The
OKCancel safety check became Cancel + gold Connect. Message kinds map to the
mark: Error = red circle, Warning = amber circle, Information = no mark.
`MessageBoxIcon.Question` is never used in scope.

Where the C# appends `ex.Message`, the mock-up shows example technical text;
the real text depends on the exception.

### Errors (red circle, single Close button)

| Title | Words (as in the C#) | Drawn |
|---|---|---|
| Open File | These files were not found: ... (command-line files) | Yes |
| Import Failed | This file could not be loaded. It may not be a valid Castle log or it contains no data. | Yes |
| Import Failed | This file is missing a required column: 'Power-Out'. It may not be a valid Castle ESC log. | Yes |
| Error | An error occurred while loading the file. + ex.Message | Yes (covers the three identical Castle / RaceBox / Mini Logger calls) |
| Telemetry Error | RaceBox telemetry is empty or could not be parsed. | Yes |
| Invalid File | This file is not a valid RaceBox export. Please select a real RaceBox CSV file. | Yes |
| RaceBox Import Failed | Telemetry section missing or incomplete. | Yes |
| Invalid File | This file is not a valid RaceBox export. Expected at least 9 header rows and discipline labels. | Yes |
| Invalid File | This file is not an RT Pro telemetry log. | Yes |
| RT Pro Import Failed | The RT Pro file could not be read. + ex.Message | Yes |
| RT Pro Import Failed | The RT Pro file has no telemetry rows. | Yes |
| No Pass Found | No pass faster than 10 mph was found in this RT Pro file. | Yes |
| Invalid File | This file is not a Mini Logger run. Expected the header: Time (s),Throttle (ms),Motor RPM,Wheel (rev/s) | Yes |
| Mini Logger Import Failed | This Mini Logger run has too few samples to plot. | Yes |
| Mini Logger Import Failed | No throttle signal was recorded in this Mini Logger run. | Yes |
| Mini Logger Import Failed | No throttle movement was found in this Mini Logger run. | Yes |
| Mini Logger Import Failed | No throttle step was found in this Mini Logger run. | Yes |
| Mini Logger | The log could not be reloaded after the car settings changed. Its previous data was kept. + ex.Message | Yes |
| Tune Import Failed | The selected tune file does not exist. | Yes |
| Tune Import Failed | This file did not look like a Castle Link tune export. | Yes |
| Tune Import Failed | The Castle tune file could not be read. + ex.Message | Yes |
| Logger | Could not search for the logger. + ex.Message | Yes |
| Logger | The logger's USB port could not be opened. Close Arduino's Serial Monitor or any other program using the logger and try again. | Yes |
| Mini Logger / Big logger | The {name} stopped answering. Please reconnect it and try again. | Yes (Mini Logger drawn; Big logger wording identical apart from the name) |
| Mini Logger / Big logger | Could not create the download folder. + ex.Message | Yes (Mini Logger drawn) |
| Mini Logger / Big logger | Run {N} was not found on the logger. | Yes (Mini Logger drawn) |
| Mini Logger / Big logger | The {name} stopped answering. The partial file was deleted. | Yes (Mini Logger drawn) |
| Mini Logger / Big logger | The download failed. The partial file was deleted. + ex.Message | Yes (Mini Logger drawn) |
| Castle Link | The Castle Link's USB port could not be opened. Close Castle Link 2 and try again. | Yes |
| Castle Link | The Castle Link stopped answering. Check both cables and try again. | Yes |
| Castle Link | The download failed. + ex.Message | Yes |
| Auto Load | An error occurred during Auto Load. + ex.Message | Yes |
| Open Project | The project file does not exist: {path} | Yes |
| Open Project | This file is not a valid .dragoverlay package: + ex.Message | Yes |
| Open Project | The package contains an unsafe entry path: {path} | Yes |
| Open Project | This file is not a valid .dragoverlay package (missing project.json). | Yes |
| Unsupported Project Version | (manifest version errors) | Yes (example text) |
| Open Project | This project does not contain any runs. | Yes |
| Open Project | The project is missing its declared log file: {path} | Yes |
| Open Project | Failed to parse Castle log for Run {N}: {message} | Yes (Castle drawn; Mini Logger / RT Pro / RaceBox variants share the layout) |
| Open Project | An error occurred while restoring the project: + ex.Message | Yes |
| Save Failed | Destination path is required. | Yes |
| Save Failed | Missing source file for archive entry '{path}'. | Yes (one of several similar Save Failed entries) |
| Save Failed | An error occurred while saving the project: + ex.Message | Yes |

Not drawn as separate frames (same title and layout, only the wording differs):
the remaining `Save Failed` entries ("Project snapshot is required.", "Project
file list contains an entry with no archive path.", "Archive path ... is not
safe.", "Archive path ... is duplicated in the project.", "Source file for ...
no longer exists on disk:", "Project manifest is invalid:"), and the per-source
"Open Project" parse failures for Mini Logger / RT Pro / RaceBox.

### Warnings (amber circle, single Close button)

| Title | Words | Drawn |
|---|---|---|
| DragOverlay | No drag pass detected in this log. Auto-trim was skipped. Arm the run and right-click the plot to trim it manually. | Yes |

Note: the C# returns this as `Severity.Warning`, but `ShowResultMessage` sends
anything that is not `Info` to `ShowError`, so today it draws with an error
icon. The mock-up draws it as a warning, which is the design-system intent.

### Questions (decision, two buttons)

| Title | Words | Drawn |
|---|---|---|
| Logger USB safety | Before connecting the USB cable: SWITCH THE CAR OFF, then UNPLUG THE LOGGER'S RECEIVER LEAD or pull its red pin. The car's BEC can feed back into the PC through the USB cable. | Yes, Cancel + gold Connect |

### Information (no mark, single Close button)

| Title | Words | Drawn |
|---|---|---|
| Incomplete Run | No complete run found in this RaceBox file. | Yes |
| Auto-align | No clear launch point was found. The existing offset was left unchanged. | Yes |
| Trim | Manual trim is only available for Castle and Mini Logger runs. | Yes |
| Attach Tune | Tune files can only be attached to Castle log runs. | Yes |
| Logger | No Mini Logger or Big logger was found. Plug the logger in with the USB cable and try again. | Yes |
| Mini Logger / Big logger | No runs are saved on the {name}. | Yes (Mini Logger drawn) |
| Mini Logger / Big logger | Download cancelled. {n} complete run(s) was/were kept in: {folder} | Yes |
| Mini Logger / Big logger | The first three runs were loaded. The other {n} run(s) were saved in: {folder} | Yes |
| Castle Link | No Castle Link was found. Plug it into the PC and try again. | Yes |
| Castle Link | The Castle Link is connected, but the ESC did not answer. Plug the ESC into the Castle Link and try again. | Yes |
| Castle Link | No logs are saved on the ESC. | Yes |
| Castle Link | The first three logs were loaded. The others were saved in: {folder} | Yes |
| Auto Load | No Castle or RaceBox log files were found in the configured folders. | Yes |
| Open Project | Project opened with warnings: ... | Yes |

## 3. States drawn

- Looking: logger search, Castle Link connecting, Castle session downloading.
- Run list: Mini Logger (nothing ticked), Big logger (nothing ticked).
- Session list: Castle sessions, newest ticked.
- Download: preparing, downloading by rows (Big logger), downloading by KB
  (Mini Logger), cancelling (disabled Cancel).
- Message boxes: errors, warnings, questions, information.
- The dark copy of every frame is produced automatically by the combine step.

## 4. Unsure of / open decisions

- Enter and Escape on the USB safety box. The C# made Enter = Cancel for
  safety, but `StewMacMessage` maps Enter to the last (gold) button. Worth
  deciding whether Cancel stays the safe Enter key.
- Whether the single OK button should read "Close" (as drawn) or "OK".
- The identity lines on the two pick windows ("Mini Logger · 6 runs") are new;
  they are standard in the design system but not in the WinForms C#.
- The download window's "done" state: the C# closes the window, so the done
  outcome is only told by the information message boxes. No "done" label exists
  in the code, so none was invented.
