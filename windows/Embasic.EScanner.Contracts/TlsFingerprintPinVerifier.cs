using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Embasic.EScanner.Contracts;

/// <summary>
/// Clean-room zero-dependency HTTPS/WSS certificate fingerprint pinning verifier (NET-03).
/// Constant-time SHA-256 comparison on SPKI/DER digests, strict SAN host matching (no wildcards),
/// validity window enforcement, and QrPairingCoordinator handshake binding.
/// </summary>
public static class TlsFingerprintPinVerifier
{
    private static readonly string ZeroPin = new('0', 64);

    public enum PinDecision
    {
        Verified,
        RejectedMalformedPin,
        RejectedEmptyChain,
        RejectedHostMismatch,
        RejectedCertExpired,
        RejectedPinMismatch
    }

    public sealed record PresentedCertificate(
        string? SpkiSha256,
        string? DerSha256,
        IReadOnlyList<string> SanHosts,
        long NotBeforeMillis,
        long NotAfterMillis)
    {
        public static PresentedCertificate FromX509Certificate(
            X509Certificate2 cert,
            IReadOnlyList<string>? sanHostsOverride = null)
        {
            string spki = Sha256LowerHex(cert.PublicKey.ExportSubjectPublicKeyInfo());
            string der = Sha256LowerHex(cert.RawData);
            var sans = sanHostsOverride ?? Array.Empty<string>();
            return new PresentedCertificate(
                SpkiSha256: spki,
                DerSha256: der,
                SanHosts: sans,
                NotBeforeMillis: new DateTimeOffset(cert.NotBefore.ToUniversalTime()).ToUnixTimeMilliseconds(),
                NotAfterMillis: new DateTimeOffset(cert.NotAfter.ToUniversalTime()).ToUnixTimeMilliseconds());
        }
    }

    public sealed record PinnedHandshakeResult(
        PinDecision PinResult,
        QrPairingCoordinator.ConsumeDecision? ConsumeResult)
    {
        public bool Authorized =>
            PinResult == PinDecision.Verified &&
            ConsumeResult == QrPairingCoordinator.ConsumeDecision.Accepted;
    }

    public static bool IsCanonicalPin(string? pinSha256) =>
        PageTransferIntegrity.IsCanonicalSha256(pinSha256) &&
        !string.Equals(pinSha256, ZeroPin, StringComparison.Ordinal);

    public static string? ExtractHostFromHostPort(string? hostPort)
    {
        if (!QrPairingSession.IsValidHostPort(hostPort)) return null;
        int colon = hostPort!.LastIndexOf(':');
        return hostPort[..colon];
    }

    public static string Sha256LowerHex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static PinDecision Verify(
        string? expectedPinSha256,
        string? expectedHost,
        PresentedCertificate? presented,
        long nowMillis)
    {
        if (!IsCanonicalPin(expectedPinSha256) || !IsValidCanonicalHost(expectedHost))
            return PinDecision.RejectedMalformedPin;

        if (presented is null)
            return PinDecision.RejectedEmptyChain;

        bool hasSpki = IsCanonicalPin(presented.SpkiSha256);
        bool hasDer = IsCanonicalPin(presented.DerSha256);
        if (!hasSpki && !hasDer)
            return PinDecision.RejectedEmptyChain;

        if (presented.NotBeforeMillis < 0 ||
            presented.NotAfterMillis <= presented.NotBeforeMillis ||
            nowMillis < presented.NotBeforeMillis ||
            nowMillis >= presented.NotAfterMillis)
        {
            return PinDecision.RejectedCertExpired;
        }

        string normalizedHost = expectedHost!.ToLowerInvariant();
        bool hostMatched = false;
        foreach (string candidate in presented.SanHosts)
        {
            if (!candidate.Contains('*') &&
                string.Equals(candidate.Trim(), normalizedHost, StringComparison.OrdinalIgnoreCase))
            {
                hostMatched = true;
                break;
            }
        }
        if (!hostMatched)
            return PinDecision.RejectedHostMismatch;

        byte[] expectedBytes = Convert.FromHexString(expectedPinSha256!);
        bool spkiMatches = hasSpki &&
            CryptographicOperations.FixedTimeEquals(expectedBytes, Convert.FromHexString(presented.SpkiSha256!));
        bool derMatches = hasDer &&
            CryptographicOperations.FixedTimeEquals(expectedBytes, Convert.FromHexString(presented.DerSha256!));

        return (spkiMatches || derMatches)
            ? PinDecision.Verified
            : PinDecision.RejectedPinMismatch;
    }

    public static PinnedHandshakeResult AuthorizePinnedSession(
        QrPairingCoordinator coordinator,
        string? qrPayloadUri,
        PresentedCertificate? presented,
        long nowMillis)
    {
        var parsed = QrPairingSession.ParsePayloadUri(qrPayloadUri);
        if (parsed is null)
        {
            return new PinnedHandshakeResult(
                PinDecision.RejectedMalformedPin,
                QrPairingCoordinator.ConsumeDecision.RejectedMalformed);
        }

        string? expectedHost = ExtractHostFromHostPort(parsed.HostPort);
        var pinDecision = Verify(parsed.CertFingerprintSha256, expectedHost, presented, nowMillis);
        if (pinDecision != PinDecision.Verified)
            return new PinnedHandshakeResult(pinDecision, null);

        var consumeDecision = coordinator.ConsumeAndAuthenticate(qrPayloadUri, nowMillis);
        return new PinnedHandshakeResult(pinDecision, consumeDecision);
    }

    private static bool IsValidCanonicalHost(string? host)
    {
        if (string.IsNullOrEmpty(host) || host.Length > 120) return false;
        if (host.Contains('*') || host.StartsWith('.') || host.EndsWith('.')) return false;
        foreach (char c in host)
        {
            if (c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '-'))
                return false;
        }
        return true;
    }
}
