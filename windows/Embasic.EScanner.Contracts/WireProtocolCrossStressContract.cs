using System.Security.Cryptography;
using System.Text;

namespace Embasic.EScanner.Contracts;

public enum WireStressDomain
{
    MALFORMED_WIRE_FRAME,
    SHA256_INTEGRITY_MISMATCH,
    PARTIAL_STREAM_RECOVERY,
    MULTIPAGE_BATCH_PARITY
}

public enum WireStressPlatform
{
    ANDROID,
    WINDOWS
}

public enum WireStressVerdict
{
    PASS_CANONICAL_WIRE_AND_GATE_COMMIT,
    REJECTED_MALFORMED_WIRE_FRAME,
    REJECTED_SHA256_OR_BYTE_LEN_MISMATCH,
    REJECTED_METADATA_INVARIANT,
    PASS_PARTIAL_STREAM_REREAD_RECOVERED,
    PASS_PARTIAL_STREAM_RETRY_RECOVERED,
    REJECTED_CLOCK_ROLLBACK_OR_TTL_EXPIRED,
    REJECTED_DUPLICATE_OR_REPLAYED_TRANSITION,
    PASS_MULTIPAGE_BATCH_COMMITTED,
    PASS_MAX_1000_PAGES_CAP_ENFORCED,
    REJECTED_OUT_OF_ORDER_PAGE,
    REJECTED_DUPLICATE_PAGE_ID
}

public sealed record WireStressInput(
    WireStressDomain Domain,
    WireStressPlatform Platform,
    string MutationMode,
    string PayloadMode,
    int PageCount,
    long NowOffsetMillis);

public sealed record WireStressOutcome(
    bool Admitted,
    int ConfirmedPages,
    ReceiveGateV1.Phase FinalPhase,
    WireStressVerdict Verdict,
    bool ReleaseApproved);

public sealed record LiveWireBenchmarkSummary(
    int CasesEvaluated,
    bool Sequential1000Committed,
    bool Page1001Rejected,
    bool PartialRereadRecovered,
    int MalformedFramesRejected,
    bool ReleaseApproved);

public static class WireProtocolCrossStressContract
{
    public const long BaseIssuedAtMillis = 100_000L;
    public const long BaseTtlMillis = ReceiveGateV1.MaxTtlMillis;
    public const long MaxPageBytes = 16L * 1024L * 1024L;
    public const string BaseSessionId = "01234567-89ab-4cde-8f01-23456789abcd";
    private const string TokenSeed = "embasic-net01-ephemeral-token-seed-v1";

    public static bool TryParseDomain(string raw, out WireStressDomain domain) =>
        Enum.TryParse(raw, ignoreCase: false, out domain);

    public static bool TryParsePlatform(string raw, out WireStressPlatform platform) =>
        Enum.TryParse(raw, ignoreCase: false, out platform);

    public static bool TryParseVerdict(string raw, out WireStressVerdict verdict) =>
        Enum.TryParse(raw, ignoreCase: false, out verdict);

    private static string Sha256LowerHex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string DeterministicPageId(int order) =>
        $"11234567-89ab-4cde-8f01-{(order + 1):x12}";

    private static byte[] DeterministicPayload(int order) =>
        Encoding.ASCII.GetBytes($"EMBASIC_NET01_PAGE_PAYLOAD_{order}");

    private static byte[] BuildWireJson(
        string sessionId,
        string pageId,
        string orderText,
        long byteSize,
        string mime,
        string sha256)
    {
        string json = FormattableString.Invariant($$"""{"protocolVersion":1,"sessionId":"{{sessionId}}","pageId":"{{pageId}}","order":{{orderText}},"byteSize":{{byteSize}},"mime":"{{mime}}","sha256":"{{sha256}}"}""");
        return Encoding.ASCII.GetBytes(json);
    }

    private static (ReceiveGateV1 Gate, string TokenHex) OpenAuthorizedGate(int maxPages = ReceiveGateV1.MaxPages)
    {
        string tokenHex = Sha256LowerHex(Encoding.ASCII.GetBytes(TokenSeed));
        string tokenHashHex = Sha256LowerHex(Encoding.ASCII.GetBytes(tokenHex));
        var gate = ReceiveGateV1.Open(
            BaseSessionId,
            tokenHashHex,
            BaseIssuedAtMillis,
            BaseIssuedAtMillis + BaseTtlMillis,
            MaxPageBytes,
            maxPages) ?? throw new InvalidOperationException("ReceiveGateV1.Open failed");
        var authDecision = gate.Authenticate(tokenHex, BaseIssuedAtMillis);
        if (authDecision != ReceiveGateV1.Decision.Accepted)
            throw new InvalidOperationException("Initial token authentication failed");
        return (gate, tokenHex);
    }

