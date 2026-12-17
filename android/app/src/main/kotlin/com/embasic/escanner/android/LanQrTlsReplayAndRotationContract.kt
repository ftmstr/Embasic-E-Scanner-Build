package com.embasic.escanner.android

import java.util.UUID
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

/**
 * Clean-room cross-platform security stress contract for NET-02 & NET-03:
 * - Concurrent multi-threaded QR pairing race (single winner, atomic nonce burn)
 * - Pre-nonce MITM pin mismatch isolation (attacker does NOT burn victim's nonce)
 * - Nonce replay & burned-nonce re-registration blocking
 * - SPKI pin survival across certificate renewal vs fail-closed key/DER rotation rejection
 * - Wildcard SAN & validity-window fail-closed guards
 *
 * Fail-closed: software simulation never substitutes for physical LAN Wi-Fi QA (releaseApproved=false).
 */
internal object LanQrTlsReplayAndRotationContract {

    const val BASE_ISSUED_AT_MILLIS = 100_000L
    const val BASE_TTL_MILLIS = 120_000L
    const val DEFAULT_HOST_PORT = "192.168.1.42:8443"
    const val DEFAULT_HOST = "192.168.1.42"

    enum class ReplayRotationDomain {
        CONCURRENT_SESSION_RACE,
        NONCE_REPLAY_GUARD,
        CERT_ROTATION_PINNING
    }

    enum class ReplayRotationPlatform {
        ANDROID,
        WINDOWS
    }

    enum class CertRotationMode {
        NONE,
        RENEW_SAME_SPKI_NEW_DER,
        ROTATE_NEW_KEY_SPKI,
        DER_LEAF_PIN_BROKEN
    }

    enum class SanMatchMode {
        EXACT_HOST,
        WILDCARD_SAN,
        WRONG_HOST
    }

    enum class ReplayRotationVerdict {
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

    data class ScenarioInput(
        val domain: ReplayRotationDomain,
        val platform: ReplayRotationPlatform,
        val workerThreads: Int,
        val nowOffsetMillis: Long,
        val mitmBeforePeer: Boolean,
        val replayAfterSuccess: Boolean,
        val reregisterUsedNonce: Boolean,
        val certRotationMode: CertRotationMode,
        val sanMatchMode: SanMatchMode,
        val certValidityOk: Boolean
    )

    data class ScenarioOutcome(
        val accepted: Boolean,
        val nonceBurned: Boolean,
        val winnersObserved: Int,
        val verdict: ReplayRotationVerdict,
        val releaseApproved: Boolean
    )

