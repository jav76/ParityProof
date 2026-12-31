# Contributing

You need the .NET 10 SDK.

```bash
dotnet test ParityProof.slnx -c Release
dotnet format ParityProof.slnx --verify-no-changes --severity warn
```

Run both commands before you open a pull request. CI runs them on every pull request, after each merge to `main` and before each release. Tests run on Linux and Windows.

## Which test project to use

| Project | Use it for |
| :--- | :--- |
| `tests/ParityProof.Engine.Tests` | Scanning, hashing, matching, copying, reports and view models |
| `tests/ParityProof.App.Tests` | Anything that depends on the real window: layout, clipping, clicks, focus |

## Add a window test

Window tests open the real `MainWindow` without a display. A scripted engine and scripted drives replace verification and drive detection, and there is no cache, so tests never touch your data.

1. Derive the test class from `MainWindowTest` and mark the test with `[AvaloniaFact]` or `[AvaloniaTheory]`.
2. Call `Open(width, height, backupCount)`.
3. Put the window in the state you need: `VerifyAsync()` finishes with `Engine.Files`, and `StartVerifyingAsync()` keeps a verification running.
4. Find controls by accessible name and check them.

```csharp
public sealed class ExampleTests : MainWindowTest
{
    [AvaloniaFact]
    public async Task CancelButton_IsVisibleWhileVerifying()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 2);

        await app.StartVerifyingAsync();

        app.AssertFullyVisible(app.Find<Button>("Cancel Active Operation"));
    }
}
```

After changing the view model or simulating input, call `Settle()` so layout catches up before you check anything.

When a window test fails, a screenshot is saved to `failed-windows` in the test output folder. CI adds it to the `test-and-coverage-results-Linux` or `test-and-coverage-results-Windows` artifact.

## See every state of the window

`WindowScenes.cs` describes every state of the main window once. `WindowSceneTests` checks each of them at 960 x 650, 1440 x 900 and 1920 x 1080, with text at 100% and 160%:

1. The buttons that apply now are fully visible and can be used, and only the most important one is highlighted.
2. At least five files are visible whenever files are listed.
3. No text is cut off without an ellipsis or a tooltip.
4. Everything that can be used has an accessible name and can be reached with Tab.
5. Nothing says that something is fine without a finished check. The strips, the numbers on the tabs and the facts show a result only while it applies, and lists of live or old results say so.

When you add a state, add it to `WindowScenes.All`. What needs scrolling at a size is listed with its reason in `KnownLimit.cs`. Everything else must be fixed.

To save a picture of each state and a page that shows them side by side, name a folder:

```bash
PARITYPROOF_SCREENSHOTS=/tmp/window-screenshots dotnet test tests/ParityProof.App.Tests --filter "FullyQualifiedName~WindowSceneTests"
```

Then open `index.html` in that folder. On every pull request, CI adds the same pictures as the artifact `window-screenshots`, also when a test fails.

## Update the README

One command draws the pictures in `resources/screenshots` again, from sample data:

```bash
PARITYPROOF_README_PICTURES=1 dotnet test tests/ParityProof.App.Tests --filter "FullyQualifiedName~ReadmePictureTests"
```

Run it when the look of the window changes, and look at the pictures before you commit them. Without a change, you get the same files again. `ReadmePictureTests.cs` describes what they show. The texts for people who cannot see them are in the README.

`ReadmeTests` fails when the README names a button, status or shortcut that the app does not have:

- **Bold words** must be words of the app, unless a colon follows, as in this list.
- **Rows of the shortcut table** must match the list in the About panel.

## What window tests do not cover

These tests do not cover native window behavior, file dialogs or GPU rendering.
