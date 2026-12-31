//=======================================================================
// NavigationSelectedEdgeProgressWork.DirectedLegs.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <content>Resolves portals and samples directed legs, including explicit connections.</content>
internal static partial class NavigationSelectedEdgeProgressWork
{
    private static NavigationGuideStatus TryResolvePortal(
        NavigationWorldGraph graph,
        NavigationGraphEdge edge,
        NavigationNodeState sourceState,
        KinematicBodyShape shape,
        ref GuideSampleWorkMeter meter,
        out GridNavigationPortal resolvedPortal,
        out Vector3d sourcePortal,
        out Vector3d targetPortal)
    {
        resolvedPortal = default;
        sourcePortal = default;
        targetPortal = default;
        if (!meter.TryConsumePortalChecks(1))
            return NavigationGuideStatus.BudgetExceeded;
        bool reverse = false;
        if (edge.Kind == NavigationGraphEdgeKind.Native)
        {
            graph.GetNativePortal(edge).TryTranslate(sourceState.Center, out resolvedPortal);
        }
        else
        {
            NavigationAutomaticSeamRef seam = edge.AutomaticSeam;
            resolvedPortal = seam.Portal;
            reverse = seam.IsReverse;
        }
        resolvedPortal.TryResolveProfile(
            shape.Radius,
            shape.Height,
            out Vector3d first,
            out Vector3d second);
        sourcePortal = reverse ? second : first;
        targetPortal = reverse ? first : second;
        return NavigationGuideStatus.Success;
    }

    private static NavigationGuideStatus TrySampleDirectedLeg(
        Vector3d sourceFootAnchor,
        Vector3d sourcePortal,
        Vector3d targetPortal,
        Vector3d targetFootAnchor,
        Vector3d actualFootPosition,
        ref GuideSampleWorkMeter meter,
        ref Vector3d target,
        out Vector3d heading)
    {
        int traceIntervals = sourcePortal == targetPortal ? 2 : 3;
        if (!meter.TryConsumeCursorLegScans(1)
            || !meter.TryConsumeTraceIntervals(traceIntervals))
        {
            heading = Vector3d.Zero;
            return NavigationGuideStatus.BudgetExceeded;
        }
        return TrySampleDirectedLegUnchecked(
            sourceFootAnchor,
            sourcePortal,
            targetPortal,
            targetFootAnchor,
            actualFootPosition,
            ref target,
            out heading);
    }

    private static NavigationGuideStatus TrySampleDirectedLegUnchecked(
        Vector3d sourceFootAnchor,
        Vector3d sourcePortal,
        Vector3d targetPortal,
        Vector3d targetFootAnchor,
        Vector3d actualFootPosition,
        ref Vector3d target,
        out Vector3d heading)
    {
        NavigationGuideStatus status = HasReachedOrPassed(
            sourceFootAnchor,
            sourcePortal,
            actualFootPosition,
            out bool passedSourcePortal);
        bool passedTargetPortal = false;
        if (status == NavigationGuideStatus.Success && passedSourcePortal)
        {
            // A one-raw crossing can still be ahead when its dot product rounds to zero.
            status = HasReachedOrPassed(
                sourcePortal,
                targetPortal,
                actualFootPosition,
                out passedTargetPortal,
                exact: sourcePortal.Y == targetPortal.Y);
        }
        if (status != NavigationGuideStatus.Success)
            return FailDirectedLeg(status, out heading);
        if (!passedSourcePortal)
        {
            return TrySetHeadingUnchecked(actualFootPosition, sourcePortal, out heading);
        }
        // Limit the crossing heading to the far side of the face. A full
        // sideways stride here could run into the end of the opening.
        if (!passedTargetPortal && sourcePortal.Y == targetPortal.Y)
            target = targetPortal;
        return TrySetHeadingUnchecked(
            actualFootPosition,
            passedTargetPortal ? targetFootAnchor : targetPortal,
            out heading);
    }

    private static NavigationGuideStatus FailDirectedLeg(
        NavigationGuideStatus status,
        out Vector3d heading)
    {
        heading = Vector3d.Zero;
        return status;
    }

