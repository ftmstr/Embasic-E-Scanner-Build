package com.embasic.escanner.android

internal data class WorkspacePageState(
    val pageId: String,
    val rotationDegrees: Int = 0,
    val quad: PageQuadRecipe = PageQuadRecipe.FULL,
    val filter: PageFilterRecipe.Mode = PageFilterRecipe.Mode.ORIGINAL
) {
    init {
        require(pageId.isNotBlank()) { "pageId must not be blank" }
        require(PageRotationRecipe.isValid(rotationDegrees)) { "invalid rotation" }
        require(quad.isValid()) { "invalid quad" }
    }
}

internal data class WorkspaceSnapshot(
    val pages: List<WorkspacePageState>,
    val selectedPageIds: Set<String> = emptySet()
)

internal class WorkspaceHistoryStack(
    initialPages: List<WorkspacePageState>,
    private val maxDepth: Int = 50
) {
    init {
        require(maxDepth > 0) { "maxDepth must be positive" }
        require(initialPages.map { it.pageId }.toSet().size == initialPages.size) { "Duplicate page ID" }
    }

    private val undoStack = ArrayDeque<WorkspaceSnapshot>()
    private val redoStack = ArrayDeque<WorkspaceSnapshot>()

    var current: WorkspaceSnapshot = WorkspaceSnapshot(initialPages.toList(), emptySet())
        private set

    val canUndo: Boolean get() = undoStack.isNotEmpty()
    val canRedo: Boolean get() = redoStack.isNotEmpty()
    val undoDepth: Int get() = undoStack.size
    val redoDepth: Int get() = redoStack.size

    private fun commit(nextPages: List<WorkspacePageState>, nextSelected: Set<String> = current.selectedPageIds) {
        if (nextPages == current.pages) return
        undoStack.addLast(current)
        while (undoStack.size > maxDepth) {
            undoStack.removeFirst()
        }
        redoStack.clear()
        val validIds = nextPages.map { it.pageId }.toSet()
        current = WorkspaceSnapshot(nextPages, nextSelected.intersect(validIds))
    }

    // UI edits keep the same immutable original assets. Membership changes reset history.
    fun recordEdits(nextPages: List<WorkspacePageState>) {
        require(nextPages.size == current.pages.size &&
            nextPages.map { it.pageId }.toSet() == current.pages.map { it.pageId }.toSet()) {
            "Edit history cannot change page membership"
        }
        commit(nextPages.toList())
    }

    fun removePage(pageId: String) {
        commit(current.pages.filterNot { it.pageId == pageId })
    }

    fun retainedPageIds(): Set<String> =
        (sequenceOf(current) + undoStack.asSequence() + redoStack.asSequence())
            .flatMap { it.pages.asSequence() }.map { it.pageId }.toSet()

    fun toggleSelection(pageId: String) {
        if (current.pages.none { it.pageId == pageId }) return
        val next = current.selectedPageIds.toMutableSet()
        if (!next.add(pageId)) next.remove(pageId)
        current = current.copy(selectedPageIds = next)
    }

    fun selectRange(fromIndex: Int, toIndex: Int) {
        if (current.pages.isEmpty()) return
        require(fromIndex in current.pages.indices && toIndex in current.pages.indices) {
            "Selection index out of range"
        }
        val lo = minOf(fromIndex, toIndex)
        val hi = maxOf(fromIndex, toIndex)
        val rangeIds = current.pages.subList(lo, hi + 1).map { it.pageId }.toSet()
        current = current.copy(selectedPageIds = current.selectedPageIds + rangeIds)
    }

    fun clearSelection() {
        current = current.copy(selectedPageIds = emptySet())
    }

    fun dragMove(fromIndex: Int, toIndex: Int) {
        require(fromIndex in current.pages.indices && toIndex in current.pages.indices) {
            "Drag reorder index out of range"
        }
        if (fromIndex == toIndex) return
        val mutable = current.pages.toMutableList()
        val moved = mutable.removeAt(fromIndex)
        mutable.add(toIndex, moved)
        commit(mutable)
    }

    fun rotateSelectedClockwise() {
        if (current.selectedPageIds.isEmpty()) return
        val next = current.pages.map { page ->
            if (page.pageId in current.selectedPageIds) {
                page.copy(rotationDegrees = PageRotationRecipe.clockwise(page.rotationDegrees))
            } else page
        }
        commit(next)
    }

    fun setFilterSelected(mode: PageFilterRecipe.Mode) {
        if (current.selectedPageIds.isEmpty()) return
        val next = current.pages.map { page ->
            if (page.pageId in current.selectedPageIds) {
                page.copy(filter = mode)
            } else page
        }
        commit(next)
    }

    fun deleteSelected() {
        if (current.selectedPageIds.isEmpty()) return
        val next = current.pages.filterNot { it.pageId in current.selectedPageIds }
        commit(next, emptySet())
    }

    fun undo(): Boolean {
        if (undoStack.isEmpty()) return false
        redoStack.addLast(current)
        current = undoStack.removeLast()
        return true
    }

    fun redo(): Boolean {
        if (redoStack.isEmpty()) return false
        undoStack.addLast(current)
        current = redoStack.removeLast()
        return true
    }
}


