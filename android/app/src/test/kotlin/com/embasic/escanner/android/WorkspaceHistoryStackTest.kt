package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class WorkspaceHistoryStackTest {
    private fun initial() = listOf(
        WorkspacePageState("p1"),
        WorkspacePageState("p2"),
        WorkspacePageState("p3")
    )

    @Test(expected = IllegalArgumentException::class)
    fun duplicatePageIdentityRejected() {
        WorkspaceHistoryStack(listOf(WorkspacePageState("p1"), WorkspacePageState("p1")))
    }

    @Test fun dragReorderAndBatchMutationsSupportUndoAndRedo() {
        val stack = WorkspaceHistoryStack(initial())
        assertFalse(stack.canUndo)

        stack.dragMove(0, 2)
        assertEquals(listOf("p2", "p3", "p1"), stack.current.pages.map { it.pageId })
        assertTrue(stack.canUndo)

        stack.selectRange(0, 1)
        stack.rotateSelectedClockwise()
        stack.setFilterSelected(PageFilterRecipe.Mode.DOCUMENT)
        assertEquals(90, stack.current.pages[0].rotationDegrees)
        assertEquals(PageFilterRecipe.Mode.DOCUMENT, stack.current.pages[1].filter)
        assertEquals(0, stack.current.pages[2].rotationDegrees)

        assertTrue(stack.undo())
        assertEquals(PageFilterRecipe.Mode.ORIGINAL, stack.current.pages[1].filter)
        assertTrue(stack.undo())
        assertEquals(0, stack.current.pages[0].rotationDegrees)
        assertTrue(stack.undo())
        assertEquals(listOf("p1", "p2", "p3"), stack.current.pages.map { it.pageId })
        assertFalse(stack.canUndo)

        assertTrue(stack.redo())
        assertEquals(listOf("p2", "p3", "p1"), stack.current.pages.map { it.pageId })
    }

    @Test fun uiEditsPreserveMembershipAndRetainRedoForNoOp() {
        val original = initial()
        val edited = listOf(original[2], original[0].copy(rotationDegrees = 90, quad = PageQuadRecipe.INSET), original[1])
        val stack = WorkspaceHistoryStack(original, maxDepth = 2)
        stack.recordEdits(edited)
        assertEquals(edited, stack.current.pages)
        assertTrue(stack.undo())
        assertEquals(original, stack.current.pages)
        stack.recordEdits(original)
        assertTrue(stack.canRedo)
        assertTrue(stack.redo())
        assertEquals(edited, stack.current.pages)
        try {
            stack.recordEdits(edited.dropLast(1))
            throw AssertionError("membership change accepted")
        } catch (_: IllegalArgumentException) { }
        assertEquals(edited, stack.current.pages)
        assertEquals(1, stack.undoDepth)
    }

    @Test fun removedPageRemainsRetainedUntilHistoryEvictionOrBranch() {
        val original = initial()
        val stack = WorkspaceHistoryStack(original, maxDepth = 1)
        stack.removePage("p2")
        assertEquals(listOf("p1", "p3"), stack.current.pages.map { it.pageId })
        assertEquals(setOf("p1", "p2", "p3"), stack.retainedPageIds())
        assertTrue(stack.undo())
        assertEquals(original, stack.current.pages)
        assertTrue(stack.redo())
        stack.removePage("missing")
        assertEquals(1, stack.undoDepth)
        stack.dragMove(0, 1)
        assertEquals(setOf("p1", "p3"), stack.retainedPageIds())
        assertTrue(stack.undo())
        assertEquals(listOf("p1", "p3"), stack.current.pages.map { it.pageId })
        val branch = WorkspaceHistoryStack(original)
        branch.removePage("p2")
        assertTrue(branch.undo())
        branch.dragMove(0, 1)
        assertFalse(branch.canRedo)
        assertEquals(setOf("p1", "p2", "p3"), branch.retainedPageIds())
    }

    @Test fun retirementRowsRejectUnsafeNamesActiveAliasesAndWrongHashes() {
        val name = "12345678-1234-1234-1234-123456789abc.jpg"
        val sha = "a".repeat(64)
        val row = RetiredAssetJournal.encode(name, sha)
        assertEquals(name to sha, RetiredAssetJournal.parse(row))
        assertEquals(null, RetiredAssetJournal.parse("#retired:../$name:$sha"))
        assertEquals(null, RetiredAssetJournal.parse("#retired:$name:bad"))
        assertFalse(RetiredAssetJournal.canClean(name, sha, setOf(name.uppercase().replace(".JPG", ".png")), sha))
        assertFalse(RetiredAssetJournal.canClean(name, sha, emptySet(), "b".repeat(64)))
        assertFalse(RetiredAssetJournal.canClean(name, sha, emptySet(), null))
        assertTrue(RetiredAssetJournal.canClean(name, sha, emptySet(), sha))
    }

    @Test fun restartRecoveryRequiresUnambiguousManifestAndExclusiveLease() {
        val name = "12345678-1234-1234-1234-123456789abc.jpg"
        val sha = "a".repeat(64)
        val row = RetiredAssetJournal.encode(name, sha)
        assertEquals(mapOf(name to sha), RetiredAssetJournal.recoveryCandidates(row))
        assertTrue(RetiredAssetJournal.recoveryCandidates("$row\n${name.replace(".jpg", ".png")}:$sha").isEmpty())
        assertTrue(RetiredAssetJournal.recoveryCandidates("$row\ninvalid").isEmpty())
        assertTrue(RetiredAssetJournal.recoveryCandidates("$row\n$row").isEmpty())
        val root = java.nio.file.Files.createTempDirectory("workspace-lease")
        try {
            val first = checkNotNull(WorkspaceLease.acquire(root))
            try { assertEquals(null, WorkspaceLease.acquire(root)) } finally { first.close() }
            val second = checkNotNull(WorkspaceLease.acquire(root))
            try {
                first.close()
                assertEquals(null, WorkspaceLease.acquire(root))
            } finally { second.close() }
        } finally { root.toFile().deleteRecursively() }
    }

    @Test fun multiDeleteCleansSelectionAndRedoClearsOnNewMutation() {
        val stack = WorkspaceHistoryStack(initial())
        stack.toggleSelection("p2")
        stack.deleteSelected()
        assertEquals(listOf("p1", "p3"), stack.current.pages.map { it.pageId })
        assertTrue(stack.current.selectedPageIds.isEmpty())

        assertTrue(stack.undo())
        assertEquals(listOf("p1", "p2", "p3"), stack.current.pages.map { it.pageId })
        assertTrue(stack.canRedo)

        stack.dragMove(2, 0)
        assertFalse(stack.canRedo)
    }
}
