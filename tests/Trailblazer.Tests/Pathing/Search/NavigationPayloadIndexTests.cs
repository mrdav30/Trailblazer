using System.Collections.Generic;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Search;

public sealed class NavigationPayloadIndexTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(128)]
    public void CollisionsAndSlotReusePreserveIdentityAndExactEvictionOrder(int capacity)
    {
        var index = new NavigationPayloadIndex<Key, Entry>(capacity);
        var order = new List<Entry>();
        for (int i = 0; i < capacity * 20; i++)
        {
            if (order.Count == capacity)
            {
                var victim = order[0];
                Assert.Same(victim, index[index.LeastRecent]);
                index.Remove(index.LeastRecent);
                order.RemoveAt(0);
                Assert.Equal(-1, index.Find(victim.Key, out _));
            }

            var entry = new Entry(new Key(i));
            Assert.Equal(-1, index.Find(entry.Key, out int hash));
            index.Add(entry, hash);
            order.Add(entry);
            Assert.Equal(order.Count, index.Count);

            // Promote a member independently of the order in its collision chain.
            int selected = (i * 7) % order.Count;
            var used = order[selected];
            int slot = index.Find(used.Key, out _);
            index.Touch(slot);
            order.RemoveAt(selected);
            order.Add(used);
            Assert.Same(used, index[slot]);
        }

        foreach (var entry in order)
        {
            Assert.Same(entry, index[index.LeastRecent]);
            index.Remove(index.LeastRecent);
        }
        Assert.Equal(-1, index.LeastRecent);
        Assert.Equal(0, index.Count);
    }

    private readonly record struct Key(int Id)
    {
        public override int GetHashCode() => Id % 4;
    }

    private sealed class Entry(Key key) : INavigationPayloadEntry<Key>
    {
        internal Key Key { get; } = key;
        public bool Matches(in Key other) => other == Key;
    }
}
