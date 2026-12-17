package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class WorkspaceHistoryStackTest {
    @Test fun syntheticRefreshFaultsPreserveOriginalAndRejectUnownedCompletion() {
        val root = java.nio.file.Files.createTempDirectory("escanner-refresh-evidence")
        try {
            val original = root.resolve("01234567-89ab-4def-8123-456789abcdef.png")
            val bytes = byteArrayOf(1, 4, 9, 16)
            java.nio.file.Files.write(original, bytes)
            val sha = java.security.MessageDigest.getInstance("SHA-256").digest(bytes)
                .joinToString("") { "%02x".format(it.toInt() and 255) }
            val manifest = root.resolve("synthetic-manifest.txt")
            java.nio.file.Files.write(manifest, byteArrayOf())
            val before = java.nio.file.Files.readAllBytes(manifest).toString(Charsets.UTF_8)
            assertEquals(1, RetiredStorageInventory.inspect(root, before).unreferenced?.count)

            val gate = StorageRefreshGate()
            assertTrue(gate.complete(checkNotNull(gate.begin()), true, true))
            gate.toggleDetails(true)
            val failed = checkNotNull(gate.begin(userInitiated = true))
            val missingRead = runCatching { java.nio.file.Files.readAllBytes(root.resolve("missing-manifest.txt")) }
            assertTrue(missingRead.exceptionOrNull() is java.nio.file.NoSuchFileException)
            assertFalse(gate.complete(failed, true, missingRead.isSuccess))
            assertEquals(StorageRefreshOutcome.FAILED, gate.userRefreshOutcome)
            assertTrue(gate.detailsExpanded && gate.stale)
            assertFalse(gate.complete(failed, true, true))
            assertEquals(StorageRefreshOutcome.FAILED, gate.userRefreshOutcome)

            val changed = checkNotNull(gate.begin(userInitiated = true))
            val snapshot = RetiredStorageInventory.inspect(root, before)
            assertEquals(1, snapshot.unreferenced?.count)
            java.nio.file.Files.write(manifest, "${original.fileName}:$sha".toByteArray(Charsets.UTF_8))
            val same = before == java.nio.file.Files.readAllBytes(manifest).toString(Charsets.UTF_8)
            assertFalse(same)
            assertFalse(gate.complete(changed, same, true))
            assertEquals(StorageRefreshOutcome.MANIFEST_CHANGED, gate.userRefreshOutcome)
            assertTrue(gate.detailsExpanded && gate.stale)

            val closing = checkNotNull(gate.begin(userInitiated = true))
            gate.close()
            assertFalse(gate.complete(closing, true, true))
            assertEquals(null, gate.userRefreshOutcome)
            assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(original)))
        } finally {
            root.toFile().deleteRecursively()
        }
    }

    @Test fun inventoryRefreshJourneyPublishesOnlyChangedStatusAndKeepsDetailsUntilSuccess() {
        val raw = checkNotNull(javaClass.getResourceAsStream("/inventory-refresh-journey-v2.tsv")) {
            "Missing shared inventory-refresh-journey-v2.tsv"
        }.bufferedReader(Charsets.UTF_8).use { it.readLines() }
        assertEquals("# step\tstatus-en\tstatus-tr", raw.firstOrNull())
        assertEquals(6, raw.size - 1)
        val rows = raw.drop(1).map { it.split('\t') }
        assertTrue(rows.all { it.size == 3 && it.none { field -> field.isBlank() } })
        val english = rows.map { (step, en, _) -> "$step\t$en" }
        val turkish = rows.map { (step, _, tr) -> "$step\t$tr" }
        val priorEnglish = checkNotNull(javaClass.getResourceAsStream("/inventory-refresh-journey-v1.tsv"))
            .bufferedReader(Charsets.UTF_8).use { it.readLines() }
        assertEquals(listOf("# step\tstatus") + english, priorEnglish)
        assertEquals(english, replayInventoryRefreshJourney(turkish = false))
        assertEquals(turkish, replayInventoryRefreshJourney(turkish = true))
    }

    private fun replayInventoryRefreshJourney(turkish: Boolean): List<String> {
        val gate = StorageRefreshGate()
        val published = mutableListOf<String>()
        var previous = ""
        fun renderStatus(step: String, hasSnapshot: Boolean, otherBusy: Boolean = false) {
            val busy = gate.refreshing || otherBusy
            val current = storageFreshnessWarning(turkish, hasSnapshot, gate.stale, !busy, busy,
                gate.userRefreshInProgress, gate.userRefreshOutcome)
            if (current != previous) published.add("$step\t$current")
            previous = current
        }
        val opening = checkNotNull(gate.begin())
        renderStatus("opening", hasSnapshot = false)
        assertTrue(gate.complete(opening, true, true))
        gate.toggleDetails(true)
        renderStatus("opened", hasSnapshot = true)
        val failing = checkNotNull(gate.begin(userInitiated = true))
        renderStatus("read-start", hasSnapshot = true)
        renderStatus("read-repeat", hasSnapshot = true)
        assertFalse(gate.complete(failing, true, false))
        assertTrue(gate.detailsExpanded)
        renderStatus("read-failed", hasSnapshot = true)
        renderStatus("read-failed-busy", hasSnapshot = true, otherBusy = true)

        val changed = checkNotNull(gate.begin(userInitiated = true))
        renderStatus("manifest-check-start", hasSnapshot = true)
        assertFalse(gate.complete(failing, true, true))
        renderStatus("late-result", hasSnapshot = true)
        assertFalse(gate.complete(changed, false, true))
        assertTrue(gate.detailsExpanded)
        renderStatus("manifest-changed", hasSnapshot = true)

        val retry = checkNotNull(gate.begin(userInitiated = true))
        renderStatus("retry-start", hasSnapshot = true)
        val wasExpanded = gate.detailsExpanded
        assertTrue(wasExpanded)
        assertTrue(gate.complete(retry, true, true))
        assertFalse(gate.detailsExpanded)
        assertEquals(InventoryFocusTarget.DISCLOSURE, inventoryFocusTarget(wasExpanded, true, true))
        assertEquals(InventoryFocusTarget.REFRESH, inventoryFocusTarget(wasExpanded, false, true))
        assertEquals(InventoryFocusTarget.NONE, inventoryFocusTarget(false, true, true))
        renderStatus("retry-succeeded", hasSnapshot = true)
        renderStatus("retry-succeeded-busy", hasSnapshot = true, otherBusy = true)
        return published
    }

    @Test fun refreshOutcomeBelongsOnlyToTheCompletedUserTicket() {
        val gate = StorageRefreshGate()
        val opening = checkNotNull(gate.begin())
        assertTrue(gate.complete(opening, true, true))
        assertEquals(null, gate.userRefreshOutcome)
        val refreshed = checkNotNull(gate.begin(userInitiated = true))
        assertTrue(gate.complete(refreshed, true, true))
        assertEquals(StorageRefreshOutcome.REFRESHED, gate.userRefreshOutcome)
        assertFalse(gate.complete(refreshed, false, false))
        assertEquals(StorageRefreshOutcome.REFRESHED, gate.userRefreshOutcome)
        val failing = checkNotNull(gate.begin(userInitiated = true))
        assertEquals(null, gate.userRefreshOutcome)
        assertFalse(gate.complete(refreshed, true, true))
        assertEquals(null, gate.userRefreshOutcome)
        gate.toggleDetails(true)
        assertFalse(gate.complete(failing, false, false))
        assertEquals(StorageRefreshOutcome.FAILED, gate.userRefreshOutcome)
        assertTrue(gate.detailsExpanded)
        val changed = checkNotNull(gate.begin(userInitiated = true))
        assertFalse(gate.complete(changed, false, true))
        assertEquals(StorageRefreshOutcome.MANIFEST_CHANGED, gate.userRefreshOutcome)
        assertTrue(gate.detailsExpanded)
        val invalidated = checkNotNull(gate.begin(userInitiated = true))
        gate.invalidate()
        assertFalse(gate.complete(invalidated, true, true))
        assertEquals(StorageRefreshOutcome.MANIFEST_CHANGED, gate.userRefreshOutcome)
        gate.invalidate()
        assertEquals(null, gate.userRefreshOutcome)
        val closing = checkNotNull(gate.begin(userInitiated = true))
        gate.close()
        assertFalse(gate.complete(closing, true, true))
        assertEquals(null, gate.userRefreshOutcome)
    }

    @Test fun refreshOutcomesAreLocalizedAndStableAcrossUnrelatedBusyChanges() {
        val examples = mapOf(
            StorageRefreshOutcome.REFRESHED to ("Depolama envanteri yenilendi." to "Storage inventory refreshed."),
            StorageRefreshOutcome.FAILED to ("Depolama envanteri yenilenemedi." to "Storage inventory refresh failed."),
            StorageRefreshOutcome.MANIFEST_CHANGED to ("Manifest değiştiği için yenileme uygulanmadı." to "Refresh discarded because the manifest changed.")
        )
        for ((outcome, texts) in examples) {
            assertEquals(texts.first, storageFreshnessWarning(true, false, true, false, false, outcome = outcome))
            assertEquals(texts.second, storageFreshnessWarning(false, false, true, false, false, outcome = outcome))
        }
        val expected = "Storage inventory refresh failed. The displayed inventory may be out of date."
        for (busy in listOf(false, true))
            assertEquals(expected, storageFreshnessWarning(false, true, true, !busy, busy,
                outcome = StorageRefreshOutcome.FAILED))
    }

    @Test fun refreshStatusTracksOnlyTheActiveUserTicket() {
        val gate = StorageRefreshGate()
        val startup = checkNotNull(gate.begin())
        assertFalse(gate.userRefreshInProgress)
        assertTrue(gate.complete(startup, sameManifest = true, success = true))
        val refresh = checkNotNull(gate.begin(userInitiated = true))
        assertFalse(gate.complete(startup, sameManifest = true, success = true))
        assertEquals("Depolama envanteri yenileniyor.", storageFreshnessWarning(
            true, false, true, false, true, gate.userRefreshInProgress))
        assertEquals("Refreshing storage inventory.", storageFreshnessWarning(
            false, true, true, false, true, gate.userRefreshInProgress))
        gate.invalidate()
        assertTrue(gate.userRefreshInProgress)
        assertFalse(gate.complete(refresh, sameManifest = true, success = true))
        assertFalse(gate.userRefreshInProgress)
        assertEquals("The displayed inventory may be out of date. An operation is in progress.",
            storageFreshnessWarning(false, true, true, false, true, gate.userRefreshInProgress))
        val closing = checkNotNull(gate.begin(userInitiated = true))
        gate.close()
        assertFalse(gate.complete(closing, sameManifest = true, success = true))
        assertFalse(gate.userRefreshInProgress)
    }

    @Test fun staleInventoryGuidanceMatchesRefreshAvailabilityInBothLanguages() {
        val guidance = listOf(
            "Gösterilen envanter eski olabilir. Depolamayı yenileyin." to "The displayed inventory may be out of date. Refresh storage.",
            "Gösterilen envanter eski olabilir. Bir işlem sürüyor." to "The displayed inventory may be out of date. An operation is in progress.",
            "Gösterilen envanter eski olabilir. Depolama şu anda yenilenemiyor." to "The displayed inventory may be out of date. Storage refresh is currently unavailable."
        )
        for (turkish in listOf(true, false)) {
            assertEquals("", storageFreshnessWarning(turkish, false, true, true, false))
            assertEquals("", storageFreshnessWarning(turkish, true, false, true, false))
            for ((index, messages) in guidance.withIndex()) {
                val expected = if (turkish) messages.first else messages.second
                assertEquals(expected, storageFreshnessWarning(turkish, true, true, index == 0, index == 1))
            }
        }
    }

    @Test fun refreshAvailabilityRequiresIdleOpenOwnedRestoredWorkspace() {
        val states = listOf(
            listOf(false, true, true, true) to true,
            listOf(true, true, true, true) to false,
            listOf(false, false, true, true) to false,
            listOf(false, true, false, true) to false,
            listOf(false, true, true, false) to false
        )
        for ((state, expected) in states) {
            val (busy, open, ownsLease, restored) = state
            val available = canRefreshStorageInventory(busy, open, ownsLease, restored)
            assertEquals(expected, available)
            assertEquals(if (expected) InventoryFocusTarget.REFRESH else InventoryFocusTarget.NONE,
                inventoryFocusTarget(true, false, available))
        }
    }

    @Test fun inventoryCollapseReturnsFocusOnlyFromInsideDetails() {
        for (hasCandidates in listOf(false, true)) {
            for (refreshEnabled in listOf(false, true)) {
                assertEquals(InventoryFocusTarget.NONE,
                    inventoryFocusTarget(false, hasCandidates, refreshEnabled))
            }
        }
        assertEquals(InventoryFocusTarget.DISCLOSURE, inventoryFocusTarget(true, true, false))
        assertEquals(InventoryFocusTarget.DISCLOSURE, inventoryFocusTarget(true, true, true))
        assertEquals(InventoryFocusTarget.REFRESH, inventoryFocusTarget(true, false, true))
        assertEquals(InventoryFocusTarget.NONE, inventoryFocusTarget(true, false, false))
    }

    @Test fun acceptedRefreshClosesDetailsEvenWithEquivalentInventory() {
        val gate = StorageRefreshGate()
        gate.toggleDetails(false)
        assertFalse(gate.detailsExpanded)
        gate.toggleDetails(true)
        assertTrue(gate.detailsExpanded)
        assertFalse(gate.complete(checkNotNull(gate.begin()), true, false))
        assertTrue(gate.detailsExpanded)
        val invalidated = checkNotNull(gate.begin())
        gate.invalidate()
        assertFalse(gate.complete(invalidated, true, true))
        assertTrue(gate.detailsExpanded)
        assertTrue(gate.complete(checkNotNull(gate.begin()), true, true))
        assertFalse(gate.detailsExpanded)
    }

    @Test fun rejectedRefreshKeepsDetailsOpenAndLateTicketCannotOwnNewRefresh() {
        val gate = StorageRefreshGate()
        gate.toggleDetails(true)
        val earlier = checkNotNull(gate.begin())
        assertTrue(gate.owns(earlier))
        assertFalse(gate.complete(earlier, sameManifest = false, success = true))
        assertTrue(gate.detailsExpanded)
        assertTrue(gate.stale)

        val current = checkNotNull(gate.begin())
        assertFalse(gate.owns(earlier))
        assertFalse(gate.complete(earlier, sameManifest = true, success = true))
        assertTrue(gate.owns(current))
        assertTrue(gate.refreshing)
        assertTrue(gate.detailsExpanded)
        assertTrue(gate.complete(current, sameManifest = true, success = true))
        assertFalse(gate.detailsExpanded)
        assertEquals(InventoryFocusTarget.DISCLOSURE, inventoryFocusTarget(true, true, true))

        gate.toggleDetails(true)
        val closing = checkNotNull(gate.begin())
        gate.close()
        assertFalse(gate.owns(closing))
        assertFalse(gate.complete(closing, sameManifest = true, success = true))
        assertTrue(gate.detailsExpanded)
    }

    @Test fun refreshMarksAnAcceptedInventoryStaleUntilAnotherResultIsAccepted() {
        val gate = StorageRefreshGate()
        assertTrue(gate.complete(checkNotNull(gate.begin()), true, true))
        assertFalse(gate.stale)
        val pending = checkNotNull(gate.begin())
        assertTrue(gate.stale)
        assertFalse(gate.complete(pending, false, true))
        assertTrue(gate.stale)
        assertTrue(gate.complete(checkNotNull(gate.begin()), true, true))
        assertFalse(gate.stale)
    }

    @Test fun multilineManifestUsesUtf8AndIgnoresTerminalSeparator() {
        val root = java.nio.file.Files.createTempDirectory("manifest-multiline")
        try {
            val multibyte = "\u3000".repeat(100)
            val padding = " ".repeat(4 * 1024 * 1024 - 302)
            for (separator in listOf("\n", "\r\n")) {
                val atLimit = multibyte + separator + padding
                assertFalse(UnreferencedOriginalInventory.inspect(root, atLimit).incomplete)
                assertTrue(UnreferencedOriginalInventory.inspect(root, atLimit + " ").incomplete)
                assertFalse(UnreferencedOriginalInventory.inspect(root, atLimit.dropLast(2) + separator).incomplete)
            }
        } finally { root.toFile().deleteRecursively() }
    }

    @Test fun normalizedManifestBoundary() {
        val root = java.nio.file.Files.createTempDirectory("manifest-bound")
        try {
            assertFalse(UnreferencedOriginalInventory.inspect(root, " ".repeat(4 * 1024 * 1024 - 1)).incomplete)
            assertTrue(UnreferencedOriginalInventory.inspect(root, " ".repeat(4 * 1024 * 1024)).incomplete)
        } finally { root.toFile().deleteRecursively() }
    }

    @Test fun aggregateHashBudgetAndLocalizedDetails() {
        val root = java.nio.file.Files.createTempDirectory("orphan-budget")
        try {
            for (i in 1..5) {
                val name = "00000000-0000-0000-0000-${i.toString().padStart(12, '0')}.jpg"
                java.io.RandomAccessFile(root.resolve(name).toFile(), "rw").use { it.setLength(8L * 1024 * 1024) }
            }
            val result = UnreferencedOriginalInventory.inspect(root, "")
            assertEquals(5, result.count)
            assertEquals(4, result.observed)
            assertEquals(1, result.details.count { it.state == "budget" && it.sha256 == null })
            assertTrue(result.incomplete)
            assertTrue(result.detailText(true).contains("Okuma bütçesi"))
            assertTrue(result.detailText(false).contains("Read budget"))
            assertTrue(UnreferencedOriginalInventory.inspect(root, " ".repeat(4 * 1024 * 1024 + 1)).incomplete)
            assertEquals(5, root.toFile().listFiles()!!.size)
        } finally { root.toFile().deleteRecursively() }
    }

    @Test fun boundedUnreferencedHashObservations() {
        val root = java.nio.file.Files.createTempDirectory("orphan-hash")
        fun name(i: Int) = "00000000-0000-0000-0000-${i.toString().padStart(12, '0')}.jpg"
        val sha = "0".repeat(64)
        val known = "039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"
        try {
            java.nio.file.Files.write(root.resolve(name(1)), byteArrayOf(1, 2, 3))
            java.nio.file.Files.write(root.resolve(name(2)), byteArrayOf(4))
            java.io.RandomAccessFile(root.resolve(name(3)).toFile(), "rw").use { it.setLength(8L * 1024 * 1024 + 1) }
            java.nio.file.Files.createSymbolicLink(root.resolve(name(4)), root.resolve(name(1)))
            val manifest = name(2).replace(".jpg", ".png") + ":" + sha
            val result = UnreferencedOriginalInventory.inspect(root, manifest)
            assertEquals(2, result.count)
            assertTrue(result.incomplete)
            assertEquals(known, result.details.single { it.name == name(1) }.sha256)
            assertEquals("oversize", result.details.single { it.name == name(3) }.state)
            assertEquals("linked", result.details.single { it.name == name(4) }.state)
            assertTrue(result.details.none { it.name == name(2) })
            for (i in 5..520) java.nio.file.Files.createFile(root.resolve(name(i)))
            val bounded = UnreferencedOriginalInventory.inspect(root, manifest)
            assertTrue(bounded.incomplete)
            assertTrue(bounded.count <= 512 && bounded.details.size <= 16)
            assertTrue(byteArrayOf(1, 2, 3).contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(1)))))
        } finally {
            java.nio.file.Files.deleteIfExists(root.resolve(name(4)))
            root.toFile().deleteRecursively()
        }
    }

    @Test fun unreferencedInventoryOnlyReportsRecognizedUnreferencedOriginals() {
        val root = java.nio.file.Files.createTempDirectory("orphan-inventory")
        try {
            val a = "00000000-0000-0000-0000-000000000001.jpg"
            val b = "00000000-0000-0000-0000-000000000002.png"
            val c = "00000000-0000-0000-0000-000000000003.jpg"
            val sha = "0".repeat(64)
            for (name in listOf(a, b, c, "other.jpg")) java.nio.file.Files.write(root.resolve(name), byteArrayOf(1, 2, 3))
            val manifest = "$a:$sha\n" + RetiredAssetJournal.encode(b, sha)
            val result = UnreferencedOriginalInventory.inspect(root, manifest)
            assertEquals(1, result.count)
            assertEquals(3L, result.bytes)
            assertFalse(result.incomplete)
            assertTrue(UnreferencedOriginalInventory.inspect(root, "broken").incomplete)
            assertEquals(0, UnreferencedOriginalInventory.inspect(root, "broken").count)
            assertTrue(java.nio.file.Files.exists(root.resolve(c)))
        } finally { root.toFile().deleteRecursively() }
    }
    @Test fun manifestCacheGuardDoesNotAdoptExternalChanges() {
        val guard = ManifestCacheWriteGuard(null)
        assertTrue(guard.permits(null))
        guard.committed("a")
        assertTrue(guard.permits("a"))
        assertFalse(guard.permits("b"))
        assertFalse(guard.permits("a"))
        val failed = ManifestCacheWriteGuard("")
        assertFalse(failed.permits(null))
        val explicitFailure = ManifestCacheWriteGuard("a")
        explicitFailure.fail()
        assertFalse(explicitFailure.permits("a"))
    }
    @Test fun refreshRejectsDuplicateStaleAndClosedCallbacks() {
        val gate = StorageRefreshGate()
        val first = checkNotNull(gate.begin())
        assertEquals(null, gate.begin())
        gate.invalidate()
        assertTrue(gate.refreshing)
        assertFalse(gate.complete(first, true, true))
        val second = checkNotNull(gate.begin())
        assertFalse(gate.complete(first, true, true))
        assertTrue(gate.refreshing)
        assertFalse(gate.complete(second, false, true))
        val third = checkNotNull(gate.begin())
        assertTrue(gate.complete(third, true, true))
        assertFalse(gate.stale)
        val fourth = checkNotNull(gate.begin())
        assertFalse(gate.complete(fourth, true, false))
        val last = checkNotNull(gate.begin())
        gate.close()
        assertFalse(gate.complete(last, true, true))
        assertEquals(null, gate.begin())
        assertTrue(gate.stale)
    }
    @Test fun retirementSummaryIsBilingualAndIncludesZeroStates() {
        val snapshot = RetiredStorageInventory.Result(mapOf("changed" to 2, "linked" to 1), 42, 3)
        assertTrue(snapshot.summary(true).contains("Değişmiş: 2"))
        assertTrue(snapshot.summary(true).contains("Eksik: 0"))
        assertTrue(snapshot.summary(false).contains("Linked: 1"))
        assertTrue(snapshot.summary(false).contains("not scanned=3"))
        assertTrue(snapshot.summary(false).contains("No deletion."))
        assertTrue(snapshot.warning)
    }
    @Test fun readOnlyRetirementInventoryDistinguishesActualFiles() {
        val root = java.nio.file.Files.createTempDirectory("retired-inventory")
        try {
            val bytes = byteArrayOf(1, 2, 3, 4)
            val sha = java.security.MessageDigest.getInstance("SHA-256").digest(bytes)
                .joinToString("") { "%02x".format(it) }
            fun name(i: Int) = "00000000-0000-0000-0000-${i.toString().padStart(12, '0')}.jpg"
            fun row(i: Int) = RetiredAssetJournal.encode(name(i), sha)
            java.nio.file.Files.write(root.resolve(name(1)), bytes)
            java.nio.file.Files.write(root.resolve(name(2)), byteArrayOf(9))
            java.nio.file.Files.createSymbolicLink(root.resolve(name(4)), root.resolve(name(1)))
            val manifest = (1..4).joinToString("\n") { row(it) }
            val result = RetiredStorageInventory.inspect(root, manifest)
            assertEquals(mapOf("match" to 1, "changed" to 1, "missing" to 1, "linked" to 1), result.counts)
            assertEquals(5L, result.bytes)
            assertTrue(result.warning)
            assertTrue(java.nio.file.Files.readAllBytes(root.resolve(name(1))).contentEquals(bytes))
            assertTrue(java.nio.file.Files.isSymbolicLink(root.resolve(name(4))))
            assertTrue(RetiredStorageInventory.inspect(root, "$manifest\nbroken").warning)
            java.io.RandomAccessFile(root.resolve(name(5)).toFile(), "rw").use { it.setLength(256L * 1024 * 1024) }
            val capacity = RetiredStorageInventory.inspect(root, row(5))
            assertEquals(256L * 1024 * 1024, capacity.bytes)
            assertEquals(mapOf("unknown" to 1), capacity.counts)
            assertTrue(capacity.warning)
            assertEquals(capacity.bytes, java.nio.file.Files.size(root.resolve(name(5))))
            assertEquals(1, RetiredStorageInventory.inspect(root, (100..612).joinToString("\n") { row(it) }).omitted)
        } finally { root.toFile().deleteRecursively() }
    }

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

    @Test fun realFilesystemRecoveryPreservesOriginalsAndReplaysAfterCrash() {
        val root = java.nio.file.Files.createTempDirectory("workspace-recovery")
        try {
            val lease = checkNotNull(WorkspaceLease.acquire(root))
            try {
                val bytes = byteArrayOf(1, 2, 3, 4)
                val sha = java.security.MessageDigest.getInstance("SHA-256").digest(bytes)
                    .joinToString("") { "%02x".format(it.toInt() and 255) }
                fun name(i: Int) = "00000000-0000-0000-0000-${i.toString().padStart(12, '0')}.jpg"
                fun row(i: Int) = RetiredAssetJournal.encode(name(i), sha)
                for (i in 1..4) java.nio.file.Files.write(root.resolve(name(i)), bytes)
                java.nio.file.Files.write(root.resolve(name(3)), byteArrayOf(9))
                val manifest = listOf(row(1), row(2), row(3), row(5),
                    name(2).replace(".jpg", ".png") + ":" + sha).joinToString("\n")
                assertTrue(RetiredAssetJournal.deferRecovery(manifest + "\nbroken").isEmpty())
                assertTrue(java.nio.file.Files.exists(root.resolve(name(1))))
                val pending = RetiredAssetJournal.deferRecovery(manifest)
                assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(1)))))
                for (i in listOf(2, 4)) assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(i)))))
                assertTrue(byteArrayOf(9).contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(3)))))
                assertEquals(mapOf(name(1) to sha, name(3) to sha, name(5) to sha), pending)
                val moved = root.resolve("external-original.jpg")
                java.nio.file.Files.move(root.resolve(name(1)), moved)
                val replacement = byteArrayOf(9, 8)
                java.nio.file.Files.write(root.resolve(name(1)), replacement)
                assertEquals(pending, RetiredAssetJournal.deferRecovery(manifest))
                assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(moved)))
                assertTrue(replacement.contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(1)))))
            } finally { lease.close() }
        } finally { root.toFile().deleteRecursively() }
    }

    @Test fun recreatedOwnerCannotEnterUntilPreviousIoQueueDrains() {
        val root = java.nio.file.Files.createTempDirectory("workspace-recreate")
        val executor = java.util.concurrent.Executors.newSingleThreadExecutor()
        val unblock = java.util.concurrent.CountDownLatch(1)
        try {
            val old = checkNotNull(WorkspaceLease.acquire(root))
            executor.submit { unblock.await() }
            val released = executor.submit { old.close() }
            assertEquals(null, WorkspaceLease.acquire(root))
            unblock.countDown()
            released.get(5, java.util.concurrent.TimeUnit.SECONDS)
            checkNotNull(WorkspaceLease.acquire(root)).close()
        } finally {
            unblock.countDown()
            executor.shutdown()
            executor.awaitTermination(5, java.util.concurrent.TimeUnit.SECONDS)
            root.toFile().deleteRecursively()
        }
    }

    @Test fun onlyDrainingOwnerAllowsRecreationRetry() {
        val root = java.nio.file.Files.createTempDirectory("workspace-handoff")
        try {
            val old = checkNotNull(WorkspaceLease.acquire(root))
            try {
                assertEquals(null to false, WorkspaceLease.acquireForHandoff(root))
                old.markDraining()
                assertTrue(WorkspaceLease.isDraining(root))
                assertEquals(null to true, WorkspaceLease.acquireForHandoff(root))
            } finally { old.close() }
            assertFalse(WorkspaceLease.isDraining(root))
            val (acquired, retry) = WorkspaceLease.acquireForHandoff(root)
            assertFalse(retry)
            val next = checkNotNull(acquired)
            try {
                old.markDraining()
                assertFalse(WorkspaceLease.isDraining(root))
                assertEquals(null, WorkspaceLease.acquire(root))
            } finally { next.close() }
        } finally { root.toFile().deleteRecursively() }
    }

    @Test fun separateJvmKilledReleasesRealLeaseWithoutChangingOriginal() {
        val root = java.nio.file.Files.createTempDirectory("workspace-child")
        val original = root.resolve("original.jpg")
        val bytes = byteArrayOf(1, 2, 3, 4)
        java.nio.file.Files.write(original, bytes)
        val classpath = listOf(WorkspaceLeaseChild::class.java, WorkspaceLease::class.java, kotlin.Unit::class.java)
            .map { java.io.File(it.protectionDomain.codeSource.location.toURI()).path }.distinct()
            .joinToString(java.io.File.pathSeparator)
        val javaExe = java.io.File(System.getProperty("java.home"), "bin/java").path
        val child = ProcessBuilder(javaExe, "-cp", classpath, WorkspaceLeaseChild::class.java.name, root.toString())
            .redirectErrorStream(true).start()
        try {
            val deadline = System.nanoTime() + java.util.concurrent.TimeUnit.SECONDS.toNanos(15)
            while (!java.nio.file.Files.exists(root.resolve("child.ready")) && child.isAlive && System.nanoTime() < deadline)
                Thread.sleep(20)
            assertTrue("child must acquire production lease", java.nio.file.Files.exists(root.resolve("child.ready")))
            assertEquals(null, WorkspaceLease.acquire(root))
            assertFalse(WorkspaceLease.isDraining(root))
            child.destroyForcibly()
            assertTrue(child.waitFor(15, java.util.concurrent.TimeUnit.SECONDS))
            checkNotNull(WorkspaceLease.acquire(root)).close()
            assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(original)))
            assertTrue(java.nio.file.Files.exists(root.resolve("workspace.lock")))
        } finally {
            child.destroyForcibly()
            child.waitFor(15, java.util.concurrent.TimeUnit.SECONDS)
            root.toFile().deleteRecursively()
        }
    }

    @Test fun recoveryRejectsSymlinkRootSizeAndChangedBytes() {
        val parent = java.nio.file.Files.createTempDirectory("recovery-boundaries")
        val root = java.nio.file.Files.createDirectory(parent.resolve("workspace"))
        try {
            val bytes = byteArrayOf(1, 2, 3, 4)
            val original = java.nio.file.Files.write(parent.resolve("original.jpg"), bytes)
            fun name(i: Int) = "00000000-0000-0000-0000-${i.toString().padStart(12, '0')}.jpg"
            fun row(i: Int, content: ByteArray): String {
                val sha = java.security.MessageDigest.getInstance("SHA-256").digest(content)
                    .joinToString("") { "%02x".format(it.toInt() and 255) }
                return RetiredAssetJournal.encode(name(i), sha)
            }
            val oversized = ByteArray(65)
            java.nio.file.Files.write(root.resolve(name(1)), oversized)
            java.nio.file.Files.write(root.resolve(name(2)), ByteArray(0))
            java.nio.file.Files.write(root.resolve(name(3)), bytes)
            val changed = byteArrayOf(4, 3, 2, 1)
            java.nio.file.Files.write(root.resolve(name(4)), changed)
            java.nio.file.Files.createSymbolicLink(root.resolve(name(5)), original)
            val manifest = listOf(row(1, oversized), row(2, ByteArray(0)), row(3, bytes), row(4, bytes), row(5, bytes)).joinToString("\n")
            val pending = RetiredAssetJournal.deferRecovery(manifest)
            assertEquals(setOf(name(1), name(2), name(3), name(4), name(5)), pending.keys)
            assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(3)))))
            assertTrue(changed.contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(4)))))
            assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(original)))
            assertTrue(java.nio.file.Files.isSymbolicLink(root.resolve(name(5))))
            java.nio.file.Files.createSymbolicLink(parent.resolve("alias"), root)
            java.nio.file.Files.write(root.resolve(name(6)), bytes)
            assertTrue(RetiredAssetJournal.deferRecovery(row(6, bytes)).containsKey(name(6)))
            assertTrue(bytes.contentEquals(java.nio.file.Files.readAllBytes(root.resolve(name(6)))))
        } finally {
            java.nio.file.Files.deleteIfExists(parent.resolve("alias"))
            java.nio.file.Files.deleteIfExists(root.resolve("00000000-0000-0000-0000-000000000005.jpg"))
            parent.toFile().deleteRecursively()
        }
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


// Standalone test-only entry point; no Gradle worker or Android runtime required.
object WorkspaceLeaseChild {
    @JvmStatic fun main(args: Array<String>) {
        val root = java.nio.file.Paths.get(args.single())
        val lease = checkNotNull(WorkspaceLease.acquire(root))
        try {
            java.nio.file.Files.createFile(root.resolve("child.ready"))
            java.util.concurrent.CountDownLatch(1).await()
        } finally { lease.close() }
    }
}
