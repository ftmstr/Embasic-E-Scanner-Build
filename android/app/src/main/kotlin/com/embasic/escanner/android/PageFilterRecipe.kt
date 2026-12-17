package com.embasic.escanner.android

import java.io.IOException

/**
 * Immutable-source deterministic enhancement filter recipe shared across Android
 * and Windows. Original imported files and pixels are never modified in place.
 */
internal object PageFilterRecipe {
    enum class Mode(val wireName: String, val turkishLabel: String) {
        ORIGINAL("ORIGINAL", "Orijinal"),
        COLOR("COLOR", "Renkli"),
        GRAY("GRAY", "Gri"),
        BW("BW", "Siyah-Beyaz"),
        DOCUMENT("DOCUMENT", "Belge"),
        RECEIPT("RECEIPT", "Fiş"),
        WHITEBOARD("WHITEBOARD", "Beyaz Tahta")
    }

    private const val MAX_EDGE = 8000
    private const val MAX_PIXELS = 24_000_000L

    fun parse(field: String?): Mode? {
        if (field == null) return Mode.ORIGINAL
        val normalized = field.trim().uppercase()
        return Mode.entries.firstOrNull { it.wireName == normalized }
    }

    private fun clampByte(value: Int): Int =
        if (value < 0) 0 else if (value > 255) 255 else value

    fun applyRgba(rgba: ByteArray, width: Int, height: Int, mode: Mode): ByteArray {
        if (width <= 0 || height <= 0 || width > MAX_EDGE || height > MAX_EDGE ||
            width.toLong() * height > MAX_PIXELS
        ) {
            throw IOException("Filtre geometri sınırları geçersiz")
        }
        val expectedLength = width.toLong() * height * 4L
        if (rgba.size.toLong() != expectedLength) {
            throw IOException("Eksik veya bozuk RGBA piksel arabelleği")
        }
        if (mode == Mode.ORIGINAL) return rgba.copyOf()

        val out = ByteArray(rgba.size)
        var i = 0
        while (i < rgba.size) {
            val r = rgba[i].toInt() and 0xFF
            val g = rgba[i + 1].toInt() and 0xFF
            val b = rgba[i + 2].toInt() and 0xFF
            val a = rgba[i + 3]
            val l = (77 * r + 150 * g + 29 * b + 128) shr 8

            when (mode) {
                Mode.ORIGINAL -> {
                    out[i] = r.toByte()
                    out[i + 1] = g.toByte()
                    out[i + 2] = b.toByte()
                }
                Mode.COLOR -> {
                    val r1 = l + ((r - l) * 120) / 100
                    val g1 = l + ((g - l) * 120) / 100
                    val b1 = l + ((b - l) * 120) / 100
                    out[i] = clampByte(((r1 - 128) * 115) / 100 + 134).toByte()
                    out[i + 1] = clampByte(((g1 - 128) * 115) / 100 + 134).toByte()
                    out[i + 2] = clampByte(((b1 - 128) * 115) / 100 + 134).toByte()
                }
                Mode.GRAY -> {
                    val gl = clampByte(((l - 128) * 115) / 100 + 132).toByte()
                    out[i] = gl
                    out[i + 1] = gl
                    out[i + 2] = gl
                }
                Mode.BW -> {
                    val bw = (if (l < 145) 0 else 255).toByte()
                    out[i] = bw
                    out[i + 1] = bw
                    out[i + 2] = bw
                }
                Mode.DOCUMENT -> {
                    if (l >= 188) {
                        out[i] = 0xFF.toByte()
                        out[i + 1] = 0xFF.toByte()
                        out[i + 2] = 0xFF.toByte()
                    } else {
                        out[i] = clampByte(((r - 128) * 145) / 100 + 136).toByte()
                        out[i + 1] = clampByte(((g - 128) * 145) / 100 + 136).toByte()
                        out[i + 2] = clampByte(((b - 128) * 145) / 100 + 136).toByte()
                    }
                }
                Mode.RECEIPT -> {
                    if (l >= 176) {
                        out[i] = 0xFF.toByte()
                        out[i + 1] = 0xFF.toByte()
                        out[i + 2] = 0xFF.toByte()
                    } else {
                        val v = clampByte(((l - 128) * 175) / 100 + 112).toByte()
                        out[i] = v
                        out[i + 1] = v
                        out[i + 2] = v
                    }
                }
                Mode.WHITEBOARD -> {
                    val maxCh = maxOf(r, maxOf(g, b))
                    val minCh = minOf(r, minOf(g, b))
                    val chroma = maxCh - minCh
                    if (l >= 165 && chroma < 28) {
                        out[i] = 0xFF.toByte()
                        out[i + 1] = 0xFF.toByte()
                        out[i + 2] = 0xFF.toByte()
                    } else {
                        out[i] = clampByte(l + ((r - l) * 150) / 100 + 12).toByte()
                        out[i + 1] = clampByte(l + ((g - l) * 150) / 100 + 12).toByte()
                        out[i + 2] = clampByte(l + ((b - l) * 150) / 100 + 12).toByte()
                    }
                }
            }
            out[i + 3] = a
            i += 4
        }
        return out
    }
}
