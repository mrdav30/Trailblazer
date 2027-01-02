//=======================================================================
// NavigationTransitionRefreshWork.PageBuild.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Builds incoming and outgoing transition pages and resumes their ordered merges.</content>
internal sealed partial class NavigationTransitionRefreshWork
{
    private sealed class PageBuildState
    {
        internal const long BaseRetainedBytes = 240L;
        private readonly NavigationTransitionPage? _prior;
        private NavigationPublishedTransition[] _outgoing =
            Array.Empty<NavigationPublishedTransition>();
        private NavigationIncomingTransitionRef[] _incoming =
            Array.Empty<NavigationIncomingTransitionRef>();
        private NavigationPublishedTransition[]? _outgoingScratch;
        private NavigationIncomingTransitionRef[]? _incomingScratch;
        private MergeSortWork<NavigationPublishedTransition, OutgoingComparer> _outgoingSort;
        private MergeSortWork<NavigationIncomingTransitionRef, IncomingComparer> _incomingSort;
        private int _prepareStage;
        private int _prepareOrdinal;
        private int _retainedOutgoingCount;
        private int _retainedIncomingCount;
        private int _outgoingFill;
        private int _incomingFill;
        private int _sealStage;
        private int _compareOrdinal;
        private bool _sameContent;

        internal PageBuildState(
            NavigationTransitionPageAddress address,
            NavigationTransitionPage? prior)
        {
            Address = address;
            _prior = prior;
        }

        internal NavigationTransitionPageAddress Address { get; }

        internal int NewOutgoingCount { get; set; }

        internal int NewIncomingCount { get; set; }

        internal void AppendOutgoing(NavigationPublishedTransition transition) =>
            _outgoing[_outgoingFill++] = transition;

        internal void AppendIncoming(NavigationIncomingTransitionRef incoming) =>
            _incoming[_incomingFill++] = incoming;

        internal bool AdvancePreparation(
            PersistentStringMap<bool> affectedSources,
            MaintenanceWorkMeter meter,
            out long addedBytes,
            out int addedPages)
        {
            addedBytes = 0;
            addedPages = 0;
            while (_prepareStage < 5)
            {
                if (_prepareStage == 0)
                {
                    int count = _prior?.OutgoingCount ?? 0;
                    while (_prepareOrdinal < count)
                    {
                        if (!meter.TryConsumeExplicitEdges(1))
                            return false;
                        if (!affectedSources.ContainsKey(
                                _prior!.GetOutgoingAt(_prepareOrdinal++).Owner.MapId))
                        {
                            _retainedOutgoingCount++;
                        }
                    }
                    _prepareStage++;
                    _prepareOrdinal = 0;
                }
                else if (_prepareStage == 1)
                {
                    int count = _prior?.IncomingCount ?? 0;
                    while (_prepareOrdinal < count)
                    {
                        if (!meter.TryConsumeExplicitEdges(1))
                            return false;
                        if (!affectedSources.ContainsKey(
                                _prior!.GetIncomingAt(_prepareOrdinal++).Owner.MapId))
                        {
                            _retainedIncomingCount++;
                        }
                    }
                    _prepareStage++;
                    _prepareOrdinal = 0;
                }
                else if (_prepareStage == 2)
                {
                    if (!meter.TryConsumeComponentNodes(1))
                        return false;
                    int outgoingLength = checked(_retainedOutgoingCount + NewOutgoingCount);
                    int incomingLength = checked(_retainedIncomingCount + NewIncomingCount);
                    _outgoing = outgoingLength == 0
                        ? Array.Empty<NavigationPublishedTransition>()
                        : new NavigationPublishedTransition[outgoingLength];
                    _incoming = incomingLength == 0
                        ? Array.Empty<NavigationIncomingTransitionRef>()
                        : new NavigationIncomingTransitionRef[incomingLength];
                    _outgoingScratch = outgoingLength > 1
                        ? new NavigationPublishedTransition[outgoingLength]
                        : null;
                    _incomingScratch = incomingLength > 1
                        ? new NavigationIncomingTransitionRef[incomingLength]
                        : null;
                    _outgoingSort.Initialize(_outgoing, _outgoingScratch);
                    _incomingSort.Initialize(_incoming, _incomingScratch);
                    addedBytes = WorkingBufferBytes;
                    addedPages = WorkingBufferPages;
                    _prepareStage++;
                }
                else if (_prepareStage == 3)
                {
                    int count = _prior?.OutgoingCount ?? 0;
                    while (_prepareOrdinal < count)
                    {
                        if (!meter.TryConsumeExplicitEdges(1))
                            return false;
                        NavigationPublishedTransition transition =
                            _prior!.GetOutgoingAt(_prepareOrdinal++);
                        if (!affectedSources.ContainsKey(transition.Owner.MapId))
                            _outgoing[_outgoingFill++] = transition;
                    }
                    _prepareStage++;
                    _prepareOrdinal = 0;
                }
                else
                {
                    int count = _prior?.IncomingCount ?? 0;
                    while (_prepareOrdinal < count)
                    {
                        if (!meter.TryConsumeExplicitEdges(1))
                            return false;
                        NavigationIncomingTransitionRef incoming =
                            _prior!.GetIncomingAt(_prepareOrdinal++);
                        if (!affectedSources.ContainsKey(incoming.Owner.MapId))
                            _incoming[_incomingFill++] = incoming;
                    }
                    _prepareStage++;
                }
            }
            return true;
        }

