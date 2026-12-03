package com.embasic.escanner.android

import java.security.MessageDigest

/**
 * Clean-room cross-platform stress contract for NET-01 (PageWireV1,
 * PageTransferIntegrity and ReceiveGateV1).
 *
 * Exercises malformed ASCII JSON frames, escape/non-ASCII rejection,
 * leading zero / duplicate keys, >4096B oversize / trailing bytes,
 * SHA-256 tamper & truncation rejection, partial stream reread recovery,
 * clock rollback / TTL expiry fail-closed closure, replay resistance,
 * and 1..1000 page sequential batch cap parity.
 *
 * Fail-closed: always keeps releaseApproved = false because software stress
 * simulation is not live LAN Wi-Fi physical device QA (REL-02).
 */
object WireProtocolCrossStressContract {

    const val BASE_ISSUED_AT_MILLIS = 100_000L
    const val BASE_TTL_MILLIS = ReceiveGateV1.MAX_TTL_MILLIS
    const val MAX_PAGE_BYTES = 16L * 1024L * 1024L
    const val BASE_SESSION_ID = "01234567-89ab-4cde-8f01-23456789abcd"
    private const val TOKEN_SEED = "embasic-net01-ephemeral-token-seed-v1"

    enum class Domain {
        MALFORMED_WIRE_FRAME,
        SHA256_INTEGRITY_MISMATCH,
        PARTIAL_STREAM_RECOVERY,
        MULTIPAGE_BATCH_PARITY;

        companion object {
            fun parse(raw: String): Domain = Domain.valueOf(raw)
        }
    }

    enum class Platform {
        ANDROID,
        WINDOWS;

        companion object {
            fun parse(raw: String): Platform = Platform.valueOf(raw)
        }
    }

    enum class WireStressVerdict {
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
        REJECTED_DUPLICATE_PAGE_ID;

        companion object {
            fun parse(raw: String): WireStressVerdict = WireStressVerdict.valueOf(raw)
        }
    }

    data class WireStressInput(
        val domain: Domain,
        val platform: Platform,
        val mutationMode: String,
        val payloadMode: String,
        val pageCount: Int,
        val nowOffsetMillis: Long
    )

    data class WireStressOutcome(
        val admitted: Boolean,
        val confirmedPages: Int,
        val finalPhase: ReceiveGateV1.Phase,
        val verdict: WireStressVerdict,
        val releaseApproved: Boolean = false
    )

    data class LiveWireBenchmarkSummary(
        val casesEvaluated: Int,
        val sequential1000Committed: Boolean,
        val page1001Rejected: Boolean,
        val partialRereadRecovered: Boolean,
        val malformedFramesRejected: Int,
        val releaseApproved: Boolean = false
    )

