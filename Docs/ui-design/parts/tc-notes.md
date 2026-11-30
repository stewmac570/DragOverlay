# TC tab mock-up: notes

Source: `src/CastleOverlayV2/Controls/TcPanel.cs`, `Controls/TopBar.cs`,
`Services/TcCurveBuilder.cs`, `Services/MiniLoggerUsb.cs`,
`Docs/TC_Logger_Overlay_Plan.md`.

## Control and text checklist

One line per control or message found in the C#, and where it appears in
`parts/tc.html` (or why it was renamed).

### Top bar (TopBar.cs)

- Brand "DragOverlay" -> header band title and window title bar.
- Tabs "Logs", "Tune", "TC" -> the `tc-tabs` strip in the toolbar; TC is the
  selected tab (gold underline).
- Settings gear "⚙" -> rightmost toolbar button. Kept as the gear character;
  in WPF it becomes the drawn `Icon.Settings`.
- "Save project" -> toolbar, drawn plain and disabled (it is `Enabled = false`
  here). The current build paints it accent; the design system keeps one gold
  button, so it is plain.
- "Open project" -> toolbar, plain.
- "View ▾" -> toolbar, plain. Opens the View menu below.
- Logs-only actions "⤓ Auto load", "⤓ From logger", "⤓ Get Castle log",
  "✂ Auto trim: On" -> not drawn, because TopBar hides them on the TC page.
- View menu "RPM: 2 pole" and "RPM: 4 pole (halves the value)" -> "View menu"
  frame, 2 pole checked. (The 1/2/3 pane items only appear on Logs, so they
  are left out here.)

### TC controls (TcPanel.cs)

- "Source run" dropdown -> top controls. Empty state shows "No log loaded";
  loaded states show a Castle run. The C# item text is "Castle - file.csv"
  with an em dash; the mock uses a middle dot, "Castle · Castle 2026-11-28
  run 3.csv" (no em dashes rule).
- "Load log…" button -> top controls.
- "Curve" dropdown, "Hard (pull)" / "Soft (pulse)" -> top controls, "Hard
  (pull)" selected.
- "Margin" text box -> top controls (blank until the user types).
- "Unit" dropdown, "RPM" / "%" -> top controls, "RPM" selected.
- "Curve end (s)" text box -> top controls.
- "Make curve" button -> top controls. The current build paints it accent; it
  is drawn plain so "Send to logger" is the one gold button.
- Launch info label "Click Load log… to open a Castle or data log." -> the
  line under the controls in the Empty state.
- Launch info "Time zero: …" plus " Right-click the chart to trim the log." ->
  the same line in the Loaded and Curve-made states.
- Chart X axis "Time from curve start (s)" and Y axis "Motor RPM" -> the SVG
  chart axes.
- Chart legend "Run RPM", "Hard curve", "Soft curve" -> the small legend
  overlay on the chart.
- Chart hint "Right-click the chart to trim the log (Ctrl+Z undoes) · left-drag
  pans · double-click to add a dot · drag a dot to move it · right-click a dot
  to delete it" -> the chart footer.
- "Fit" button -> chart footer.
- Cursor readout (time plus "Run RPM", "Hard curve", "Soft curve" values) ->
  the hover box over the chart in the Curve-made state.
- Points grid columns "Time (ms)" and "RPM" -> the points table.
- "Add point" and "Delete row" buttons -> the strip under the points table.
- "Read logger", "Send to logger", "Clear logger curve" -> the bottom strip.
  "Send to logger" is the one gold button (it is the tab's final action).
- Status box "Read logger shows its TC state and settings here." -> the Empty
  state status box.

### Trim menu (ShowTrimMenu)

- "Remove data before here", "Remove data after here", "Undo last trim"
  (Ctrl+Z), "Reset trim" -> the "Chart trim menu" frame.

### MessageBox calls (the ten in TcPanel.cs)

Each is drawn once as a notice or decision window.

- Load log failure (title "Load log" / "Import Failed"): "This file is missing
  a required column: 'Power-Out'. It may not be a valid Castle ESC log." ->
  "could not load the log" warning notice. Title renamed to "Could not load
  the log" per the "failures start with Could not" rule.
- Make curve failure (title "Make TC curve"): "The curve end is beyond the
  selected run." -> "could not make the curve" warning notice.
- Send, bad row (title "TC curve"): "Row 3 must contain a whole time in ms and
  a whole RPM." -> "fix the points list" warning notice.
- Send, no hard curve (title "TC curve"): "Make the hard curve first. The soft
  curve is sent with it." -> "make the hard curve first" warning notice.
- Send refused, ACTIVE (title "Send TC curve"): "The TC logger is ACTIVE.
  Curve changes are refused while a pass is running." -> red error notice.
- Send failed, not found (title "Send TC curve"): "No Mini Logger was found.
  Plug it in by USB and try again." -> red error notice.
- Clear confirm (title "Clear logger curve"): "Clear the saved TC curves (hard
  and soft) from the logger?" -> decision window. Yes/No renamed to
  "Clear curves" / "Keep curves" (result-named buttons).
