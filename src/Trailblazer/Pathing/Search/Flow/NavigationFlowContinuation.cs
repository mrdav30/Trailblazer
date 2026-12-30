//=======================================================================
// NavigationFlowContinuation.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <summary>Tracks one frozen cohort's right to resume an intact, exclusively owned Flow workspace.</summary>
internal sealed class NavigationFlowContinuation
{
    private NavigationDependencyWorkspace _reads;
    private NavigationFlowFieldPayloadKey _key;
    private long _graphVersion;
    private ulong _worldSequence;
    private bool _saved;
    private NavigationWorkBudget _beforeSearch;
    private NavigationWorkBudget _integration;
    private int _check;
    private int _missingPages;
    private int _missingComponents;
    private int _copy;

    internal bool RequiresWorldStamp { get; set; }
    internal NavigationFlowFieldPayload? Prefix { get; set; }
    internal NavigationFlowLookupMerge Merge;
    internal bool VerifyCostOrder { get; set; }

    internal NavigationFlowContinuation(NavigationFlowFieldWorkspace workspace)
    {
        // One connected 2,048-cell floor fits in 32 semantic pages.
        // Avoid duplicating a large world's entire dependency allowance.
        _reads = new NavigationDependencyWorkspace(System.Math.Min(32, workspace.DependencyPageCapacity),
            System.Math.Min(4, workspace.DependencyComponentCapacity));
    }

    internal void EndCapture(NavigationDependencyWorkspace admission)
    {
        // Cancellation or failure can arrive before publication. Retain
        // any larger buffers even when the frontier itself must be dropped.
        _reads = admission.SearchReads ?? _reads;
        admission.SearchReads = null;
    }

    internal void InvalidateFrontier()
    {
        _saved = false;
        _key = default;
        Prefix = null;
        _reads.Reset();
        RequiresWorldStamp = false;
        VerifyCostOrder = false;
    }

    internal void Begin(NavigationResolvedPathQuery query, NavigationDependencyWorkspace admission)
    {
        InvalidateFrontier();
        _key = new NavigationFlowFieldPayloadKey(query.Query, query.End.Address, query.StartMedium, query.TargetMedia);
        _graphVersion = query.Graph.GraphVersion;
        _worldSequence = query.WorldChangeSequence;
        _beforeSearch = query.Meter.RemainingBudget;
        admission.SearchReads = _reads;
    }

    internal void Save(NavigationWorkMeter meter)
    {
        // Snapshot before transition replay, proof sorting and publication.
        // Each answer pays for its own finalization exactly once.
        _integration = NavigationWorkMeter.Difference(_beforeSearch, meter.RemainingBudget);
        _saved = true;
    }

    internal bool TryResume(NavigationResolvedPathQuery query, NavigationFlowFieldWorkspace workspace,
        NavigationFlowFieldPayload? candidate)
    {
        if (!_saved || _graphVersion != query.Graph.GraphVersion || _worldSequence != query.WorldChangeSequence
            || !_key.Equals(new NavigationFlowFieldPayloadKey(query.Query, query.End.Address, query.StartMedium, query.TargetMedia))
            || !query.Meter.CanAffordFlowIntegration(_integration))
            return false;

        _saved = false;
        _beforeSearch = query.Meter.RemainingBudget;
        Prefix = candidate?.NodeCount == workspace.SettledCount ? candidate : null;
        var admission = workspace.EndpointWorkspace.Dependencies;
        _check = admission.CanFit(_reads.ComponentCount, _reads.PageCount)
            ? 0 : _reads.ComponentCount + _reads.PageCount;
        _missingComponents = _missingPages = _copy = 0;
        return true;
    }

    internal bool Restore(NavigationDependencyWorkspace admission, ref int lookups, out bool fits)
    {
        // Only a tight workspace needs a distinct union count. Do not
        // mutate the caller's evidence until we know the whole union fits.
        fits = true;
        while (_check > 0 && lookups > 0)
        {
            lookups--;
            int i = --_check;
            if (i < _reads.PageCount)
            {
                if (!admission.Contains(_reads.Pages[i]))
                    _missingPages++;
            }
            else if (!admission.Contains(_reads.Components[i - _reads.PageCount]))
                _missingComponents++;
        }
        if (_check != 0)
            return false;
        // A previous slice may already have filled the last available slot.
        fits = _copy > 0 || admission.CanFit(_missingComponents, _missingPages);
        if (!fits)
            return true;

        int total = _reads.PageCount + _reads.ComponentCount;
        while (_copy < total && lookups > 0)
        {
            lookups--;
            if (_copy < _reads.PageCount)
            {
                var page = _reads.Pages[_copy];
                admission.TryRecordPage(page.MapId, page.PageIndex);
            }
            else
                admission.TryRecordComponent(_reads.Components[_copy - _reads.PageCount]);
            _copy++;
        }
        if (_copy != total)
            return false;
        if (_reads.HasTransitionDependency)
            admission.RecordTransitionDependency();
        admission.SearchReads = _reads;
        return true;
    }

    internal void Charge(NavigationWorkMeter meter) => meter.DeductFlowIntegration(_integration);
}
