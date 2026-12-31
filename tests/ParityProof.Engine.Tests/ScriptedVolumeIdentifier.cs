using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using ParityProof.Core.Interfaces;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Knows only the drives a test tells it about, by the name of the folder. The window tests use it too.
/// </summary>
internal sealed class ScriptedVolumeIdentifier : IVolumeIdentifier
{
    private int _slowLookCount;

    public ConcurrentDictionary<string, string> Ids { get; } = new();

    /// <summary>
    /// A folder that does not answer until the test sets the event.
    /// </summary>
    public (string FolderName, ManualResetEventSlim Answer)? Slow { get; set; }

    /// <summary>
    /// How often the app has looked at the slow folder.
    /// </summary>
    public int SlowLookCount => _slowLookCount;

    public string? GetVolumeId(string realPath)
    {
        string name = Path.GetFileName(realPath);
        if (Slow is { } slow && slow.FolderName == name)
        {
            Interlocked.Increment(ref _slowLookCount);
            slow.Answer.Wait();
        }

        return Ids.TryGetValue(name, out string? id) ? id : null;
    }
}