// Durable retirement records are explicit evidence, not an orphan-directory scan.
internal object RetiredAssetJournal {
    private val namePattern = Regex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\\.(jpg|png)")
    private val hashPattern = Regex("[0-9a-f]{64}")
    const val PREFIX = "#retired:"

    fun parse(row: String): Pair<String, String>? {
        if (!row.startsWith(PREFIX)) return null
        val fields = row.removePrefix(PREFIX).split(':')
        if (fields.size != 2 || !namePattern.matches(fields[0]) || !hashPattern.matches(fields[1])) return null
        return fields[0] to fields[1]
    }

    fun encode(name: String, sha: String): String {
        val row = "$PREFIX$name:$sha"
        require(parse(row) != null)
        return row
    }

    // Every active row is considered, including rows omitted by the UI page budget.
    // Ambiguous or malformed manifests preserve all retirement candidates.
    fun recoveryCandidates(manifest: String): Map<String, String> {
        val active = mutableSetOf<String>()
        val retired = linkedMapOf<String, String>()
        val identities = mutableSetOf<String>()
        for (row in manifest.lineSequence().filter { it.isNotBlank() }) {
            if (row.startsWith(PREFIX)) {
                val (name, sha) = parse(row) ?: return emptyMap()
                if (!identities.add(name.substringBefore('.').lowercase(java.util.Locale.ROOT))) return emptyMap()
                retired[name] = sha
            } else {
                val fields = row.split(':')
                if (fields.size !in 2..4 || !namePattern.matches(fields[0]) || !hashPattern.matches(fields[1]) ||
                    PageRotationRecipe.parsePersisted(fields.getOrNull(2)) == null ||
                    PageQuadRecipe.parse(fields.getOrNull(3)) == null) return emptyMap()
                active.add(fields[0])
            }
        }
        return retired.filter { (name, sha) -> canClean(name, sha, active, sha) }
    }

    // Logical retirement only. The lease excludes cooperating owners, not
    // arbitrary filesystem writers. Never authorize path-based physical deletion.
    fun deferRecovery(manifest: String): Map<String, String> = recoveryCandidates(manifest)

    fun canClean(name: String, sha: String, activeNames: Set<String>, actualSha: String?): Boolean =
        parse("$PREFIX$name:$sha") != null &&
            activeNames.none { it.substringBefore('.').equals(name.substringBefore('.'), ignoreCase = true) } &&
            actualSha == sha
}


