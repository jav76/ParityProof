using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ParityProof.App.Controls;

/// <summary>
/// Makes its content fill the available space, and scrolls only when that space is smaller than the content's
/// MinWidth or MinHeight.
/// </summary>
/// <remarks>
/// A plain ScrollViewer offers its content unlimited space, which would make the file list create every row. The
/// size is set while measuring, not by a binding to Bounds, because Bounds is empty during the first layout pass.
/// </remarks>
public sealed class FillScrollViewer : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Content is Layoutable content && double.IsFinite(availableSize.Width) && double.IsFinite(availableSize.Height))
        {
            content.Width = Math.Max(availableSize.Width, content.MinWidth);
            content.Height = Math.Max(availableSize.Height, content.MinHeight);
        }

        return base.MeasureOverride(availableSize);
    }
}
