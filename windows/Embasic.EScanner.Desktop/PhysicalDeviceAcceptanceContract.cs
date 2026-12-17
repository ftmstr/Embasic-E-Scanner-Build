using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Embasic.EScanner.Desktop;

public enum DevicePlatform
{
    ANDROID,
    WINDOWS
}

public enum PhysicalProbeId
{
    AND_CAMERAX_CAPTURE,
    AND_SAF_ATOMIC_REPLACE,
    AND_PDF_1000P_MEMORY,
    AND_OFFLINE_OCR_LATENCY,
    AND_LAN_QR_TLS_CLIENT,
    WIN_WINUI3_WORKSPACE_UI,
    WIN_WINRT_PDF_REOPEN,
    WIN_HOSTILE_RENAME_OWNER_KILL,
    WIN_PDF_1000P_MEMORY,
    WIN_LAN_QR_TLS_HOST
}

public enum ProbeVerdict
{
    ACCEPTED_PHYSICAL_PROBE,
    OPEN_NOT_EXECUTED_IN_SANDBOX,
    REJECTED_EMULATOR_OR_VIRTUAL,
    REJECTED_INVALID_EVIDENCE_OR_BUDGET,
    REJECTED_PROBE_FAILED
}

public sealed record PhysicalProbeEvidence(
    DevicePlatform Platform,
    PhysicalProbeId ProbeId,
    bool DeviceModelPresent,
    bool OsBuildPresent,
    bool IsPhysicalHardware,
    string TargetGateId,
    bool ProbePassed,
    string EvidenceSha256,
    long MetricValue,
    long MetricLimit);

public sealed record ProbeEvaluation(
    bool Accepted,
    ProbeVerdict Verdict,
    bool ReleaseApproved);

public sealed record SuiteEvaluation(
    int MandatoryProbeCount,
    int AcceptedProbeCount,
    bool PhysicalQaComplete,
    bool ReleaseApproved,
    IReadOnlyList<PhysicalProbeId> MissingProbes);

public static class PhysicalDeviceAcceptanceContract
{
    private static readonly Regex Sha256Hex = new("^[0-9a-f]{64}$", RegexOptions.Compiled);

    private static readonly IReadOnlyDictionary<PhysicalProbeId, DevicePlatform> ProbePlatforms =
        new Dictionary<PhysicalProbeId, DevicePlatform>
        {
            [PhysicalProbeId.AND_CAMERAX_CAPTURE] = DevicePlatform.ANDROID,
            [PhysicalProbeId.AND_SAF_ATOMIC_REPLACE] = DevicePlatform.ANDROID,
            [PhysicalProbeId.AND_PDF_1000P_MEMORY] = DevicePlatform.ANDROID,
            [PhysicalProbeId.AND_OFFLINE_OCR_LATENCY] = DevicePlatform.ANDROID,
            [PhysicalProbeId.AND_LAN_QR_TLS_CLIENT] = DevicePlatform.ANDROID,
            [PhysicalProbeId.WIN_WINUI3_WORKSPACE_UI] = DevicePlatform.WINDOWS,
            [PhysicalProbeId.WIN_WINRT_PDF_REOPEN] = DevicePlatform.WINDOWS,
            [PhysicalProbeId.WIN_HOSTILE_RENAME_OWNER_KILL] = DevicePlatform.WINDOWS,
            [PhysicalProbeId.WIN_PDF_1000P_MEMORY] = DevicePlatform.WINDOWS,
            [PhysicalProbeId.WIN_LAN_QR_TLS_HOST] = DevicePlatform.WINDOWS,
        };

    public static bool TryParsePlatform(string raw, out DevicePlatform platform)
        => Enum.TryParse(raw, ignoreCase: false, out platform);

    public static bool TryParseProbeId(string raw, out PhysicalProbeId probeId)
        => Enum.TryParse(raw, ignoreCase: false, out probeId);

    public static bool TryParseVerdict(string raw, out ProbeVerdict verdict)
        => Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static ProbeEvaluation EvaluateProbe(PhysicalProbeEvidence evidence)
    {
        string normalizedSha = (evidence.EvidenceSha256 ?? string.Empty).Trim().ToLowerInvariant();
        bool hasSha = Sha256Hex.IsMatch(normalizedSha);
        bool hasAnyExecutionAttempt = evidence.ProbePassed ||
            normalizedSha.Length > 0 ||
            evidence.DeviceModelPresent ||
            evidence.OsBuildPresent;

        ProbeVerdict verdict;
        if (!evidence.IsPhysicalHardware && !hasAnyExecutionAttempt)
        {
            verdict = ProbeVerdict.OPEN_NOT_EXECUTED_IN_SANDBOX;
        }
        else if (!evidence.IsPhysicalHardware)
        {
            verdict = ProbeVerdict.REJECTED_EMULATOR_OR_VIRTUAL;
        }
        else if (!evidence.ProbePassed)
        {
            verdict = ProbeVerdict.REJECTED_PROBE_FAILED;
        }
        else if (!ProbePlatforms.TryGetValue(evidence.ProbeId, out var expectedPlatform) ||
                 evidence.Platform != expectedPlatform ||
                 !evidence.DeviceModelPresent ||
                 !evidence.OsBuildPresent ||
                 !hasSha ||
                 evidence.MetricLimit <= 0L ||
                 evidence.MetricValue < 0L ||
                 evidence.MetricValue > evidence.MetricLimit ||
                 string.IsNullOrWhiteSpace(evidence.TargetGateId))
        {
            verdict = ProbeVerdict.REJECTED_INVALID_EVIDENCE_OR_BUDGET;
        }
        else
        {
            verdict = ProbeVerdict.ACCEPTED_PHYSICAL_PROBE;
        }

        return new ProbeEvaluation(
            Accepted: verdict == ProbeVerdict.ACCEPTED_PHYSICAL_PROBE,
            Verdict: verdict,
            ReleaseApproved: false
        );
    }

    public static SuiteEvaluation EvaluateSuite(IReadOnlyList<PhysicalProbeEvidence> evidences)
    {
        var mandatory = (PhysicalProbeId[])Enum.GetValues(typeof(PhysicalProbeId));
        var accepted = new HashSet<PhysicalProbeId>();
        foreach (PhysicalProbeEvidence item in evidences)
        {
            if (EvaluateProbe(item).Accepted)
            {
                accepted.Add(item.ProbeId);
            }
        }
        var missing = new List<PhysicalProbeId>();
        foreach (PhysicalProbeId probe in mandatory)
        {
            if (!accepted.Contains(probe))
            {
                missing.Add(probe);
            }
        }
        return new SuiteEvaluation(
            MandatoryProbeCount: mandatory.Length,
            AcceptedProbeCount: accepted.Count,
            PhysicalQaComplete: missing.Count == 0,
            ReleaseApproved: false,
            MissingProbes: missing
        );
    }
}