// A lock file remains in place across crashes; the OS releases its lock when the owner exits.
internal class WorkspaceLease private constructor(
    private val channel: java.nio.channels.FileChannel,
    private val lock: java.nio.channels.FileLock,
    private val identity: java.nio.file.Path
) : AutoCloseable {
    private var closed = false
    fun markDraining() = synchronized(Companion) {
        if (!closed) draining.add(identity)
        Unit
    }
    override fun close() = synchronized(Companion) {
        if (closed) return@synchronized
        closed = true
        try { lock.release() } finally {
            try { channel.close() } finally { draining.remove(identity); owners.remove(identity) }
        }
    }

    companion object {
        private val owners = mutableSetOf<java.nio.file.Path>()
        private val draining = mutableSetOf<java.nio.file.Path>()

        @Synchronized
        fun isDraining(root: java.nio.file.Path): Boolean {
            val identity = try { root.toRealPath() } catch (_: Exception) { return false }
            return identity in draining
        }

        @Synchronized
        fun acquireForHandoff(root: java.nio.file.Path): Pair<WorkspaceLease?, Boolean> {
            val lease = acquire(root)
            return lease to (lease == null && isDraining(root))
        }

        @Synchronized
        fun acquire(root: java.nio.file.Path): WorkspaceLease? {
            if (!java.nio.file.Files.isDirectory(root, java.nio.file.LinkOption.NOFOLLOW_LINKS)) return null
            val identity = try { root.toRealPath() } catch (_: Exception) { return null }
            if (identity in owners) return null
            val channel = try {
                java.nio.channels.FileChannel.open(identity.resolve("workspace.lock"),
                    java.nio.file.StandardOpenOption.CREATE, java.nio.file.StandardOpenOption.WRITE,
                    java.nio.file.LinkOption.NOFOLLOW_LINKS)
            } catch (_: Exception) { return null }
            return try {
                val lock = channel.tryLock()
                if (lock == null) { channel.close(); null } else {
                    owners.add(identity)
                    WorkspaceLease(channel, lock, identity)
                }
            } catch (_: Exception) { channel.close(); null }
        }
    }
}

// Advisory snapshot only: never grants cleanup permission. Logical bytes, not disk allocation.
internal object RetiredStorageInventory {
    data class Result(val counts: Map<String, Int>, val bytes: Long, val omitted: Int, val unreferenced: UnreferencedOriginalInventory.Result? = null) {
        val warning get() = bytes >= 256L * 1024 * 1024 || omitted > 0 ||
            counts.any { (key, value) -> key != "match" && value > 0 }
        fun summary(tr: Boolean = true): String {
            val labels = if (tr) listOf("Eşleşen SHA", "Değişmiş", "Eksik", "Bağlantı", "Belirsiz")
                else listOf("Matching SHA", "Changed", "Missing", "Linked", "Unknown")
            val keys = listOf("match", "changed", "missing", "linked", "unknown")
            val detail = keys.zip(labels).joinToString(", ") { (key, label) -> "$label: ${counts[key] ?: 0}" }
            val base = if (tr) "Emekli dosyalar: $bytes B (gözlenen mantıksal boyut); $detail; taranmadı=$omitted. " +
                (if (warning) "Depolama kontrolü gerekli. " else "") + "Silme yok."
            else "Retired files: $bytes B (observed logical size); $detail; not scanned=$omitted. " +
                (if (warning) "Storage review required. " else "") + "No deletion."
            return base + (unreferenced?.let { if (tr) " Referanssız aday: ${it.count}, ${it.bytes} B; eksik tarama=${it.incomplete}; gözlenen SHA-256=${it.observed}/${it.details.size} (kimlik doğrulaması değil)." else " Unreferenced candidates: ${it.count}, ${it.bytes} B; partial=${it.incomplete}; observed SHA-256=${it.observed}/${it.details.size} (not authentication)." } ?: "")
        }
    }

