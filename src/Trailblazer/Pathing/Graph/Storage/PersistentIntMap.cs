//=======================================================================
// PersistentIntMap.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Stores integer-addressed persistent pages with logarithmic path copying.</summary>
internal sealed class PersistentIntMap<T>
{
    private readonly Node? _root;

    internal static PersistentIntMap<T> Empty { get; } = new(null);

    private PersistentIntMap(Node? root) => _root = root;

    internal int Count => CountOf(_root);

    internal long RetainedBytes => checked(32L + ((long)Count * 72L));

    internal int PersistentNodeCount => Count;

    internal bool TryGetValue(int key, out T value)
    {
        Node? node = _root;
        while (node != null)
        {
            if (key == node.Key)
            {
                value = node.Value;
                return true;
            }
            node = key < node.Key ? node.Left : node.Right;
        }
        value = default!;
        return false;
    }

    internal PersistentIntMap<T> Set(int key, T value) => new(Set(_root, key, value));

    internal PersistentIntMap<T> Set(int key, T value, out int copiedNodeCount)
    {
        copiedNodeCount = 0;
        return new PersistentIntMap<T>(Set(_root, key, value, ref copiedNodeCount));
    }

    internal PersistentIntMap<T> Remove(int key)
    {
        Node? root = Remove(_root, key, out bool removed);
        return removed ? new PersistentIntMap<T>(root) : this;
    }

    internal PersistentIntMap<T> Remove(int key, out int copiedNodeCount)
    {
        copiedNodeCount = 0;
        Node? root = Remove(_root, key, out bool removed, ref copiedNodeCount);
        return removed ? new PersistentIntMap<T>(root) : this;
    }

