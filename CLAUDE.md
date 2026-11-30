# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

**DragOverlay** (repo: `CastleOverlayV2`) is a Windows tool (WPF shell on the Stew Mac design system, with some pages still hosting old WinForms controls) that overlays up to 3 Castle ESC `.csv` logs and optional RaceBox GPS logs on a single ScottPlot chart for RC drag-racing analysis. Castle Link 2 is the reference for hover, colors, alignment, and axis layout.

## Build / Run

There is no automated lint. Tests live in `Tests/CastleOverlayV2.Tests` (xUnit; `dotnet test Tests/CastleOverlayV2.Tests/CastleOverlayV2.Tests.csproj`). Build, run, and publish from `src/CastleOverlayV2/`:

```powershell
dotnet build src/CastleOverlayV2/CastleOverlayV2.csproj -c Release
dotnet run   --project src/CastleOverlayV2/CastleOverlayV2.csproj
dotnet publish src/CastleOverlayV2/CastleOverlayV2.csproj -c Release -r win-x64 --self-contained false -o publish/win-x64
```

The Inno Setup installer script at `installer/installer.iss` packages `publish/win-x64/` — bump `MyAppVersion` and `Models/Config.cs::CurrentBuildNumber` together when releasing, then push a `v<version>` tag to run `.github/workflows/release.yml`. Visual Studio 2022+ also builds via `src/CastleOverlayV2/CastleOverlayV2.sln`.

**Stewart's test build.** His desktop icon "DragOverlay (test build)" opens `src/CastleOverlayV2/bin/Release/net8.0-windows/CastleOverlayV2.exe`. Whenever a change is ready for him to test, build Release from the branch he is testing (`dotnet build ... -c Release`) so the icon runs it. If the build can't copy the exe, the app is open: ask him to close it. His other desktop icon is the installed copy, his stable fallback.

**Local installer.** The local `publish/win-x64/` holds leftover Mac and Linux files from an old build, which bloat the installer to 35 MB. Publish into an empty folder and point ISCC at it (`/DMyPublishDir=...`) instead.

## Pinned dependencies

Treat these versions as constraints, not suggestions:

- **ScottPlot.WPF 5.0.55** (project pins ScottPlot v5; ScottPlot v4 syntax is incompatible — never mix). ScottPlot.WinForms 5.0.55 is still referenced only for the hosted WinForms TC page (`TcPanel`); remove it when that page is rebuilt in WPF.
- **CsvHelper 33.1.0**
- **Newtonsoft.Json 13.0.3**
- **.NET 8 (net8.0-windows)**, WPF (UseWPF) plus WinForms for hosted controls, Windows-only

## Architecture

The window is a top bar (Logs / Tune / TC tabs; Logs-only actions show only on Logs), the run strip (Logs page only), then one page. The Logs page is the channel list (left) and the chart, which can be split into 1-3 stacked panes sharing one time axis; the Tune page compares every run's tune. See `Docs/UI_Layout_Plan.md` and `Docs/Split_View_Plan.md`.

Data flows in one direction: **CSV → Loader → `RunData` → `PlotManager` → ScottPlot `FormsPlot`**. `MainFormPresenter` owns the runs and all business logic; `MainWindow` (WPF) is the view (`IMainView`) and forwards control events to it. Pages live in `Views/` (LogsPage, TunePage, TcPage). `Theme/` is a straight copy of the design system theme: never edit it, put our styles in `Theme/DragOverlay.xaml`. `ThemeService` switches light/dark. Settings (`Views/SettingsWindow.cs`, with the Logger WiFi card `Views/LoggerWifiCard.cs` built in; there is no separate WiFi window) and the small dialogs (`Views/DialogWindows.cs`: looking, run/session pickers, download progress) are WPF; notices use `StewMacMessage`. `CastleOverlayV2.exe --shots <folder>` saves pictures of each window and runs the layout checks (see `Preview/`). `ConfigService` reads/writes user prefs to `%AppData%\Roaming\DragOverlay\config.json`.

### Slot model (read carefully — it's load-bearing)

`MainFormPresenter` keeps runs in `_runs` (`Dictionary<int, RunData>`), keyed by slot, as two parallel sets:

- Castle slots 1–3
- RaceBox / Mini Logger slots 4–6 (UI slot 1–3 + 3); RaceBox header metadata is held separately as `_raceBox1/2/3` (`RaceBoxData`)
- In `PlotManager`, RaceBox uses **plot slot = UI slot + 3** (so UI RaceBox slot 1 is plot slot 4)
- `LineStyleHelper.GetLinePattern(slot - 1)` indexes off the plot slot — keep that mapping intact when touching either side

`RunData` is dual-purpose: Castle runs populate `.DataPoints` (flat sample list); RaceBox runs populate `.Data` (channel → list) and set `IsRaceBox = true`. Accessing `.DataPoints` on a RaceBox run returns time-only dummies, not real values.

### Plot pipeline

- `PlotManager.PlotAllRuns()` is the canonical replot. Prefer it to assembling a partial run dict by hand.
- `SetSpeedMode` only flips an enum — it has no visible effect on its own; follow with a replot.
- Y axes are per-channel and hidden; X-only zoom is enforced via `ScottPlot.AxisRules` and must be reapplied after any plot rebuild.
- The channel → Y-axis switch expression in `PlotManager` must keep its default arm (`_ => throttleAxis`) — without it, an unknown channel name throws `SwitchExpressionException` and crashes the form.
- Castle colors: Run 1 blue, Run 2 red, Run 3 green. Line styles: solid / dashed / dotted by slot.

