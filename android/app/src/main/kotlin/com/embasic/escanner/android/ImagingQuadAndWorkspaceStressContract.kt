package com.embasic.escanner.android

import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

/**
 * Clean-room cross-platform stress contract for:
 * - IMG-01: 4-corner perspective quad validation, edge-quality corner cases & 6000px/12MP bounds
 * - IMG-02: All 6 enhancement filter modes (COLOR, GRAY, BW, DOCUMENT, RECEIPT, WHITEBOARD)
 * - UX-01: Multi-page selection, drag-reorder & bounded Undo/Redo stack (maxDepth=50) stress checks
 *
 * Fail-closed: software stress contracts never approve hardware/visual release gates (releaseApproved=false).
 */
internal object ImagingQuadAndWorkspaceStressContract {

    const val WORKSPACE_HISTORY_MAX_DEPTH = 50
    val ENHANCEMENT_MODES: List<PageFilterRecipe.Mode> = listOf(
        PageFilterRecipe.Mode.COLOR,
        PageFilterRecipe.Mode.GRAY,
        PageFilterRecipe.Mode.BW,
        PageFilterRecipe.Mode.DOCUMENT,
        PageFilterRecipe.Mode.RECEIPT,
        PageFilterRecipe.Mode.WHITEBOARD
    )

    enum class StressDomain {
        QUAD_CORNER_VALIDATION,
        EDGE_AND_FILTER_STRESS,
        WORKSPACE_HISTORY_STRESS
    }

    enum class StressPlatform {
        ANDROID,
        WINDOWS
    }

    enum class StressVerdict {
        PASS_QUAD_CROP_WITHIN_BUDGET,
        PASS_QUAD_DOWNSAMPLED_CAP,
        PASS_EDGE_AND_FILTER_PIPELINE,
        PASS_HISTORY_BOUNDED_DEPTH_50,
        PASS_HISTORY_ROUNDTRIP_EXACT,
        REJECT_NON_CONVEX_OR_BOWTIE_QUAD,
        REJECT_TINY_QUAD_BELOW_5PCT,
        REJECT_OUT_OF_BOUNDS_QUAD,
        WARN_OR_REJECT_BLURRY_EDGE,
        REJECT_CLIPPED_OR_LOW_CONTRAST_EDGE,
        REJECT_INVALID_HISTORY_INDEX_OR_DEPTH
    }

    data class StressCaseInput(
        val domain: StressDomain,
        val platform: StressPlatform,
        val quadSpec: String,
        val inputWidth: Int,
        val inputHeight: Int,
        val filterMode: String,
        val edgeVerdict: DocumentEdgeDetector.QualityVerdict,
        val mutationCount: Int
    )

    data class StressCaseOutcome(
        val valid: Boolean,
        val verdict: StressVerdict,
        val plannedOutWidth: Int,
        val plannedOutHeight: Int,
        val releaseApproved: Boolean
    )

    data class HistoryStressSummary(
        val mutationCount: Int,
        val maxObservedUndoDepth: Int,
        val undoStepsExecuted: Int,
        val redoStepsExecuted: Int,
        val allPagesIntactAfterRoundtrip: Boolean,
        val outOfRangeDragRejected: Boolean
    )

    private fun parseRawQuadCoords(quadSpec: String): IntArray? {
        val pairs = quadSpec.split(';')
        if (pairs.size != 4) return null
        val out = IntArray(8)
        var idx = 0
        for (pair in pairs) {
            val parts = pair.split(',')
            if (parts.size != 2) return null
            for (part in parts) {
                val n = part.toIntOrNull() ?: return null
                out[idx++] = n
            }
        }
        return out
    }

    private fun classifyQuadFailure(coords: IntArray?): StressVerdict? {
        if (coords == null || coords.any { it !in 0..1000 }) {
            return StressVerdict.REJECT_OUT_OF_BOUNDS_QUAD
        }
        var area2 = 0L
        var tinyEdge = false
        for (i in 0..3) {
            val j = (i + 1) % 4
            val k = (i + 2) % 4
            val x = coords[i * 2].toLong()
            val y = coords[i * 2 + 1].toLong()
            val nx = coords[j * 2].toLong()
            val ny = coords[j * 2 + 1].toLong()
            area2 += x * ny - nx * y
            val ex = nx - x
            val ey = ny - y
            val fx = coords[k * 2].toLong() - nx
            val fy = coords[k * 2 + 1].toLong() - ny
            if (ex * fy - ey * fx <= 0L) {
                return StressVerdict.REJECT_NON_CONVEX_OR_BOWTIE_QUAD
            }
            if (ex * ex + ey * ey < 400L) {
                tinyEdge = true
            }
        }
        if (tinyEdge || area2 < 100_000L) {
            return StressVerdict.REJECT_TINY_QUAD_BELOW_5PCT
        }
        return null
    }

