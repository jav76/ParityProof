using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Cache;
using ParityProof.Engine.Matching;

namespace ParityProof.Engine.Tests;

public sealed class OverwrittenBackupTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _backupDir;

    public OverwrittenBackupTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_Overwritten_" + Guid.NewGuid().ToString("N"));
        _cardDir = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        _backupDir = Directory.CreateDirectory(Path.Combine(_rootDir, "backup")).FullName;
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task BackupOverwrittenWithTheNextPhotoOfABurst_IsNoticed(VerificationMode mode)
    {
        DateTime takenUtc = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        WritePhotoOnCardAndBackup("IMG_0001.JPG", takenUtc);
        string nextPhoto = WritePhotoOnCardAndBackup("IMG_0002.JPG", takenUtc.AddMilliseconds(500));
        Assert.Equal(OverallSafetyStatus.SafeToFormat, await VerifyAsync(mode));

        File.Copy(nextPhoto, Path.Combine(_backupDir, "IMG_0001.JPG"), overwrite: true);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, await VerifyAsync(mode));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_rootDir, recursive: true);
    }

    private async Task<OverallSafetyStatus> VerifyAsync(VerificationMode mode)
    {
        MultiDestinationVerifier verifier = new(new SqliteIndexCache(Path.Combine(_rootDir, "cache_index.db")));
        (VerificationSummary summary, _) = await verifier.VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", _backupDir)],
            mode,
            FilterPreset.PhotosOnly);
        return summary.SafetyStatus;
    }

    private string WritePhotoOnCardAndBackup(string name, DateTime takenUtc)
    {
        string photo = Path.Combine(_cardDir, name);
        byte[] content = new byte[4096];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(photo, content);
        File.SetLastWriteTimeUtc(photo, takenUtc);
        File.Copy(photo, Path.Combine(_backupDir, name));
        return photo;
    }
}