    internal T GetValueAt(int ordinal)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            (uint)ordinal >= (uint)Count,
            ordinal,
            nameof(ordinal));
        Node node = _root!;
        int leftCount = CountOf(node.Left);
        while (ordinal != leftCount)
        {
            if (ordinal < leftCount)
                node = node.Left!;
            else
            {
                ordinal -= leftCount + 1;
                node = node.Right!;
            }
            leftCount = CountOf(node.Left);
        }

        return node.Value;
    }

    private static Node Set(Node? node, int key, T value)
    {
        if (node == null)
            return new Node(key, value, null, null);
        if (key == node.Key)
            return ReferenceEquals(value, node.Value)
                ? node
                : new Node(key, value, node.Left, node.Right);
        return key < node.Key
            ? Balance(new Node(node.Key, node.Value, Set(node.Left, key, value), node.Right))
            : Balance(new Node(node.Key, node.Value, node.Left, Set(node.Right, key, value)));
    }

    private static Node Set(Node? node, int key, T value, ref int copiedNodeCount)
    {
        if (node == null)
            return NewNode(key, value, null, null, ref copiedNodeCount);
        if (key == node.Key)
            return ReferenceEquals(value, node.Value)
                ? node
                : NewNode(key, value, node.Left, node.Right, ref copiedNodeCount);
        return key < node.Key
            ? Balance(
                NewNode(
                    node.Key,
                    node.Value,
                    Set(node.Left, key, value, ref copiedNodeCount),
                    node.Right,
                    ref copiedNodeCount),
                ref copiedNodeCount)
            : Balance(
                NewNode(
                    node.Key,
                    node.Value,
                    node.Left,
                    Set(node.Right, key, value, ref copiedNodeCount),
                    ref copiedNodeCount),
                ref copiedNodeCount);
    }

    private static Node? Remove(Node? node, int key, out bool removed)
    {
        if (node == null)
        {
            removed = false;
            return null;
        }
        if (key < node.Key)
        {
            Node? left = Remove(node.Left, key, out removed);
            return removed ? Balance(new Node(node.Key, node.Value, left, node.Right)) : node;
        }
        if (key > node.Key)
        {
            Node? right = Remove(node.Right, key, out removed);
            return removed ? Balance(new Node(node.Key, node.Value, node.Left, right)) : node;
        }
        removed = true;
        if (node.Left == null)
            return node.Right;
        if (node.Right == null)
            return node.Left;
        Node successor = node.Right;
        while (successor.Left != null)
            successor = successor.Left;
        return Balance(new Node(
            successor.Key,
            successor.Value,
            node.Left,
            RemoveMinimum(node.Right)));
    }

    private static Node? Remove(
        Node? node,
        int key,
        out bool removed,
        ref int copiedNodeCount)
    {
        if (node == null)
        {
            removed = false;
            return null;
        }
        if (key < node.Key)
        {
            Node? left = Remove(node.Left, key, out removed, ref copiedNodeCount);
            return removed
                ? Balance(
                    NewNode(node.Key, node.Value, left, node.Right, ref copiedNodeCount),
                    ref copiedNodeCount)
                : node;
        }
        if (key > node.Key)
        {
            Node? right = Remove(node.Right, key, out removed, ref copiedNodeCount);
            return removed
                ? Balance(
                    NewNode(node.Key, node.Value, node.Left, right, ref copiedNodeCount),
                    ref copiedNodeCount)
                : node;
        }
        removed = true;
        if (node.Left == null)
            return node.Right;
        if (node.Right == null)
            return node.Left;
        Node successor = node.Right;
        while (successor.Left != null)
            successor = successor.Left;
        return Balance(
            NewNode(
                successor.Key,
                successor.Value,
                node.Left,
                RemoveMinimum(node.Right, ref copiedNodeCount),
                ref copiedNodeCount),
            ref copiedNodeCount);
    }

    private static Node? RemoveMinimum(Node node) => node.Left == null
        ? node.Right
        : Balance(new Node(node.Key, node.Value, RemoveMinimum(node.Left), node.Right));

    private static Node? RemoveMinimum(Node node, ref int copiedNodeCount) => node.Left == null
        ? node.Right
        : Balance(
            NewNode(
                node.Key,
                node.Value,
                RemoveMinimum(node.Left, ref copiedNodeCount),
                node.Right,
                ref copiedNodeCount),
            ref copiedNodeCount);

    private static Node Balance(Node node)
    {
        int balance = HeightOf(node.Left) - HeightOf(node.Right);
        if (balance > 1)
        {
            if (HeightOf(node.Left!.Left) < HeightOf(node.Left.Right))
                node = new Node(node.Key, node.Value, RotateLeft(node.Left), node.Right);
            return RotateRight(node);
        }
        if (balance < -1)
        {
            if (HeightOf(node.Right!.Right) < HeightOf(node.Right.Left))
                node = new Node(node.Key, node.Value, node.Left, RotateRight(node.Right));
            return RotateLeft(node);
        }
        return node;
    }

    private static Node Balance(Node node, ref int copiedNodeCount)
    {
        int balance = HeightOf(node.Left) - HeightOf(node.Right);
        if (balance > 1)
        {
            if (HeightOf(node.Left!.Left) < HeightOf(node.Left.Right))
            {
                node = NewNode(
                    node.Key,
                    node.Value,
                    RotateLeft(node.Left, ref copiedNodeCount),
                    node.Right,
                    ref copiedNodeCount);
            }
            return RotateRight(node, ref copiedNodeCount);
        }
        if (balance < -1)
        {
            if (HeightOf(node.Right!.Right) < HeightOf(node.Right.Left))
            {
                node = NewNode(
                    node.Key,
                    node.Value,
                    node.Left,
                    RotateRight(node.Right, ref copiedNodeCount),
                    ref copiedNodeCount);
            }
            return RotateLeft(node, ref copiedNodeCount);
        }
        return node;
    }

    private static Node RotateLeft(Node node)
    {
        Node right = node.Right!;
        return new Node(
            right.Key,
            right.Value,
            new Node(node.Key, node.Value, node.Left, right.Left),
            right.Right);
    }

    private static Node RotateRight(Node node)
    {
        Node left = node.Left!;
        return new Node(
            left.Key,
            left.Value,
            left.Left,
            new Node(node.Key, node.Value, left.Right, node.Right));
    }

    private static Node RotateLeft(Node node, ref int copiedNodeCount)
    {
        Node right = node.Right!;
        Node left = NewNode(
            node.Key,
            node.Value,
            node.Left,
            right.Left,
            ref copiedNodeCount);
        return NewNode(right.Key, right.Value, left, right.Right, ref copiedNodeCount);
    }

    private static Node RotateRight(Node node, ref int copiedNodeCount)
    {
        Node left = node.Left!;
        Node right = NewNode(
            node.Key,
            node.Value,
            left.Right,
            node.Right,
            ref copiedNodeCount);
        return NewNode(left.Key, left.Value, left.Left, right, ref copiedNodeCount);
    }

    private static Node NewNode(
        int key,
        T value,
        Node? left,
        Node? right,
        ref int copiedNodeCount)
    {
        copiedNodeCount = checked(copiedNodeCount + 1);
        return new Node(key, value, left, right);
    }

    private static int CountOf(Node? node) => node?.Count ?? 0;
    private static int HeightOf(Node? node) => node?.Height ?? 0;

    private sealed class Node
    {
        internal Node(int key, T value, Node? left, Node? right)
        {
            Key = key;
            Value = value;
            Left = left;
            Right = right;
            Height = Math.Max(HeightOf(left), HeightOf(right)) + 1;
            Count = CountOf(left) + CountOf(right) + 1;
        }

        internal int Key { get; }
        internal T Value { get; }
        internal Node? Left { get; }
        internal Node? Right { get; }
        internal int Height { get; }
        internal int Count { get; }
    }
}
