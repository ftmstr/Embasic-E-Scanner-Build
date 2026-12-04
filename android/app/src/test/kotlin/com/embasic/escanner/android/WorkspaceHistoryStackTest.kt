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
