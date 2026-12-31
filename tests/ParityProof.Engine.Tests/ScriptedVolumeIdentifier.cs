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
    public ConcurrentDictionary<string, string> Ids { get; } = new();

    /// <summary>
    /// A folder that does not answer until the test sets the event.
    /// </summary>
    public (string FolderName, ManualResetEventSlim Answer)? Slow { get; set; }

    public string? GetVolumeId(string realPath)
    {
        string name = Path.GetFileName(realPath);
        if (Slow is { } slow && slow.FolderName == name)
        {
            slow.Answer.Wait();
        }

        return Ids.TryGetValue(name, out string? id) ? id : null;
    }
}
