using System;
using System.Reflection;
using Avalonia.Platform;

namespace ParityProof.App.Tests;

/// <summary>
/// The settings of the headless system, with a theme that a test can change while the app runs. It starts light.
/// </summary>
/// <remarks>
/// A proxy, because Avalonia does not let other code implement <see cref="IPlatformSettings"/>.
/// </remarks>
internal class ScriptedPlatformSettings : DispatchProxy
{
    private IPlatformSettings? _headless;
    private PlatformColorValues _colors = new() { ThemeVariant = PlatformThemeVariant.Light };
    private EventHandler<PlatformColorValues>? _colorValuesChanged;

    public static IPlatformSettings Create(IPlatformSettings headless)
    {
        IPlatformSettings settings = Create<IPlatformSettings, ScriptedPlatformSettings>();
        ((ScriptedPlatformSettings)(object)settings)._headless = headless;
        return settings;
    }

    public void ChangeTheme(PlatformThemeVariant theme)
    {
        _colors = new PlatformColorValues { ThemeVariant = theme };
        _colorValuesChanged?.Invoke(this, _colors);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        switch (targetMethod!.Name)
        {
            case nameof(IPlatformSettings.GetColorValues):
                return _colors;
            case "add_" + nameof(IPlatformSettings.ColorValuesChanged):
                _colorValuesChanged += (EventHandler<PlatformColorValues>?)args![0];
                return null;
            case "remove_" + nameof(IPlatformSettings.ColorValuesChanged):
                _colorValuesChanged -= (EventHandler<PlatformColorValues>?)args![0];
                return null;
            default:
                return targetMethod.Invoke(_headless, args);
        }
    }
}
