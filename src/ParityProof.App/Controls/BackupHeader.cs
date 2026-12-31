using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;

namespace ParityProof.App.Controls;

/// <summary>
/// The name of a backup above its column. A name that does not fit is shortened to the parts that differ from the other
/// backups.
/// </summary>
internal sealed class BackupHeader : Border
{
    private readonly string _fullName;
    private readonly string[] _otherNames;
    private readonly TextBlock _shownName = new()
    {
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxLines = 2
    };

    public BackupHeader(BackupDestination backup, IReadOnlyList<BackupDestination> allBackups)
    {
        _fullName = backup.Name;
        _otherNames = allBackups.Where(other => other.Id != backup.Id).Select(other => other.Name).ToArray();
        AutomationProperties.SetAccessibilityView(_shownName, AccessibilityView.Raw);
        ToolTip.SetTip(this, $"{backup.Name}\n{backup.RootPath}");
        Background = Brushes.Transparent;
        Child = _shownName;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!Fits(_fullName, availableSize.Width))
        {
            int context = 1;
            while (context < _fullName.Length && Fits(Shorten(context + 1), availableSize.Width))
            {
                context++;
            }

            _shownName.Text = Shorten(context);
        }

        return base.MeasureOverride(availableSize);
    }

    private string Shorten(int context) => BackupNames.Shorten(_fullName, _otherNames, context);

    private bool Fits(string name, double width)
    {
        _shownName.Text = name;
        _shownName.Measure(new Size(width, double.PositiveInfinity));
        return !_shownName.TextLayout.TextLines.Any(line => line.HasCollapsed);
    }
}
