using System;
using System.Collections.Generic;
using System.Linq;

namespace Embasic.EScanner.Desktop;

internal enum StressDomain
{
    QUAD_CORNER_VALIDATION,
    EDGE_AND_FILTER_STRESS,
    WORKSPACE_HISTORY_STRESS
}

internal enum StressPlatform
{
    ANDROID,
    WINDOWS
}

internal enum StressVerdict
{
    PASS_QUAD_CROP_WITHIN_BUDGET,
    PASS_QUAD_DOWNSAMPLED_CAP,
    PASS_EDGE_AND_FILTER_PIPELINE,
    PASS_HISTORY_BOUNDED_DEPTH_50,
    PASS_HISTORY_ROUNDTRIP_EXACT,
    REJECT_NON_CONVEX_OR_BOWTIE_QUAD,
    REJECT_TINY_QUAD_BELOW_5PCT,
    REJECT_OUT_OF_BOUNDS_QUAD,
    WARN_OR_REJECT_BLURRY_EDGE,
    REJECT_CLIPPED_OR_LOW_CONTRAST_EDGE,
    REJECT_INVALID_HISTORY_INDEX_OR_DEPTH
}

internal sealed record StressCaseInput(
    StressDomain Domain,
    StressPlatform Platform,
    string QuadSpec,
    int InputWidth,
    int InputHeight,
    string FilterMode,
    DocumentQualityVerdict EdgeVerdict,
    int MutationCount
);

internal sealed record StressCaseOutcome(
    bool Valid,
    StressVerdict Verdict,
    int PlannedOutWidth,
    int PlannedOutHeight,
    bool ReleaseApproved
);

internal sealed record HistoryStressSummary(
    int MutationCount,
    int UndoStepsExecuted,
    int RedoStepsExecuted,
    bool AllPagesIntactAfterRoundtrip,
    bool OutOfRangeDragRejected
);

internal static class ImagingQuadAndWorkspaceStressContract
{
    internal const int WorkspaceHistoryMaxDepth = 50;

    internal static readonly IReadOnlyList<PageFilterMode> EnhancementModes = new[]
    {
        PageFilterMode.Color,
        PageFilterMode.Gray,
        PageFilterMode.Bw,
        PageFilterMode.Document,
        PageFilterMode.Receipt,
        PageFilterMode.Whiteboard
    };

    internal static bool TryParseDomain(string raw, out StressDomain domain)
        => Enum.TryParse(raw, ignoreCase: false, out domain);

    internal static bool TryParsePlatform(string raw, out StressPlatform platform)
        => Enum.TryParse(raw, ignoreCase: false, out platform);

    internal static bool TryParseVerdict(string raw, out StressVerdict verdict)
        => Enum.TryParse(raw, ignoreCase: false, out verdict);

    internal static bool TryParseEdgeVerdict(string raw, out DocumentQualityVerdict verdict)
    {
        switch (raw.Trim().ToUpperInvariant())
        {
            case "ACCEPTABLE": verdict = DocumentQualityVerdict.Acceptable; return true;
            case "BLURRY": verdict = DocumentQualityVerdict.Blurry; return true;
            case "LOW_CONTRAST": verdict = DocumentQualityVerdict.LowContrast; return true;
            case "CLIPPED": verdict = DocumentQualityVerdict.Clipped; return true;
            default: verdict = default; return false;
        }
    }

    private static int[]? ParseRawCoords(string quadSpec)
    {
        var pairs = quadSpec.Split(';');
        if (pairs.Length != 4) return null;
        var coords = new int[8];
        int idx = 0;
        foreach (var pair in pairs)
        {
            var items = pair.Split(',');
            if (items.Length != 2) return null;
            foreach (var item in items)
            {
                if (!int.TryParse(item, out int n)) return null;
                coords[idx++] = n;
            }
        }
        return coords;
    }