    private static NavigationGuideStatus TrySampleExplicit(
        NavigationWorldGraph graph,
        NavigationExplicitConnectionRecord record,
        NavigationCellAddress sourceAddress,
        NavigationNodeState sourceState,
        GridCellPrism sourcePrism,
        NavigationNodeState targetState,
        GridCellPrism targetPrism,
        bool sourceContains,
        bool targetContains,
        Vector3d actualFootPosition,
        NavigationFlowFieldPayload payload,
        bool targetIsDestination,
        ref GuideSampleWorkMeter meter,
        out NavigationCellAddress nextSourceAddress,
        out Vector3d target,
        out Vector3d heading,
        out bool isGoalApproach,
        out bool isGoalReached)
    {
        nextSourceAddress = sourceAddress;
        target = targetState.FootAnchor;
        heading = Vector3d.Zero;
        isGoalApproach = false;
        isGoalReached = false;
        KinematicBodyShape shape = payload.Key.Agent.Shape;
        NavigationConnection connection = record.Definition;
        NavigationPagedSequence<GridNavigationPortal>.Enumerator portals =
            record.NavigationPortals.GetEnumerator();
        NavigationGuideStatus firstPortalStatus = TryReadExplicitPortal(
            ref portals,
            connection.PortalRadiusClearance, shape.Height,
            ref meter,
            out GridNavigationPortal incomingPortal,
            out Vector3d incomingSourceAnchor,
            out Vector3d incomingTargetAnchor);
        if (firstPortalStatus != NavigationGuideStatus.Success)
            return firstPortalStatus;

        bool zeroWitnessTargetBodyValid = connection.Witnesses.Count == 0
            && targetContains
            && GridCellGeometry.IsNavigationBodyAnchorValid(
                targetPrism,
                actualFootPosition,
                shape.Radius,
                shape.Height,
                incomingPortal);
        if (targetIsDestination && zeroWitnessTargetBodyValid && actualFootPosition == targetState.FootAnchor)
        {
            isGoalApproach = true;
            isGoalReached = true;
            return NavigationGuideStatus.Success;
        }
        bool sourceBodyValid = sourceContains
            && GridCellGeometry.IsNavigationBodyAnchorValid(
                sourcePrism,
                actualFootPosition,
                shape.Radius,
                shape.Height,
                incomingPortal);
        if (sourceBodyValid && !zeroWitnessTargetBodyValid)
        {
            NavigationGuideStatus progressStatus = HasReachedOrPassed(
                sourceState.FootAnchor,
                connection.EntryAnchor,
                actualFootPosition,
                out bool passedEntry);
            if (progressStatus != NavigationGuideStatus.Success)
                return progressStatus;
            if (!passedEntry)
            {
                return TrySetHeading(
                    actualFootPosition,
                    connection.EntryAnchor,
                    ref meter,
                    out heading);
            }
            if (connection.Witnesses.Count == 0)
            {
                return TrySampleDirectedLeg(
                    connection.EntryAnchor,
                    incomingSourceAnchor,
                    incomingTargetAnchor,
                    connection.ExitAnchor,
                    actualFootPosition,
                    ref meter,
                    ref target,
                    out heading);
            }
            NavigationCellAddress firstAddress = connection.Witnesses[0];
            graph.TryGetNodeRef(firstAddress, out NavigationNodeRef firstRef);
            graph.TryGetNodeState(firstRef, out NavigationNodeState firstState);
            return TrySampleDirectedLeg(
                connection.EntryAnchor,
                incomingSourceAnchor,
                incomingTargetAnchor,
                firstState.FootAnchor,
                actualFootPosition,
                ref meter,
                ref target,
                out heading);
        }

        for (int i = 0; i < connection.Witnesses.Count; i++)
        {
            NavigationGuideStatus outgoingPortalStatus = TryReadExplicitPortal(
                ref portals,
                connection.PortalRadiusClearance, shape.Height,
                ref meter,
                out GridNavigationPortal outgoingPortal,
                out Vector3d outgoingSourceAnchor,
                out Vector3d outgoingTargetAnchor);
            if (outgoingPortalStatus != NavigationGuideStatus.Success)
                return outgoingPortalStatus;
            NavigationCellAddress witnessAddress = connection.Witnesses[i];
            graph.TryGetSeamPrism(witnessAddress, out GridCellPrism witnessPrism);
            if (!meter.TryConsumePrismChecks(1))
                return NavigationGuideStatus.BudgetExceeded;
            if (!witnessPrism.Contains(actualFootPosition))
            {
                incomingPortal = outgoingPortal;
                incomingTargetAnchor = outgoingTargetAnchor;
                continue;
            }
            bool witnessBodyValid = GridCellGeometry.IsNavigationBodyAnchorValid(
                    witnessPrism,
                    actualFootPosition,
                    shape.Radius,
                    shape.Height,
                    outgoingPortal)
                || GridCellGeometry.IsNavigationBodyAnchorValid(
                    witnessPrism,
                    actualFootPosition,
                    shape.Radius,
                    shape.Height,
                    incomingPortal);
            if (!witnessBodyValid)
            {
                incomingPortal = outgoingPortal;
                incomingTargetAnchor = outgoingTargetAnchor;
                continue;
            }
            NavigationCellAddress nextAddress = i + 1 < connection.Witnesses.Count
                ? connection.Witnesses[i + 1]
                : record.Destination;
            NavigationNodeState nextState;
            if (nextAddress == record.Destination)
            {
                nextState = targetState;
            }
            else
            {
                graph.TryGetNodeRef(nextAddress, out NavigationNodeRef nextRef);
                graph.TryGetNodeState(nextRef, out nextState);
            }
            return TrySampleDirectedLeg(
                incomingTargetAnchor,
                outgoingSourceAnchor,
                outgoingTargetAnchor,
                nextAddress == record.Destination
                    ? connection.ExitAnchor
                    : nextState.FootAnchor,
                actualFootPosition,
                ref meter,
                ref target,
                out heading);
        }

        bool targetBodyValid = zeroWitnessTargetBodyValid
            || (connection.Witnesses.Count > 0
                && targetContains
                && GridCellGeometry.IsNavigationBodyAnchorValid(
                    targetPrism,
                    actualFootPosition,
                    shape.Radius,
                    shape.Height,
                    incomingPortal));
        if (targetBodyValid)
        {
            if (targetIsDestination && actualFootPosition == targetState.FootAnchor)
            {
                isGoalApproach = true;
                isGoalReached = true;
                return NavigationGuideStatus.Success;
            }
            NavigationGuideStatus progressStatus = HasReachedOrPassed(
                incomingTargetAnchor,
                connection.ExitAnchor,
                actualFootPosition,
                out bool passedExit,
                exact: targetIsDestination);
            if (progressStatus != NavigationGuideStatus.Success)
                return progressStatus;
            if (!passedExit)
            {
                isGoalApproach = targetIsDestination;
                target = connection.ExitAnchor;
                return TrySetHeading(
                    actualFootPosition,
                    target,
                    ref meter,
                    out heading);
            }
            progressStatus = HasReachedOrPassed(
                connection.ExitAnchor,
                targetState.FootAnchor,
                actualFootPosition,
                out bool passedTarget,
                exact: targetIsDestination);
            if (progressStatus != NavigationGuideStatus.Success)
                return progressStatus;
            if (!passedTarget)
            {
                isGoalApproach = targetIsDestination;
                if (targetIsDestination
                    && GridCellGeometry.IsNavigationBodyAnchorValid(targetPrism, actualFootPosition, shape.Radius,
                        shape.Height, default)
                    && IsGoalReached(payload, actualFootPosition, targetState.FootAnchor))
                {
                    isGoalReached = true;
                    return NavigationGuideStatus.Success;
                }
                return TrySetHeading(
                    actualFootPosition,
                    targetState.FootAnchor,
                    ref meter,
                    out heading);
            }
            if (!meter.TryConsumeCursorRebases(1))
                return NavigationGuideStatus.BudgetExceeded;
            nextSourceAddress = record.Destination;
            return NavigationGuideStatus.Success;
        }
        return NavigationGuideStatus.LocalRecoveryRequired;
    }

    private static NavigationGuideStatus TryReadExplicitPortal(
        ref NavigationPagedSequence<GridNavigationPortal>.Enumerator portals,
        Fixed64 corridorRadius, Fixed64 height,
        ref GuideSampleWorkMeter meter,
        out GridNavigationPortal portal,
        out Vector3d sourcePortalAnchor,
        out Vector3d targetPortalAnchor)
    {
        portal = default;
        sourcePortalAnchor = default;
        targetPortalAnchor = default;
        if (!meter.TryConsumePortalChecks(1))
            return NavigationGuideStatus.BudgetExceeded;
        portals.MoveNext();
        portal = portals.Current;
        portal.TryResolveProfile(
            corridorRadius,
            height,
            out sourcePortalAnchor,
            out targetPortalAnchor);
        return NavigationGuideStatus.Success;
    }
}
