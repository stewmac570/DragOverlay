# Logs page mock-up: notes

Every control, label and state on the real Logs screen, and where each one is
drawn in `logs.html`. Sourced from `MainForm.cs`, `MainForm.Designer.cs`,
`TopBar.cs`, `RunStrip.cs`, `ChannelDrawer.cs`, `AlignmentBar.cs`,
`CursorReadout.cs`, `ChartStack.cs`, `ChartPane.cs`, `ChannelPaneMap.cs`,
`ColorMap.cs`, `LineStyleHelper.cs`, `ChannelText.cs` and `Config.cs`.

## Controls and text

### Window title bar

- `DragOverlay · Build 1.20` - the title in every frame. The C# writes the
  title with a long dash between `DragOverlay` and `Build 1.20`; the mock-up
  uses the design system's middle dot separator instead.

### Header band (new, Pattern D)

The current WinForms app has no header band. Pattern D prescribes one, so the
mock-up adds it. The app name moves here from the old top-bar brand label, so
it is not repeated in the toolbar.

- Badge `assets/stewmac-badge-128.png` - header band, every frame.
- `DragOverlay` - band title, every frame.
- Identity line - the loaded-run summary (blank when empty, `3 Castle runs`,
  `2 Castle runs · 1 GPS run`). This is the closest thing the app has to the
  design system's "what it is working on" identity line.

### Top bar / toolbar (`TopBar.cs`)

- Tabs `Logs` (selected), `Tune`, `TC` - toolbar left, every frame.
- `Drag` / `Speed` two-way switch - toolbar right, every frame. Drag is picked
  (default). The switch is the WinForms `runTypeSwitch` pill.
- `View ▾` - toolbar right, every frame. Its menu is drawn open in the last
  frame.
- `✂ Auto trim: On` - toolbar right, every frame (AutoTrim defaults to on).
- `⤓ Get Castle log` - toolbar right, every frame.
- `⤓ From logger` - toolbar right, every frame.
- `⤓ Auto load` - toolbar right, every frame.
- `Open project` - toolbar right, every frame.
- `Save project` - toolbar right, every frame. Gold, as the one main action.
  The C# paints it blue (`AccentBlue`); the design system reserves gold for the
  main button, so the mock-up recolours it. It is disabled (grey) in the empty
  frame, matching `SetSaveProjectEnabled`.
- `⚙` settings gear - toolbar right, every frame.

### View menu (`TopBar.ShowViewMenu`)

Drawn open in the last frame:

- `1 pane` (checked), `2 panes`, `3 panes`.
- `Panes by source (ESC, GPS, data log)`.
- Separator.
- `RPM: 2 pole` (checked), `RPM: 4 pole (halves the value)`.

### Run strip (`RunStrip.cs`)

- Nine slots, in order: `Load Castle 1`, `Load Castle 2`, `Load Castle 3`,
  `Load GPS 1`, `Load GPS 2`, `Load GPS 3`, `Load Data Log 1`,
  `Load Data Log 2`, `Load Data Log 3`. All empty in the first frame.
- A loaded slot is a chip: eye toggle (`●` on / `○` off), source tag
  (`ESC`, `GPS`, or `LOG` for Mini Logger data logs), a truncated file name,
  and a `×` delete mark. Example names follow the brief:
  `Castle 2026-11-28 run 1.csv`, `RaceBox 2026-11-28 run 1.csv`.
- An armed chip is highlighted (gold tint + gold border) in the alignment
  frame.

### Channel drawer (`ChannelDrawer.cs`)

- Title `Channels` and the collapse button `‹` - frames with the list open.
- Collapsed strip `› CHANNELS` - the collapsed frame and the View-menu frame.
- Column header `Value at cursor · run`, then three run line-style keys
  (solid, dashed, dotted) numbered `1`, `2`, `3`.
- Groups `ESC (Castle)`, `GPS (RaceBox)`, `Mini Logger`. ESC shows `(10)`;
  the other two show `(no log loaded)` until their log type loads.
