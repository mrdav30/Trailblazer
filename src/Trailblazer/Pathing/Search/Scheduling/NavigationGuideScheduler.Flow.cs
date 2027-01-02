//=======================================================================
// NavigationGuideScheduler.Flow.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Bounds optional Flow work independently of the FIFO ticket allowance.</content>
internal sealed partial class NavigationGuideScheduler
{
    private int[]? _proofSlots;
    private bool _flowReuseDisabled;
    private NavigationFlowContinuation? _flowContinuation;

    internal NavigationFlowContinuation GetContinuation(NavigationFlowFieldWorkspace workspace) =>
        _flowContinuation ??= new NavigationFlowContinuation(workspace);

    internal long RetainedFlowProofBytes { get; private set; }

    // Called under the scheduler and Flow gate locks. Include the undiscovered
    // frozen tail so a large wave cannot fill scratch before failing the
    // headroom check. Gaps and incompatible tickets may overestimate demand.
    internal bool CanReuseFlow(NavigationFlowFieldPayloadCache cache, NavigationFlowFieldWorkspace workspace)
    {
        long maximum = workspace.MaximumPayloadBytes(_cohortQuery);
        long proof = GraphDependencyStamp.GetRetainedBytes(
            workspace.DependencyComponentCapacity, workspace.DependencyPageCapacity);
        _flowReuseDisabled = !cache.HasHeadroom(FrozenReaderCount(), maximum, proof);
        return !_flowReuseDisabled;
    }

    private int FrozenReaderCount()
    {
        int readers = _cohortPending;
        if (_grouping && _scan != null && _scan.SubmissionSequence <= _freezeSequence)
            readers += (int)System.Math.Min(_count - readers, _freezeSequence - _scan.SubmissionSequence + 1);
        return readers;
    }

    internal bool CanSaveFlowProof(int identities) =>
        identities <= NavigationFlowAdmissionProof.MaxIdentities &&
        RetainedFlowProofBytes <= _settings.MaxRetainedDescriptorBytes - NavigationFlowAdmissionProof.Reservation;

    internal void SaveProof(NavigationGuideRequest ticket, NavigationResolvedPathQuery resolved,
        NavigationWorkBudget remaining, NavigationDependencyWorkspace dependencies)
    {
        // Adjacent actors need not occupy adjacent pages. Probe one prior
        // reader by start page, never scan the queue. Keep only indices so
        // cancellation and cohort cleanup also release the last copy.
        _proofSlots ??= new int[System.Math.Min(64, _cohort.Length)];
        int page = resolved.Start.Node.CellSlot / NavigationSemanticPage.SlotCount;
        ref int slot = ref _proofSlots[page % _proofSlots.Length];
        // Slots start at index zero, the current cohort's leader. Members
        // remain in the array through fan-out even after cancellation.
        var candidate = _cohort[slot]!.FlowProof;
        System.Diagnostics.Debug.Assert(_cohort[_fanout - 1] == ticket);
        slot = _fanout - 1;
        ticket.FlowProof = new NavigationFlowAdmissionProof(resolved, remaining, dependencies, candidate);
        RetainedFlowProofBytes += NavigationFlowAdmissionProof.Reservation;
    }

    internal void DropProof(NavigationGuideRequest ticket)
    {
        if (ticket.FlowProof == null)
            return;
        ticket.FlowProof = null;
        RetainedFlowProofBytes -= NavigationFlowAdmissionProof.Reservation;
    }
}
