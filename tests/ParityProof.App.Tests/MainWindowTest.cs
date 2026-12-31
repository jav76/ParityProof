using System;
using System.IO;
using System.Linq;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Base for window tests. Saves a screenshot of the window when a test fails; CI uploads the folder.
/// </summary>
public abstract class MainWindowTest : IDisposable
{
    private MainWindowHarness? _harness;

    internal MainWindowHarness Open(double width, double height, int backupCount, string? rootDir = null)
    {
        Assert.Null(_harness);
        _harness = new MainWindowHarness(width, height, backupCount, rootDir);
        return _harness;
    }

    public void Dispose()
    {
        if (_harness is not null && TestContext.Current.TestState?.Result == TestResult.Failed)
        {
            string testName = TestContext.Current.Test?.TestDisplayName ?? "unknown";
            string fileName = string.Concat(testName.Select(character => char.IsLetterOrDigit(character) ? character : '_'));
            _harness.SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "failed-windows", fileName + ".png"));
        }

        _harness?.Dispose();
        GC.SuppressFinalize(this);
    }
}
