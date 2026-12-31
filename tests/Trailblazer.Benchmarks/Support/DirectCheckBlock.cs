using System;
using Chronicler.Diagnostics;

namespace Trailblazer.Benchmarks;

/// <summary>Records direct checks during a frame block and verifies each actor's schedule outside timing.</summary>
internal sealed class DirectCheckBlock(int frames, int agentCount)
{
    private readonly byte[] _observations = new byte[frames * agentCount];

    internal int[] Counts { get; } = new int[frames];

    internal void Clear()
    {
        Array.Clear(Counts);
        Array.Clear(_observations);
    }

    internal void Simulate(TrailblazerWorldContext context, BenchmarkNavigator[] agents, int frame)
    {
        Counts[frame] = BenchmarkNavigator.SimulateWithDirectChecks(context, agents,
            _observations.AsSpan(frame * agents.Length, agents.Length));
    }

    internal void Validate(string mode, int?[] phases, long clockOrigin, bool preparation)
    {
        int total = 0;
        for (int frame = 0; frame < Counts.Length; frame++)
        {
            long logicalFrame = preparation
                ? clockOrigin - Counts.Length + frame
                : clockOrigin + frame;
            int remainder = (int)(logicalFrame % 16);
            int expected = 0;
            int observed = 0;
            for (int agent = 0; agent < phases.Length; agent++)
            {
                bool expectedAgent = preparation && frame == 0
                    || mode == "Unphased" && frame % 16 == 0
                    || mode != "Unphased" && phases[agent] == remainder;
                bool observedAgent = _observations[frame * phases.Length + agent] != 0;
                if (expectedAgent)
                    expected++;
                if (observedAgent)
                    observed++;
                ChronicleGuard.ThrowIfTrue(
                    observedAgent != expectedAgent,
                    $"Guided frame {mode} {(preparation ? "preparation" : "measured")} per-agent LOS schedule "
                    + $"mismatch at frame {frame}, agent {agent}: expected={expectedAgent}, actual={observedAgent}.");
            }
            ChronicleGuard.ThrowIfTrue(
                Counts[frame] != observed || observed != expected,
                $"Guided frame {mode} {(preparation ? "preparation" : "measured")} LOS schedule "
                + $"mismatch at frame {frame}: expected={expected}, observed={observed}, actual={Counts[frame]}.");
            if (!preparation)
                total += observed;
        }
        if (!preparation)
        {
            ChronicleGuard.ThrowIfTrue(
                total != phases.Length * 4,
                $"Guided frame {mode} measured {total} periodic rays instead of {phases.Length * 4}.");
            for (int agent = 0; agent < phases.Length; agent++)
            {
                int agentTotal = 0;
                for (int frame = 0; frame < Counts.Length; frame++)
                    agentTotal += _observations[frame * phases.Length + agent];
                ChronicleGuard.ThrowIfTrue(
                    agentTotal != 4,
                    $"Guided frame {mode} agent {agent} measured {agentTotal} periodic rays instead of 4.");
            }
        }
    }
}
