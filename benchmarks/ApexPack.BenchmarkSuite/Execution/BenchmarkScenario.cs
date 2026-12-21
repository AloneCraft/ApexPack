using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using ApexPack.BenchmarkSuite.Contracts;
using ApexPack.BenchmarkSuite.Verification;

namespace ApexPack.BenchmarkSuite.Execution;

internal sealed class BenchmarkScenario<T, TOps> : IBenchmarkScenario
    where TOps : struct, IScenarioOps<T>
{
    private const int AllocationSampleIterations = 64;
    private const int PayloadWarmupIterations = 32;
    private const int MaxStackRounds = 32;

    private readonly Func<T> _factory;
    private readonly Func<T, T, bool> _verify;

    public ScenarioDescriptor Descriptor { get; }

    public BenchmarkScenario(
        string id,
        string tier,
        string description,
        Func<T> factory,
        Func<T, T, bool>? verify = null)
    {
        Descriptor = new ScenarioDescriptor(id, tier, description);
        _factory = factory;
        _verify = verify ?? (static (expected, actual) => DeepGraphVerifier.AreEqual(expected, actual));
    }

    public ScenarioMetrics Execute(in BenchmarkProfile profile)
    {
        T item = _factory();
        byte[] apexBytes = TOps.ApexSerialize(item);
        byte[] mpBytes = TOps.MpSerialize(item);
        bool verified = Verify(item, apexBytes, mpBytes);

        if (profile.PayloadOnly)
        {
            TimeApexSerialize(item, PayloadWarmupIterations);
            TimeMpSerialize(item, PayloadWarmupIterations);
            TimeApexDeserialize(apexBytes, PayloadWarmupIterations);
            TimeMpDeserialize(mpBytes, PayloadWarmupIterations);

            return CreateMetrics(
                item,
                apexBytes,
                mpBytes,
                verified,
                measureAllocations: profile.MeasureAllocations,
                apexSerNs: 0,
                apexDesNs: 0,
                mpSerNs: 0,
                mpDesNs: 0);
        }

        // Warmup past tiered-compilation call threshold so both libraries run fully optimized code.
        if (profile.WarmupMs > 0)
        {
            var warmup = Stopwatch.StartNew();
            while (warmup.ElapsedMilliseconds < profile.WarmupMs)
            {
                TimeApexSerialize(item, 4);
                TimeMpSerialize(item, 4);
                TimeApexDeserialize(apexBytes, 4);
                TimeMpDeserialize(mpBytes, 4);
            }
        }

        if (profile.TieredJitSettleMs > 0 && !OperatingSystem.IsBrowser())
        {
            Thread.Sleep(profile.TieredJitSettleMs);
        }

        int iters = Calibrate(item, apexBytes, mpBytes, profile.BatchTargetMs);
        int rounds = Math.Max(1, profile.Rounds);
        bool settleLoh = !OperatingSystem.IsBrowser() && (apexBytes.Length >= 65536 || mpBytes.Length >= 65536);
        if (settleLoh)
        {
            int maxPayload = Math.Max(apexBytes.Length, mpBytes.Length);
            iters = Math.Min(iters, Math.Max(16, (16 * 1024 * 1024) / maxPayload));
        }

        Span<double> apexSer = rounds <= MaxStackRounds ? stackalloc double[rounds] : new double[rounds];
        Span<double> apexDes = rounds <= MaxStackRounds ? stackalloc double[rounds] : new double[rounds];
        Span<double> mpSer = rounds <= MaxStackRounds ? stackalloc double[rounds] : new double[rounds];
        Span<double> mpDes = rounds <= MaxStackRounds ? stackalloc double[rounds] : new double[rounds];

        for (int r = 0; r < rounds; r++)
        {
            // Alternate library order across rounds to cancel frequency scaling and cache bias.
            if ((r & 1) == 0)
            {
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                apexSer[r] = TimeApexSerialize(item, iters);
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                mpSer[r] = TimeMpSerialize(item, iters);
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                apexDes[r] = TimeApexDeserialize(apexBytes, iters);
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                mpDes[r] = TimeMpDeserialize(mpBytes, iters);
            }
            else
            {
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                mpSer[r] = TimeMpSerialize(item, iters);
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                apexSer[r] = TimeApexSerialize(item, iters);
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                mpDes[r] = TimeMpDeserialize(mpBytes, iters);
                if (settleLoh) GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
                apexDes[r] = TimeApexDeserialize(apexBytes, iters);
            }
        }

        return CreateMetrics(
            item,
            apexBytes,
            mpBytes,
            verified,
            measureAllocations: profile.MeasureAllocations,
            apexSerNs: MedianInPlace(apexSer),
            apexDesNs: MedianInPlace(apexDes),
            mpSerNs: MedianInPlace(mpSer),
            mpDesNs: MedianInPlace(mpDes));
    }

    private bool Verify(T item, byte[] apexBytes, byte[] mpBytes)
    {
        bool apexVerified = _verify(item, TOps.ApexDeserialize(apexBytes));
        bool memoryVerified = _verify(item, TOps.MpDeserialize(mpBytes));
        return apexVerified && memoryVerified;
    }

    private static ScenarioMetrics CreateMetrics(
        T item,
        byte[] apexBytes,
        byte[] mpBytes,
        bool verified,
        bool measureAllocations,
        double apexSerNs,
        double apexDesNs,
        double mpSerNs,
        double mpDesNs)
    {
        long apexSerAlloc = measureAllocations ? MeasureAllocApexSerialize(item) : 0;
        long apexDesAlloc = measureAllocations ? MeasureAllocApexDeserialize(apexBytes) : 0;
        long mpSerAlloc = measureAllocations ? MeasureAllocMpSerialize(item) : 0;
        long mpDesAlloc = measureAllocations ? MeasureAllocMpDeserialize(mpBytes) : 0;

        return new ScenarioMetrics(
            ApexSerializeNs: apexSerNs,
            ApexDeserializeNs: apexDesNs,
            ApexSizeBytes: apexBytes.Length,
            ApexSerializeAllocBytes: apexSerAlloc,
            ApexDeserializeAllocBytes: apexDesAlloc,
            MpSerializeNs: mpSerNs,
            MpDeserializeNs: mpDesNs,
            MpSizeBytes: mpBytes.Length,
            MpSerializeAllocBytes: mpSerAlloc,
            MpDeserializeAllocBytes: mpDesAlloc,
            RoundtripVerified: verified);
    }

    private static int Calibrate(T item, byte[] apexBytes, byte[] mpBytes, double batchTargetMs)
    {
        double targetMs = Math.Max(0.5, batchTargetMs);
        int iters = OperatingSystem.IsBrowser() ? 4 : 16;
        while (true)
        {
            long start = Stopwatch.GetTimestamp();
            TimeApexSerialize(item, iters);
            TimeMpSerialize(item, iters);
            TimeApexDeserialize(apexBytes, iters);
            TimeMpDeserialize(mpBytes, iters);
            double perOpMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 4.0;
            if (perOpMs >= targetMs || iters >= 50_000_000)
            {
                return Math.Max(1, (int)(iters * (targetMs / Math.Max(perOpMs, 1e-6))));
            }
            iters *= 4;
        }
    }

    private static object? s_sink;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double TimeApexSerialize(T item, int iters)
    {
        byte[]? last = null;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++) last = TOps.ApexSerialize(item);
        long end = Stopwatch.GetTimestamp();
        s_sink = last;
        return ToNs(end - start, iters);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double TimeMpSerialize(T item, int iters)
    {
        byte[]? last = null;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++) last = TOps.MpSerialize(item);
        long end = Stopwatch.GetTimestamp();
        s_sink = last;
        return ToNs(end - start, iters);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double TimeApexDeserialize(byte[] bytes, int iters)
    {
        T last = default!;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++) last = TOps.ApexDeserialize(bytes);
        long end = Stopwatch.GetTimestamp();
        s_sink = last;
        return ToNs(end - start, iters);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double TimeMpDeserialize(byte[] bytes, int iters)
    {
        T last = default!;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++) last = TOps.MpDeserialize(bytes);
        long end = Stopwatch.GetTimestamp();
        s_sink = last;
        return ToNs(end - start, iters);
    }

    // Closure-free allocation probes so lambda display classes never distort per-op byte counts.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MeasureAllocApexSerialize(T item)
    {
        s_sink = TOps.ApexSerialize(item);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[]? last = null;
        for (int i = 0; i < AllocationSampleIterations; i++) last = TOps.ApexSerialize(item);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        s_sink = last;
        return Math.Max(0, bytes / AllocationSampleIterations);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MeasureAllocMpSerialize(T item)
    {
        s_sink = TOps.MpSerialize(item);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[]? last = null;
        for (int i = 0; i < AllocationSampleIterations; i++) last = TOps.MpSerialize(item);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        s_sink = last;
        return Math.Max(0, bytes / AllocationSampleIterations);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MeasureAllocApexDeserialize(byte[] bytes)
    {
        s_sink = TOps.ApexDeserialize(bytes);
        long before = GC.GetAllocatedBytesForCurrentThread();
        T last = default!;
        for (int i = 0; i < AllocationSampleIterations; i++) last = TOps.ApexDeserialize(bytes);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        s_sink = last;
        return Math.Max(0, allocated / AllocationSampleIterations);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MeasureAllocMpDeserialize(byte[] bytes)
    {
        s_sink = TOps.MpDeserialize(bytes);
        long before = GC.GetAllocatedBytesForCurrentThread();
        T last = default!;
        for (int i = 0; i < AllocationSampleIterations; i++) last = TOps.MpDeserialize(bytes);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        s_sink = last;
        return Math.Max(0, allocated / AllocationSampleIterations);
    }

    private static double ToNs(long ticks, int iters) => ticks * (1e9 / Stopwatch.Frequency) / iters;

    private static double MedianInPlace(Span<double> values)
    {
        values.Sort();
        return values[values.Length / 2];
    }
}
