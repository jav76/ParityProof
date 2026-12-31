using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.Controls;

namespace ParityProof.App.Tests;

/// <summary>
/// The rules for every state of the main window. Each one returns what is wrong, so that one run finds all faults.
/// </summary>
internal sealed partial class WindowChecks(MainWindowHarness app, WindowScene scene)
{
    private const int MINIMUM_ROWS = 5;
    private const int MAX_TAB_STOPS = 200;
    private const double ROUNDING = 0.5;

    // Only for screen readers, so it is drawn outside its box on purpose.
    private const string ANNOUNCEMENT = "Announcement";

    /// <summary>
    /// The buttons that apply now are in sight without scrolling, and only the most important one is highlighted.
    /// </summary>
    public IEnumerable<string> FindActionsOutOfSight(WindowView view)
    {
        Button[] buttons = Visible<Button>().ToArray();
        string[] usable = scene.PrimaryAction is null ? [.. scene.Actions] : [scene.PrimaryAction, .. scene.Actions];
        foreach (string action in usable.Concat(scene.DisabledActions))
        {
            Button? button = buttons.SingleOrDefault(candidate => GetName(candidate) == action);
            if (button is null)
            {
                yield return $"\"{action}\" is not there";
                continue;
            }

            if (button.IsEffectivelyEnabled != usable.Contains(action))
            {
                yield return $"\"{action}\" can {(button.IsEffectivelyEnabled ? "be used" : "not be used")}";
            }

            string? fault = app.DescribeCutOff(button);
            if (KnownLimit.Find(action, scene, view) is not null)
            {
                fault = fault is null ? $"\"{action}\" is in sight now, so its limit can go" : DescribeCutOffAfterScrolling(button);
            }

            if (fault is not null)
            {
                yield return fault;
            }
        }

        Button[] highlighted = buttons.Where(button => button.Classes.Contains("primary") && button.IsEffectivelyEnabled).ToArray();
        bool isAsExpected = scene.PrimaryAction is null
            ? highlighted.Length == 0
            : highlighted.Length == 1 && GetName(highlighted[0]) == scene.PrimaryAction;
        if (!isAsExpected)
        {
            yield return $"Highlighted: {string.Join(", ", highlighted.Select(GetName))}. Expected: {scene.PrimaryAction ?? "nothing"}";
        }
    }

    /// <summary>
    /// At least five files are in sight without scrolling whenever files are listed.
    /// </summary>
    public IEnumerable<string> FindTooFewFiles(WindowView view)
    {
        int rows = CountFilesInSight();
        if (!scene.ListsFiles)
        {
            return rows == 0 ? [] : [$"{rows} files are listed"];
        }

        if (KnownLimit.Find(KnownLimit.FILES, scene, view) is not { } limit)
        {
            return rows >= MINIMUM_ROWS ? [] : [$"Only {rows} files are in sight"];
        }

        if (rows >= MINIMUM_ROWS || rows < limit.MinimumRows)
        {
            return [$"{rows} files are in sight, so the limit is wrong"];
        }

        FillScrollViewer area = Visible<FillScrollViewer>().Single();
        area.Offset = new Vector(0, area.Extent.Height);
        app.Settle();
        int rowsAfterScrolling = CountFilesInSight();
        ScrollToTop();
        return rowsAfterScrolling >= MINIMUM_ROWS ? [] : [$"Only {rowsAfterScrolling} files are in sight after scrolling"];
    }

    /// <summary>
    /// A text that has too little room ends with an ellipsis or has a tooltip with all of it. What scrolls is not cut off,
    /// except for the text in a field.
    /// </summary>
    public IEnumerable<string> FindCutOffTexts()
    {
        foreach (TextBlock text in Visible<TextBlock>().Where(text => text.Name != ANNOUNCEMENT))
        {
            string content = text.Text ?? text.Inlines?.Text ?? string.Empty;
            if (content.Length > 0 && !HasTooltipWith(text, content) && DescribeCutOffText(text, content) is { } fault)
            {
                yield return $"\"{content}\" {fault}";
            }
        }

        foreach (TextBox field in Visible<TextBox>())
        {
            ScrollViewer area = field.GetVisualDescendants().OfType<ScrollViewer>().Single();
            if (area.Extent.Width > area.Viewport.Width + ROUNDING && !HasTooltipWith(field, field.Text!))
            {
                yield return $"\"{field.Text}\" needs {area.Extent.Width:F1} px and has {area.Viewport.Width:F1}";
            }
        }
    }

