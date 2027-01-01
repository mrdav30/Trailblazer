using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Trailblazer.Benchmarks.Pathing;

/// <summary>Separates owned world setup allocations from managed memory retained across replacement.</summary>
internal static class NavigationWorldMemoryCapture
{
    internal static int Run(int samples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samples, 1);

        Console.WriteLine("slots,readers_per_pool,sample,setup_bytes,one_live,both_live,disposed_rooted,replacement_live");
        foreach (int slots in new[] { 1, 2, 4, 8 })
        {
            foreach (int readers in new[] { 1, 100, 128, 500, 1000 })
            {
                var settings = NavigationQueryCapacityCapture.SettingsFor(slots, readers);
                for (int sample = -1; sample < samples; sample++)
                    Capture(settings, slots, readers, sample);
            }
        }
        return 0;
    }

    // Settle finalizers before sampling. One forced read alone can undercount even an empty world.
    private static long LiveBytes()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(true);
    }

    // Keep each replacement out of the next baseline, even when the JIT extends local lifetimes.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Capture(TrailblazerWorldContextSettings settings, int slots, int readers, int sample)
    {
        long baseline = LiveBytes();
        using var replacement = Replace(settings, baseline, out long setup, out long one, out long both, out long rooted);
        long remaining = LiveBytes() - baseline;
        GC.KeepAlive(settings);

        if (sample >= 0)
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{slots},{readers},{sample},{setup},{one},{both},{rooted},{remaining}"));
    }

    // Return before measuring the survivor so no local can still root the old world.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TrailblazerWorldContext Replace(TrailblazerWorldContextSettings settings, long baseline,
        out long setup, out long one, out long both, out long rooted)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        var old = TrailblazerWorldContext.CreateOwned(settings: settings);
        setup = GC.GetAllocatedBytesForCurrentThread() - start;
        TrailblazerWorldContext replacement;
        using (old)
        {
            one = LiveBytes() - baseline;
            replacement = TrailblazerWorldContext.CreateOwned(settings: settings);
            both = LiveBytes() - baseline;
        }

        rooted = LiveBytes() - baseline;
        GC.KeepAlive(old);
        return replacement;
    }
}
