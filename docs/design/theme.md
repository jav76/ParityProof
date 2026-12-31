# Theme

One place decides how the app looks: `src/ParityProof.App/Themes`.

- `Tokens.axaml`: colors, fonts, sizes, corner radius and spacing.
- `Styles.axaml`: style classes built from the tokens.
- `Icons.axaml`: every icon, and which icon each file type gets.
- `StatusMark.axaml`: shape, color and wording of every status.
- `ParityStrip.axaml`: legend of the strip, and the shapes that only the strip needs.

`ThemeTests` checks every rule on this page that can be measured. `WindowThemeTests` checks the text in the window.
`ColorLiteralTests` fails when a color is written anywhere in the app outside `Themes`. `Transparent` is allowed.
`SymbolTests` fails when a symbol or emoji character is used in the source. `IconTests` checks icons and icon-only buttons.

## Rules

- Use a token, never a color literal.
- Pick a token by what the value means, not by its color.
- Status colors are only for the status of files, the verdict on the card, warnings and errors. Buttons, links,
  progress and totals stay gray. A drive is gray until it is 85% full.
- Show a status color as an edge or a mark. Text stays on a surface token: white on a status color is hard to read.
- Never show a status by color alone. Add a shape or a label.
- Never use a symbol or emoji character as an icon. It looks different on every system, and screen readers read it aloud.
- No text below 12 px.
- Use `DynamicResource` for colors, so that they follow a change of theme. Fonts and sizes can use `StaticResource`.

## Dark and light

The app follows the system, also while it is open. In the `Aa` menu, the user can choose System, Light or Dark instead.
`MainViewModel.Theme` holds the choice, and the preferences save it by name.

A Linux desktop reports its theme shortly after the app starts. With the choice System, the app waits for it before it
shows the window, but at most 250 ms. A slower desktop shows a light window first.

- `Tokens.axaml` has one set of values per theme. When you add a color, give it a value in both.
- Choose a light value for light surfaces and measure it. Do not invert the dark one.
- The stock controls get their colors from the two palettes in `App.axaml`. The light set in `Tokens.axaml` also
  replaces a few stock colors that are too faint on light surfaces.
- Code that draws with theme colors must draw again when the theme changes, like `ParityStrip`.

## Layout

`MainWindow` has two columns. [`ui-review.html`](ui-review.html) is the visual reference.

- **Left:** `HeaderView`, then `SetupView` with the card, backups, check depth and files to include. The check button stays
  below it, outside the part that scrolls.
- **Right, from top to bottom:** `VerdictView`, `FileToolbarView` with the tabs and the search, then `FileListView` or
  `DuplicatesView`. `InspectorView` is beside the files.

All views except `SetupView` and `InspectorView` show the `MainViewModel` directly.

