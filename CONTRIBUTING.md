# Contributing

You need the .NET 10 SDK.

```bash
dotnet test ParityProof.slnx -c Release
dotnet format ParityProof.slnx --verify-no-changes --severity warn
```

Run both commands before you open a pull request. CI runs on every push to a branch of this repository, before each release, or when started by hand from the Actions tab. It does not run on pull requests from forks: the maintainer runs it on the change after reviewing it.

## Which test project to use

| Project | Use it for |
| :--- | :--- |
| `tests/ParityProof.Engine.Tests` | Scanning, hashing, matching, copying, reports and view models |
| `tests/ParityProof.App.Tests` | Anything that depends on the real window: layout, clipping, clicks, focus |

## Add a window test

Window tests open the real `MainWindow` without a display. A scripted engine replaces verification, and the cache is a temporary file, so tests never touch your data.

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

When a window test fails, a screenshot is saved to `failed-windows` in the test output folder. CI adds it to the `self-hosted-test-results` artifact, or to `test-and-coverage-results` when `ci.yml` runs.

These tests do not cover native window behavior, file dialogs or GPU rendering.
