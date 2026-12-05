using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Embasic.EScanner.Contracts;

/// <summary>
/// Clean-room zero-dependency QR pairing session & ephemeral token/nonce generator (NET-02).
/// Retains only token SHA-256 and consumed nonces; bridges directly into ReceiveGateV1.
/// </summary>
public sealed record QrPairingSession(
    string SessionId,
    string TokenSha256,
    string Nonce,
    string HostPort,
    string CertFingerprintSha256,
    long IssuedAtMillis,
    long ExpiresAtMillis,
    long MaxPageBytes,
    int MaxPages)
{
    public const string UriPrefix = "embasic://pair/v1?";
    public const int MaxPayloadLength = 512;
    public const long DefaultTtlMillis = 120_000;
    public const long MaxTtlMillis = ReceiveGateV1.MaxTtlMillis;
    public const int MinPort = 1024;
    public const int MaxPort = 65535;

    public sealed record ParsedPayload(
        string SessionId,
        string RawToken,
        string Nonce,
        string HostPort,
        string CertFingerprintSha256,
        long IssuedAtMillis,
        long ExpiresAtMillis);

    public sealed record IssuedPairing(
        QrPairingSession Session,
        string QrPayloadUri,
        string RawToken,
        string Nonce);

    public ReceiveGateV1? OpenReceiveGate() =>
        ReceiveGateV1.Open(SessionId, TokenSha256, IssuedAtMillis, ExpiresAtMillis, MaxPageBytes, MaxPages);

    public static bool IsCanonicalNonce(string? value)
    {
        if (value is null || value.Length != 32) return false;
        foreach (char c in value)
        {
            if (c is not (>= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        }
        return true;
    }

    public static bool IsValidHostPort(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 128) return false;
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || c is '@' or '/' or '?' or '#' or '\\') return false;
        }
        int colon = value.LastIndexOf(':');
        if (colon <= 0 || colon >= value.Length - 1) return false;
        string host = value[..colon];
        string portStr = value[(colon + 1)..];
        if (host.Contains(':') || host.StartsWith('.') || host.EndsWith('.')) return false;
        foreach (char c in host)
        {
            if (c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '-'))
                return false;
        }
        if (!TryParseCanonicalLong(portStr, out long port)) return false;
        return port is >= MinPort and <= MaxPort;
    }

    private static bool TryParseCanonicalLong(string? raw, out long value)
    {
        value = 0;
        if (string.IsNullOrEmpty(raw) || raw.Length > 19) return false;
        if (raw.Length > 1 && raw[0] == '0') return false;
        foreach (char c in raw)
        {
            if (c is < '0' or > '9') return false;
        }
        return long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    public static string Sha256LowerHex(string asciiValue) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(asciiValue))).ToLowerInvariant();

    private static string RandomUuidV4()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        string hex = Convert.ToHexString(bytes).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..32]}";
    }

    public static IssuedPairing? Issue(
        string hostPort,
        string certFingerprintSha256,
        long issuedAtMillis,
        long ttlMillis = DefaultTtlMillis,
        long maxPageBytes = 32L * 1024L * 1024L,
        int maxPages = 200)
    {
        if (!IsValidHostPort(hostPort) ||
            !PageTransferIntegrity.IsCanonicalSha256(certFingerprintSha256) ||
            issuedAtMillis < 0 ||
            ttlMillis <= 0 ||
            ttlMillis > MaxTtlMillis ||
            maxPageBytes <= 0 ||
            maxPages is < 1 or > ReceiveGateV1.MaxPages)
        {
            return null;
        }

        string sessionId = RandomUuidV4();
        Span<byte> tokenBytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(tokenBytes);
        string rawToken = Convert.ToHexString(tokenBytes).ToLowerInvariant();
        string tokenSha256 = Sha256LowerHex(rawToken);

        Span<byte> nonceBytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(nonceBytes);
        string nonce = Convert.ToHexString(nonceBytes).ToLowerInvariant();

        long expiresAtMillis = issuedAtMillis + ttlMillis;
        string uri = FormattableString.Invariant(
            $"{UriPrefix}s={sessionId}&t={rawToken}&n={nonce}&h={hostPort}&p={certFingerprintSha256}&iat={issuedAtMillis}&exp={expiresAtMillis}");
        if (uri.Length > MaxPayloadLength) return null;

        var session = new QrPairingSession(
            sessionId, tokenSha256, nonce, hostPort, certFingerprintSha256,
            issuedAtMillis, expiresAtMillis, maxPageBytes, maxPages);
        return new IssuedPairing(session, uri, rawToken, nonce);
    }

    public static ParsedPayload? ParsePayloadUri(string? uri)
    {
        if (uri is null || uri.Length > MaxPayloadLength || !uri.StartsWith(UriPrefix, StringComparison.Ordinal))
            return null;
        foreach (char c in uri)
        {
            if (char.IsWhiteSpace(c) || c == '#') return null;
        }
        string query = uri[UriPrefix.Length..];
        if (query.Length == 0) return null;

        string[] parts = query.Split('&');
        if (parts.Length != 7) return null;

        var fields = new Dictionary<string, string>(8, StringComparer.Ordinal);
        foreach (string part in parts)
        {
            int eq = part.IndexOf('=');
            if (eq <= 0 || eq >= part.Length - 1) return null;
            string key = part[..eq];
            string val = part[(eq + 1)..];
            if (!fields.TryAdd(key, val)) return null;
        }

        if (!fields.TryGetValue("s", out string? s) ||
            !fields.TryGetValue("t", out string? t) ||
            !fields.TryGetValue("n", out string? n) ||
            !fields.TryGetValue("h", out string? h) ||
            !fields.TryGetValue("p", out string? p) ||
            !fields.TryGetValue("iat", out string? iatRaw) ||
            !fields.TryGetValue("exp", out string? expRaw))
            return null;

        if (!TryParseCanonicalLong(iatRaw, out long iat) ||
            !TryParseCanonicalLong(expRaw, out long exp))
            return null;

        if (!PageTransferIntegrity.IsCanonicalUuid(s) ||
            !PageTransferIntegrity.IsCanonicalSha256(t) ||
            !IsCanonicalNonce(n) ||
            !IsValidHostPort(h) ||
            !PageTransferIntegrity.IsCanonicalSha256(p) ||
            iat < 0 ||
            exp <= iat ||
            exp - iat > MaxTtlMillis)
            return null;

        return new ParsedPayload(s, t, n, h, p, iat, exp);
    }
}