- Clear not confirmed (title "Clear logger curve"): "The logger did not
  confirm an empty curve after clearing." -> red error notice.
- Clear failed, not found (title "Clear logger curve"): "No Mini Logger was
  found. Plug it in by USB and try again." -> red error notice.
- USB safety (title "Mini Logger USB safety"): "Switch the car off and unplug
  the logger's receiver lead." plus "The car's BEC can back-feed the USB
  cable if both are connected." -> decision window. OK/Cancel renamed to
  "Continue" / "Cancel".

### Status-box messages not drawn as dialogs

These write to the status box, not a pop-up. The Empty, Loaded, Curve-made,
busy and Logger-read frames show the representative ones; the rest are listed
here so nothing is forgotten:

- "Loaded <file>. Enter a margin and curve end, then Make curve." (Loaded).
- "Hard curve made: N points. Edit the list before sending if needed."
  (Curve made; "Soft curve made:" when editing soft).
- "Looking for the Mini Logger…", "Sending curves to logger…", "Clearing
  logger curve…" (busy states; the last one is not drawn as its own frame).
- "Loaded the logger's curves: hard N points, soft N points." + the tc status
  block (Logger read).
- "This is a plain Mini Logger, not a TC logger (tc status returned
  Commands:)." (not drawn; same status box).
- "This logger's firmware can't report its curve. Update the logger to read it
  here." (not drawn).
- "Read failed: …", "Send failed: …", "Clear failed: …" (not drawn).
- "Point added at X ms, Y RPM.", "Point deleted.", "Point moved to X ms,
  Y RPM." (not drawn).
- "A point cannot be added before 0 ms.", "That chart position is outside the
  curve range.", "That would remove all the data. Pick a point after the
  start." (not drawn).
- "Trim cleared. The curve starts at the detected launch." and "Log trimmed.
  Enter a margin, then Make curve builds from the part you kept." (not drawn).
- "Editing the hard curve: over it the throttle is pulled. Make curve or click
  to add dots." and the soft equivalent (not drawn).
- "No launch found (…).", "Can't show this log's RPM: …" (not drawn).

## States drawn

1. Empty.
2. Loaded, no curve yet.
3. Curve made.
4. Reading the logger (busy).
5. Sending to the logger (busy).
6. Logger read (tc status in the box).
7. View menu popup.
8. Chart trim menu popup.
9-18. The ten MessageBox dialogs listed above.

## Unsure / decisions to confirm

- Gold button: I made "Send to logger" the single gold button and left
  "Make curve" and "Save project" plain. The current build paints both
  "Make curve" and "Send to logger" accent, so this is the main thing to
  approve.
- Header band identity "TC curve editor · v1.20" is a plain-English name I
  added; the tab is just "TC" in code.
- Version: the real title is "DragOverlay - Build 1.20". I used "DragOverlay
  v1.20" (no em dash, design-system title format). The build number may move
  before release.
- Renames: "Yes"/"No" became "Clear curves"/"Keep curves"; "OK"/"Cancel"
  became "Continue"/"Cancel"; "Import Failed"/"Load log" became "Could not
  load the log". All follow the "name the result" and "failures start with
  Could not" rules.
- The gear stays "⚙" in the mock; in WPF it becomes the drawn gear icon.
- Tooltips (Settings, Save project, etc.) are not drawn; they stay as hover
  text in the real app.
