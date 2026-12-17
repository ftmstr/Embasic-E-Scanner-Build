package com.embasic.escanner.android

import android.graphics.Bitmap
import java.io.IOException

internal object PageFilterPipeline {
    fun apply(source: Bitmap, mode: PageFilterRecipe.Mode): Bitmap {
        val w = source.width
        val h = source.height
        if (w <= 0 || h <= 0) throw IOException("Geçersiz bitmap boyutu")
        if (mode == PageFilterRecipe.Mode.ORIGINAL) {
            return source.copy(Bitmap.Config.ARGB_8888, false)
        }
        val required = w.toLong() * h * 8L + 16L * 1024L * 1024L
        val runtime = Runtime.getRuntime()
        val free = runtime.maxMemory() - (runtime.totalMemory() - runtime.freeMemory())
        if (required > free) throw IOException("Filtre bellek sınırı aşıldı")

        val argbSource = if (source.config == Bitmap.Config.ARGB_8888) {
            source
        } else {
            source.copy(Bitmap.Config.ARGB_8888, false)
        }
        try {
            val pixels = IntArray(w * h)
            argbSource.getPixels(pixels, 0, w, 0, 0, w, h)
            val rgba = ByteArray(w * h * 4)
            var idx = 0
            for (p in pixels) {
                rgba[idx] = ((p ushr 16) and 0xFF).toByte()
                rgba[idx + 1] = ((p ushr 8) and 0xFF).toByte()
                rgba[idx + 2] = (p and 0xFF).toByte()
                rgba[idx + 3] = ((p ushr 24) and 0xFF).toByte()
                idx += 4
            }
            val filtered = PageFilterRecipe.applyRgba(rgba, w, h, mode)
            val outPixels = IntArray(w * h)
            var pIdx = 0
            var bIdx = 0
            while (pIdx < outPixels.size) {
                val r = filtered[bIdx].toInt() and 0xFF
                val g = filtered[bIdx + 1].toInt() and 0xFF
                val b = filtered[bIdx + 2].toInt() and 0xFF
                val a = filtered[bIdx + 3].toInt() and 0xFF
                outPixels[pIdx] = (a shl 24) or (r shl 16) or (g shl 8) or b
                pIdx++
                bIdx += 4
            }
            return Bitmap.createBitmap(outPixels, w, h, Bitmap.Config.ARGB_8888)
        } finally {
            if (argbSource !== source) argbSource.recycle()
        }
    }
}
