using System;
using System.Collections.Generic;

namespace Embasic.EScanner.Desktop;

public enum FaultDomain
{
    ANDROID_SAF_REPLACE,
    WINDOWS_DURABLE_JOURNAL,
    PDF_STREAMING_1000P
}

public enum TargetPlatform
{
    ANDROID,
    WINDOWS
}

public enum InjectedFault
{
    NONE,
    STALE_CLOUD_READBACK,
    ZERO_READ_SPIN_16,
    OUTPUT_CLOSE_IO_ERROR,
    STAGE_MUTATED_DURING_COPY,
    SYMLINK_ESCAPE_DETECTED,
    HOSTILE_ROOT_RENAME,
    OWNER_PROCESS_KILLED,
    REPARSE_OR_SYMLINK_ATTACK,
    MEMORY_PRESSURE_OOM,
    DISK_FULL_OR_CORRUPT_XREF
}

public enum RecoveryVerdict
{
    COMMITTED_ATOMIC_REPLACE,
    COMMITTED_JOURNAL_CLEAN,
    COMMITTED_PDF_STREAM,
    ROLLED_BACK_TARGET_PRESERVED,
    POISONED_HOSTILE_RENAME,
    RECOVERED_SAFE_FAIL_CLOSED,
    REJECTED_UNSAFE_STAGE_OR_SYMLINK
}

public sealed record FaultSimulationInput(
    FaultDomain Domain,
    TargetPlatform Platform,
    int PageCount,
    int PeakHeapMb,
    int HeapLimitMb,
    InjectedFault InjectedFault,
    bool StageShaMatched,
    bool OrphanSwept);

public sealed record FaultSimulationOutcome(
    bool Committed,
    bool TargetPreserved,
    bool TokenRegrantBlocked,
    RecoveryVerdict Verdict,
    bool ReleaseApproved);

public static class StorageAndPdfFaultInjectionContract
{
    public static readonly IReadOnlyList<int> SupportedPageMilestones = new[] { 1, 20, 100, 500, 1000 };

    public static bool TryParseDomain(string raw, out FaultDomain domain)
        => Enum.TryParse(raw, ignoreCase: false, out domain);

    public static bool TryParsePlatform(string raw, out TargetPlatform platform)
        => Enum.TryParse(raw, ignoreCase: false, out platform);

    public static bool TryParseFault(string raw, out InjectedFault fault)
        => Enum.TryParse(raw, ignoreCase: false, out fault);

    public static bool TryParseVerdict(string raw, out RecoveryVerdict verdict)
        => Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static FaultSimulationOutcome EvaluateFaultSimulation(FaultSimulationInput input)
    {
        bool memoryOk = input.HeapLimitMb > 0 && input.PeakHeapMb >= 1 && input.PeakHeapMb <= input.HeapLimitMb;
        bool pagesOk = input.PageCount >= 1 && input.PageCount <= 1000;

        RecoveryVerdict verdict;
        if (input.InjectedFault == InjectedFault.SYMLINK_ESCAPE_DETECTED ||
            input.InjectedFault == InjectedFault.REPARSE_OR_SYMLINK_ATTACK)
        {
            verdict = RecoveryVerdict.REJECTED_UNSAFE_STAGE_OR_SYMLINK;
        }
        else if (input.InjectedFault == InjectedFault.HOSTILE_ROOT_RENAME)
        {
            verdict = RecoveryVerdict.POISONED_HOSTILE_RENAME;
        }
        else if (input.InjectedFault == InjectedFault.OWNER_PROCESS_KILLED)
        {
            verdict = RecoveryVerdict.RECOVERED_SAFE_FAIL_CLOSED;
        }
        else if (input.InjectedFault != InjectedFault.NONE ||
                 !input.StageShaMatched ||
                 !memoryOk ||
                 !pagesOk ||
                 !input.OrphanSwept)
        {
            verdict = RecoveryVerdict.ROLLED_BACK_TARGET_PRESERVED;
        }
        else if (input.Domain == FaultDomain.ANDROID_SAF_REPLACE)
        {
            verdict = RecoveryVerdict.COMMITTED_ATOMIC_REPLACE;
        }
        else if (input.Domain == FaultDomain.WINDOWS_DURABLE_JOURNAL)
        {
            verdict = RecoveryVerdict.COMMITTED_JOURNAL_CLEAN;
        }
        else
        {
            verdict = RecoveryVerdict.COMMITTED_PDF_STREAM;
        }

        bool committed = verdict == RecoveryVerdict.COMMITTED_ATOMIC_REPLACE ||
                         verdict == RecoveryVerdict.COMMITTED_JOURNAL_CLEAN ||
                         verdict == RecoveryVerdict.COMMITTED_PDF_STREAM;

        return new FaultSimulationOutcome(
            Committed: committed,
            TargetPreserved: true,
            TokenRegrantBlocked: true,
            Verdict: verdict,
            ReleaseApproved: false
        );
    }
}
