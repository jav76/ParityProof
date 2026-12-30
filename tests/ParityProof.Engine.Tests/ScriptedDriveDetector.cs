using System;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Reports only the drives a test plugs in or removes, and never looks at the real ones. The window tests use it too.
/// </summary>
internal sealed class ScriptedDriveDetector : IDriveDetector
{
    public event EventHandler<DriveNotificationEventArgs>? DriveChanged;

    public bool IsStarted { get; private set; }

    public bool HasListeners => DriveChanged is not null;

    public Action? OnDispose { get; set; }

    public void Start() => IsStarted = true;

    public void Stop() => IsStarted = false;

    public void Dispose() => OnDispose?.Invoke();

    /// <summary>
    /// Raises the event on a background thread, like the real detectors. It still has to be applied on the UI thread.
    /// </summary>
    public void Raise(string drivePath, DriveEventType eventType, string volumeLabel = "OTHER")
    {
        DriveNotificationEventArgs args = new(drivePath, volumeLabel, isRemovable: true, eventType);
        Task.Run(() => DriveChanged?.Invoke(this, args)).GetAwaiter().GetResult();
    }
}