    private static StressVerdict? ClassifyQuadFailure(int[]? coords)
    {
        if (coords == null || coords.Any(v => v < 0 || v > 1000))
            return StressVerdict.REJECT_OUT_OF_BOUNDS_QUAD;

        long area2 = 0;
        bool tinyEdge = false;
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            int k = (i + 2) % 4;
            long x = coords[i * 2];
            long y = coords[i * 2 + 1];
            long nx = coords[j * 2];
            long ny = coords[j * 2 + 1];
            area2 += x * ny - nx * y;

            long ex = nx - x;
            long ey = ny - y;
            long fx = coords[k * 2] - nx;
            long fy = coords[k * 2 + 1] - ny;
            if (ex * fy - ey * fx <= 0)
                return StressVerdict.REJECT_NON_CONVEX_OR_BOWTIE_QUAD;
            if (ex * ex + ey * ey < 400)
                tinyEdge = true;
        }
        if (tinyEdge || area2 < 100_000)
            return StressVerdict.REJECT_TINY_QUAD_BELOW_5PCT;
        return null;
    }

    internal static StressCaseOutcome EvaluateStressCase(StressCaseInput input)
    {
        var failure = ClassifyQuadFailure(ParseRawCoords(input.QuadSpec));
        if (failure.HasValue)
            return new StressCaseOutcome(false, failure.Value, 0, 0, false);

        if (!PageQuadRecipe.TryParse(input.QuadSpec, out var quad) || quad is null)
            return new StressCaseOutcome(false, StressVerdict.REJECT_OUT_OF_BOUNDS_QUAD, 0, 0, false);

        if (!PageFilterRecipe.TryParse(input.FilterMode, out _))
            return new StressCaseOutcome(false, StressVerdict.REJECT_INVALID_HISTORY_INDEX_OR_DEPTH, 0, 0, false);

        var plan = CropOutputPlan.Measure(input.InputWidth, input.InputHeight, quad);

        if (input.Domain == StressDomain.QUAD_CORNER_VALIDATION)
        {
            double w = input.InputWidth;
            double h = input.InputHeight;
            double Dist(int i, int j)
            {
                double dx = (quad.X(j) - quad.X(i)) * w;
                double dy = (quad.Y(j) - quad.Y(i)) * h;
                return Math.Sqrt(dx * dx + dy * dy);
            }
            double targetW = Math.Max(Dist(0, 1), Dist(3, 2));
            double targetH = Math.Max(Dist(0, 3), Dist(1, 2));
            double factor = Math.Min(1.0, Math.Min(
                CropOutputPlan.MaxEdge / Math.Max(targetW, targetH),
                Math.Sqrt((double)CropOutputPlan.MaxPixels / (targetW * targetH))));
            var verdict = factor < 1.0
                ? StressVerdict.PASS_QUAD_DOWNSAMPLED_CAP
                : StressVerdict.PASS_QUAD_CROP_WITHIN_BUDGET;
            return new StressCaseOutcome(true, verdict, plan.Width, plan.Height, false);
        }

        if (input.Domain == StressDomain.EDGE_AND_FILTER_STRESS)
        {
            var verdict = input.EdgeVerdict switch
            {
                DocumentQualityVerdict.Acceptable => StressVerdict.PASS_EDGE_AND_FILTER_PIPELINE,
                DocumentQualityVerdict.Blurry => StressVerdict.WARN_OR_REJECT_BLURRY_EDGE,
                DocumentQualityVerdict.Clipped => StressVerdict.REJECT_CLIPPED_OR_LOW_CONTRAST_EDGE,
                DocumentQualityVerdict.LowContrast => StressVerdict.REJECT_CLIPPED_OR_LOW_CONTRAST_EDGE,
                _ => throw new InvalidDataException("Unsupported edge verdict")
            };
            return new StressCaseOutcome(
                verdict == StressVerdict.PASS_EDGE_AND_FILTER_PIPELINE,
                verdict,
                plan.Width,
                plan.Height,
                false);
        }

        if (input.MutationCount < 0)
            return new StressCaseOutcome(false, StressVerdict.REJECT_INVALID_HISTORY_INDEX_OR_DEPTH, plan.Width, plan.Height, false);

        var historyVerdict = input.MutationCount > WorkspaceHistoryMaxDepth
            ? StressVerdict.PASS_HISTORY_BOUNDED_DEPTH_50
            : StressVerdict.PASS_HISTORY_ROUNDTRIP_EXACT;
        return new StressCaseOutcome(true, historyVerdict, plan.Width, plan.Height, false);
    }

    internal static HistoryStressSummary RunLiveHistoryStress(int pageCount = 20, int mutations = 65)
    {
        var initial = Enumerable.Range(1, pageCount)
            .Select(i => new WorkspacePageState($"page-{i}"))
            .ToList();
        var stack = new WorkspaceHistoryStack(initial, maxDepth: WorkspaceHistoryMaxDepth);

        for (int step = 0; step < mutations; step++)
        {
            switch (step % 4)
            {
                case 0:
                    int from = step % pageCount;
                    int to = (from + 3) % pageCount;
                    if (from != to) stack.DragMove(from, to);
                    else stack.DragMove(0, 1);
                    break;
                case 1:
                    stack.ClearSelection();
                    stack.SelectRange(0, Math.Min(3, pageCount - 1));
                    stack.RotateSelectedClockwise();
                    break;
                case 2:
                    stack.ClearSelection();
                    stack.ToggleSelection($"page-{(step % pageCount) + 1}");
                    stack.SetFilterSelected(EnhancementModes[step % EnhancementModes.Count]);
                    break;
                default:
                    stack.DragMove(pageCount - 1, 0);
                    break;
            }
        }

        var peakPages = stack.Current.Pages.ToList();
        int undoSteps = 0;
        while (stack.Undo()) undoSteps++;
        int redoSteps = 0;
        while (stack.Redo()) redoSteps++;

        bool intact = stack.Current.Pages.SequenceEqual(peakPages) &&
                      stack.Current.Pages.Count == pageCount;

        bool outOfRangeRejected = false;
        try
        {
            stack.DragMove(-1, 0);
        }
        catch (ArgumentOutOfRangeException)
        {
            outOfRangeRejected = true;
        }

        return new HistoryStressSummary(
            MutationCount: mutations,
            UndoStepsExecuted: undoSteps,
            RedoStepsExecuted: redoSteps,
            AllPagesIntactAfterRoundtrip: intact,
            OutOfRangeDragRejected: outOfRangeRejected);
    }
}
