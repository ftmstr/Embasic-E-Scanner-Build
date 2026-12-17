using System.Text;

namespace Embasic.EScanner.Contracts;

public enum ReplayRotationDomain
{
    CONCURRENT_SESSION_RACE,
    NONCE_REPLAY_GUARD,
    CERT_ROTATION_PINNING
}

public enum ReplayRotationPlatform
{
    ANDROID,
    WINDOWS
}

public enum CertRotationMode
{
    NONE,
    RENEW_SAME_SPKI_NEW_DER,
    ROTATE_NEW_KEY_SPKI,
    DER_LEAF_PIN_BROKEN
}

public enum SanMatchMode
{
    EXACT_HOST,
    WILDCARD_SAN,
    WRONG_HOST
}

public enum ReplayRotationVerdict
{
    PASS_SINGLE_WINNER_RACE,
    PASS_MITM_BLOCKED_NONCE_PRESERVED,
    PASS_SPKI_PIN_SURVIVES_CERT_RENEWAL,
    REJECTED_NONCE_REPLAY_BURNED,
    REJECTED_NONCE_REUSE_REGISTRATION,
    REJECTED_TTL_OR_CLOCK_ROLLBACK,
    REJECTED_UNPINNED_KEY_ROTATION,
    REJECTED_DER_PIN_BROKEN_ON_ROTATION,
    REJECTED_WILDCARD_OR_HOST_MISMATCH,
    REJECTED_CERT_VALIDITY_WINDOW
}

public sealed record ReplayRotationScenarioInput(
    ReplayRotationDomain Domain,
    ReplayRotationPlatform Platform,
    int WorkerThreads,
    long NowOffsetMillis,
    bool MitmBeforePeer,
    bool ReplayAfterSuccess,
    bool ReregisterUsedNonce,
    CertRotationMode CertRotationMode,
    SanMatchMode SanMatchMode,
    bool CertValidityOk
);

public sealed record ReplayRotationScenarioOutcome(
    bool Accepted,
    bool NonceBurned,
    int WinnersObserved,
    ReplayRotationVerdict Verdict,
    bool ReleaseApproved
);

public static class LanQrTlsReplayAndRotationContract
{
    public const long BaseIssuedAtMillis = 100_000L;
    public const long BaseTtlMillis = 120_000L;
    public const string DefaultHostPort = "192.168.1.42:8443";
    public const string DefaultHost = "192.168.1.42";

    public static bool TryParseDomain(string raw, out ReplayRotationDomain domain)
        => Enum.TryParse(raw, ignoreCase: false, out domain);

    public static bool TryParsePlatform(string raw, out ReplayRotationPlatform platform)
        => Enum.TryParse(raw, ignoreCase: false, out platform);

    public static bool TryParseCertRotationMode(string raw, out CertRotationMode mode)
        => Enum.TryParse(raw, ignoreCase: false, out mode);

    public static bool TryParseSanMatchMode(string raw, out SanMatchMode mode)
        => Enum.TryParse(raw, ignoreCase: false, out mode);

