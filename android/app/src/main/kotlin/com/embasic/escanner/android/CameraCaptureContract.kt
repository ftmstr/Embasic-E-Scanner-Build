package com.embasic.escanner.android

import java.io.IOException

/**
 * Clean-room, zero-dependency CameraX capture admission contract (AND-01).
 * Enforces canonical format, magic-header, rotation, pixel-budget, and byte-size
 * bounds before any captured buffer enters the private stage or originals store.
 */
object CameraCaptureContract {
    const val MAX_DIMENSION_PX: Int = 8_000
    const val MAX_PIXELS: Long = 24_000_000L
    const val MAX_CAPTURE_BYTES: Int = 32 * 1024 * 1024

    enum class CaptureFormat(val extension: String, val mimeType: String) {
        JPEG("jpg", "image/jpeg"),
        PNG("png", "image/png");

        companion object {
            fun parse(wire: String?): CaptureFormat? = when (wire?.trim()?.uppercase()) {
                "JPEG", "JPG" -> JPEG
                "PNG" -> PNG
                else -> null
            }
        }
    }

    enum class CaptureFlashMode {
        OFF,
        AUTO,
        TORCH;

        companion object {
            fun parse(wire: String?): CaptureFlashMode? = when (wire?.trim()?.uppercase()) {
                "OFF" -> OFF
                "AUTO" -> AUTO
                "TORCH", "ON" -> TORCH
                else -> null
            }
        }
    }

    data class CaptureRequestSpec(
        val captureNonce: String,
        val targetFormat: CaptureFormat = CaptureFormat.JPEG,
        val flashMode: CaptureFlashMode = CaptureFlashMode.AUTO,
        val requestedRotationDegrees: Int = 0,
        val preferDocumentEdgeSnap: Boolean = true
    )

    data class AdmittedCapture(
        val captureNonce: String,
        val format: CaptureFormat,
        val flashMode: CaptureFlashMode,
        val widthPx: Int,
        val heightPx: Int,
        val byteCount: Int,
        val rotationDegrees: Int
    )

    fun isAllowedRotation(degrees: Int): Boolean =
        degrees == 0 || degrees == 90 || degrees == 180 || degrees == 270

    fun isValidNonce(nonce: String): Boolean {
        val trimmed = nonce.trim()
        if (trimmed.isEmpty() || trimmed.length > 64) return false
        return trimmed.all { it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '-' || it == '_' }
    }

    fun hasValidMagicHeader(bytes: ByteArray, format: CaptureFormat): Boolean = when (format) {
        CaptureFormat.JPEG ->
            bytes.size >= 3 &&
                (bytes[0].toInt() and 0xFF) == 0xFF &&
                (bytes[1].toInt() and 0xFF) == 0xD8 &&
                (bytes[2].toInt() and 0xFF) == 0xFF
        CaptureFormat.PNG ->
            bytes.size >= 8 &&
                (bytes[0].toInt() and 0xFF) == 0x89 &&
                (bytes[1].toInt() and 0xFF) == 0x50 &&
                (bytes[2].toInt() and 0xFF) == 0x4E &&
                (bytes[3].toInt() and 0xFF) == 0x47 &&
                (bytes[4].toInt() and 0xFF) == 0x0D &&
                (bytes[5].toInt() and 0xFF) == 0x0A &&
                (bytes[6].toInt() and 0xFF) == 0x1A &&
                (bytes[7].toInt() and 0xFF) == 0x0A
    }

    fun admitMetadataAndHeader(
        spec: CaptureRequestSpec,
        headerBytes: ByteArray,
        declaredByteCount: Int,
        widthPx: Int,
        heightPx: Int
    ): AdmittedCapture {
        if (!isValidNonce(spec.captureNonce)) {
            throw IOException("Geçersiz capture nonce")
        }
        if (!isAllowedRotation(spec.requestedRotationDegrees)) {
            throw IOException("Desteklenmeyen yakalama yönü: ${spec.requestedRotationDegrees}")
        }
        if (widthPx <= 0 || heightPx <= 0 || widthPx > MAX_DIMENSION_PX || heightPx > MAX_DIMENSION_PX) {
            throw IOException("Yakalama boyutları sınır dışı: ${widthPx}x${heightPx}")
        }
        val pixels = widthPx.toLong() * heightPx.toLong()
        if (pixels <= 0L || pixels > MAX_PIXELS) {
            throw IOException("Yakalama piksel bütçesi aşıldı: $pixels")
        }
        if (declaredByteCount <= 0 || declaredByteCount > MAX_CAPTURE_BYTES) {
            throw IOException("Yakalama bayt boyutu sınır dışı: $declaredByteCount")
        }
        if (!hasValidMagicHeader(headerBytes, spec.targetFormat)) {
            throw IOException("Beklenen format başlığı doğrulanamadı: ${spec.targetFormat}")
        }
        return AdmittedCapture(
            captureNonce = spec.captureNonce.trim(),
            format = spec.targetFormat,
            flashMode = spec.flashMode,
            widthPx = widthPx,
            heightPx = heightPx,
            byteCount = declaredByteCount,
            rotationDegrees = spec.requestedRotationDegrees
        )
    }

    fun admitCapturedPayload(
        spec: CaptureRequestSpec,
        payload: ByteArray,
        widthPx: Int,
        heightPx: Int
    ): AdmittedCapture = admitMetadataAndHeader(spec, payload, payload.size, widthPx, heightPx)
}
