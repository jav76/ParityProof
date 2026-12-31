using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using Serilog;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Shows one file with its camera data and a preview, which are read in the background.
/// </summary>
/// <remarks>
/// Call every member on the UI thread. Changes are raised there too. Only the last file asked for is ever shown,
/// whatever order the reads end in. The preview belongs to this class, so use it only while it is the current one.
/// </remarks>
public sealed class InspectorViewModel : ViewModelBase, IDisposable
{
    private static readonly ILogger _logger = AppLogger.ForContext<InspectorViewModel>();

    private readonly IMediaDetailsReader _detailsReader;
    private CancellationTokenSource? _loading;

    public InspectorViewModel(IMediaDetailsReader detailsReader)
    {
        _detailsReader = detailsReader;
    }

    public MediaItemViewModel? Item
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public InspectorState State
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsLoading));
                OnPropertyChanged(nameof(HasNoPreview));
            }
        }
    }

    public bool IsLoading => State == InspectorState.Loading;

    public bool HasNoPreview => State is InspectorState.Empty or InspectorState.NoPreview;

    /// <summary>
    /// Known before the preview, so it can appear while <see cref="State"/> is still loading.
    /// </summary>
    public ExifMetadataInfo Metadata
    {
        get;
        private set => SetProperty(ref field, value);
    } = ExifMetadataInfo.Empty;

    /// <summary>
    /// Set only while <see cref="State"/> is ready.
    /// </summary>
    public Bitmap? Preview
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Does nothing if the file is already shown or loading. A file without a preview is read again.
    /// </summary>
    public void Show(MediaItemViewModel item)
    {
        if (item == Item && State is InspectorState.Loading or InspectorState.Ready)
        {
            return;
        }

        Replace(item, InspectorState.Loading);
        _loading = new CancellationTokenSource();
        _ = LoadAsync(item.FullPath, _loading.Token);
    }

    public void Clear() => Replace(null, InspectorState.Empty);

    public void Dispose() => Clear();

    private void Replace(MediaItemViewModel? item, InspectorState state)
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;

        Bitmap? replacedPreview = Preview;
        Preview = null;
        Metadata = ExifMetadataInfo.Empty;
        Item = item;
        State = state;

        // Last, because the view uses the bitmap until it hears that the preview changed.
        replacedPreview?.Dispose();
    }

    private async Task LoadAsync(string filePath, CancellationToken cancellationToken)
    {
        Bitmap? preview = null;
        try
        {
            ExifMetadataInfo metadata = await _detailsReader.ReadMetadataAsync(filePath, cancellationToken).ConfigureAwait(true);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            Metadata = metadata;
            preview = await _detailsReader.ReadPreviewAsync(filePath, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load thumbnail preview for {FilePath}", filePath);
        }

        // A decode that has started cannot be stopped, so its bitmap can still arrive after the file was replaced.
        if (cancellationToken.IsCancellationRequested)
        {
            preview?.Dispose();
            return;
        }

        Preview = preview;
        State = preview is null ? InspectorState.NoPreview : InspectorState.Ready;
    }
}