    public static bool TryParseVerdict(string raw, out ReplayRotationVerdict verdict)
        => Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static ReplayRotationScenarioOutcome EvaluateScenario(ReplayRotationScenarioInput input)
    {
        if (input.WorkerThreads < 1)
            throw new ArgumentOutOfRangeException(nameof(input.WorkerThreads));

        string spkiV1 = TlsFingerprintPinVerifier.Sha256LowerHex(Encoding.UTF8.GetBytes("embasic-spki-v1"));
        string spkiV2 = TlsFingerprintPinVerifier.Sha256LowerHex(Encoding.UTF8.GetBytes("embasic-spki-v2-rotated"));
        string derV1 = TlsFingerprintPinVerifier.Sha256LowerHex(Encoding.UTF8.GetBytes("embasic-der-v1"));
        string derV2 = TlsFingerprintPinVerifier.Sha256LowerHex(Encoding.UTF8.GetBytes("embasic-der-v2-renewed"));
        string mitmSpki = TlsFingerprintPinVerifier.Sha256LowerHex(Encoding.UTF8.GetBytes("attacker-mitm-spki"));

        string expectedPin = input.CertRotationMode == CertRotationMode.DER_LEAF_PIN_BROKEN
            ? derV1
            : spkiV1;

        var issued = QrPairingSession.Issue(
            hostPort: DefaultHostPort,
            certFingerprintSha256: expectedPin,
            issuedAtMillis: BaseIssuedAtMillis,
            ttlMillis: BaseTtlMillis)
            ?? throw new InvalidOperationException("Failed to issue synthetic QR pairing session");

        var coordinator = new QrPairingCoordinator();
        var gate = coordinator.Register(issued.Session)
            ?? throw new InvalidOperationException("Failed to register synthetic session");
        long nowMillis = BaseIssuedAtMillis + input.NowOffsetMillis;

        string[] sanHosts = input.SanMatchMode switch
        {
            SanMatchMode.EXACT_HOST => new[] { DefaultHost },
            SanMatchMode.WILDCARD_SAN => new[] { "*.168.1.42" },
            SanMatchMode.WRONG_HOST => new[] { "192.168.1.99" },
            _ => throw new InvalidOperationException("Unsupported SAN match mode")
        };

        const long notBefore = 1_000L;
        long notAfter = input.CertValidityOk ? 500_000L : 50_000L;

        var presented = input.CertRotationMode switch
        {
            CertRotationMode.NONE => new TlsFingerprintPinVerifier.PresentedCertificate(spkiV1, derV1, sanHosts, notBefore, notAfter),
            CertRotationMode.RENEW_SAME_SPKI_NEW_DER => new TlsFingerprintPinVerifier.PresentedCertificate(spkiV1, derV2, sanHosts, notBefore, notAfter),
            CertRotationMode.ROTATE_NEW_KEY_SPKI => new TlsFingerprintPinVerifier.PresentedCertificate(spkiV2, derV2, sanHosts, notBefore, notAfter),
            CertRotationMode.DER_LEAF_PIN_BROKEN => new TlsFingerprintPinVerifier.PresentedCertificate(null, derV2, sanHosts, notBefore, notAfter),
            _ => throw new InvalidOperationException("Unsupported cert rotation mode")
        };

        if (!input.CertValidityOk)
        {
            var res = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (res.Authorized || res.PinResult != TlsFingerprintPinVerifier.PinDecision.RejectedCertExpired || res.ConsumeResult is not null || gate.CurrentPhase != ReceiveGateV1.Phase.Pending)
                throw new InvalidOperationException("Expected cert validity rejection before nonce consumption");
            return new ReplayRotationScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_CERT_VALIDITY_WINDOW, false);
        }

