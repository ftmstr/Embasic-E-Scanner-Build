package com.embasic.escanner.android

/**
 * Clean-room fault-injection and crash-recovery simulation contract for
 * Android SAF atomic replacement (AND-04), Windows NTFS hostile rename / owner-kill
 * durable journal recovery (WIN-04), and 1/20/100/500/1000-page PDF streaming.
 *
 * Fail-closed: injected storage, provider, process-kill, or memory faults must
 * preserve preexisting targets, prevent token replay, sweep staging orphans, and
 * always keep releaseApproved=false.
 */
object StorageAndPdfFaultInjectionContract {

    val SUPPORTED_PAGE_MILESTONES: List<Int> = listOf(1, 20, 100, 500, 1000)

    enum class FaultDomain {
        ANDROID_SAF_REPLACE,
        WINDOWS_DURABLE_JOURNAL,
        PDF_STREAMING_1000P
    }

    enum class TargetPlatform {
        ANDROID,
        WINDOWS
    }

    enum class InjectedFault {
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

    enum class RecoveryVerdict {
        COMMITTED_ATOMIC_REPLACE,
        COMMITTED_JOURNAL_CLEAN,
        COMMITTED_PDF_STREAM,
        ROLLED_BACK_TARGET_PRESERVED,
        POISONED_HOSTILE_RENAME,
        RECOVERED_SAFE_FAIL_CLOSED,
        REJECTED_UNSAFE_STAGE_OR_SYMLINK
    }

    data class FaultSimulationInput(
        val domain: FaultDomain,
        val platform: TargetPlatform,
        val pageCount: Int,
        val peakHeapMb: Int,
        val heapLimitMb: Int,
        val injectedFault: InjectedFault,
        val stageShaMatched: Boolean,
        val orphanSwept: Boolean
    )

    data class FaultSimulationOutcome(
        val committed: Boolean,
        val targetPreserved: Boolean,
        val tokenRegrantBlocked: Boolean,
        val verdict: RecoveryVerdict,
        val releaseApproved: Boolean
    )

    fun evaluateFaultSimulation(input: FaultSimulationInput): FaultSimulationOutcome {
        val memoryOk = input.peakHeapMb in 1..input.heapLimitMb && input.heapLimitMb > 0
        val pagesOk = input.pageCount in 1..1000

        val verdict = when {
            input.injectedFault == InjectedFault.SYMLINK_ESCAPE_DETECTED ||
                input.injectedFault == InjectedFault.REPARSE_OR_SYMLINK_ATTACK ->
                RecoveryVerdict.REJECTED_UNSAFE_STAGE_OR_SYMLINK
            input.injectedFault == InjectedFault.HOSTILE_ROOT_RENAME ->
                RecoveryVerdict.POISONED_HOSTILE_RENAME
            input.injectedFault == InjectedFault.OWNER_PROCESS_KILLED ->
                RecoveryVerdict.RECOVERED_SAFE_FAIL_CLOSED
            input.injectedFault != InjectedFault.NONE ||
                !input.stageShaMatched ||
                !memoryOk ||
                !pagesOk ||
                !input.orphanSwept ->
                RecoveryVerdict.ROLLED_BACK_TARGET_PRESERVED
            input.domain == FaultDomain.ANDROID_SAF_REPLACE ->
                RecoveryVerdict.COMMITTED_ATOMIC_REPLACE
            input.domain == FaultDomain.WINDOWS_DURABLE_JOURNAL ->
                RecoveryVerdict.COMMITTED_JOURNAL_CLEAN
            else ->
                RecoveryVerdict.COMMITTED_PDF_STREAM
        }

        val committed = verdict == RecoveryVerdict.COMMITTED_ATOMIC_REPLACE ||
            verdict == RecoveryVerdict.COMMITTED_JOURNAL_CLEAN ||
            verdict == RecoveryVerdict.COMMITTED_PDF_STREAM

        return FaultSimulationOutcome(
            committed = committed,
            targetPreserved = true,
            tokenRegrantBlocked = true,
            verdict = verdict,
            releaseApproved = false
        )
    }
}
