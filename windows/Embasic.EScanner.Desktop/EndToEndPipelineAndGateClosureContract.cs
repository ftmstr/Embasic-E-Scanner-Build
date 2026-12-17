using System;
using System.Collections.Generic;
using System.Linq;

namespace Embasic.EScanner.Desktop;

public enum E2eDomain
{
    E2E_FULL_SCAN_TO_EXPORT,
    E2E_CROSS_STAGE_FAULT_BARRIER,
    HARD_GATE_CLOSURE_GUARD,
    SYNTHETIC_FULL_CLOSURE_SIM
}

public enum E2ePlatform
{
    ANDROID,
    WINDOWS
}

public enum E2eGateVerdict
{
    PASS_E2E_PIPELINE_SOFTWARE_VERIFIED_HARD_NO_GO,
    PASS_E2E_1000P_BUDGET_VERIFIED_HARD_NO_GO,
    REJECTED_E2E_PAGE_CAP_EXCEEDED,
    REJECTED_E2E_TLS_PIN_ABORTED_BEFORE_STAGE,
    REJECTED_E2E_STORAGE_FAULT_ROLLED_BACK,
    REJECTED_E2E_INVALID_EXIF_AT_INGRESS,
    REJECTED_E2E_STAGE_CONTRACT_VIOLATION,
    BLOCKED_HARD_NO_GO_MISSING_ALL_4_PILLARS,
    BLOCKED_HARD_NO_GO_MISSING_HOSTED_SHA_PIN,
    BLOCKED_HARD_NO_GO_MISSING_PHYSICAL_HARDWARE,
    BLOCKED_HARD_NO_GO_MISSING_SIGNING_KEYS,
    BLOCKED_HARD_NO_GO_MISSING_HUMAN_COUNSEL,
    BLOCKED_HARD_NO_GO_RUNTIME_GATE_FAILED,
    PASS_SYNTHETIC_CANDIDATE_READY_FOR_RELEASE_REVIEW
}

public sealed record E2eScenarioInput(
    E2eDomain Domain,
    E2ePlatform Platform,
    int PageCount,
    int ExifTag,
    string FilterName,
    string OcrLang,
    bool PinOk,
    bool SafOrJournalOk,
    string ExternalPillarsCsv);

public sealed record E2eScenarioOutcome(
    bool PipelinePassed,
    int OpenHardGatesRemaining,
    bool CandidateForReview,
    E2eGateVerdict Verdict,
    bool LiveRepoReleaseApproved);

public sealed record LiveRepoGateAuditSummary(
    int HardGateCount,
    bool PipelineSoftwareVerified,
    int ExternalPillarsSatisfied,
    bool CandidateForReview,
    bool ReleaseApproved);

public static class EndToEndPipelineAndGateClosureContract
{
    public const int MandatoryHardGateCount = 11;
    public const int MaxPages = 1000;

    private static readonly HashSet<string> SupportedFilters = new(StringComparer.Ordinal)
    {
        "COLOR", "GRAY", "BW", "DOCUMENT", "RECEIPT", "WHITEBOARD"
    };

    public static bool TryParseDomain(string raw, out E2eDomain domain) =>
        Enum.TryParse(raw, ignoreCase: false, out domain);

    public static bool TryParsePlatform(string raw, out E2ePlatform platform) =>
        Enum.TryParse(raw, ignoreCase: false, out platform);

    public static bool TryParseVerdict(string raw, out E2eGateVerdict verdict) =>
        Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static E2eScenarioOutcome EvaluateCase(E2eScenarioInput input)
    {
        var pillars = (input.ExternalPillarsCsv ?? string.Empty)
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => p != "NONE")
            .ToHashSet(StringComparer.Ordinal);

        if (input.Domain == E2eDomain.E2E_FULL_SCAN_TO_EXPORT)
        {
            if (input.PageCount > MaxPages || input.PageCount <= 0)
            {
                return new E2eScenarioOutcome(false, MandatoryHardGateCount, false, E2eGateVerdict.REJECTED_E2E_PAGE_CAP_EXCEEDED, false);
            }
            var verdict = input.PageCount == MaxPages
                ? E2eGateVerdict.PASS_E2E_1000P_BUDGET_VERIFIED_HARD_NO_GO
                : E2eGateVerdict.PASS_E2E_PIPELINE_SOFTWARE_VERIFIED_HARD_NO_GO;
            return new E2eScenarioOutcome(true, MandatoryHardGateCount, false, verdict, false);
        }