    /// <summary>
    /// Everything that can be used has a name for screen readers. Tab goes to it, or the arrow keys once Tab is in its list,
    /// and it is in sight when it has the focus.
    /// </summary>
    public IEnumerable<string> FindKeyboardFaults()
    {
        Control[] controls = Visible<Control>().Where(IsInteractive).ToArray();
        HashSet<Control> tabStops = [];
        IInputElement? focused = app.Window.FocusManager.GetFocusedElement();
        app.Window.FocusManager.Focus(null);
        for (int i = 0; i < MAX_TAB_STOPS; i++)
        {
            PressTab();
            if (app.Window.FocusManager.GetFocusedElement() is not Control stop || !tabStops.Add(stop))
            {
                break;
            }

            if (!IsInSight(stop))
            {
                yield return $"{Describe(stop)} is out of sight when it has the focus";
            }
        }

        app.Window.FocusManager.Focus(focused);
        ScrollToTop();

        // The list of duplicate groups takes its items away when they scroll out of sight.
        foreach (Control control in controls.Where(control => control.IsAttachedToVisualTree() && control.IsEffectivelyVisible))
        {
            string name = GetName(control);
            if (string.IsNullOrWhiteSpace(name) || name.Contains("ParityProof.App") || name.Contains("Avalonia."))
            {
                yield return $"{Describe(control)} has no name for screen readers";
            }

            if (!tabStops.Contains(control) && !tabStops.Any(stop => IsInSameList(stop, control)))
            {
                yield return $"{Describe(control)} cannot be reached with Tab";
            }
        }
    }

    /// <summary>
    /// Nothing says or looks as if the card or its backups were fine, except what a finished check or scan has shown.
    /// </summary>
    public IEnumerable<string> FindFalseSuccesses()
    {
        string[] texts = Visible<Control>()
            .SelectMany(control => new[]
            {
                (control as TextBlock)?.Text,
                AutomationProperties.GetName(control),
                AutomationProperties.GetHelpText(control),
                ToolTip.GetTip(control) as string
            })
            .OfType<string>()
            .Distinct()
            .ToArray();
        foreach (string text in texts.Where(text => SuccessWords().IsMatch(text)).Except(scene.Successes))
        {
            yield return $"\"{text}\" is shown";
        }

        foreach (string text in scene.Successes.Except(texts))
        {
            yield return $"\"{text}\" is not shown";
        }

        Border edge = Visible<Border>().Single(border => border.Name == "VerdictEdge");
        if (ReferenceEquals(edge.BorderBrush, edge.FindResource(edge.ActualThemeVariant, "StatusVerified")) != scene.IsSafe)
        {
            yield return "The color of the verdict is wrong";
        }
    }

