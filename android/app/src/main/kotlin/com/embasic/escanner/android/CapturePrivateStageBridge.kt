package com.embasic.escanner.android

import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.nio.file.Files
import java.nio.file.LinkOption
import java.nio.file.StandardOpenOption
import java.security.MessageDigest
import java.util.UUID

/**
 * Bridges CameraCaptureContract admission with PrivateImageStageCache so captured
 * payloads are staged, fsynced, SHA-256 verified, and copied to immutable private
 * originals without leaking temp files or following symlinks.
 */
object CapturePrivateStageBridge {
    data class CaptureAssetReceipt(
        val pageId: String,
        val captureNonce: String,
        val format: CameraCaptureContract.CaptureFormat,
        val originalFile: File,
        val sha256Hex: String,
        val widthPx: Int,
        val heightPx: Int,
        val byteCount: Int,
        val rotationDegrees: Int
    )

    fun commitCapturedBytes(
        cacheDir: File,
        originalsDir: File,
        spec: CameraCaptureContract.CaptureRequestSpec,
        payload: ByteArray,
        widthPx: Int,
        heightPx: Int
    ): CaptureAssetReceipt {
        val admitted = CameraCaptureContract.admitCapturedPayload(spec, payload, widthPx, heightPx)

        val originalsPath = originalsDir.toPath()
        if (Files.exists(originalsPath, LinkOption.NOFOLLOW_LINKS)) {
            if (!Files.isDirectory(originalsPath, LinkOption.NOFOLLOW_LINKS)) {
                throw IOException("Özel originals klasörü güvenli değil")
            }
        } else {
            val parent = originalsPath.parent
            if (parent != null && Files.exists(parent, LinkOption.NOFOLLOW_LINKS) &&
                !Files.isDirectory(parent, LinkOption.NOFOLLOW_LINKS)
            ) {
                throw IOException("Özel originals üst dizini güvenli değil")
            }
            if (!originalsDir.mkdirs() && !Files.isDirectory(originalsPath, LinkOption.NOFOLLOW_LINKS)) {
                throw IOException("Özel originals klasörü oluşturulamadı")
            }
        }

        val stageFile = PrivateImageStageCache.create(cacheDir)
        var destFile: File? = null
        try {
            FileOutputStream(stageFile).use { fos ->
                fos.write(payload)
                fos.flush()
                fos.fd.sync()
            }
            val stageSha = sha256Hex(Files.readAllBytes(stageFile.toPath()))
            if (!ScanContract.isCanonicalSha256Hex(stageSha)) {
                throw IOException("Stage SHA-256 kanonik değil")
            }

            val pageId = UUID.randomUUID().toString()
            val target = File(originalsDir, "$pageId.${admitted.format.extension}")
            val targetPath = target.toPath()
            destFile = target

            Files.newOutputStream(
                targetPath,
                StandardOpenOption.CREATE_NEW,
                StandardOpenOption.WRITE
            ).use { out ->
                Files.copy(stageFile.toPath(), out)
                out.flush()
            }

            if (!Files.isRegularFile(targetPath, LinkOption.NOFOLLOW_LINKS)) {
                throw IOException("Kaydedilen orijinal dosya düzenli dosya değil")
            }
            val committedBytes = Files.readAllBytes(targetPath)
            val committedSha = sha256Hex(committedBytes)
            if (committedBytes.size != payload.size || committedSha != stageSha) {
                throw IOException("Stage -> original SHA-256 doğrulaması başarısız")
            }

            destFile = null
            return CaptureAssetReceipt(
                pageId = pageId,
                captureNonce = admitted.captureNonce,
                format = admitted.format,
                originalFile = target,
                sha256Hex = committedSha,
                widthPx = admitted.widthPx,
                heightPx = admitted.heightPx,
                byteCount = admitted.byteCount,
                rotationDegrees = admitted.rotationDegrees
            )
        } catch (t: Throwable) {
            destFile?.let {
                try {
                    Files.deleteIfExists(it.toPath())
                } catch (_: Throwable) {
                }
            }
            if (t is IOException) throw t
            throw IOException("Yakalama commit hatası: ${t.message}", t)
        } finally {
            PrivateImageStageCache.finish(cacheDir, stageFile)
        }
    }

    private fun sha256Hex(bytes: ByteArray): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
        val sb = StringBuilder(digest.size * 2)
        for (b in digest) {
            val v = b.toInt() and 0xFF
            sb.append(Character.forDigit(v ushr 4, 16))
            sb.append(Character.forDigit(v and 0x0F, 16))
        }
        return sb.toString()
    }
}