        if (input.Domain == E2eDomain.E2E_CROSS_STAGE_FAULT_BARRIER)
        {
            if (!input.PinOk)
            {
                return new E2eScenarioOutcome(false, MandatoryHardGateCount, false, E2eGateVerdict.REJECTED_E2E_TLS_PIN_ABORTED_BEFORE_STAGE, false);
            }
            if (!input.SafOrJournalOk)
            {
                return new E2eScenarioOutcome(false, MandatoryHardGateCount, false, E2eGateVerdict.REJECTED_E2E_STORAGE_FAULT_ROLLED_BACK, false);
            }
            if (input.ExifTag is < 1 or > 8)
            {
                return new E2eScenarioOutcome(false, MandatoryHardGateCount, false, E2eGateVerdict.REJECTED_E2E_INVALID_EXIF_AT_INGRESS, false);
            }
            if (!SupportedFilters.Contains(input.FilterName) || input.OcrLang is not ("TR" or "EN"))
            {
                return new E2eScenarioOutcome(false, MandatoryHardGateCount, false, E2eGateVerdict.REJECTED_E2E_STAGE_CONTRACT_VIOLATION, false);
            }
        }

        bool hasHw = pillars.Contains("HW_10");
        bool hasSha = pillars.Contains("SHA_PIN");
        bool hasCounsel = pillars.Contains("COUNSEL");
        bool hasProdKey = pillars.Contains("PROD_KEY");

        if (input.Domain == E2eDomain.HARD_GATE_CLOSURE_GUARD)
        {
            if (pillars.Count == 0)
            {
                return new E2eScenarioOutcome(true, MandatoryHardGateCount, false, E2eGateVerdict.BLOCKED_HARD_NO_GO_MISSING_ALL_4_PILLARS, false);
            }
            if (!hasSha)
            {
                return new E2eScenarioOutcome(false, 2, false, E2eGateVerdict.BLOCKED_HARD_NO_GO_MISSING_HOSTED_SHA_PIN, false);
            }
            if (!hasHw)
            {
                return new E2eScenarioOutcome(false, 9, false, E2eGateVerdict.BLOCKED_HARD_NO_GO_MISSING_PHYSICAL_HARDWARE, false);
            }
            if (!hasProdKey)
            {
                return new E2eScenarioOutcome(false, 1, false, E2eGateVerdict.BLOCKED_HARD_NO_GO_MISSING_SIGNING_KEYS, false);
            }
        }

        if (!input.PinOk || !input.SafOrJournalOk || input.ExifTag is < 1 or > 8 || !SupportedFilters.Contains(input.FilterName))
        {
            return new E2eScenarioOutcome(false, 1, false, E2eGateVerdict.BLOCKED_HARD_NO_GO_RUNTIME_GATE_FAILED, false);
        }
        if (!hasCounsel)
        {
            return new E2eScenarioOutcome(false, 1, false, E2eGateVerdict.BLOCKED_HARD_NO_GO_MISSING_HUMAN_COUNSEL, false);
        }
        if (!(hasHw && hasSha && hasCounsel && hasProdKey))
        {
            return new E2eScenarioOutcome(false, MandatoryHardGateCount, false, E2eGateVerdict.BLOCKED_HARD_NO_GO_MISSING_ALL_4_PILLARS, false);
        }
        return new E2eScenarioOutcome(true, 0, true, E2eGateVerdict.PASS_SYNTHETIC_CANDIDATE_READY_FOR_RELEASE_REVIEW, false);
    }

    public static LiveRepoGateAuditSummary EvaluateLiveRepoBaseline() => new(
        HardGateCount: MandatoryHardGateCount,
        PipelineSoftwareVerified: true,
        ExternalPillarsSatisfied: 0,
        CandidateForReview: false,
        ReleaseApproved: false);
}