    fun inspect(root: java.nio.file.Path, manifest: String): Result {
        val candidates = RetiredAssetJournal.deferRecovery(manifest)
        val counts = linkedMapOf<String, Int>()
        var bytes = 0L
        var budget = 128L * 1024 * 1024
        val noFollow = java.nio.file.LinkOption.NOFOLLOW_LINKS
        fun attrs(path: java.nio.file.Path) = java.nio.file.Files.readAttributes(
            path, java.nio.file.attribute.BasicFileAttributes::class.java, noFollow)
        val safeRoot = try {
            generateSequence(root.toAbsolutePath().normalize()) { it.parent }
                .all { attrs(it).isDirectory && !attrs(it).isSymbolicLink }
        } catch (_: Exception) { false }
        for ((name, sha) in candidates.entries.take(512)) {
            var state = "unknown"
            if (safeRoot) try {
                val path = root.resolve(name)
                val before = attrs(path)
                state = when {
                    before.isSymbolicLink -> "linked"
                    !before.isRegularFile -> "unknown"
                    else -> {
                        bytes += before.size()
                        if (before.size() !in 1..minOf(64L * 1024 * 1024, budget)) "unknown"
                        else {
                            budget -= before.size()
                            val digest = java.security.MessageDigest.getInstance("SHA-256")
                            var remaining = before.size()
                            java.nio.file.Files.newByteChannel(path, setOf(java.nio.file.StandardOpenOption.READ, noFollow)).use { channel ->
                                val buffer = java.nio.ByteBuffer.allocate(8192)
                                while (remaining > 0) {
                                    buffer.clear()
                                    buffer.limit(minOf(remaining, buffer.capacity().toLong()).toInt())
                                    val n = channel.read(buffer)
                                    if (n <= 0) break
                                    remaining -= n
                                    digest.update(buffer.array(), 0, n)
                                }
                            }
                            val after = attrs(path)
                            if (remaining != 0L || !after.isRegularFile || before.size() != after.size() ||
                                before.lastModifiedTime() != after.lastModifiedTime() || before.fileKey() != after.fileKey()) "unknown"
                            else if (digest.digest().joinToString("") { "%02x".format(it) } == sha) "match" else "changed"
                        }
                    }
                }
            } catch (_: java.nio.file.NoSuchFileException) { state = "missing" }
              catch (_: Exception) { state = "unknown" }
            counts[state] = (counts[state] ?: 0) + 1
        }
        val known = candidates.size
        val omitted = (known - 512).coerceAtLeast(0) +
            if (known == 0 && manifest.lineSequence().any { it.startsWith(RetiredAssetJournal.PREFIX) }) 1 else 0
        return Result(counts, bytes, omitted, UnreferencedOriginalInventory.inspect(root, manifest))
    }
}

internal fun canRefreshStorageInventory(
    busy: Boolean,
    workspaceOpen: Boolean,
    ownsLease: Boolean,
    restored: Boolean
): Boolean = !busy && workspaceOpen && ownsLease && restored

internal enum class StorageRefreshOutcome { REFRESHED, FAILED, MANIFEST_CHANGED }

internal fun storageFreshnessWarning(
    turkish: Boolean,
    hasSnapshot: Boolean,
    stale: Boolean,
    refreshAvailable: Boolean,
    busy: Boolean,
    userRefreshInProgress: Boolean = false,
    outcome: StorageRefreshOutcome? = null
): String {
    if (userRefreshInProgress) return if (turkish) "Depolama envanteri yenileniyor." else "Refreshing storage inventory."
    val warning = if (turkish) "Gösterilen envanter eski olabilir." else "The displayed inventory may be out of date."
    val result = when (outcome) {
        StorageRefreshOutcome.REFRESHED -> if (turkish) "Depolama envanteri yenilendi." else "Storage inventory refreshed."
        StorageRefreshOutcome.FAILED -> if (turkish) "Depolama envanteri yenilenemedi." else "Storage inventory refresh failed."
        StorageRefreshOutcome.MANIFEST_CHANGED -> if (turkish) "Manifest değiştiği için yenileme uygulanmadı." else "Refresh discarded because the manifest changed."
        null -> null
    }
    if (result != null) return if (hasSnapshot && stale) "$result $warning" else result
    if (!hasSnapshot || !stale) return ""
    val guidance = when {
        refreshAvailable -> if (turkish) "Depolamayı yenileyin." else "Refresh storage."
        busy -> if (turkish) "Bir işlem sürüyor." else "An operation is in progress."
        else -> if (turkish) "Depolama şu anda yenilenemiyor." else "Storage refresh is currently unavailable."
    }
    return "$warning $guidance"
}