public sealed class QrPairingCoordinator
{
    public enum ConsumeDecision
    {
        Accepted,
        RejectedMalformed,
        RejectedUnknownSession,
        RejectedExpired,
        RejectedReplay,
        RejectedTokenMismatch
    }

    private sealed record ActiveEntry(QrPairingSession Session, ReceiveGateV1 Gate);

    private readonly object _mutex = new();
    private readonly Dictionary<string, ActiveEntry> _sessions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _consumedNonces = new(StringComparer.Ordinal);

    public ReceiveGateV1? Register(QrPairingSession session)
    {
        lock (_mutex)
        {
            if (_sessions.ContainsKey(session.SessionId) || _consumedNonces.Contains(session.Nonce))
                return null;
            var gate = session.OpenReceiveGate();
            if (gate is null) return null;
            _sessions[session.SessionId] = new ActiveEntry(session, gate);
            return gate;
        }
    }

    public ConsumeDecision ConsumeAndAuthenticate(string? qrPayloadUri, long nowMillis)
    {
        var parsed = QrPairingSession.ParsePayloadUri(qrPayloadUri);
        if (parsed is null) return ConsumeDecision.RejectedMalformed;

        lock (_mutex)
        {
            if (!_sessions.TryGetValue(parsed.SessionId, out var entry))
                return ConsumeDecision.RejectedUnknownSession;

            if (_consumedNonces.Contains(parsed.Nonce) ||
                !string.Equals(parsed.Nonce, entry.Session.Nonce, StringComparison.Ordinal))
                return ConsumeDecision.RejectedReplay;

            if (nowMillis < entry.Session.IssuedAtMillis || nowMillis >= entry.Session.ExpiresAtMillis)
                return ConsumeDecision.RejectedExpired;

            if (!string.Equals(parsed.CertFingerprintSha256, entry.Session.CertFingerprintSha256, StringComparison.Ordinal) ||
                !string.Equals(parsed.HostPort, entry.Session.HostPort, StringComparison.Ordinal))
                return ConsumeDecision.RejectedMalformed;

            if (entry.Gate.Authenticate(parsed.RawToken, nowMillis) != ReceiveGateV1.Decision.Accepted)
                return ConsumeDecision.RejectedTokenMismatch;

            _consumedNonces.Add(parsed.Nonce);
            return ConsumeDecision.Accepted;
        }
    }
}