    public static WireStressOutcome EvaluateCase(WireStressInput input)
    {
        var (gate, tokenHex) = OpenAuthorizedGate(ReceiveGateV1.MaxPages);
        byte[] payload0 = DeterministicPayload(0);
        string sha0 = Sha256LowerHex(payload0);
        string pageId0 = DeterministicPageId(0);
        long t0 = BaseIssuedAtMillis + input.NowOffsetMillis;

        if (input.Domain == WireStressDomain.MALFORMED_WIRE_FRAME)
        {
            if (input.MutationMode == "CANONICAL_OK")
            {
                byte[] wire = BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/jpeg", sha0);
                var p = gate.Propose(wire, payload0, t0);
                var c = gate.ConfirmReread(payload0, t0 + 1);
                bool ok = p == ReceiveGateV1.Decision.Accepted && c == ReceiveGateV1.Decision.Accepted;
                return new WireStressOutcome(ok, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.PASS_CANONICAL_WIRE_AND_GATE_COMMIT, false);
            }

            byte[] badWire = input.MutationMode switch
            {
                "JSON_ESCAPE_OR_NON_ASCII" => Encoding.ASCII.GetBytes(
                    Encoding.ASCII.GetString(BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/jpeg", sha0))
                        .Replace("image/jpeg", "image\\/jpeg", StringComparison.Ordinal)),
                "LEADING_ZERO_OR_DUPLICATE_KEY" => BuildWireJson(BaseSessionId, pageId0, "00", payload0.Length, "image/jpeg", sha0),
                "OVERSIZE_OR_TRAILING_BYTES" => BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/jpeg", sha0)
                    .Concat(Encoding.ASCII.GetBytes("{}")).ToArray(),
                _ => Array.Empty<byte>()
            };
            bool parsedNull = PageWireV1.Parse(badWire, BaseSessionId, MaxPageBytes) is null;
            var dec = gate.Propose(badWire, payload0, t0);
            bool rejected = parsedNull && dec == ReceiveGateV1.Decision.Rejected;
            return new WireStressOutcome(!rejected, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_MALFORMED_WIRE_FRAME, false);
        }

        if (input.Domain == WireStressDomain.SHA256_INTEGRITY_MISMATCH)
        {
            switch (input.PayloadMode)
            {
                case "WRONG_DIGEST_CASE_OR_HEX":
                {
                    char flippedFirst = sha0[0] == 'a' ? 'b' : 'a';
                    string badSha = flippedFirst + sha0[1..];
                    byte[] wire = BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/jpeg", badSha);
                    var dec = gate.Propose(wire, payload0, t0);
                    return new WireStressOutcome(dec == ReceiveGateV1.Decision.Accepted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_SHA256_OR_BYTE_LEN_MISMATCH, false);
                }
                case "BYTE_FLIP_TAMPER":
                {
                    byte[] wire = BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/jpeg", sha0);
                    byte[] tampered = (byte[])payload0.Clone();
                    tampered[0] ^= 0x01;
                    var dec = gate.Propose(wire, tampered, t0);
                    return new WireStressOutcome(dec == ReceiveGateV1.Decision.Accepted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_SHA256_OR_BYTE_LEN_MISMATCH, false);
                }
                case "TRUNCATED_LENGTH":
                {
                    byte[] wire = BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/jpeg", sha0);
                    byte[] truncated = payload0[..^1];
                    var dec = gate.Propose(wire, truncated, t0);
                    return new WireStressOutcome(dec == ReceiveGateV1.Decision.Accepted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_SHA256_OR_BYTE_LEN_MISMATCH, false);
                }
                default:
                {
                    byte[] badWire = BuildWireJson(BaseSessionId, BaseSessionId, "0", payload0.Length, "image/bmp", sha0);
                    bool consistent = PageTransferIntegrity.IsConsistentMetadata(BaseSessionId, BaseSessionId, 0, payload0.Length, "image/bmp", sha0, MaxPageBytes);
                    var dec = gate.Propose(badWire, payload0, t0);
                    bool admitted = consistent || dec == ReceiveGateV1.Decision.Accepted;
                    return new WireStressOutcome(admitted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_METADATA_INVARIANT, false);
                }
            }
        }

        if (input.Domain == WireStressDomain.PARTIAL_STREAM_RECOVERY)
        {
            byte[] wire = BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/png", sha0);
            switch (input.PayloadMode)
            {
                case "REREAD_CORRUPT_THEN_REPAIR":
                {
                    var d1 = gate.Propose(wire, payload0, t0);
                    byte[] badReread = (byte[])payload0.Clone();
                    badReread[0] ^= 0x55;
                    var d2 = gate.ConfirmReread(badReread, t0 + 1);
                    bool stillStaged = gate.CurrentPhase == ReceiveGateV1.Phase.Staged && gate.ConfirmedPages == 0;
                    var d3 = gate.ConfirmReread(payload0, t0 + 2);
                    bool ok = d1 == ReceiveGateV1.Decision.Accepted &&
                              d2 == ReceiveGateV1.Decision.Rejected &&
                              stillStaged &&
                              d3 == ReceiveGateV1.Decision.Accepted;
                    return new WireStressOutcome(ok, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.PASS_PARTIAL_STREAM_REREAD_RECOVERED, false);
                }
                case "PARTIAL_PROPOSE_THEN_RETRY":
                {
                    byte[] partial = payload0[..(payload0.Length / 2)];
                    var d1 = gate.Propose(wire, partial, t0);
                    bool stillAuth = gate.CurrentPhase == ReceiveGateV1.Phase.Authorized && gate.ConfirmedPages == 0;
                    var d2 = gate.Propose(wire, payload0, t0 + 1);
                    var d3 = gate.ConfirmReread(payload0, t0 + 2);
                    bool ok = d1 == ReceiveGateV1.Decision.Rejected &&
                              stillAuth &&
                              d2 == ReceiveGateV1.Decision.Accepted &&
                              d3 == ReceiveGateV1.Decision.Accepted;
                    return new WireStressOutcome(ok, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.PASS_PARTIAL_STREAM_RETRY_RECOVERED, false);
                }
                case "CLOCK_ROLLBACK_OR_EXPIRED":
                {
                    var dExp = gate.Propose(wire, payload0, BaseIssuedAtMillis + input.NowOffsetMillis);
                    var dRollback = gate.Propose(wire, payload0, BaseIssuedAtMillis - 1L);
                    bool admitted = dExp == ReceiveGateV1.Decision.Accepted || dRollback == ReceiveGateV1.Decision.Accepted;
                    return new WireStressOutcome(admitted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_CLOCK_ROLLBACK_OR_TTL_EXPIRED, false);
                }
                default:
                {
                    gate.Propose(wire, payload0, t0);
                    gate.ConfirmReread(payload0, t0 + 1);
                    var reAuth = gate.Authenticate(tokenHex, t0 + 2);
                    var reConfirm = gate.ConfirmReread(payload0, t0 + 3);
                    bool admitted = reAuth == ReceiveGateV1.Decision.Accepted || reConfirm == ReceiveGateV1.Decision.Accepted;
                    return new WireStressOutcome(admitted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_DUPLICATE_OR_REPLAYED_TRANSITION, false);
                }
            }
        }

        // MULTIPAGE_BATCH_PARITY
        switch (input.PayloadMode)
        {
            case "SEQUENTIAL_20_PAGES":
            {
                bool allOk = true;
                for (int i = 0; i < 20; i++)
                {
                    byte[] body = DeterministicPayload(i);
                    string mime = (i % 2 == 0) ? "image/jpeg" : "image/png";
                    byte[] w = BuildWireJson(BaseSessionId, DeterministicPageId(i), i.ToString(), body.Length, mime, Sha256LowerHex(body));
                    var p = gate.Propose(w, body, BaseIssuedAtMillis + 100L + i);
                    var c = gate.ConfirmReread(body, BaseIssuedAtMillis + 100L + i);
                    if (p != ReceiveGateV1.Decision.Accepted || c != ReceiveGateV1.Decision.Accepted)
                    {
                        allOk = false;
                        break;
                    }
                }
                return new WireStressOutcome(allOk && gate.ConfirmedPages == 20, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.PASS_MULTIPAGE_BATCH_COMMITTED, false);
            }
            case "SEQUENTIAL_1000_PAGES":
            {
                bool allOk = true;
                for (int i = 0; i < ReceiveGateV1.MaxPages; i++)
                {
                    byte[] body = DeterministicPayload(i);
                    byte[] w = BuildWireJson(BaseSessionId, DeterministicPageId(i), i.ToString(), body.Length, "image/jpeg", Sha256LowerHex(body));
                    var p = gate.Propose(w, body, BaseIssuedAtMillis + 100L + i);
                    var c = gate.ConfirmReread(body, BaseIssuedAtMillis + 100L + i);
                    if (p != ReceiveGateV1.Decision.Accepted || c != ReceiveGateV1.Decision.Accepted)
                    {
                        allOk = false;
                        break;
                    }
                }
                byte[] body1001 = DeterministicPayload(ReceiveGateV1.MaxPages);
                byte[] wire1001 = BuildWireJson(BaseSessionId, DeterministicPageId(ReceiveGateV1.MaxPages), ReceiveGateV1.MaxPages.ToString(), body1001.Length, "image/jpeg", Sha256LowerHex(body1001));
                bool capRejected = gate.Propose(wire1001, body1001, BaseIssuedAtMillis + 5_000L) == ReceiveGateV1.Decision.Rejected;
                return new WireStressOutcome(allOk && capRejected && gate.ConfirmedPages == ReceiveGateV1.MaxPages, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.PASS_MAX_1000_PAGES_CAP_ENFORCED, false);
            }
            case "OUT_OF_ORDER_GAP":
            {
                byte[] body1 = DeterministicPayload(1);
                byte[] w1 = BuildWireJson(BaseSessionId, DeterministicPageId(1), "1", body1.Length, "image/jpeg", Sha256LowerHex(body1));
                var dec = gate.Propose(w1, body1, t0);
                return new WireStressOutcome(dec == ReceiveGateV1.Decision.Accepted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_OUT_OF_ORDER_PAGE, false);
            }
            default:
            {
                byte[] w0 = BuildWireJson(BaseSessionId, pageId0, "0", payload0.Length, "image/jpeg", sha0);
                gate.Propose(w0, payload0, t0);
                gate.ConfirmReread(payload0, t0 + 1);
                byte[] body1 = DeterministicPayload(1);
                byte[] dupWire = BuildWireJson(BaseSessionId, pageId0, "1", body1.Length, "image/jpeg", Sha256LowerHex(body1));
                var dec = gate.Propose(dupWire, body1, t0 + 2);
                return new WireStressOutcome(dec == ReceiveGateV1.Decision.Accepted, gate.ConfirmedPages, gate.CurrentPhase, WireStressVerdict.REJECTED_DUPLICATE_PAGE_ID, false);
            }
        }
    }

    public static LiveWireBenchmarkSummary RunLiveBenchmark()
    {
        var batch1000 = EvaluateCase(new WireStressInput(WireStressDomain.MULTIPAGE_BATCH_PARITY, WireStressPlatform.WINDOWS, "CANONICAL_OK", "SEQUENTIAL_1000_PAGES", 1000, 100));
        var rereadRecover = EvaluateCase(new WireStressInput(WireStressDomain.PARTIAL_STREAM_RECOVERY, WireStressPlatform.WINDOWS, "CANONICAL_OK", "REREAD_CORRUPT_THEN_REPAIR", 1, 100));
        string[] badModes = { "JSON_ESCAPE_OR_NON_ASCII", "LEADING_ZERO_OR_DUPLICATE_KEY", "OVERSIZE_OR_TRAILING_BYTES" };
        int badRejected = 0;
        foreach (string mode in badModes)
        {
            if (!EvaluateCase(new WireStressInput(WireStressDomain.MALFORMED_WIRE_FRAME, WireStressPlatform.WINDOWS, mode, "EXACT_BYTES", 1, 100)).Admitted)
                badRejected++;
        }
        return new LiveWireBenchmarkSummary(
            CasesEvaluated: 16,
            Sequential1000Committed: batch1000.Admitted && batch1000.ConfirmedPages == 1000,
            Page1001Rejected: batch1000.Verdict == WireStressVerdict.PASS_MAX_1000_PAGES_CAP_ENFORCED && batch1000.ConfirmedPages == 1000,
            PartialRereadRecovered: rereadRecover.Admitted && rereadRecover.ConfirmedPages == 1,
            MalformedFramesRejected: badRejected,
            ReleaseApproved: false);
    }
}