        internal bool AdvanceSeal(
            MaintenanceWorkMeter meter,
            out bool changed,
            out long releasedWorkingBytes,
            out int releasedWorkingPages)
        {
            changed = false;
            releasedWorkingBytes = 0;
            releasedWorkingPages = 0;
            if (_sealStage == 0)
            {
                if (!_outgoingSort.Advance(meter) || !_incomingSort.Advance(meter))
                    return false;
                releasedWorkingBytes = SortScratchBytes;
                releasedWorkingPages = SortScratchPages;
                _outgoingScratch = null;
                _incomingScratch = null;
                _outgoingSort.Release();
                _incomingSort.Release();
                _sameContent = _prior != null
                    && _prior.OutgoingCount == _outgoing.Length
                    && _prior.IncomingCount == _incoming.Length;
                _sealStage++;
            }
            if (_sealStage == 1 && _sameContent)
            {
                int total = checked(_outgoing.Length + _incoming.Length);
                while (_compareOrdinal < total)
                {
                    if (!meter.TryConsumeExplicitEdges(1))
                        return false;
                    bool equal = _compareOrdinal < _outgoing.Length
                        ? _prior!.GetOutgoingAt(_compareOrdinal).Equals(
                            _outgoing[_compareOrdinal])
                        : _prior!.GetIncomingAt(_compareOrdinal - _outgoing.Length).Equals(
                            _incoming[_compareOrdinal - _outgoing.Length]);
                    _compareOrdinal++;
                    if (!equal)
                    {
                        _sameContent = false;
                        break;
                    }
                }
                _sealStage++;
            }
            else if (_sealStage == 1)
                _sealStage++;
            changed = !_sameContent;
            return true;
        }

        internal NavigationTransitionPage CreatePage(long version) =>
            new(Address, version, _outgoing, _incoming);

        internal void ReleaseFinalBuffers(out long bytes, out int pages)
        {
            bytes = FinalArrayBytes;
            pages = FinalArrayPages;
            _outgoing = Array.Empty<NavigationPublishedTransition>();
            _incoming = Array.Empty<NavigationIncomingTransitionRef>();
        }

        private long WorkingBufferBytes => checked(FinalArrayBytes + SortScratchBytes);

        private int WorkingBufferPages => checked(FinalArrayPages + SortScratchPages);

