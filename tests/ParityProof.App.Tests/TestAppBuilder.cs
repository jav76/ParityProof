using Avalonia;
using Avalonia.Headless;
using Avalonia.Platform;
using ParityProof.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace ParityProof.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .AfterPlatformServicesSetup(_ => ReplacePlatformSettings())
        .WithInterFont();

    // Avalonia has no public way to replace a part of the headless system, so the compiler cannot see these members.
    private static void ReplacePlatformSettings()
    {
        dynamic services = typeof(AvaloniaLocator).GetProperty("CurrentMutable")!.GetValue(null)!;
        IPlatformSettings headless = services.GetService(typeof(IPlatformSettings));
        services.Bind<IPlatformSettings>().ToConstant(ScriptedPlatformSettings.Create(headless));
    }
}