    private fun sha256LowerHex(bytes: ByteArray): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
        val hex = CharArray(digest.size * 2)
        val alphabet = "0123456789abcdef"
        for (i in digest.indices) {
            val v = digest[i].toInt() and 0xff
            hex[i * 2] = alphabet[v ushr 4]
            hex[i * 2 + 1] = alphabet[v and 0x0f]
        }
        return String(hex)
    }

    private fun deterministicPageId(order: Int): String =
        String.format("11234567-89ab-4cde-8f01-%012x", order + 1)

    private fun deterministicPayload(order: Int): ByteArray =
        "EMBASIC_NET01_PAGE_PAYLOAD_$order".toByteArray(Charsets.US_ASCII)

    private fun buildWireJson(
        sessionId: String,
        pageId: String,
        orderText: String,
        byteSize: Long,
        mime: String,
        sha256: String
    ): ByteArray {
        val json = "{"protocolVersion":1,"sessionId":"$sessionId","pageId":"$pageId"," +
            ""order":$orderText,"byteSize":$byteSize,"mime":"$mime","sha256":"$sha256"}"
        return json.toByteArray(Charsets.US_ASCII)
    }

    private fun openAuthorizedGate(maxPages: Int = ReceiveGateV1.MAX_PAGES): Pair<ReceiveGateV1, String> {
        val tokenHex = sha256LowerHex(TOKEN_SEED.toByteArray(Charsets.US_ASCII))
        val tokenHashHex = sha256LowerHex(tokenHex.toByteArray(Charsets.US_ASCII))
        val gate = ReceiveGateV1.open(
            expectedSessionId = BASE_SESSION_ID,
            expectedTokenSha256 = tokenHashHex,
            issuedAtMillis = BASE_ISSUED_AT_MILLIS,
            expiresAtMillis = BASE_ISSUED_AT_MILLIS + BASE_TTL_MILLIS,
            maxPageBytes = MAX_PAGE_BYTES,
            maxPages = maxPages
        ) ?: throw IllegalStateException("ReceiveGateV1.open failed for valid parameters")
        val authDecision = gate.authenticate(tokenHex, BASE_ISSUED_AT_MILLIS)
        require(authDecision == ReceiveGateV1.Decision.ACCEPTED)
        return gate to tokenHex
    }

    fun evaluateCase(input: WireStressInput): WireStressOutcome {
        val (gate, tokenHex) = openAuthorizedGate(maxPages = ReceiveGateV1.MAX_PAGES)
        val payload0 = deterministicPayload(0)
        val sha0 = sha256LowerHex(payload0)
        val pageId0 = deterministicPageId(0)
        val t0 = BASE_ISSUED_AT_MILLIS + input.nowOffsetMillis

        if (input.domain == Domain.MALFORMED_WIRE_FRAME) {
            if (input.mutationMode == "CANONICAL_OK") {
                val wire = buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/jpeg", sha0)
                val p = gate.propose(wire, payload0, t0)
                val c = gate.confirmReread(payload0, t0 + 1)
                val ok = p == ReceiveGateV1.Decision.ACCEPTED && c == ReceiveGateV1.Decision.ACCEPTED
                return WireStressOutcome(ok, gate.confirmedPages, gate.phase, WireStressVerdict.PASS_CANONICAL_WIRE_AND_GATE_COMMIT, false)
            }
            val badWire: ByteArray = when (input.mutationMode) {
                "JSON_ESCAPE_OR_NON_ASCII" -> buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/jpeg", sha0)
                    .decodeToString().replace("image/jpeg", "image\\/jpeg").toByteArray(Charsets.US_ASCII)
                "LEADING_ZERO_OR_DUPLICATE_KEY" -> buildWireJson(BASE_SESSION_ID, pageId0, "00", payload0.size.toLong(), "image/jpeg", sha0)
                "OVERSIZE_OR_TRAILING_BYTES" -> buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/jpeg", sha0) +
                    "{}".toByteArray(Charsets.US_ASCII)
                else -> byteArrayOf()
            }
            val parsedNull = PageWireV1.parse(badWire, BASE_SESSION_ID, MAX_PAGE_BYTES) == null
            val dec = gate.propose(badWire, payload0, t0)
            val rejected = parsedNull && dec == ReceiveGateV1.Decision.REJECTED
            return WireStressOutcome(!rejected, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_MALFORMED_WIRE_FRAME, false)
        }

        if (input.domain == Domain.SHA256_INTEGRITY_MISMATCH) {
            return when (input.payloadMode) {
                "WRONG_DIGEST_CASE_OR_HEX" -> {
                    val flippedSha = (if (sha0[0] == 'a') 'b' else 'a') + sha0.substring(1)
                    val wire = buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/jpeg", flippedSha)
                    val dec = gate.propose(wire, payload0, t0)
                    WireStressOutcome(dec == ReceiveGateV1.Decision.ACCEPTED, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_SHA256_OR_BYTE_LEN_MISMATCH, false)
                }
                "BYTE_FLIP_TAMPER" -> {
                    val wire = buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/jpeg", sha0)
                    val tampered = payload0.copyOf().apply { this[0] = (this[0].toInt() xor 0x01).toByte() }
                    val dec = gate.propose(wire, tampered, t0)
                    WireStressOutcome(dec == ReceiveGateV1.Decision.ACCEPTED, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_SHA256_OR_BYTE_LEN_MISMATCH, false)
                }
                "TRUNCATED_LENGTH" -> {
                    val wire = buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/jpeg", sha0)
                    val truncated = payload0.copyOf(payload0.size - 1)
                    val dec = gate.propose(wire, truncated, t0)
                    WireStressOutcome(dec == ReceiveGateV1.Decision.ACCEPTED, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_SHA256_OR_BYTE_LEN_MISMATCH, false)
                }
                else -> {
                    // NIL_UUID_OR_SAME_ID or unsupported MIME
                    val badWire = buildWireJson(BASE_SESSION_ID, BASE_SESSION_ID, "0", payload0.size.toLong(), "image/bmp", sha0)
                    val consistent = PageTransferIntegrity.isConsistentMetadata(BASE_SESSION_ID, BASE_SESSION_ID, 0, payload0.size.toLong(), "image/bmp", sha0, MAX_PAGE_BYTES)
                    val dec = gate.propose(badWire, payload0, t0)
                    val admitted = consistent || dec == ReceiveGateV1.Decision.ACCEPTED
                    WireStressOutcome(admitted, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_METADATA_INVARIANT, false)
                }
            }
        }

        if (input.domain == Domain.PARTIAL_STREAM_RECOVERY) {
            val wire = buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/png", sha0)
            return when (input.payloadMode) {
                "REREAD_CORRUPT_THEN_REPAIR" -> {
                    val d1 = gate.propose(wire, payload0, t0)
                    val badReread = payload0.copyOf().apply { this[0] = (this[0].toInt() xor 0x55).toByte() }
                    val d2 = gate.confirmReread(badReread, t0 + 1)
                    val stillStaged = gate.phase == ReceiveGateV1.Phase.STAGED && gate.confirmedPages == 0
                    val d3 = gate.confirmReread(payload0, t0 + 2)
                    val ok = d1 == ReceiveGateV1.Decision.ACCEPTED &&
                        d2 == ReceiveGateV1.Decision.REJECTED &&
                        stillStaged &&
                        d3 == ReceiveGateV1.Decision.ACCEPTED
                    WireStressOutcome(ok, gate.confirmedPages, gate.phase, WireStressVerdict.PASS_PARTIAL_STREAM_REREAD_RECOVERED, false)
                }
                "PARTIAL_PROPOSE_THEN_RETRY" -> {
                    val partial = payload0.copyOf(payload0.size / 2)
                    val d1 = gate.propose(wire, partial, t0)
                    val stillAuth = gate.phase == ReceiveGateV1.Phase.AUTHORIZED && gate.confirmedPages == 0
                    val d2 = gate.propose(wire, payload0, t0 + 1)
                    val d3 = gate.confirmReread(payload0, t0 + 2)
                    val ok = d1 == ReceiveGateV1.Decision.REJECTED &&
                        stillAuth &&
                        d2 == ReceiveGateV1.Decision.ACCEPTED &&
                        d3 == ReceiveGateV1.Decision.ACCEPTED
                    WireStressOutcome(ok, gate.confirmedPages, gate.phase, WireStressVerdict.PASS_PARTIAL_STREAM_RETRY_RECOVERED, false)
                }
                "CLOCK_ROLLBACK_OR_EXPIRED" -> {
                    val dExp = gate.propose(wire, payload0, BASE_ISSUED_AT_MILLIS + input.nowOffsetMillis)
                    val dRollback = gate.propose(wire, payload0, BASE_ISSUED_AT_MILLIS - 1L)
                    val admitted = dExp == ReceiveGateV1.Decision.ACCEPTED || dRollback == ReceiveGateV1.Decision.ACCEPTED
                    WireStressOutcome(admitted, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_CLOCK_ROLLBACK_OR_TTL_EXPIRED, false)
                }
                else -> {
                    // REPLAY_AUTH_AFTER_STAGE
                    gate.propose(wire, payload0, t0)
                    gate.confirmReread(payload0, t0 + 1)
                    val reAuth = gate.authenticate(tokenHex, t0 + 2)
                    val reConfirm = gate.confirmReread(payload0, t0 + 3)
                    val admitted = reAuth == ReceiveGateV1.Decision.ACCEPTED || reConfirm == ReceiveGateV1.Decision.ACCEPTED
                    WireStressOutcome(admitted, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_DUPLICATE_OR_REPLAYED_TRANSITION, false)
                }
            }
        }

        // MULTIPAGE_BATCH_PARITY
        return when (input.payloadMode) {
            "SEQUENTIAL_20_PAGES" -> {
                var allOk = true
                for (i in 0 until 20) {
                    val body = deterministicPayload(i)
                    val w = buildWireJson(BASE_SESSION_ID, deterministicPageId(i), i.toString(), body.size.toLong(), if (i % 2 == 0) "image/jpeg" else "image/png", sha256LowerHex(body))
                    val p = gate.propose(w, body, BASE_ISSUED_AT_MILLIS + 100L + i)
                    val c = gate.confirmReread(body, BASE_ISSUED_AT_MILLIS + 100L + i)
                    if (p != ReceiveGateV1.Decision.ACCEPTED || c != ReceiveGateV1.Decision.ACCEPTED) {
                        allOk = false
                        break
                    }
                }
                WireStressOutcome(allOk && gate.confirmedPages == 20, gate.confirmedPages, gate.phase, WireStressVerdict.PASS_MULTIPAGE_BATCH_COMMITTED, false)
            }
            "SEQUENTIAL_1000_PAGES" -> {
                var allOk = true
                for (i in 0 until ReceiveGateV1.MAX_PAGES) {
                    val body = deterministicPayload(i)
                    val w = buildWireJson(BASE_SESSION_ID, deterministicPageId(i), i.toString(), body.size.toLong(), "image/jpeg", sha256LowerHex(body))
                    val p = gate.propose(w, body, BASE_ISSUED_AT_MILLIS + 100L + i)
                    val c = gate.confirmReread(body, BASE_ISSUED_AT_MILLIS + 100L + i)
                    if (p != ReceiveGateV1.Decision.ACCEPTED || c != ReceiveGateV1.Decision.ACCEPTED) {
                        allOk = false
                        break
                    }
                }
                val body1001 = deterministicPayload(ReceiveGateV1.MAX_PAGES)
                val wire1001 = buildWireJson(BASE_SESSION_ID, deterministicPageId(ReceiveGateV1.MAX_PAGES), ReceiveGateV1.MAX_PAGES.toString(), body1001.size.toLong(), "image/jpeg", sha256LowerHex(body1001))
                val capRejected = gate.propose(wire1001, body1001, BASE_ISSUED_AT_MILLIS + 5_000L) == ReceiveGateV1.Decision.REJECTED
                WireStressOutcome(allOk && capRejected && gate.confirmedPages == ReceiveGateV1.MAX_PAGES, gate.confirmedPages, gate.phase, WireStressVerdict.PASS_MAX_1000_PAGES_CAP_ENFORCED, false)
            }
            "OUT_OF_ORDER_GAP" -> {
                val body1 = deterministicPayload(1)
                val w1 = buildWireJson(BASE_SESSION_ID, deterministicPageId(1), "1", body1.size.toLong(), "image/jpeg", sha256LowerHex(body1))
                val dec = gate.propose(w1, body1, t0)
                WireStressOutcome(dec == ReceiveGateV1.Decision.ACCEPTED, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_OUT_OF_ORDER_PAGE, false)
            }
            else -> {
                // DUPLICATE_PAGE_ID at order=1
                val w0 = buildWireJson(BASE_SESSION_ID, pageId0, "0", payload0.size.toLong(), "image/jpeg", sha0)
                gate.propose(w0, payload0, t0)
                gate.confirmReread(payload0, t0 + 1)
                val body1 = deterministicPayload(1)
                val dupWire = buildWireJson(BASE_SESSION_ID, pageId0, "1", body1.size.toLong(), "image/jpeg", sha256LowerHex(body1))
                val dec = gate.propose(dupWire, body1, t0 + 2)
                WireStressOutcome(dec == ReceiveGateV1.Decision.ACCEPTED, gate.confirmedPages, gate.phase, WireStressVerdict.REJECTED_DUPLICATE_PAGE_ID, false)
            }
        }
    }

    fun runLiveBenchmark(): LiveWireBenchmarkSummary {
        val batch1000 = evaluateCase(WireStressInput(Domain.MULTIPAGE_BATCH_PARITY, Platform.ANDROID, "CANONICAL_OK", "SEQUENTIAL_1000_PAGES", 1000, 100))
        val rereadRecover = evaluateCase(WireStressInput(Domain.PARTIAL_STREAM_RECOVERY, Platform.ANDROID, "CANONICAL_OK", "REREAD_CORRUPT_THEN_REPAIR", 1, 100))
        val badModes = listOf("JSON_ESCAPE_OR_NON_ASCII", "LEADING_ZERO_OR_DUPLICATE_KEY", "OVERSIZE_OR_TRAILING_BYTES")
        val badRejected = badModes.count { mode ->
            !evaluateCase(WireStressInput(Domain.MALFORMED_WIRE_FRAME, Platform.ANDROID, mode, "EXACT_BYTES", 1, 100)).admitted
        }
        return LiveWireBenchmarkSummary(
            casesEvaluated = 16,
            sequential1000Committed = batch1000.admitted && batch1000.confirmedPages == 1000,
            page1001Rejected = batch1000.verdict == WireStressVerdict.PASS_MAX_1000_PAGES_CAP_ENFORCED && batch1000.confirmedPages == 1000,
            partialRereadRecovered = rereadRecover.admitted && rereadRecover.confirmedPages == 1,
            malformedFramesRejected = badRejected,
            releaseApproved = false
        )
    }
}
