package com.embasic.escanner.android

import android.app.Activity
import android.app.Instrumentation
import android.graphics.Color
import android.graphics.Paint
import android.graphics.pdf.PdfDocument
import android.net.Uri
import android.os.Bundle
import android.os.ParcelFileDescriptor
import java.io.File
import java.io.FileOutputStream

/**
 * Native Android smoke without additional test libraries.
 * File URI resolver transport only: system SAF picker and DocumentsProvider remain separate gates.
 */
class NativePdfSmokeRunner : Instrumentation() {
    private var inventoryAccessibility = false

    override fun onCreate(arguments: Bundle?) {
        super.onCreate(arguments)
        inventoryAccessibility = arguments?.getString("inventory_a11y") == "true"
        start()
    }

    override fun onStart() {
        if (inventoryAccessibility) {
            val result = Bundle()
            try {
                InventoryAccessibilitySmoke(this).run()
                result.putString("stream", "\nINVENTORY_A11Y_SMOKE PASS input_focus=refresh live_region=polite\n")
                finish(Activity.RESULT_OK, result)
            } catch (error: Throwable) {
                result.putString("stream", "\nINVENTORY_A11Y_SMOKE FAIL ${error.stackTraceToString()}\n")
                finish(Activity.RESULT_CANCELED, result)
            }
            return
        }
        val result = Bundle()
        try {
            runSmoke()
            result.putString("stream", "\nNATIVE_PDF_SMOKE PASS counts=1,20,100 transport=file-uri\n")
            finish(Activity.RESULT_OK, result)
        } catch (error: Throwable) {
            result.putString("stream", "\nNATIVE_PDF_SMOKE FAIL ${error.stackTraceToString()}\n")
            finish(Activity.RESULT_CANCELED, result)
        }
    }

    private fun createPdf(target: File, order: List<Int>) {
        val pdf = PdfDocument()
        try {
            for ((index, identity) in order.withIndex()) {
                val page = pdf.startPage(PdfDocument.PageInfo.Builder(595, 842, index + 1).create())
                page.canvas.drawColor(Color.WHITE)
                val paint = Paint().apply { color = Color.BLACK }
                val left = 20f + identity * 4f
                page.canvas.drawRect(left, 120f, left + 80f, 240f, paint)
                pdf.finishPage(page)
            }
            FileOutputStream(target).use { pdf.writeTo(it); it.fd.sync() }
        } finally {
            pdf.close()
        }
    }

    private fun raster(file: File, count: Int) = PdfRasterGate.verify(
        ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY), count
    )

    private fun runSmoke() {
        val directory = java.nio.file.Files.createTempDirectory(targetContext.cacheDir.toPath(), "native-pdf-").toFile()
        try {
            val resolver = targetContext.contentResolver
            for (count in listOf(1, 20, 100)) {
                val staged = File(directory, "stage.pdf")
                val target = File(directory, "target.pdf")
                val reversed = File(directory, "reversed.pdf")
                val order = (0 until count).toList()
                createPdf(staged, order)
                val expected = raster(staged, count)
                target.writeBytes(ByteArray((staged.length() + 100).toInt()))
                val uri = Uri.fromFile(target)
                val receipt = VerifiedSafPdfTransfer.copyAndVerify(staged,
                    { resolver.openOutputStream(uri, "wt") },
                    { resolver.openInputStream(uri) })
                check(receipt.bytes == staged.length())
                check(target.length() == staged.length())
                check(staged.readBytes().contentEquals(target.readBytes()))
                val descriptor = checkNotNull(resolver.openFileDescriptor(uri, "r"))
                check(PdfRasterGate.verify(descriptor, count) == expected)
                if (count > 1) {
                    createPdf(reversed, order.reversed())
                    check(raster(reversed, count) != expected)
                }
            }
        } finally {
            directory.deleteRecursively()
        }
    }
}
