using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class ShortcutTests : MainWindowTest
{
    [AvaloniaTheory]
    [InlineData(PhysicalKey.R, RawInputModifiers.Control, "Check started.")]
    [InlineData(PhysicalKey.F5, RawInputModifiers.None, "Check started.")]
    [InlineData(PhysicalKey.D, RawInputModifiers.Control, "Duplicate scan started.")]
    [InlineData(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift, "Copy started.")]
    public async Task Operations_StartOnceFromTheKeyboard(PhysicalKey key, RawInputModifiers modifiers, string announcement)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.WriteCardPhoto();
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();
        List<string> announcements = [];
        int starts = 0;
        app.ViewModel.PropertyChanged += (_, e) =>
            starts += e.PropertyName == nameof(MainViewModel.IsOperationActive) && app.ViewModel.IsOperationActive ? 1 : 0;
        app.ViewModel.Run.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunViewModel.Announcement))
            {
                announcements.Add(app.ViewModel.Run.Announcement);
            }
        };

        Press(app, key, modifiers);
        await app.WaitUntilOperationEndsAsync();

        Assert.Equal(1, starts);
        Assert.Equal(announcement, announcements.First());
    }

    [AvaloniaFact]
    public async Task ControlP_Pauses()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        await app.StartVerifyingAsync();

        Press(app, PhysicalKey.P, RawInputModifiers.Control);

        Assert.Equal("Pausing...", app.ViewModel.Run.Display.PauseButtonText);
    }

    [AvaloniaFact]
    public async Task ListShortcuts_StillWork()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        MainViewModel vm = app.ViewModel;

        foreach ((PhysicalKey key, string tab) in new[]
            {
                (PhysicalKey.Digit2, "Verified"), (PhysicalKey.Digit3, "Missing"), (PhysicalKey.Digit4, "Partial"),
                (PhysicalKey.Digit5, "Corrupt"), (PhysicalKey.Digit6, "Duplicates"), (PhysicalKey.Digit1, "All")
            })
        {
            Press(app, key, RawInputModifiers.Control);
            Assert.Equal(tab, vm.ActiveTab);
        }

        Press(app, PhysicalKey.F, RawInputModifiers.Control);
        Assert.Same(app.Find<TextBox>("Search Media Files"), app.Window.FocusManager.GetFocusedElement());

        vm.SelectedMediaItem = vm.FilteredItems[0];
        Assert.True(vm.IsInspectorOpen);
        Press(app, PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(vm.IsInspectorOpen);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Equal, PhysicalKey.Minus, PhysicalKey.Digit0)]
    [InlineData(PhysicalKey.NumPadAdd, PhysicalKey.NumPadSubtract, PhysicalKey.NumPad0)]
    public void TextSizeShortcuts_StillWork(PhysicalKey larger, PhysicalKey smaller, PhysicalKey reset)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);

        Press(app, larger, RawInputModifiers.Control);
        Assert.Equal(1.1, app.ViewModel.TextScale);
        Press(app, smaller, RawInputModifiers.Control);
        Press(app, smaller, RawInputModifiers.Control);
        Assert.Equal(0.9, app.ViewModel.TextScale);
        Press(app, reset, RawInputModifiers.Control);
        Assert.Equal(1, app.ViewModel.TextScale);
    }

    private static void Press(MainWindowHarness app, PhysicalKey key, RawInputModifiers modifiers)
    {
        app.Window.KeyPressQwerty(key, modifiers);
        app.Window.KeyReleaseQwerty(key, modifiers);
        app.Settle();
    }
}