        private long FinalArrayBytes => checked(
            NavigationTransitionPage.GetArrayBytes(
                _outgoing.Length,
                NavigationTransitionPage.OutgoingRecordBytes)
            + NavigationTransitionPage.GetArrayBytes(
                _incoming.Length,
                NavigationTransitionPage.IncomingRecordBytes));

        private int FinalArrayPages =>
            (_outgoing.Length == 0 ? 0 : 1) + (_incoming.Length == 0 ? 0 : 1);

        private long SortScratchBytes => checked(
            NavigationTransitionPage.GetArrayBytes(
                _outgoingScratch?.Length ?? 0,
                NavigationTransitionPage.OutgoingRecordBytes)
            + NavigationTransitionPage.GetArrayBytes(
                _incomingScratch?.Length ?? 0,
                NavigationTransitionPage.IncomingRecordBytes));

        private int SortScratchPages =>
            (_outgoingScratch == null ? 0 : 1) + (_incomingScratch == null ? 0 : 1);
    }

    private interface ITransitionRecordComparer<T>
    {
        int Compare(T left, T right);
    }

    private readonly struct OutgoingComparer : ITransitionRecordComparer<NavigationPublishedTransition>
    {
        public int Compare(
            NavigationPublishedTransition left,
            NavigationPublishedTransition right) =>
            NavigationTransitionPage.CompareOutgoing(left, right);
    }

    private readonly struct IncomingComparer : ITransitionRecordComparer<NavigationIncomingTransitionRef>
    {
        public int Compare(
            NavigationIncomingTransitionRef left,
            NavigationIncomingTransitionRef right) =>
            NavigationTransitionPage.CompareIncoming(left, right);
    }

    private struct MergeSortWork<T, TComparer>
        where TComparer : struct, ITransitionRecordComparer<T>
    {
        private T[]? _values;
        private T[]? _source;
        private T[]? _destination;
        private int _width;
        private int _left;
        private int _middle;
        private int _right;
        private int _sourceLeft;
        private int _sourceRight;
        private int _destinationOrdinal;
        private bool _runActive;

        internal void Initialize(T[] values, T[]? scratch)
        {
            _values = values;
            _source = values;
            _destination = scratch;
            _width = 1;
            _left = 0;
        }

        internal bool Advance(MaintenanceWorkMeter meter)
        {
            System.Diagnostics.Debug.Assert(_values != null,
                "Transition page sorting is initialized during page preparation.");
            if (_values!.Length < 2)
                return true;
            var comparer = default(TComparer);
            while (_width < _values.Length)
            {
                if (!_runActive)
                {
                    _middle = Math.Min(_left + _width, _values.Length);
                    _right = Math.Min(_left + (_width * 2), _values.Length);
                    _sourceLeft = _left;
                    _sourceRight = _middle;
                    _destinationOrdinal = _left;
                    _runActive = true;
                }
                while (_destinationOrdinal < _right)
                {
                    if (!meter.TryConsumeExplicitEdges(1))
                        return false;
                    T[] source = _source!;
                    T[] destination = _destination!;
                    bool takeLeft = _sourceRight >= _right
                        || (_sourceLeft < _middle
                            && comparer.Compare(
                                source[_sourceLeft],
                                source[_sourceRight]) <= 0);
                    destination[_destinationOrdinal++] = takeLeft
                        ? source[_sourceLeft++]
                        : source[_sourceRight++];
                }
                _runActive = false;
                _left = _right;
                if (_left < _values.Length)
                    continue;
                T[] priorSource = _source!;
                _source = _destination;
                _destination = priorSource;
                _width = _width > _values.Length / 2
                    ? _values.Length
                    : _width * 2;
                _left = 0;
            }
            if (!ReferenceEquals(_source, _values))
            {
                while (_left < _values.Length)
                {
                    if (!meter.TryConsumeExplicitEdges(1))
                        return false;
                    _values[_left] = _source![_left];
                    _left++;
                }
            }
            return true;
        }

        internal void Release()
        {
            _values = null;
            _source = null;
            _destination = null;
        }
    }
}