    fun evaluateStressCase(input: StressCaseInput): StressCaseOutcome {
        val raw = parseRawQuadCoords(input.quadSpec)
        val quadFailure = classifyQuadFailure(raw)
        if (quadFailure != null) {
            return StressCaseOutcome(
                valid = false,
                verdict = quadFailure,
                plannedOutWidth = 0,
                plannedOutHeight = 0,
                releaseApproved = false
            )
        }
        val quad = PageQuadRecipe.parse(input.quadSpec)
            ?: return StressCaseOutcome(false, StressVerdict.REJECT_OUT_OF_BOUNDS_QUAD, 0, 0, false)
        val mode = PageFilterRecipe.parse(input.filterMode)
            ?: return StressCaseOutcome(false, StressVerdict.REJECT_INVALID_HISTORY_INDEX_OR_DEPTH, 0, 0, false)
        val plan = CropOutputPlan.measure(input.inputWidth, input.inputHeight, quad)

        if (input.domain == StressDomain.QUAD_CORNER_VALIDATION) {
            val w = input.inputWidth.toDouble()
            val h = input.inputHeight.toDouble()
            fun dist(i: Int, j: Int) = hypot(
                (quad.x(j) - quad.x(i)).toDouble() * w,
                (quad.y(j) - quad.y(i)).toDouble() * h
            )
            val targetW = max(dist(0, 1), dist(3, 2))
            val targetH = max(dist(0, 3), dist(1, 2))
            val factor = min(
                1.0,
                min(
                    CropOutputPlan.MAX_EDGE / max(targetW, targetH),
                    sqrt(CropOutputPlan.MAX_PIXELS.toDouble() / (targetW * targetH))
                )
            )
            val verdict = if (factor < 1.0) {
                StressVerdict.PASS_QUAD_DOWNSAMPLED_CAP
            } else {
                StressVerdict.PASS_QUAD_CROP_WITHIN_BUDGET
            }
            return StressCaseOutcome(true, verdict, plan.width, plan.height, false)
        }

        if (input.domain == StressDomain.EDGE_AND_FILTER_STRESS) {
            // Confirm mode is canonical
            check(mode.wireName.isNotEmpty())
            val verdict = when (input.edgeVerdict) {
                DocumentEdgeDetector.QualityVerdict.ACCEPTABLE ->
                    StressVerdict.PASS_EDGE_AND_FILTER_PIPELINE
                DocumentEdgeDetector.QualityVerdict.BLURRY ->
                    StressVerdict.WARN_OR_REJECT_BLURRY_EDGE
                DocumentEdgeDetector.QualityVerdict.CLIPPED,
                DocumentEdgeDetector.QualityVerdict.LOW_CONTRAST ->
                    StressVerdict.REJECT_CLIPPED_OR_LOW_CONTRAST_EDGE
            }
            return StressCaseOutcome(
                valid = verdict == StressVerdict.PASS_EDGE_AND_FILTER_PIPELINE,
                verdict = verdict,
                plannedOutWidth = plan.width,
                plannedOutHeight = plan.height,
                releaseApproved = false
            )
        }

        // WORKSPACE_HISTORY_STRESS
        if (input.mutationCount < 0) {
            return StressCaseOutcome(
                valid = false,
                verdict = StressVerdict.REJECT_INVALID_HISTORY_INDEX_OR_DEPTH,
                plannedOutWidth = plan.width,
                plannedOutHeight = plan.height,
                releaseApproved = false
            )
        }
        val verdict = if (input.mutationCount > WORKSPACE_HISTORY_MAX_DEPTH) {
            StressVerdict.PASS_HISTORY_BOUNDED_DEPTH_50
        } else {
            StressVerdict.PASS_HISTORY_ROUNDTRIP_EXACT
        }
        return StressCaseOutcome(true, verdict, plan.width, plan.height, false)
    }

    fun runLiveHistoryStress(pageCount: Int = 20, mutations: Int = 65): HistoryStressSummary {
        require(pageCount >= 4 && mutations >= 1)
        val initial = (1..pageCount).map { idx -> WorkspacePageState("page-$idx") }
        val stack = WorkspaceHistoryStack(initial, maxDepth = WORKSPACE_HISTORY_MAX_DEPTH)
        var maxUndo = 0
        for (step in 0 until mutations) {
            when (step % 4) {
                0 -> {
                    val from = step % pageCount
                    val to = (from + 3) % pageCount
                    if (from != to) stack.dragMove(from, to) else stack.dragMove(0, 1)
                }
                1 -> {
                    stack.clearSelection()
                    stack.selectRange(0, min(3, pageCount - 1))
                    stack.rotateSelectedClockwise()
                }
                2 -> {
                    stack.clearSelection()
                    stack.toggleSelection("page-${(step % pageCount) + 1}")
                    stack.setFilterSelected(ENHANCEMENT_MODES[step % ENHANCEMENT_MODES.size])
                }
                else -> {
                    stack.dragMove(pageCount - 1, 0)
                }
            }
            maxUndo = max(maxUndo, stack.undoDepth)
        }
        val peakSnapshot = stack.current
        var undoSteps = 0
        while (stack.undo()) {
            undoSteps++
        }
        var redoSteps = 0
        while (stack.redo()) {
            redoSteps++
        }
        val restored = stack.current.pages == peakSnapshot.pages
        var outOfRangeRejected = false
        try {
            stack.dragMove(-1, 0)
        } catch (_: IllegalArgumentException) {
            outOfRangeRejected = true
        }
        return HistoryStressSummary(
            mutationCount = mutations,
            maxObservedUndoDepth = maxUndo,
            undoStepsExecuted = undoSteps,
            redoStepsExecuted = redoSteps,
            allPagesIntactAfterRoundtrip = restored && stack.current.pages.size == pageCount,
            outOfRangeDragRejected = outOfRangeRejected
        )
    }
}