internal enum class InventoryFocusTarget { NONE, DISCLOSURE, REFRESH }

internal fun inventoryFocusTarget(
    focusWasInDetails: Boolean,
    hasCandidates: Boolean,
    refreshEnabled: Boolean
): InventoryFocusTarget = when {
    !focusWasInDetails -> InventoryFocusTarget.NONE
    hasCandidates -> InventoryFocusTarget.DISCLOSURE
    refreshEnabled -> InventoryFocusTarget.REFRESH
    else -> InventoryFocusTarget.NONE
}

// UI-thread confined admission gate. Invalidation never releases an in-flight scan.
internal class StorageRefreshGate {
    class Ticket internal constructor(internal val userInitiated: Boolean)
    private var active: Ticket? = null
    private var invalidated = false
    private var closed = false
    var stale = true
        private set
    val refreshing get() = active != null
    val userRefreshInProgress get() = active?.userInitiated == true
    var userRefreshOutcome: StorageRefreshOutcome? = null
        private set
    var detailsExpanded = false
        private set
    fun toggleDetails(hasDetails: Boolean) {
        if (!closed) detailsExpanded = hasDetails && !detailsExpanded
    }
    fun begin(userInitiated: Boolean = false): Ticket? {
        if (closed || active != null) return null
        invalidated = false
        stale = true
        userRefreshOutcome = null
        return Ticket(userInitiated).also { active = it }
    }
    fun invalidate() {
        invalidated = true
        stale = true
        userRefreshOutcome = null
    }
    fun owns(ticket: Ticket): Boolean = !closed && active === ticket
    fun complete(ticket: Ticket, sameManifest: Boolean, success: Boolean): Boolean {
        if (!owns(ticket)) return false
        active = null
        stale = invalidated || !sameManifest || !success
        if (ticket.userInitiated) {
            userRefreshOutcome = when {
                !success -> StorageRefreshOutcome.FAILED
                stale -> StorageRefreshOutcome.MANIFEST_CHANGED
                else -> StorageRefreshOutcome.REFRESHED
            }
        }
        if (!stale) detailsExpanded = false
        return !stale
    }
    fun close() {
        closed = true
        active = null
        stale = true
        userRefreshOutcome = null
    }
}

// Cache-level optimistic guard; not a filesystem CAS or a cross-process guarantee.
internal class ManifestCacheWriteGuard(initial: String?) {
    private var expected = initial
    var blocked = false
        private set
    fun permits(current: String?): Boolean {
        if (blocked || current != expected) { blocked = true; return false }
        return true
    }
    fun committed(next: String) { if (!blocked) expected = next }
    fun fail() { blocked = true }
}

