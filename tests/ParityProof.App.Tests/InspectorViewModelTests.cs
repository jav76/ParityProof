using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class InspectorViewModelTests : IDisposable
{
    private const string FILE_A = "/card/IMG_000A.JPG";
    private const string FILE_B = "/card/IMG_000B.JPG";

    private static readonly ExifMetadataInfo CameraA = new(CameraModel: "Camera A", HasExif: true);
    private static readonly ExifMetadataInfo CameraB = new(CameraModel: "Camera B", HasExif: true);

    private readonly ScriptedMediaDetailsReader _reader = new() { KeepReading = true };
    private readonly InspectorViewModel _inspector;
    private readonly string _rootDir = Directory.CreateTempSubdirectory("ParityProof_Inspector_").FullName;

    public InspectorViewModelTests()
    {
        _inspector = new InspectorViewModel(_reader);
    }

    [AvaloniaFact]
    public void NewInspector_IsEmpty()
    {
        AssertIsEmpty();
    }

    [AvaloniaFact]
    public void Show_GoesFromLoadingToReady()
    {
        MediaItemViewModel item = CreateItem(FILE_A);
        CountingBitmap preview = new();

        _inspector.Show(item);
        Assert.Same(item, _inspector.Item);
        Assert.Equal(InspectorState.Loading, _inspector.State);
        Assert.True(_inspector.IsLoading);
        Assert.False(_inspector.HasNoPreview);

        FinishMetadata(FILE_A, CameraA);
        Assert.Equal("Camera A", _inspector.Metadata.CameraModel);
        Assert.Equal(InspectorState.Loading, _inspector.State);

        FinishPreview(FILE_A, preview);
        Assert.Equal(InspectorState.Ready, _inspector.State);
        Assert.Same(preview, _inspector.Preview);
        Assert.False(_inspector.IsLoading);
        Assert.False(_inspector.HasNoPreview);
        Assert.Equal(0, preview.DisposeCount);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShowingAnotherFileWhileOneIsLoading_EndsWithTheOtherFile(bool firstFileFinishesLast)
    {
        CountingBitmap previewA = new();
        CountingBitmap previewB = new();
        _inspector.Show(CreateItem(FILE_A));
        FinishMetadata(FILE_A, CameraA);

        _inspector.Show(CreateItem(FILE_B));
        Assert.Same(ExifMetadataInfo.Empty, _inspector.Metadata);
        Assert.True(_reader.PreviewTokens[FILE_A].IsCancellationRequested);

        FinishMetadata(FILE_B, CameraB);
        Assert.False(_reader.PreviewTokens[FILE_B].IsCancellationRequested);
        if (firstFileFinishesLast)
        {
            FinishPreview(FILE_B, previewB);
            FinishPreview(FILE_A, previewA);
        }
        else
        {
            FinishPreview(FILE_A, previewA);
            Assert.Equal(InspectorState.Loading, _inspector.State);
            FinishPreview(FILE_B, previewB);
        }

        Assert.Equal("IMG_000B.JPG", _inspector.Item?.FileName);
        Assert.Equal("Camera B", _inspector.Metadata.CameraModel);
        Assert.Equal(InspectorState.Ready, _inspector.State);
        Assert.Same(previewB, _inspector.Preview);
        Assert.Equal(1, previewA.DisposeCount);
        Assert.Equal(0, previewB.DisposeCount);
    }

    [AvaloniaFact]
    public void CameraDataOfAnEarlierFile_IsNotShownForTheNextOne()
    {
        _inspector.Show(CreateItem(FILE_A));
        _inspector.Show(CreateItem(FILE_B));

        FinishMetadata(FILE_A, CameraA);

        Assert.Same(ExifMetadataInfo.Empty, _inspector.Metadata);
        Assert.DoesNotContain(FILE_A, _reader.PreviewTokens.Keys);
    }

    [AvaloniaFact]
    public void FailureOfAnEarlierFile_DoesNotEndTheLoadingOfTheNextOne()
    {
        _inspector.Show(CreateItem(FILE_A));
        FinishMetadata(FILE_A, CameraA);
        _inspector.Show(CreateItem(FILE_B));

        _reader.FailPreview(FILE_A, new IOException("The card was removed."));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(InspectorState.Loading, _inspector.State);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearingDuringALoad_EndsEmpty(bool isAppExit)
    {
        CountingBitmap preview = new();
        _inspector.Show(CreateItem(FILE_A));
        FinishMetadata(FILE_A, CameraA);

        if (isAppExit)
        {
            _inspector.Dispose();
        }
        else
        {
            _inspector.Clear();
        }

        AssertIsEmpty();
        Assert.True(_reader.PreviewTokens[FILE_A].IsCancellationRequested);

        FinishPreview(FILE_A, preview);
        AssertIsEmpty();
        Assert.Equal(1, preview.DisposeCount);
    }

    [AvaloniaFact]
    public void ReplacedPreview_IsDisposedOnceAndOnlyAfterTheViewLetItGo()
    {
        CountingBitmap preview = new();
        _inspector.Show(CreateItem(FILE_A));
        FinishMetadata(FILE_A, CameraA);
        FinishPreview(FILE_A, preview);
        List<int> disposedWhenTheViewHears = new();
        _inspector.PropertyChanged += (_, _) => disposedWhenTheViewHears.Add(preview.DisposeCount);

        _inspector.Show(CreateItem(FILE_B));
        Assert.Null(_inspector.Preview);
        Assert.Equal(1, preview.DisposeCount);
        Assert.NotEmpty(disposedWhenTheViewHears);
        Assert.All(disposedWhenTheViewHears, count => Assert.Equal(0, count));

        _inspector.Clear();
        _inspector.Dispose();
        Assert.Equal(1, preview.DisposeCount);
    }

    [AvaloniaFact]
    public void MovingThroughManyFiles_DisposesEveryPreviewButTheLast()
    {
        CountingBitmap[] previews = Enumerable.Range(0, 100).Select(_ => new CountingBitmap()).ToArray();
        for (int i = 0; i < 100; i++)
        {
            _inspector.Show(CreateItem($"/card/IMG_{i:0000}.JPG"));
            FinishMetadata($"/card/IMG_{i:0000}.JPG", CameraA);

            // Some previews are shown before the next file is chosen, the others are still being decoded then.
            if (i % 3 == 0)
            {
                FinishPreview($"/card/IMG_{i:0000}.JPG", previews[i]);
            }
        }

        for (int i = 98; i >= 0; i--)
        {
            if (i % 3 != 0)
            {
                FinishPreview($"/card/IMG_{i:0000}.JPG", previews[i]);
            }
        }

        Assert.Equal("IMG_0099.JPG", _inspector.Item?.FileName);
        Assert.Same(previews[99], _inspector.Preview);
        Assert.Equal(0, previews[99].DisposeCount);
        Assert.All(previews.SkipLast(1), preview => Assert.Equal(1, preview.DisposeCount));

        _inspector.Dispose();
        Assert.Equal(1, previews[99].DisposeCount);
    }

    [AvaloniaFact]
    public void ShowingTheSameFileAgain_ReadsItAgainOnlyWithoutAPreview()
    {
        MediaItemViewModel item = CreateItem(FILE_A);
        _inspector.Show(item);
        _inspector.Show(item);
        FinishMetadata(FILE_A, CameraA);
        FinishPreview(FILE_A, null);
        Assert.Equal(InspectorState.NoPreview, _inspector.State);
        Assert.Equal([FILE_A], _reader.Files);

        _inspector.Show(item);
        Assert.Equal(InspectorState.Loading, _inspector.State);
        Assert.Equal([FILE_A, FILE_A], _reader.Files);

        FinishMetadata(FILE_A, CameraA);
        FinishPreview(FILE_A, new CountingBitmap());
        _inspector.Show(item);
        Assert.Equal(InspectorState.Ready, _inspector.State);
        Assert.Equal([FILE_A, FILE_A], _reader.Files);
    }

    [AvaloniaFact]
    public void FailedRead_EndsWithoutAPreview()
    {
        _inspector.Show(CreateItem(FILE_A));
        FinishMetadata(FILE_A, CameraA);

        _reader.FailPreview(FILE_A, new IOException("The card was removed."));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(InspectorState.NoPreview, _inspector.State);
        Assert.True(_inspector.HasNoPreview);
        Assert.Null(_inspector.Preview);
        Assert.Equal("Camera A", _inspector.Metadata.CameraModel);
    }

    [AvaloniaFact]
    public async Task CorruptImage_EndsWithoutAPreview()
    {
        string filePath = Path.Combine(_rootDir, "IMG_0001.JPG");
        File.WriteAllBytes(filePath, [0xFF, 0xD8, .. new byte[1000]]);
        using InspectorViewModel inspector = new(new MediaDetailsReader());

        inspector.Show(CreateItem(filePath));
        await WaitUntilLoadedAsync(inspector);

        Assert.Equal(InspectorState.NoPreview, inspector.State);
        Assert.Null(inspector.Preview);
    }

    [AvaloniaFact]
    public async Task MovingQuicklyThroughRealPhotos_EndsWithTheLastOne()
    {
        const int COUNT = 100;
        for (int i = 0; i < COUNT; i++)
        {
            // Only the last photo is higher than wide.
            TestImages.Save(Path.Combine(_rootDir, $"IMG_{i:0000}.JPG"), 60, i == COUNT - 1 ? 120 : 30);
        }

        using InspectorViewModel inspector = new(new MediaDetailsReader());
        List<bool> isOnUiThread = new();
        inspector.PropertyChanged += (_, _) => isOnUiThread.Add(Dispatcher.UIThread.CheckAccess());
        for (int i = 0; i < COUNT; i++)
        {
            inspector.Show(CreateItem(Path.Combine(_rootDir, $"IMG_{i:0000}.JPG")));
            if (i % 10 == 0)
            {
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
        }

        await WaitUntilLoadedAsync(inspector);

        Assert.Equal("IMG_0099.JPG", inspector.Item?.FileName);
        Assert.Equal(InspectorState.Ready, inspector.State);
        Assert.Equal(new PixelSize(360, 720), inspector.Preview?.PixelSize);
        Assert.All(isOnUiThread, Assert.True);
    }

    public void Dispose()
    {
        _inspector.Dispose();
        try
        {
            Directory.Delete(_rootDir, recursive: true);
        }
        catch (IOException)
        {
            // On Windows, a cancelled decode that is still running keeps its photo open.
        }
    }

    private static MediaItemViewModel CreateItem(string filePath) => new(new VerificationResultItem(
        new MediaFile(Path.GetFileName(filePath), filePath, 1024, DateTime.UnixEpoch, MediaCategory.PhotoStandard),
        new Dictionary<string, FileMatchStatus>()));

    private static async Task WaitUntilLoadedAsync(InspectorViewModel inspector)
    {
        while (inspector.IsLoading)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    private void FinishMetadata(string filePath, ExifMetadataInfo metadata)
    {
        _reader.FinishMetadata(filePath, metadata);
        Dispatcher.UIThread.RunJobs();
    }

    private void FinishPreview(string filePath, Bitmap? preview)
    {
        _reader.FinishPreview(filePath, preview);
        Dispatcher.UIThread.RunJobs();
    }

    private void AssertIsEmpty()
    {
        Assert.Equal(InspectorState.Empty, _inspector.State);
        Assert.Null(_inspector.Item);
        Assert.Null(_inspector.Preview);
        Assert.Same(ExifMetadataInfo.Empty, _inspector.Metadata);
        Assert.False(_inspector.IsLoading);
        Assert.True(_inspector.HasNoPreview);
    }

    private sealed class CountingBitmap : Bitmap
    {
        public CountingBitmap()
            : base(new MemoryStream(TestImages.Create(4, 3)))
        {
        }

        public int DisposeCount { get; private set; }

        public override void Dispose()
        {
            DisposeCount++;
            base.Dispose();
        }
    }
}