    /// <summary>
    /// The strips, the numbers on the tabs and the facts below the verdict show a result only while it applies. Live and old
    /// results say what they are.
    /// </summary>
    public IEnumerable<string> FindWrongResults()
    {
        StripContent[] strips = Visible<ParityStrip>().SelectMany(ReadLanes).Distinct().DefaultIfEmpty(StripContent.None).ToArray();
        if (strips is not [StripContent strip] || strip != scene.Strips)
        {
            yield return $"The strips show {string.Join(" and ", strips)}. Expected: {scene.Strips}";
        }

        string legend = JoinTexts(Visible<ParityStrip>());
        string expectedLegend = scene.Strips switch
        {
            StripContent.NotChecked => "Not checked",
            StripContent.Live => "Check not finished, results so far: Verified Missing Corrupt Not checked",
            StripContent.Hidden => "Not shown during the duplicate scan",
            StripContent.Final => "Verified Missing Corrupt",
            _ => string.Empty
        };
        if (legend != expectedLegend)
        {
            yield return $"The legend of the strips is \"{legend}\". Expected: \"{expectedLegend}\"";
        }

        string counts = string.Join(", ", Visible<RadioButton>()
            .Where(tab => tab.GroupName == "FileTabs")
            .Select(tab => JoinTexts([tab]))
            .Where(text => text.Any(char.IsDigit)));
        if (counts != string.Join(", ", scene.Counts))
        {
            yield return $"The numbers on the tabs are \"{counts}\". Expected: \"{string.Join(", ", scene.Counts)}\"";
        }

        string? facts = Visible<TextBlock>().SingleOrDefault(text => text.Name == "Facts")?.Text;
        if (facts != scene.Facts)
        {
            yield return $"The facts are \"{facts}\". Expected: \"{scene.Facts}\"";
        }

        string[] notes = Visible<TextBlock>()
            .Select(text => text.Text)
            .Where(text => text is WindowScenes.LIVE_LIST or WindowScenes.OLD_LIST)
            .OfType<string>()
            .ToArray();
        if (!notes.SequenceEqual(scene.ListNote is null ? [] : [scene.ListNote]))
        {
            yield return $"The list says \"{string.Join(" ", notes)}\". Expected: \"{scene.ListNote}\"";
        }
    }

    /// <summary>
    /// The rules are about what is in sight before anyone scrolls.
    /// </summary>
    public void ScrollToTop()
    {
        ScrollViewer[] scrolled = Visible<ScrollViewer>().Where(area => area.Offset != default).ToArray();
        foreach (ScrollViewer area in scrolled)
        {
            area.Offset = default;
        }

        // Drawing the window takes longer than all the rules together.
        if (scrolled.Length > 0)
        {
            app.Settle();
        }
    }

    [GeneratedRegex(
        @"\bsafe\b|good cop|every file is|no duplicates|\bcomplete(d)?\b|success|(?<!partially )backed up|protected|can be formatted",
        RegexOptions.IgnoreCase)]
    private static partial Regex SuccessWords();

    private IEnumerable<T> Visible<T>()
        where T : Control => app.Window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    // With large text, a row can be wider than the space for it. Then the list scrolls to the side too.
    private int CountFilesInSight() => Visible<DataGridRow>()
        .Count(row => app.VisibleHeight(row) >= app.BoundsInWindow(row).Height - app.ViewModel.TextScale);

    private string? DescribeCutOffAfterScrolling(Control control)
    {
        // A request stops at the first scroll area that moves.
        for (int i = 0; i < 2; i++)
        {
            control.BringIntoView();
            app.Settle();
        }

        string? fault = app.DescribeCutOff(control);
        ScrollToTop();
        return fault;
    }

    private static string JoinTexts(IEnumerable<Control> controls) => string.Join(" ", controls
        .SelectMany(control => control.GetVisualDescendants())
        .OfType<TextBlock>()
        .Where(text => text.IsEffectivelyVisible)
        .Select(text => text.Text));

    private static IEnumerable<StripContent> ReadLanes(ParityStrip strip) =>
        strip.Progress?.Select(lane => lane switch
        {
            { Cells: not null } => StripContent.Live,
            { IsResultHidden: true } => StripContent.Hidden,
            _ => StripContent.NotChecked
        }) ?? strip.Map?.Rows.Select(_ => StripContent.Final) ?? [];

    private static string GetName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static string Describe(Control control) => $"{control.GetType().Name} \"{GetName(control)}\"";

    private static bool HasTooltipWith(Control text, string content) =>
        text.GetSelfAndVisualAncestors().OfType<Control>().Any(control =>
            (ToolTip.GetTip(control) as string)?.Contains(content, StringComparison.Ordinal) == true);