// Advisory bounded observations; never a deletion or restore authorization.
internal object UnreferencedOriginalInventory {
    data class Candidate(val name: String, val bytes: Long, val state: String, val sha256: String? = null)
    data class Result(val count: Int, val bytes: Long, val incomplete: Boolean, val details: List<Candidate> = emptyList()) {
        val observed get() = details.count { it.sha256 != null }
        fun detailText(tr: Boolean): String = details.take(16).joinToString("\n") { candidate ->
            val status = when (candidate.state) {
                "observed" -> if (tr) "Gözlendi" else "Observed"
                "oversize" -> if (tr) "Boyut sınırı" else "Size limit"
                "budget" -> if (tr) "Okuma bütçesi" else "Read budget"
                "linked" -> if (tr) "Bağlantı" else "Linked"
                else -> if (tr) "Belirsiz" else "Unknown"
            }
            "${candidate.name} — ${candidate.bytes} B — $status — ${candidate.sha256 ?: "—"}"
        }
    }
    fun inspect(root: java.nio.file.Path, manifest: String): Result {
        var count = 0
        var bytes = 0L
        var incomplete = false
        val details = mutableListOf<Candidate>()
        var budget = 32L * 1024 * 1024
        val noFollow = java.nio.file.LinkOption.NOFOLLOW_LINKS
        fun attrs(path: java.nio.file.Path) = java.nio.file.Files.readAttributes(path,
            java.nio.file.attribute.BasicFileAttributes::class.java, noFollow)
        return try {
            if (manifest.length > 4 * 1024 * 1024 || manifest.toByteArray(Charsets.UTF_8).size > 4 * 1024 * 1024)
                return Result(0, 0, true)
            val referenced = mutableSetOf<String>()
            var rowBytes = 0L
            manifest.trimStart('\uFEFF').reader().buffered().use { reader ->
                while (true) {
                    val row = reader.readLine() ?: break
                    rowBytes += row.toByteArray(Charsets.UTF_8).size + 1L
                    if (rowBytes > 4L * 1024 * 1024) return Result(0, 0, true)
                    if (row.isBlank()) continue
                    val name = if (row.startsWith(RetiredAssetJournal.PREFIX)) {
                        RetiredAssetJournal.parse(row)?.first ?: return Result(0, 0, true)
                    } else {
                        val fields = row.split(':')
                        if (fields.size !in 2..4 || RetiredAssetJournal.parse("#retired:${fields[0]}:${fields[1]}") == null ||
                            PageRotationRecipe.parsePersisted(fields.getOrNull(2)) == null ||
                            PageQuadRecipe.parse(fields.getOrNull(3)) == null) return Result(0, 0, true)
                        fields[0]
                    }
                    referenced.add(name.substringBefore('.').lowercase(java.util.Locale.ROOT))
                }
            }
            if (!generateSequence(root.toAbsolutePath().normalize()) { it.parent }
                    .all { attrs(it).isDirectory && !attrs(it).isSymbolicLink }) return Result(0, 0, true)
            java.nio.file.Files.newDirectoryStream(root).use { entries ->
                var visited = 0
                for (path in entries) {
                    if (++visited > 512) { incomplete = true; break }
                    val name = path.fileName.toString()
                    if (RetiredAssetJournal.parse("#retired:$name:" + "0".repeat(64)) == null ||
                        name.substringBefore('.').lowercase(java.util.Locale.ROOT) in referenced) continue
                    val a = attrs(path)
                    if (!a.isRegularFile || a.isSymbolicLink) {
                        incomplete = true
                        if (details.size < 16) details.add(Candidate(name, 0, if (a.isSymbolicLink) "linked" else "unknown"))
                        continue
                    }
                    bytes = Math.addExact(bytes, a.size())
                    count++
                    if (details.size >= 16) { incomplete = true; continue }
                    val size = a.size()
                    var state = "unknown"
                    var sha: String? = null
                    if (size > 8L * 1024 * 1024) state = "oversize"
                    else if (size > budget) state = "budget"
                    else {
                        budget -= size
                        try {
                            val digest = java.security.MessageDigest.getInstance("SHA-256")
                            var remaining = size
                            java.nio.file.Files.newByteChannel(path, setOf(java.nio.file.StandardOpenOption.READ, noFollow)).use { channel ->
                                val buffer = java.nio.ByteBuffer.allocate(8192)
                                while (remaining > 0) {
                                    buffer.clear()
                                    buffer.limit(minOf(remaining, buffer.capacity().toLong()).toInt())
                                    val n = channel.read(buffer)
                                    if (n <= 0) break
                                    remaining -= n
                                    digest.update(buffer.array(), 0, n)
                                }
                                val after = attrs(path)
                                if (remaining == 0L && channel.size() == size && after.isRegularFile &&
                                    a.size() == after.size() && a.lastModifiedTime() == after.lastModifiedTime() &&
                                    a.fileKey() == after.fileKey()) {
                                    sha = digest.digest().joinToString("") { "%02x".format(it) }
                                    state = "observed"
                                }
                            }
                        } catch (_: Exception) { state = "unknown"; sha = null }
                    }
                    if (sha == null) incomplete = true
                    details.add(Candidate(name, size, state, sha))
                }
            }
            Result(count, bytes, incomplete, details.toList())
        } catch (_: Exception) { Result(count, bytes, true, details.toList()) }
    }
}