- Each channel row, left to right: tick (show on chart), colour swatch,
  `B` (bold line), `↕` (line size), a pane-number button (only when there is
  more than one pane), the channel name, and three value columns (the value at
  the cursor for runs 1, 2, 3). The brief calls the `↕` and pane buttons
  "axis buttons"; the code keeps them as two separate controls.
- ESC channel names in drawer order: `RPM`, `Throttle %`, `Voltage`,
  `Current`, `Ripple`, `Power Out`, `Motor Temp`, `ESC Temp`,
  `Motor Timing`, `Acceleration`.
- GPS channel names: `Speed`, `Distance`, `G-Force X`.
- Mini Logger channel names: `RPM`, `TC Curve`, `TC Soft Curve`,
  `Throttle %`, `Throttle Out %`, `TC State`, `Wheel Speed`, `Rear Speed`,
  `Slip %`, `Wheel rev/s`.
- The line-size popup (`BandPopup`: Height and Position sliders and
  `Reset to full`) is a popup, not part of the six window states, so it is
  not drawn.

### Chart (`ChartPane.cs`, `PlotManager.cs`, `CursorReadout.cs`)

- `Waiting for log...` - centred empty message, first frame.
- `Time (s)` axis label with tick labels from `-0.50` to `2.50`.
- Three Castle runs drawn as solid / dashed / dotted. RPM is the focused,
  loud channel; Throttle %, Voltage and Current are drawn dim as context.
- Cursor line in gold, at `0.85 s` in the loaded frames.
- Cursor readout box (second frame): `0.850 s`, then `run 1`, `run 2`,
  `run 3` columns, then one line per visible channel (RPM, Throttle %,
  Voltage, Current) with a colour swatch and the three values.
- Split markers (`Start`, `66 ft`, `132 ft`) are in the app when a GPS log
  carries splits, but are not drawn here - see open items.

### Alignment bar (`AlignmentBar.cs`)

Drawn in the fifth frame:

- `aligning: Castle 2026-11-28 run 2.csv`.
- Buttons `auto`, `<<`, `<`, `>`, `>>`, `reset`, `X`.
- Offset readout `offset +0.020s`.

### Status strip (new, Pattern D)

The current app has no status strip. Pattern D prescribes one, so the mock-up
adds a thin strip. Left shows the loaded-run summary; right shows `Ready`.
No new data is invented.

## States drawn

1. Empty: no logs loaded, channel list open with empty value cells.
2. Three Castle runs loaded, channel list open, cursor and readout shown.
3. Channel list collapsed to the thin strip, chart nearly full width.
4. Chart split into three stacked panes sharing one time axis; pane numbers
   appear on the channel rows.
5. A log armed for alignment, with the alignment bar and an armed chip.
6. View menu open, run strip with some slots loaded and some empty.

## Decisions recorded in the mock-up

- Channel colour: the app has more channels than the six design-system series
  colours, and red and green are reserved for pass and fail. The mock-up
  cycles the six series colours in drawer order, so each channel keeps a
  stable colour and the focused-channel model stops any clash. This is written
  under "Rules this screen follows".
- The old theme's blue accents (selected tab, Save project, B button, armed
  chip, alignment bar) become gold in the design system.

## Open items / unsure

- Split markers (66 ft / 132 ft) need a colour in the design system chart
  tokens. The mock-up leaves them out rather than invent a colour.
- The current config defaults every ESC channel to visible, plus GPS Speed and
  G-Force X. The mock-up draws a typical focused working state (RPM,
  Throttle %, Voltage, Current on, the rest off) to show the focus model
  clearly.
- The header band title: the mock-up uses `DragOverlay` (as the workbench
  template does). The design docs say the band title names the window, so
  `Logs` is the alternative worth confirming.
- The pane button and the `↕` line-size button both exist in the code; the
  brief grouped them as "axis buttons". The mock-up keeps them separate and
  faithful.
- The alignment bar uses gold tint for the armed state; the design system has
  no dedicated "armed" colour, so gold-as-active was chosen.