    // The parts of a scroll bar or a text field belong to it and are not used on their own. The same goes for the cells of the
    // file list, where the arrow keys move from row to row. A control that cannot take the focus by mistake counts too.
    private static bool IsInteractive(Control control) =>
        control.IsEffectivelyEnabled &&
        control is not (Window or ScrollViewer or DataGridCell) &&
        (control.Focusable ||
            (control is Button or TextBox or ComboBox or ListBox or DataGrid or ParityStrip or GridSplitter &&
                control.TemplatedParent is null));

    private static bool IsInSameList(Control tabStop, Control control) =>
        control.FindAncestorOfType<SelectingItemsControl>(includeSelf: true) is { } list &&
        control is ListBoxItem or ListBox &&
        tabStop.FindAncestorOfType<SelectingItemsControl>(includeSelf: true) == list;

    // These can be higher than the space for them, so one part of them has to be enough.
    private bool IsInSight(Control control) =>
        control is DataGrid or ParityStrip or ListBoxItem ? app.VisibleHeight(control) > 0 : app.DescribeCutOff(control) is null;

    // The headless window would draw itself twice for each key, which takes most of the time of these tests.
    private void PressTab()
    {
        InputElement target = app.Window.FocusManager.GetFocusedElement() as InputElement ?? app.Window;
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Tab, Source = target });
        Dispatcher.UIThread.RunJobs();
    }

    private string? DescribeCutOffText(TextBlock text, string content)
    {
        TextLayout layout = text.TextLayout;
        Size room = text.Bounds.Size.Deflate(text.Padding);
        if (layout.Width > room.Width + ROUNDING || layout.Height > room.Height + ROUNDING)
        {
            return $"needs {layout.Width:F1} x {layout.Height:F1} and has {room.Width:F1} x {room.Height:F1}";
        }

        if (layout.TextLines.Sum(line => line.Length) < content.Length && !layout.TextLines.Any(line => line.HasCollapsed))
        {
            return "ends without an ellipsis";
        }

        double left = text.TextAlignment switch
        {
            TextAlignment.Right => room.Width - layout.Width,
            TextAlignment.Center => (room.Width - layout.Width) / 2,
            _ => 0
        };
        Rect drawn = new Rect(text.Padding.Left + left, text.Padding.Top, layout.Width, layout.Height)
            .TransformToAABB(text.TransformToVisual(app.Window)!.Value);
        double tolerance = app.ViewModel.TextScale;
        foreach (Visual container in text.GetVisualAncestors())
        {
            (bool scrollsX, bool scrollsY) = GetScrollDirections(container);
            if (!scrollsX && !scrollsY && !container.ClipToBounds && container != app.Window)
            {
                continue;
            }

            Rect area = app.BoundsInWindow(container).Inflate(tolerance);
            if ((!scrollsX && (drawn.Left < area.Left || drawn.Right > area.Right)) ||
                (!scrollsY && (drawn.Top < area.Top || drawn.Bottom > area.Bottom)))
            {
                return $"at {drawn} is cut off by {container.GetType().Name} at {area}";
            }

            // Whatever is around a scroll area cuts off the area and not the text, which can be anywhere in it.
            drawn = new Rect(
                scrollsX ? area.X + tolerance : drawn.X,
                scrollsY ? area.Y + tolerance : drawn.Y,
                scrollsX ? area.Width - (2 * tolerance) : drawn.Width,
                scrollsY ? area.Height - (2 * tolerance) : drawn.Height);
        }

        return null;
    }

    private static (bool X, bool Y) GetScrollDirections(Visual container) => container switch
    {
        // Nobody should have to scroll to the side and back to read a line.
        ScrollContentPresenter { TemplatedParent: FillScrollViewer } => (false, true),
        ScrollContentPresenter presenter => (presenter.CanHorizontallyScroll, presenter.CanVerticallyScroll),
        DataGridRowsPresenter => (true, true),
        DataGridCellsPresenter or DataGridColumnHeadersPresenter => (true, false),
        _ => (false, false)
    };
}
