using System;
using ParityProof.Core.Utils;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class EtaSmootherTests
{
    [Fact]
    public void InitialState_HasNoEstimate()
    {
        EtaSmoother smoother = new();
        Assert.Equal(TimeSpan.Zero, smoother.CurrentEstimate);
        Assert.Equal(-1.0, smoother.SmoothedSeconds);
    }

    [Fact]
    public void RegisterSample_ZeroOrNegative_LeavesItUnknown()
    {
        long currentTimeMs = 1000;
        EtaSmoother smoother = new(timestampProviderMs: () => currentTimeMs);

        smoother.RegisterSample(TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, smoother.CurrentEstimate);

        smoother.RegisterSample(TimeSpan.FromSeconds(-5));
        Assert.Equal(TimeSpan.Zero, smoother.CurrentEstimate);
    }

    [Fact]
    public void RegisterSample_FirstPositiveEstimate_ImmediatelyUpdates()
    {
        long currentTimeMs = 1000;
        EtaSmoother smoother = new(timestampProviderMs: () => currentTimeMs);

        smoother.RegisterSample(TimeSpan.FromSeconds(65));
        Assert.Equal(TimeSpan.FromSeconds(65), smoother.CurrentEstimate);
        Assert.Equal(65.0, smoother.SmoothedSeconds);
    }

    [Fact]
    public void RegisterSample_SubsequentEstimates_ThrottledByInterval()
    {
        long currentTimeMs = 0;
        EtaSmoother smoother = new(
            alpha: 0.5,
            minUpdateIntervalMs: 2000,
            timestampProviderMs: () => currentTimeMs);

        // Initial sample at t=0ms -> immediate update
        smoother.RegisterSample(TimeSpan.FromSeconds(100));
        Assert.Equal(TimeSpan.FromSeconds(100), smoother.CurrentEstimate);

        // Sample at t=500ms (within 2000ms threshold)
        currentTimeMs = 500;
        smoother.RegisterSample(TimeSpan.FromSeconds(80));
        // Smoothed value: 0.5 * 80 + 0.5 * 100 = 90
        Assert.Equal(90.0, smoother.SmoothedSeconds);
        // Displayed text should remain unchanged from initial update
        Assert.Equal(TimeSpan.FromSeconds(100), smoother.CurrentEstimate);

        // Sample at t=1500ms (still within 2000ms threshold)
        currentTimeMs = 1500;
        smoother.RegisterSample(TimeSpan.FromSeconds(70));
        // Smoothed value: 0.5 * 70 + 0.5 * 90 = 80
        Assert.Equal(80.0, smoother.SmoothedSeconds);
        Assert.Equal(TimeSpan.FromSeconds(100), smoother.CurrentEstimate);

        // Sample at t=2100ms (interval >= 2000ms reached)
        currentTimeMs = 2100;
        smoother.RegisterSample(TimeSpan.FromSeconds(60));
        // Smoothed value: 0.5 * 60 + 0.5 * 80 = 70 (01:10)
        Assert.Equal(70.0, smoother.SmoothedSeconds);
        Assert.Equal(TimeSpan.FromSeconds(70), smoother.CurrentEstimate);
    }

    [Fact]
    public void RegisterSample_SpikeIsDampenedByEma()
    {
        long currentTimeMs = 0;
        EtaSmoother smoother = new(
            alpha: 0.2,
            minUpdateIntervalMs: 2000,
            timestampProviderMs: () => currentTimeMs);

        smoother.RegisterSample(TimeSpan.FromSeconds(100));
        Assert.Equal(100.0, smoother.SmoothedSeconds);

        currentTimeMs = 2500;
        // Sudden spike to 500s: 0.2 * 500 + 0.8 * 100 = 100 + 80 = 180s
        smoother.RegisterSample(TimeSpan.FromSeconds(500));
        Assert.Equal(180.0, smoother.SmoothedSeconds);
        Assert.Equal(TimeSpan.FromSeconds(180), smoother.CurrentEstimate);
    }
}