### Launch alignment

- t = 0 is detected as `Throttle > 1.65ms` AND `PowerOut > 10W` with debounce (v1.11+).
- Chart window is fixed `-0.5s → +2.5s` around launch; all logs are re-zeroed to this point.
- The CSV column literally named `Temperature` is mapped to the `ESC Temp` channel.
- RPM has a 2P/4P toggle (4P halves the value); the choice is persisted in config.

## Locale / parsing rules

The Castle CSV header sets `CsvConfiguration(CultureInfo.InvariantCulture)`, but that does **not** apply to manual `double.TryParse` / `int.Parse` / `DateTime.Parse` calls on extracted fields. Every numeric or date parse in `CsvLoader`, `RaceBoxLoader`, and anywhere CSV strings are re-parsed must pass `CultureInfo.InvariantCulture` explicitly — otherwise European-locale machines silently parse channels as 0. Recent commits (`cb388e5`) fixed this across the loaders; preserve the pattern when adding new fields.

## Config

`%AppData%\Roaming\DragOverlay\config.json` stores channel visibility, RPM mode, alignment threshold, debug-logging flag, and build number. `ConfigService.Save()` is called on every channel toggle and RPM-mode change, so it's on the hot path — keep it cheap and don't introduce blocking I/O.

`Services/Logger.cs` writes to `%AppData%\Roaming\DragOverlay\debug_log.txt` only when `EnableDebugLogging` is true in config.

## Conventions and gotchas

- **Empty `points` from `RaceBoxLoader`**: `LoadTelemetry` can return `null` or an empty list for malformed/idle files. Always null- and count-check before `.First()` / `.Last()` / `points[launchIndex]`. RaceBox load handlers in `MainForm` were retrofitted with try/catch (`3c8f431`) — keep that pattern when adding new RaceBox slots.
- **Missing `Power-Out` column**: `CsvLoader` now warns and aborts (`e2035d4`) rather than silently returning empty `DataPoints`. Don't reintroduce the silent path.
- **Hover scan**: `PlotManager`'s mouse hover is now a single linear pass (`f56292f`) — don't re-add per-pixel `Array.Sort` / `BinarySearch` over every scatter.
- **GovGain**: referenced in docs and README but **not implemented** — no axis, no color, no entry in `GetChannelsWithRaw`. Treat it as not-yet-supported, not as broken.
- Services (`CsvLoader`, `RaceBoxLoader`) currently call `MessageBox.Show` directly. That makes them un-unit-testable and unsafe off the UI thread — don't add new direct UI calls there if there's another way.

## Project layout

```
src/CastleOverlayV2/
├─ Program.cs, MainForm.cs(/.Designer.cs/.resx)
├─ MainFormPresenter.cs, IMainView.cs
├─ Views/      LogsPage (RunStrip, AlignmentBar, ChannelList, status strip), TunePage, TcPage
├─ Controls/   TunePanel, TuneCurvePreview, TcPanel (still WinForms), ChartStack, CursorReadout
├─ Models/     RunData, DataPoint, Config, RaceBoxData, RaceBoxPoint
├─ Services/   CsvLoader, RaceBoxLoader, ConfigService, Logger, ThrottlePercent
├─ Plot/       PlotManager (coordinator: shared state, hover, cursor box, alignment, trim menu),
│              ChartPane (one ScottPlot chart: lines, axes, locks), ChannelPaneMap (channel → pane)
├─ Utils/      ColorMap, LineStyleHelper
└─ Resources/  icon + screenshots
Docs/          FEATURES, DELIVERY_PLAN, STRUCTURE, DEVELOPMENT_LOG, audit/
installer/     installer.iss (Inno Setup)
publish/       output of `dotnet publish` (ignored by IDE, used by installer)
Tests/         CastleOverlayV2.Tests (xUnit), sample logs and tunes, WorkingMWE (rollback reference)
```

## Development workflow — MANDATORY

Claude Code must follow this process for every code or doc change in this repo. No exceptions.

1. **Never commit directly to `main`.** `main` is the merge target, not a working branch.
2. **Branch per change.** Create a new branch off `main` for every task. Naming:
   - `feature/<short-name>` for new functionality
   - `fix/<short-name>` for bug fixes
   - `docs/<short-name>` for documentation-only changes
   - `chore/<short-name>` for cleanup, deps, build, etc.
3. **Push the branch and open a PR.** Use `gh pr create` against `main`. Include a summary and a test/verify plan in the body.
4. **Do not merge.** Only the user (Stewart) merges. Wait for explicit approval — phrasing like "merge it", "go ahead and merge", or "ship it". A thumbs-up on the diff is not authority to merge.
5. **Never force-push to `main`.** Never push directly to `main`. Never `git reset --hard` on `main` without explicit instruction.
6. **One logical change per PR.** Don't bundle unrelated work. If scope grows mid-task, stop and ask before expanding.

If a change has already been committed to `main` locally by mistake, stop and tell the user — do not push. Offer to move the commit onto a branch and reset `main` to `origin/main`.

## Project conventions

- Deliver full files, not partial snippets. Commit only stable, testable chunks.
- Verify ScottPlot v5 / CsvHelper API against official docs — don't guess; v4 and v5 are not compatible.
- `Docs/audit/` contains a recent multi-pass audit (sessions 2026-03-05 / 06). When touching `PlotManager`, `CsvLoader`, or the RaceBox handlers, skim those files first — most known landmines are catalogued there.
