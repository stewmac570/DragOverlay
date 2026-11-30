# Tune page mock-up notes

## Controls and text from the C# and where they appear

### TunePanel.cs

- "Tune comparison" (bar label) -> the bar above the table in every frame. Kept as is.
- Difference badge ("8 settings differ" / "1 setting differs") -> the amber pill in the bar. Frames 2 and 4 show "8 settings differ" and "3 settings differ". Renamed from a bare yellow badge to the design system's amber pill.
- "Show only differences" checkbox -> the checkbox in the bar. Kept as is; drawn unchecked.
- Empty message "Load a Castle log on the Logs tab, then attach its Castle Link .dat tune to compare it here." -> the empty frame. Kept as is.
- "Preview a tune without a log…" button -> the empty frame. Kept as is.
- Header "Setting" + one "Run N" column per run -> the table header row in every loaded frame.
- Run line sample (solid / dashed / dotted) -> the small line in each run column header, drawn with the same solid / dashed / dotted pattern.
- Log file name and tune file name, or "no tune file" -> the two mono lines under each run title. Frame 4 shows "no tune file" for Run 2.
- "Attach tune…" / "Change tune…" button per run -> the button in each run column header. "Attach tune…" when there is no tune, "Change tune…" when there is one.
- Group "Radio throttle speed (typed in, saved with the project)" -> the Radio group row. Kept as is.
- Radio rows: "Radio mode" (dropdown Mode 1/2/3), "Point 1 position", "Point 1 speed", "Point 2 position", "Point 2 speed", "Point 3 speed" -> the Radio group. Frames 2 and 4 show a subset; the rest scroll below.
- "Not used in Mode N" dash -> drawn as a blank cell, per the design system rule "never show a dash as a placeholder". Noted, not kept.
- Boost group rows: "Boost on", "Boost mode", "Boost timing", "Boost start RPM", "Boost end RPM", "Boost start throttle", "Boost end throttle" -> the Boost group. Frames 2 and 4 show a subset.
- Turbo, Power and throttle, Brake, Device and Other settings groups -> not drawn; the table scrolls and these follow the same row pattern.
- "Throttle curve" and "Boost by throttle (faded = boost off in that tune)" -> the two curve cards on the right. The boost title is split into a heading "Boost by throttle" plus a hint line "Faded = boost off in that tune." so it reads cleanly.
- "⤢ Enlarge" hint -> the link button in each curve card header. Kept the glyph and the word.
- "No throttle curve" / "No boost curve" empty text -> the empty frame's two charts.
- "same in all 3 tunes" / "same in both tunes" note -> the small note inside the curve chart when the visible curves are identical. Shown in frames 2, 3 and 4.
- Enlarged pop-out (ClientSize 900 x 620, closes on Escape or Enter) -> frame 3, drawn as a bare styled viewer with the Input % / Output % axis captions that only show at the larger size.

### TopBar.cs (shared tab bar, drawn as on the Tune page)

- "DragOverlay" brand label -> moved to the header band title, not repeated in the toolbar. Noted, not kept in the toolbar.
- "Logs" / "Tune" / "TC" tabs -> the three-way segment control in the toolbar, Tune picked (gold).
- "Open project" -> the toolbar button. Kept as is.
- "Save project" -> the toolbar button, gold and enabled when runs are loaded, disabled when empty (as the code disables it with nothing to save).
- "Settings" gear (⚙) -> the icon toolbar button on the right.
- Logs-only actions (Auto load, From logger, Get Castle log, Auto trim, View) -> hidden on the Tune page, exactly as the code hides them.

### MainForm.cs

- Window title "DragOverlay: Build 1.20" -> the title bar "DragOverlay · v1.20". The em dash became a middle dot, and "Build 1.20" became "v1.20" to match the design system's version format. Noted.

## States drawn

1. Empty: no runs loaded, the empty message, the preview button, and two empty curve charts.
2. Three runs compared: the full table with differing rows marked amber, the "8 settings differ" badge, and the two curve charts with all three runs.
3. Enlarged curve preview: the 900 x 620 pop-out of the throttle curve, with axis captions.
4. One run missing its tune: Run 2 shows "no tune file", an "Attach tune…" button, a blank value column, and no curve lines.

## Things I was unsure of

- Page tabs. The design system has no tab component, so I used the three-way segment control with Tune picked. If a real tab strip is wanted, it would be a new component.
- The missing-value en dash. The code shows an en dash "–" for a value with no tune. The design system says never show a dash as a placeholder, so I left those cells blank.
- No status strip. The app's main window has no bottom status strip. The design system's workbench pattern suggests one, but I left it out rather than invent content for it.
- "Save project" is the one gold button. It was blue in the current app; the design system allows one gold button per window, and saving the project is the recommended action.
- Curve colours. Throttle is gold (series 1) and boost is teal (series 2), treating the two mini-charts as two data sets. Run identity stays as line style, never colour.
- Radio rows for a run with no tune. They still appear because they are typed in and saved with the project, not read from the tune file, so frame 4 shows Run 2 with its default Mode 1 and 0% values.