    fun evaluateScenario(input: ScenarioInput): ScenarioOutcome {
        require(input.workerThreads >= 1) { "workerThreads must be positive" }

        val spkiV1 = TlsFingerprintPinVerifier.sha256LowerHex("embasic-spki-v1".toByteArray())
        val spkiV2 = TlsFingerprintPinVerifier.sha256LowerHex("embasic-spki-v2-rotated".toByteArray())
        val derV1 = TlsFingerprintPinVerifier.sha256LowerHex("embasic-der-v1".toByteArray())
        val derV2 = TlsFingerprintPinVerifier.sha256LowerHex("embasic-der-v2-renewed".toByteArray())
        val mitmSpki = TlsFingerprintPinVerifier.sha256LowerHex("attacker-mitm-spki".toByteArray())

        val expectedPin = if (input.certRotationMode == CertRotationMode.DER_LEAF_PIN_BROKEN) {
            derV1
        } else {
            spkiV1
        }

        val issued = checkNotNull(
            QrPairingSession.issue(
                hostPort = DEFAULT_HOST_PORT,
                certFingerprintSha256 = expectedPin,
                issuedAtMillis = BASE_ISSUED_AT_MILLIS,
                ttlMillis = BASE_TTL_MILLIS
            )
        )
        val coordinator = QrPairingCoordinator()
        val gate = checkNotNull(coordinator.register(issued.session))
        val nowMillis = BASE_ISSUED_AT_MILLIS + input.nowOffsetMillis

        val sanHosts = when (input.sanMatchMode) {
            SanMatchMode.EXACT_HOST -> listOf(DEFAULT_HOST)
            SanMatchMode.WILDCARD_SAN -> listOf("*.168.1.42")
            SanMatchMode.WRONG_HOST -> listOf("192.168.1.99")
        }
        val notBefore = 1_000L
        val notAfter = if (input.certValidityOk) 500_000L else 50_000L

        val presented = when (input.certRotationMode) {
            CertRotationMode.NONE -> TlsFingerprintPinVerifier.PresentedCertificate(
                spkiSha256 = spkiV1,
                derSha256 = derV1,
                sanHosts = sanHosts,
                notBeforeMillis = notBefore,
                notAfterMillis = notAfter
            )
            CertRotationMode.RENEW_SAME_SPKI_NEW_DER -> TlsFingerprintPinVerifier.PresentedCertificate(
                spkiSha256 = spkiV1,
                derSha256 = derV2,
                sanHosts = sanHosts,
                notBeforeMillis = notBefore,
                notAfterMillis = notAfter
            )
            CertRotationMode.ROTATE_NEW_KEY_SPKI -> TlsFingerprintPinVerifier.PresentedCertificate(
                spkiSha256 = spkiV2,
                derSha256 = derV2,
                sanHosts = sanHosts,
                notBeforeMillis = notBefore,
                notAfterMillis = notAfter
            )
            CertRotationMode.DER_LEAF_PIN_BROKEN -> TlsFingerprintPinVerifier.PresentedCertificate(
                spkiSha256 = null,
                derSha256 = derV2,
                sanHosts = sanHosts,
                notBeforeMillis = notBefore,
                notAfterMillis = notAfter
            )
        }

        // 1. Certificate validity, SAN & pin checks must reject BEFORE touching the session nonce
        if (!input.certValidityOk) {
            val res = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(!res.authorized && res.pinDecision == TlsFingerprintPinVerifier.PinDecision.REJECTED_CERT_EXPIRED)
            check(res.consumeDecision == null && gate.phase == ReceiveGateV1.Phase.PENDING)
            return ScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_CERT_VALIDITY_WINDOW, false)
        }
        if (input.sanMatchMode != SanMatchMode.EXACT_HOST) {
            val res = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(!res.authorized && res.pinDecision == TlsFingerprintPinVerifier.PinDecision.REJECTED_HOST_MISMATCH)
            check(res.consumeDecision == null && gate.phase == ReceiveGateV1.Phase.PENDING)
            return ScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_WILDCARD_OR_HOST_MISMATCH, false)
        }
        if (input.certRotationMode == CertRotationMode.ROTATE_NEW_KEY_SPKI) {
            val res = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(!res.authorized && res.pinDecision == TlsFingerprintPinVerifier.PinDecision.REJECTED_PIN_MISMATCH)
            check(res.consumeDecision == null && gate.phase == ReceiveGateV1.Phase.PENDING)
            return ScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_UNPINNED_KEY_ROTATION, false)
        }
        if (input.certRotationMode == CertRotationMode.DER_LEAF_PIN_BROKEN) {
            val res = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(!res.authorized && res.pinDecision == TlsFingerprintPinVerifier.PinDecision.REJECTED_PIN_MISMATCH)
            check(res.consumeDecision == null && gate.phase == ReceiveGateV1.Phase.PENDING)
            return ScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_DER_PIN_BROKEN_ON_ROTATION, false)
        }

        // 2. Clock rollback / TTL expiry check
        if (input.nowOffsetMillis < 0L || input.nowOffsetMillis >= BASE_TTL_MILLIS) {
            val res = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(!res.authorized && res.consumeDecision == QrPairingCoordinator.ConsumeDecision.REJECTED_EXPIRED)
            return ScenarioOutcome(false, false, 0, ReplayRotationVerdict.REJECTED_TTL_OR_CLOCK_ROLLBACK, false)
        }

        // 3. Burned nonce re-registration attempt
        if (input.reregisterUsedNonce) {
            val first = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(first.authorized)
            val cloned = issued.session.copy(sessionId = UUID.randomUUID().toString().lowercase())
            val reregistered = coordinator.register(cloned)
            check(reregistered == null)
            return ScenarioOutcome(false, true, 1, ReplayRotationVerdict.REJECTED_NONCE_REUSE_REGISTRATION, false)
        }

        // 4. Replay after first valid authentication
        if (input.replayAfterSuccess) {
            val first = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(first.authorized)
            val replay = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis + 1L)
            check(!replay.authorized && replay.consumeDecision == QrPairingCoordinator.ConsumeDecision.REJECTED_REPLAY)
            return ScenarioOutcome(false, true, 1, ReplayRotationVerdict.REJECTED_NONCE_REPLAY_BURNED, false)
        }

        // 5. Optional MITM probe BEFORE legitimate peer (nonce must survive MITM rejection)
        if (input.mitmBeforePeer) {
            val mitmCert = TlsFingerprintPinVerifier.PresentedCertificate(
                spkiSha256 = mitmSpki,
                derSha256 = null,
                sanHosts = listOf(DEFAULT_HOST),
                notBeforeMillis = notBefore,
                notAfterMillis = notAfter
            )
            val mitmRes = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, mitmCert, nowMillis)
            check(!mitmRes.authorized && mitmRes.consumeDecision == null && gate.phase == ReceiveGateV1.Phase.PENDING)

            val realRes = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis + 1L)
            check(realRes.authorized && gate.phase == ReceiveGateV1.Phase.AUTHORIZED)
            return ScenarioOutcome(true, true, 1, ReplayRotationVerdict.PASS_MITM_BLOCKED_NONCE_PRESERVED, false)
        }

        // 6. Concurrent worker race vs SPKI cert renewal
        if (input.certRotationMode == CertRotationMode.RENEW_SAME_SPKI_NEW_DER) {
            val ok = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            check(ok.authorized && gate.phase == ReceiveGateV1.Phase.AUTHORIZED)
            return ScenarioOutcome(true, true, 1, ReplayRotationVerdict.PASS_SPKI_PIN_SURVIVES_CERT_RENEWAL, false)
        }

        val winners = AtomicInteger(0)
        if (input.workerThreads == 1) {
            val res = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
            if (res.authorized) winners.incrementAndGet()
        } else {
            val pool = Executors.newFixedThreadPool(input.workerThreads)
            val start = CountDownLatch(1)
            val done = CountDownLatch(input.workerThreads)
            val replays = AtomicInteger(0)
            for (i in 0 until input.workerThreads) {
                pool.execute {
                    try {
                        start.await()
                        val res = TlsFingerprintPinVerifier.authorizePinnedSession(coordinator, issued.qrPayloadUri, presented, nowMillis)
                        if (res.authorized) {
                            winners.incrementAndGet()
                        } else if (res.consumeDecision == QrPairingCoordinator.ConsumeDecision.REJECTED_REPLAY) {
                            replays.incrementAndGet()
                        }
                    } finally {
                        done.countDown()
                    }
                }
            }
            start.countDown()
            done.await()
            pool.shutdown()
            check(winners.get() == 1 && replays.get() == input.workerThreads - 1)
        }

        return ScenarioOutcome(
            accepted = true,
            nonceBurned = true,
            winnersObserved = winners.get(),
            verdict = ReplayRotationVerdict.PASS_SINGLE_WINNER_RACE,
            releaseApproved = false
        )
    }
}