`VerdictView` shows the headline, the reason, the facts about the check, the actions, messages and one strip per backup. It
does not scroll with the list, and no filter changes it. While an operation runs, `RunView` takes the place of the headline,
the reason, the facts and the actions. See [Running operations](#running-operations).

**One highlighted action.** Only `IsCheckNext` and `IsCopyNext` decide which button is `primary`, and never both do:

| State | Highlighted |
| :--- | :--- |
| Not checked yet, inputs changed, no media, not fully checked | Check |
| Files are missing, partial or corrupt | Copy |
| A folder could not be read, and no file needs a copy | Check |
| Safe | Nothing: the app never nudges anyone towards formatting |

**After a stopped copy,** the old files stay listed, so that the copy can be repeated. A line above the list says so
(`IsFileListOutdated`). The strips say "Not checked", the tabs have no counts, and the duplicates have to be scanned again.
The same line is there while the copy runs.

**Small windows.** Two containers can be used in a `ContainerQuery`: `layout` is the window and `results` is the right
column, both before the text size is applied.

- Up to 880 px high: smaller gaps, and thin lanes from four backups on. More than seven lanes scroll.
- Right column up to 1020 px wide: search and columns go below the tabs. Up to 900 px: the actions go below the reason,
  and the answers to a question about a backup go below its text. Up to 560 px: `RunView` has a smaller headline, so that
  counting does not add a line. Up to 510 px: on the Duplicates tab, the totals are in two rows and each path has its own
  line. Up to 400 px: the buttons of `RunView` are narrower.
- Window up to 900 px wide, for example with large text: the setup is always 240 px wide, and the right column scrolls up and
  down. It never scrolls to the side, because then nobody could read a line in one go.

`WindowSceneTests` checks every state at every supported size. `KnownLimit.cs` lists what needs scrolling, with the reason.

**Edges of the side panels.** A `PanelSplitter` sets the width of the column with the panel, and closes the column while it is
hidden. `PanelWidthLimits` holds the limits. They only apply when the user moves the edge.

| Input | Effect |
| :--- | :--- |
| Drag | Resizes the panel |
| Left, Right | Resizes the panel by 10 |
| Double click, Home | Brings the first width back |

An edge can lose the keyboard focus. When the inspector closes, the files get it. When there are none, or when larger text leaves
the setup only one width, a running operation gets it, or else the button that starts a check.

**Without files,** the place of the list says what to do next: `SetupSteps` before the first check, otherwise one sentence.

## Colors

| Token | Dark | Light | Use |
| :--- | :--- | :--- | :--- |
| `SurfaceWindow` | `#161616` | `#F4F4F2` | Window background |
| `SurfacePanel` | `#1D1D1D` | `#FFFFFF` | Panels |
| `SurfaceRaised` | `#282828` | `#E8E8E6` | Hovered items, menus, empty slots |
| `Line` | `#3A3A3A` | `#D8D8D6` | Borders and dividers, selected row |
| `TextPrimary` | `#F2F2F0` | `#1A1A19` | Main text |
| `TextSecondary` | `#B4B4B0` | `#4C4C49` | Supporting text |
| `TextMuted` | `#949490` | `#5E5E5A` | Captions and disabled text |
| `StatusVerified` | `#3D9A74` | `#0A6852` | Every backup has the file |
| `StatusPartial` | `#D6A32A` | `#977300` | Some backups have the file |
| `StatusMissing` | `#E4572E` | `#AB1116` | No backup has the file |
| `StatusCorrupt` | `#B07BE8` | `#7F50C8` | A backup differs from the card |
| `StatusNotChecked` | `#C8C8C4` | `#2A2A28` | Not checked yet, or left out |
| `ControlAccent` | `#767672` | `#6E6E6A` | Check boxes and other stock controls |

The `Action...` tokens belong to the button classes.

## Measured values

Lowest text contrast on the three surfaces (at least 4.5 is required):

| Text | Dark | Light |
| :--- | :--- | :--- |
| `TextPrimary` | 13.15 | 14.20 |
| `TextSecondary` | 7.09 | 7.02 |
| `TextMuted` | 4.84 | 5.31 |

Distance between status colors, in OKLab times 100. Each cell shows full color vision, then the lower of red and green
color blindness (at least 15 and 8 are required).

Dark:

| | Partial | Missing | Corrupt | Not checked |
| :--- | :--- | :--- | :--- | :--- |
| **Verified** | 20.3 / 12.1 | 26.2 / 10.4 | 26.2 / 16.2 | 23.5 / 18.5 |
| **Partial** | | 17.3 / 10.3 | 29.1 / 28.2 | 16.2 / 15.7 |
| **Missing** | | | 25.3 / 25.0 | 26.6 / 21.4 |
| **Corrupt** | | | | 22.6 / 21.1 |

A mid gray for `StatusNotChecked` does not work: `#767672` is only 5.7 away from `StatusVerified` with color blindness.

Light:

| | Partial | Missing | Corrupt | Not checked |
| :--- | :--- | :--- | :--- | :--- |
| **Verified** | 18.0 / 11.1 | 26.0 / 9.4 | 25.6 / 18.1 | 19.7 / 17.6 |
| **Partial** | | 19.1 / 9.8 | 28.8 / 27.8 | 31.3 / 29.1 |
| **Missing** | | | 26.4 / 25.6 | 26.3 / 10.6 |
| **Corrupt** | | | | 31.7 / 29.4 |

Every status color also has a contrast of at least 3 on the selected row. That is why the light ones are dark:
`StatusPartial` has 3.09.

## Status marks

Show a status with the `StatusMark` control: `<controls:StatusMark Status="{Binding StatusKind}"/>`. Never choose a status
color in a view model: report the state there and let a style class pick the color.

| Status | Shape |
| :--- | :--- |
| Verified | A full slot |
| Partial | A slot that is half full |
| Missing | An empty slot, open at the top |
| Corrupt | Taller than its slot, with a crack through it |
| Not checked | A dash |

- `StatusKindExtensions` turns the engine's statuses into a `StatusKind`. An unknown status becomes "Not checked", never
  "Verified".
- `ShowLabel="False"` hides the label. Screen readers still announce it.
- `Label` replaces the wording where the status word does not fit, such as "Match" for a checksum.
- `Size` sets the height of the mark. The default is 16.
- `AutomationProperties.Name` replaces what screen readers announce where the status alone is not clear, such as
  "Studio NAS: Missing".

## Icons

Show an icon with the `Icon` control: `<controls:Icon Data="{StaticResource IconClose}"/>`.

- **Color:** an icon has the color of the text around it, and fades with it in a disabled button or menu item.
- **Size:** 16 px. Set `Width` and `Height` together for another size.
- **Next to text:** put both in a horizontal `StackPanel` with a spacing of 6. In a menu, use `MenuItem.Icon`.
  Give the button an `AutomationProperties.Name`, and the label `AutomationProperties.AccessibilityView="Raw"`, so that
  screen readers read the button once.
- **Without text:** give the button an `AutomationProperties.Name` and a `ToolTip.Tip`. Screen readers skip the icon.
- **File types:** `<controls:FileTypeIcon Category="..."/>`. They are gray, because color is only for a status.
- **New icons:** draw only lines, in a box of 16 by 16, at least 1 away from its edges. The control adds round line ends
  and a line width of 1.5.

**Source and license:** all icons were drawn for ParityProof and use the license of the project (MIT). None comes from an
icon set.

## Shortcuts

`Shortcuts.All` is the only place that names keys that work in the whole window. To add a shortcut, add one line there. It then
works, and the About panel lists it. Never set a `HotKey` or a second `KeyBinding` for the same keys.

Show the keys in a tooltip or an accessible name with the name of the shortcut in brackets:
`ToolTip.Tip="{views:WithKeys 'Larger text ([LargerText])'}"` becomes "Larger text (Ctrl++)".

## Setup

`SetupView` shows a `SetupViewModel`. It needs nothing from the rest of the window.

- **Problems:** each one is a `notice error` below its field: the card (`CardProblem`), the list of backups (`BackupsProblem`)
  or one backup (`BackupDestinationViewModel.Problem`). The field has the same text as `AutomationProperties.HelpText`, and
  the text itself is a polite live region. Never repeat it as a `Notice`. It goes away when the field is
  corrected or the card is gone, and it changes when another drive is at the path of the backup.
- **Focus:** when a check cannot start, the focus moves to the field with the problem.
- **Check depth:** a `StepList` with the class `scale`. Every step up to the chosen one is filled. Its name and one sentence
  are below the scale, and the button beside the heading explains all steps. Arrow keys, Home and End choose a step. The scale
  ends at both sides, so that one key too many never turns Full into Super-Fast.

## Backups

- **`BackupCard`:** one backup in the setup. It says "Checking..." when a drive takes more than half a second to answer, and
  shows the "Not checked" mark with "Not connected", "Different drive" or "Blocked by Flatpak". Free space is only shown
  while the backup is connected.
- **`BackupQuestionView`:** a `notice warning` with buttons below the verdict. It appears when an operation needs a backup that
  is not there. The keyboard focus moves to its first button, and back when it is answered.

## Running operations

`RunView` shows checks, copies and duplicate scans. Its only source is the `OperationSnapshot`, which `RunViewModel` turns
into words. There is exactly one progress bar for the operation.

| | Rule |
| :--- | :--- |
| Refresh | At once for a new state or phase, otherwise at most every 250 ms. Speeds at most once per second |
| Time left | Shown once the estimate stayed within 25% for 5 seconds. Other words replace it after they were true for 5 seconds. Pauses do not count |
| Slowest drive | Named once its measured speed was at most half of the next slowest for 5 seconds. Never when only one drive is measured |
| Details | Closed at first. The choice is kept until the app closes |
| Screen readers | One polite live region: start, pause, resume, cancel and end. A run without a result ends with "not done". In between, the first problem of a check, and each quarter of the files, at most every 30 seconds |

The live region is in `VerdictView`, because `RunView` is hidden when the end is announced.

**Strips while an operation runs.** They never show a final result:

| Operation | Strips |
| :--- | :--- |
| Check | The results so far, with "Check not finished, results so far:" before the legend. All lanes fill together, because the engine finishes a file on all backups at once |
| Copy | "Not checked": the backups are changing |
| Duplicate scan | Empty lanes with "Not shown during the duplicate scan". The result comes back at the end. Without a result: "Not checked" |

**Live results.** While a check runs, its results are only there to be looked at. The verdict, the counts, the reports and the
copy use nothing but the final results.

- **Source:** `LiveResults` collects what the engine reports. Every check has its own, so a late result of an old check cannot
  get into a new one.
- **Refresh:** strips and list change together with the headline, at most every 250 ms. Only the cells of finished files are
  worked out again.
- **Status colors:** a file has its final status as soon as it is reported, so its cell looks as it will at the end. A cell with
  a file that is not checked yet never looks verified. The label before the legend and "check not finished" in the text of
  every lane must stay, because a green lane without them would look like a verdict.
- **List:** only problems, at most 500 of each status, so that many missing files never hide a corrupt one. A line above it
  says so (`IsFileListLive`). Selection, scroll position and sort order stay. All files are listed at the end, problems first.
- **New rows:** 25 at a time, corrupt files first. Hundreds at once in a sorted list would stop the window for a moment.
- **Keyboard focus:** it stays in the list, the search and the inspector when the final results arrive. If it moved to
  "Check again", the next key would start a new check and take the result away.
- **No longer valid:** `ClearVerificationResults` takes live results away like every other result. That happens when the check
  is cancelled or fails, and at once when the setup changes. Nothing more is shown until the next check.

`DesignTimeData` has a scripted moment of every state for the previewer and the tests.

## File list

`FileTable` is the `DataGrid` for the files of a check. It adds one status column per backup after the overall status.

- **Which backups:** `Backups` gets the backups of the last check (`MainViewModel.CheckedBackups`), not the current list.
  Without results there are no backup columns.
- **Names:** backups with the same folder name also show parent folders: "Samsung T7/Photos". Use the names in
  `CheckedBackups` wherever results are shown.
- **Little space:** all backup columns get the same width, from 108 px down to 39 px. Below 100 px, only the mark is
  shown. The tooltip and the accessible name always say "backup: status".
- **Long names:** `BackupHeader` shows two lines. A name that does not fit keeps its start and the parts that differ
  from the other backups: "Wedding Backup 2" becomes "Wed…2". It gets a third line if even its shortest form does not
  fit in two. The tooltip and the accessible name keep the full name.
- **Sort arrow:** it is before the name in every column, so that it takes no space from the name.
- **Sorting:** the first click puts problems first: corrupt, missing, not checked, verified.
- **No result:** a file without a result for a backup shows "Not checked".

## HTML report

The HTML report must work as a single file, so it has its own copy of the theme in `src/ParityProof.Engine/Reporting`:

- `ReportStyles.cs`: the dark color tokens as CSS variables with the same names, and white paper colors for printing.
- `ReportMark.cs`: shape and wording of every status. On paper, each mark has a dark edge, because the status colors are
  too light for white.

`HtmlReportThemeTests` fails when a color, shape or word differs from the app. Change both places together.

## Parity strip

`ParityStrip` draws a `ParityMap`: one lane per backup, in the order the files were shot. It uses the shapes and colors
of `StatusMark`.

- **Cells:** 5 to 24 px wide. A cell with several files shows the most serious status. In a cell narrower than 8 px,
  the missing shape is only its base.
- **No result:** set `Progress` without `Cells`. Each lane is then one long thin dash. `Progress` hides `Map`, so an old
  result never shows through.
- **Results so far:** set `Progress` with `Cells`. They look like those of a result, but the legend starts with "Check not
  finished, results so far:", and they cannot be selected.
- **Result hidden:** set `IsResultHidden` for a result that exists but must not be seen now. The lanes are empty.
- **Number of cells:** divide the map again with `WithCellCount` when `CellCapacity` changes, away from the UI thread.
  Until then the strip stretches the old map. `MainViewModel.FitCardMap` does this.
- **Height of a lane:** `LaneHeight` is 32, or 16 for many backups in a low window. Four or more lanes set `:many`.
- **Selection:** `Selection` holds file positions, so it stays valid when the number of cells changes. Clear it when
  the map gets other files.
- **Current cell or name:** the strip marks it itself while the keyboard is used, with an outline in the text color
  around a cell or a line under a name. The usual focus frame is off, because it would cover names and cells.
- **Marked file:** `HighlightedFile` puts a small arrow above its cell.

| Input | Effect |
| :--- | :--- |
| Point at a cell | Shows its backup, frames and counts |
| Point at a backup name | Shows the counts of the whole lane |
| Click, or drag | Selects one cell, or several |
| Arrow keys, Home, End | Move to another cell and show the same text as pointing at it |
| Left from the first cell | Goes to the backup name and shows the counts of the whole lane |
| Shift with Left, Right, Home or End | Extends the selection and shows its counts |
| Enter | Selects |
| Escape | Clears the selection |
| F8 | Goes to the next place where files are not verified |

While `Progress` is set, there are no cells. Up and Down then go from one backup name to the next.

## Type

| Token | Font | Use |
| :--- | :--- | :--- |
| `FontText` | Barlow | All text |
| `FontHeading` | Barlow Semi Condensed (Medium, SemiBold) | Headings and the verdict |
| `FontData` | IBM Plex Mono | Frame numbers, hashes, versions |

Sizes: `FontSizeCaption` 12, `FontSizeSmall` 13, `FontSizeBody` 14, `FontSizeEmphasis` 15, `FontSizeTitle` 18,
`FontSizeVerdict` 34.

The window turns off ligatures (`FontFeatures="-liga"`), because both Barlow fonts draw two hyphens as one long dash.
A name or a command would then look wrong. A control with its own `FontFeatures` must repeat it, for example
`tnum, -liga`.

Barlow has no Cyrillic, Greek or Asian letters. File names with those letters use a system font.

## Style classes

| Class | On | Use |
| :--- | :--- | :--- |
| `primary` | `Button` | The one main action of a view |
| `secondary` | `Button`, `ToggleButton` | Other actions |
| `quiet` | `Button` | Minor actions, without a border |
| `compact` | `Button`, `ToggleButton` | Together with one of the above: a smaller button for rows and dialogs |
| `panel` | `Border` | A panel |
| `badge` | `Border` | A short label on a raised surface |
| `verdict` | `Border` | The colored edge of the verdict: add `safe`, `partial`, `incomplete` or `unsafe`, or `operation` while something runs. The headline beside it always says the same in words |
| `band` | `Border` | A panel from edge to edge, with a line above and below |
| `handle` | `PanelSplitter` | The edge of a side panel that can be moved: add `left` or `right` for the side with the line |
| `notice` | `Border` | A message: add `warning` or `error` |
| `total` | `HeaderedContentControl` | A number with its name |
| `operation` | `ProgressBar` | Progress of a running operation |
| `capacity` | `ProgressBar` | Used space of a drive: add `low` or `critical` |
| `tab` | `RadioButton` | One of several views of the same list |
| `choices` | `ChoiceList` | A short list with one choice, drawn as radio buttons |
| `scale` | `StepList` | Steps from the least to the most, drawn as a bar |
| `files` | `DataGrid` | A table of files |
| `heading` | `TextBlock` | Headings. Add `verdict` for the verdict |
| `section` | `TextBlock` | The name of a group of settings |
| `supporting` | `TextBlock` | Supporting sentences |
| `caption` | `TextBlock` | Small explanations |
| `figures` | `TextBlock` | Numbers that line up below each other |
| `data` | `TextBlock` | Frame numbers, hashes, versions |

## Fonts

The font files come from [google/fonts](https://github.com/google/fonts) at commit
`d50d12f162efc7bde4ce60f64b03949c56c9f317` and use the SIL Open Font License. Each license sits next to its font and is
copied to `licenses` in every package. When you add a font, add its `OFL.txt` too.