        if (input.SanMatchMode != SanMatchMode.EXACT_HOST)
        {
            var res = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (res.Authorized || res.PinResult != TlsFingerprintPinVerifier.PinDecision.RejectedHostMismatch || res.ConsumeResult is not null || gate.CurrentPhase != ReceiveGateV1.Phase.Pending)
                throw new InvalidOperationException("Expected SAN host rejection before nonce consumption");
            return new ReplayRotationScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_WILDCARD_OR_HOST_MISMATCH, false);
        }

        if (input.CertRotationMode == CertRotationMode.ROTATE_NEW_KEY_SPKI)
        {
            var res = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (res.Authorized || res.PinResult != TlsFingerprintPinVerifier.PinDecision.RejectedPinMismatch || res.ConsumeResult is not null || gate.CurrentPhase != ReceiveGateV1.Phase.Pending)
                throw new InvalidOperationException("Expected key rotation pin rejection before nonce consumption");
            return new ReplayRotationScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_UNPINNED_KEY_ROTATION, false);
        }

        if (input.CertRotationMode == CertRotationMode.DER_LEAF_PIN_BROKEN)
        {
            var res = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (res.Authorized || res.PinResult != TlsFingerprintPinVerifier.PinDecision.RejectedPinMismatch || res.ConsumeResult is not null || gate.CurrentPhase != ReceiveGateV1.Phase.Pending)
                throw new InvalidOperationException("Expected DER leaf pin break rejection before nonce consumption");
            return new ReplayRotationScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_DER_PIN_BROKEN_ON_ROTATION, false);
        }

        if (input.NowOffsetMillis < 0L || input.NowOffsetMillis >= BaseTtlMillis)
        {
            var res = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (res.Authorized || res.ConsumeResult != QrPairingCoordinator.ConsumeDecision.RejectedExpired)
                throw new InvalidOperationException("Expected clock rollback / TTL expiry rejection");
            return new ReplayRotationScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_TTL_OR_CLOCK_ROLLBACK, false);
        }

        if (input.ReregisterUsedNonce)
        {
            var first = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (!first.Authorized) throw new InvalidOperationException("Initial session should succeed");
            var cloned = issued.Session with { SessionId = Guid.NewGuid().ToString("D") };
            if (coordinator.Register(cloned) is not null)
                throw new InvalidOperationException("Re-registering burned nonce must fail");
            return new ReplayRotationScenarioOutcome(false, true, 1, ReplayRotationVerdict.REJECTED_NONCE_REUSE_REGISTRATION, false);
        }

        if (input.ReplayAfterSuccess)
        {
            var first = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (!first.Authorized) throw new InvalidOperationException("Initial session should succeed");
            var replay = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis + 1L);
            if (replay.Authorized || replay.ConsumeResult != QrPairingCoordinator.ConsumeDecision.RejectedReplay)
                throw new InvalidOperationException("Replay with consumed nonce must fail");
            return new ReplayRotationScenarioOutcome(false, true, 1, ReplayRotationVerdict.REJECTED_NONCE_REPLAY_BURNED, false);
        }

        if (input.MitmBeforePeer)
        {
            var mitmCert = new TlsFingerprintPinVerifier.PresentedCertificate(mitmSpki, null, new[] { DefaultHost }, notBefore, notAfter);
            var mitmRes = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, mitmCert, nowMillis);
            if (mitmRes.Authorized || mitmRes.ConsumeResult is not null || gate.CurrentPhase != ReceiveGateV1.Phase.Pending)
                throw new InvalidOperationException("MITM attempt must not consume nonce");
            var okRes = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis + 1L);
            if (!okRes.Authorized || gate.CurrentPhase != ReceiveGateV1.Phase.Authorized)
                throw new InvalidOperationException("Legitimate peer must still succeed after MITM rejection");
            return new ReplayRotationScenarioOutcome(true, true, 1, ReplayRotationVerdict.PASS_MITM_BLOCKED_NONCE_PRESERVED, false);
        }

        if (input.CertRotationMode == CertRotationMode.RENEW_SAME_SPKI_NEW_DER)
        {
            var okRes = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (!okRes.Authorized || gate.CurrentPhase != ReceiveGateV1.Phase.Authorized)
                throw new InvalidOperationException("Same-SPKI cert renewal must stay pinned");
            return new ReplayRotationScenarioOutcome(true, true, 1, ReplayRotationVerdict.PASS_SPKI_PIN_SURVIVES_CERT_RENEWAL, false);
        }

        int winners = 0;
        if (input.WorkerThreads == 1)
        {
            var res = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
            if (res.Authorized) winners = 1;
        }
        else
        {
            using var startGate = new ManualResetEventSlim(false);
            int replays = 0;
            var tasks = Enumerable.Range(0, input.WorkerThreads).Select(_ => Task.Run(() =>
            {
                startGate.Wait();
                var res = TlsFingerprintPinVerifier.AuthorizePinnedSession(coordinator, issued.QrPayloadUri, presented, nowMillis);
                if (res.Authorized) Interlocked.Increment(ref winners);
                else if (res.ConsumeResult == QrPairingCoordinator.ConsumeDecision.RejectedReplay) Interlocked.Increment(ref replays);
            })).ToArray();
            startGate.Set();
            Task.WaitAll(tasks);
            if (winners != 1 || replays != input.WorkerThreads - 1)
                throw new InvalidOperationException($"Expected single winner in concurrent race, got {winners}/{input.WorkerThreads}");
        }

        return new ReplayRotationScenarioOutcome(true, true, winners, ReplayRotationVerdict.PASS_SINGLE_WINNER_RACE, false);
    }
}
