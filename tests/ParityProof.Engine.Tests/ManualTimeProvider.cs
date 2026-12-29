using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ParityProof.Engine.Tests;

/// <summary>
/// A clock that moves only when a test says so. Timers fire on the calling thread, inside <see cref="Advance"/>.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly List<ManualTimer> _timers = new();
    private TimeSpan _now;

    public int ActiveTimerCount => _timers.Count;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _now.Ticks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ManualTimer timer = new(this, () => callback(state), _now + dueTime, period);
        _timers.Add(timer);
        return timer;
    }

    public void Advance(TimeSpan duration)
    {
        TimeSpan end = _now + duration;
        while (_timers.Where(timer => timer.DueAt <= end).MinBy(timer => timer.DueAt) is { } next)
        {
            _now = next.DueAt;
            next.Fire();
        }

        _now = end;
    }

    private sealed class ManualTimer : ITimer
    {
        private readonly ManualTimeProvider _owner;
        private readonly Action _callback;
        private readonly TimeSpan _period;

        public ManualTimer(ManualTimeProvider owner, Action callback, TimeSpan dueAt, TimeSpan period)
        {
            _owner = owner;
            _callback = callback;
            _period = period;
            DueAt = dueAt;
        }

        public TimeSpan DueAt { get; private set; }

        public void Fire()
        {
            DueAt += _period;
            _callback();
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => _owner._timers.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
