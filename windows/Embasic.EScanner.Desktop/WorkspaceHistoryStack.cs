namespace Embasic.EScanner.Desktop;

internal sealed record WorkspacePageState(
    string PageId,
    int RotationDegrees = 0,
    PageQuadRecipe? Quad = null,
    PageFilterMode Filter = PageFilterMode.Original)
{
    internal PageQuadRecipe EffectiveQuad => Quad ?? PageQuadRecipe.Full;

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(PageId))
            throw new InvalidDataException("PageId cannot be blank");
        if (!PageRotationRecipe.IsValid(RotationDegrees))
            throw new InvalidDataException("Invalid page rotation");
        if (!EffectiveQuad.IsValid())
            throw new InvalidDataException("Invalid page crop quad");
    }
}

internal sealed record WorkspaceSnapshot(
    IReadOnlyList<WorkspacePageState> Pages,
    IReadOnlySet<string> SelectedPageIds);

internal sealed class WorkspaceHistoryStack
{
    private readonly int _maxDepth;
    private readonly List<WorkspaceSnapshot> _undo = new();
    private readonly List<WorkspaceSnapshot> _redo = new();

    internal WorkspaceSnapshot Current { get; private set; }
    internal bool CanUndo => _undo.Count > 0;
    internal bool CanRedo => _redo.Count > 0;

    internal WorkspaceHistoryStack(IEnumerable<WorkspacePageState> initialPages, int maxDepth = 50)
    {
        if (maxDepth <= 0) throw new ArgumentOutOfRangeException(nameof(maxDepth));
        _maxDepth = maxDepth;
        var list = initialPages.ToList();
        foreach (var p in list) p.Validate();
        if (list.Select(p => p.PageId).Distinct(StringComparer.Ordinal).Count() != list.Count)
            throw new InvalidDataException("Duplicate page ID");
        Current = new WorkspaceSnapshot(list, new HashSet<string>(StringComparer.Ordinal));
    }

    private void Commit(List<WorkspacePageState> nextPages, IReadOnlySet<string>? nextSelected = null)
    {
        if (nextPages.SequenceEqual(Current.Pages)) return;
        _undo.Add(Current);
        while (_undo.Count > _maxDepth) _undo.RemoveAt(0);
        _redo.Clear();
        var validIds = nextPages.Select(p => p.PageId).ToHashSet(StringComparer.Ordinal);
        var selSource = nextSelected ?? Current.SelectedPageIds;
        var filtered = selSource.Where(validIds.Contains).ToHashSet(StringComparer.Ordinal);
        Current = new WorkspaceSnapshot(nextPages, filtered);
    }

    internal void RecordEdits(IEnumerable<WorkspacePageState> nextPages)
    {
        var list = nextPages.ToList();
        foreach (var page in list) page.Validate();
        var ids = list.Select(p => p.PageId).ToHashSet(StringComparer.Ordinal);
        if (list.Count != Current.Pages.Count || !ids.SetEquals(Current.Pages.Select(p => p.PageId)))
            throw new InvalidDataException("Edit history cannot change page membership");
        Commit(list);
    }

    internal void RemovePage(string pageId) =>
        Commit(Current.Pages.Where(p => p.PageId != pageId).ToList());

    internal IReadOnlySet<string> RetainedPageIds() =>
        _undo.Concat(_redo).Append(Current).SelectMany(snapshot => snapshot.Pages)
            .Select(page => page.PageId).ToHashSet(StringComparer.Ordinal);

    internal void ToggleSelection(string pageId)
    {
        if (Current.Pages.All(p => p.PageId != pageId)) return;
        var next = new HashSet<string>(Current.SelectedPageIds, StringComparer.Ordinal);
        if (!next.Add(pageId)) next.Remove(pageId);
        Current = Current with { SelectedPageIds = next };
    }

    internal void SelectRange(int fromIndex, int toIndex)
    {
        if (Current.Pages.Count == 0) return;
        if (fromIndex < 0 || fromIndex >= Current.Pages.Count ||
            toIndex < 0 || toIndex >= Current.Pages.Count)
            throw new ArgumentOutOfRangeException(nameof(fromIndex));
        int lo = Math.Min(fromIndex, toIndex);
        int hi = Math.Max(fromIndex, toIndex);
        var next = new HashSet<string>(Current.SelectedPageIds, StringComparer.Ordinal);
        for (int i = lo; i <= hi; i++) next.Add(Current.Pages[i].PageId);
        Current = Current with { SelectedPageIds = next };
    }

    internal void ClearSelection() =>
        Current = Current with { SelectedPageIds = new HashSet<string>(StringComparer.Ordinal) };

    internal void DragMove(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= Current.Pages.Count ||
            toIndex < 0 || toIndex >= Current.Pages.Count)
            throw new ArgumentOutOfRangeException(nameof(fromIndex));
        if (fromIndex == toIndex) return;
        var next = Current.Pages.ToList();
        var moved = next[fromIndex];
        next.RemoveAt(fromIndex);
        next.Insert(toIndex, moved);
        Commit(next);
    }

    internal void RotateSelectedClockwise()
    {
        if (Current.SelectedPageIds.Count == 0) return;
        var next = Current.Pages.Select(p =>
            Current.SelectedPageIds.Contains(p.PageId)
                ? p with { RotationDegrees = PageRotationRecipe.Clockwise(p.RotationDegrees) }
                : p).ToList();
        Commit(next);
    }

    internal void SetFilterSelected(PageFilterMode mode)
    {
        if (Current.SelectedPageIds.Count == 0) return;
        var next = Current.Pages.Select(p =>
            Current.SelectedPageIds.Contains(p.PageId)
                ? p with { Filter = mode }
                : p).ToList();
        Commit(next);
    }

    internal void DeleteSelected()
    {
        if (Current.SelectedPageIds.Count == 0) return;
        var next = Current.Pages.Where(p => !Current.SelectedPageIds.Contains(p.PageId)).ToList();
        Commit(next, new HashSet<string>(StringComparer.Ordinal));
    }

    internal bool Undo()
    {
        if (_undo.Count == 0) return false;
        _redo.Add(Current);
        Current = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        return true;
    }

    internal bool Redo()
    {
        if (_redo.Count == 0) return false;
        _undo.Add(Current);
        Current = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        return true;
    }
}


internal static class RetiredAssetJournal
{
    internal const string Prefix = "#retired:";

    internal static bool TryParse(string row, out string name, out string sha)
    {
        name = sha = "";
        if (!row.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var fields = row[Prefix.Length..].Split(':');
        if (fields.Length != 2 ||
            !System.Text.RegularExpressions.Regex.IsMatch(fields[0], @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\.(jpg|png)$") ||
            !System.Text.RegularExpressions.Regex.IsMatch(fields[1], @"^[0-9a-f]{64}$")) return false;
        name = fields[0];
        sha = fields[1];
        return true;
    }

    internal static string Encode(string name, string sha)
    {
        var row = Prefix + name + ":" + sha;
        if (!TryParse(row, out _, out _)) throw new InvalidDataException("Invalid retirement record");
        return row;
    }

    internal static IReadOnlyDictionary<string, string> RecoveryCandidates(IEnumerable<string> manifest)
    {
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var retired = new Dictionary<string, string>(StringComparer.Ordinal);
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in manifest.Where(row => !string.IsNullOrWhiteSpace(row)))
        {
            if (row.StartsWith(Prefix, StringComparison.Ordinal))
            {
                if (!TryParse(row, out var name, out var sha) || !identities.Add(Path.GetFileNameWithoutExtension(name)))
                    return new Dictionary<string, string>();
                retired.Add(name, sha);
            }
            else
            {
                var fields = row.Split(':');
                if (fields.Length is not (2 or 3 or 4) ||
                    !TryParse(Prefix + fields[0] + ":" + fields[1], out _, out _) ||
                    !PageRotationRecipe.TryParse(fields.Length >= 3 ? fields[2] : null, out _) ||
                    !PageQuadRecipe.TryParse(fields.Length == 4 ? fields[3] : null, out _))
                    return new Dictionary<string, string>();
                active.Add(fields[0]);
            }
        }
        return retired.Where(pair => CanClean(pair.Key, pair.Value, active, pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    // Logical retirement only. A path-based check followed by deletion cannot
    // exclude an uncooperative writer. Preserve even absent paths for replay.
    internal static Dictionary<string, string> DeferRecovery(IEnumerable<string> manifest) =>
        RecoveryCandidates(manifest).ToDictionary(pair => pair.Key, pair => pair.Value);

    internal static bool CanClean(string name, string sha, IEnumerable<string> activeNames, string? actualSha) =>
        TryParse(Prefix + name + ":" + sha, out _, out _) &&
        !activeNames.Any(active => string.Equals(Path.GetFileNameWithoutExtension(active),
            Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase)) &&
        actualSha == sha;
}


internal static class WorkspaceLease
{
    internal static FileStream? Acquire(string root)
    {
        try
        {
            if ((File.GetAttributes(root) & System.IO.FileAttributes.ReparsePoint) != 0) return null;
            var path = Path.Combine(root, "workspace.lock");
            if (File.Exists(path) && (File.GetAttributes(path) & System.IO.FileAttributes.ReparsePoint) != 0)
                return null;
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}

// Advisory snapshot only: never grants cleanup permission. Logical bytes, not disk allocation.
internal static class RetiredStorageInventory
{
    internal sealed record Result(Dictionary<string, int> Counts, long Bytes, int Omitted, UnreferencedOriginalInventory.Result? Unreferenced = null)
    {
        internal bool Warning => Bytes >= 256L * 1024 * 1024 || Omitted > 0 ||
            Counts.Any(pair => pair.Key != "match" && pair.Value > 0);
        internal string Summary => LocalizedSummary(true);
        internal string LocalizedSummary(bool tr)
        {
            string[] keys = ["match", "changed", "missing", "linked", "unknown"];
            string[] labels = tr ? ["Eşleşen SHA", "Değişmiş", "Eksik", "Bağlantı", "Belirsiz"]
                : ["Matching SHA", "Changed", "Missing", "Linked", "Unknown"];
            string detail = string.Join(", ", keys.Zip(labels, (key, label) => $"{label}: {Counts.GetValueOrDefault(key)}"));
            string summary = tr
                ? $"Emekli dosyalar: {Bytes} B (gözlenen mantıksal boyut); {detail}; taranmadı={Omitted}. " +
                    (Warning ? "Depolama kontrolü gerekli. " : "") + "Silme yok."
                : $"Retired files: {Bytes} B (observed logical size); {detail}; not scanned={Omitted}. " +
                    (Warning ? "Storage review required. " : "") + "No deletion.";
            return summary + (Unreferenced is null ? "" : tr ? $" Referanssız aday: {Unreferenced.Count}, {Unreferenced.Bytes} B; eksik tarama={Unreferenced.Incomplete}; gözlenen SHA-256={Unreferenced.Observed}/{Unreferenced.Details?.Count ?? 0} (kimlik doğrulaması değil)." : $" Unreferenced candidates: {Unreferenced.Count}, {Unreferenced.Bytes} B; partial={Unreferenced.Incomplete}; observed SHA-256={Unreferenced.Observed}/{Unreferenced.Details?.Count ?? 0} (not authentication).");
        }
    }

    internal static Result Inspect(string root, IEnumerable<string> manifest)
    {
        var rows = manifest.ToArray();
        var candidates = RetiredAssetJournal.DeferRecovery(rows);
        var counts = new Dictionary<string, int>();
        long bytes = 0, budget = 128L * 1024 * 1024;
        bool safeRoot = true;
        try
        {
            for (DirectoryInfo? dir = new(Path.GetFullPath(root)); dir != null; dir = dir.Parent)
                if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) { safeRoot = false; break; }
        }
        catch (Exception) { safeRoot = false; }
        foreach (var (name, sha) in candidates.Take(512))
        {
            string state = "unknown";
            if (safeRoot) try
            {
                var path = Path.Combine(root, name);
                var attr = File.GetAttributes(path);
                if (attr.HasFlag(FileAttributes.ReparsePoint)) state = "linked";
                else if ((attr & (FileAttributes.Directory | FileAttributes.Device)) == 0)
                {
                    var before = new FileInfo(path);
                    long size = before.Length;
                    var modified = before.LastWriteTimeUtc;
                    bytes = checked(bytes + size);
                    if (size > 0 && size <= Math.Min(64L * 1024 * 1024, budget))
                    {
                        budget -= size;
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        using var digest = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                        var buffer = new byte[8192];
                        long remaining = size;
                        while (remaining > 0)
                        {
                            int n = stream.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                            if (n == 0) break;
                            remaining -= n;
                            digest.AppendData(buffer, 0, n);
                        }
                        var after = new FileInfo(path);
                        if (remaining == 0 && stream.Length == size && after.Length == size &&
                            after.LastWriteTimeUtc == modified && !after.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            state = Convert.ToHexString(digest.GetHashAndReset()).Equals(sha, StringComparison.OrdinalIgnoreCase) ? "match" : "changed";
                    }
                }
            }
            catch (FileNotFoundException) { state = "missing"; }
            catch (DirectoryNotFoundException) { state = "missing"; }
            catch (Exception) { state = "unknown"; }
            counts[state] = counts.GetValueOrDefault(state) + 1;
        }
        int omitted = Math.Max(0, candidates.Count - 512) +
            (candidates.Count == 0 && rows.Any(row => row.StartsWith(RetiredAssetJournal.Prefix, StringComparison.Ordinal)) ? 1 : 0);
        return new Result(counts, bytes, omitted, UnreferencedOriginalInventory.Inspect(root, rows));
    }
}

internal enum StorageRefreshOutcome { Refreshed, Failed, ManifestChanged }

internal static class StorageFreshness
{
    internal static string Warning(bool turkish, bool hasSnapshot, bool stale, bool refreshAvailable, bool busy,
        bool userRefreshInProgress = false, StorageRefreshOutcome? outcome = null)
    {
        if (userRefreshInProgress) return turkish ? "Depolama envanteri yenileniyor." : "Refreshing storage inventory.";
        var warning = turkish ? "Gösterilen envanter eski olabilir." : "The displayed inventory may be out of date.";
        var result = outcome switch
        {
            StorageRefreshOutcome.Refreshed => turkish ? "Depolama envanteri yenilendi." : "Storage inventory refreshed.",
            StorageRefreshOutcome.Failed => turkish ? "Depolama envanteri yenilenemedi." : "Storage inventory refresh failed.",
            StorageRefreshOutcome.ManifestChanged => turkish ? "Manifest değiştiği için yenileme uygulanmadı." : "Refresh discarded because the manifest changed.",
            _ => null
        };
        if (result != null) return hasSnapshot && stale ? $"{result} {warning}" : result;
        if (!hasSnapshot || !stale) return "";
        var guidance = refreshAvailable
            ? (turkish ? "Depolamayı yenileyin." : "Refresh storage.")
            : busy
                ? (turkish ? "Bir işlem sürüyor." : "An operation is in progress.")
                : (turkish ? "Depolama şu anda yenilenemiyor." : "Storage refresh is currently unavailable.");
        return $"{warning} {guidance}";
    }
}

internal enum InventoryFocusTarget { None, Disclosure, Refresh }

internal static class InventoryFocus
{
    internal static InventoryFocusTarget Target(bool focusWasInDetails, bool hasCandidates, bool refreshEnabled)
    {
        if (!focusWasInDetails) return InventoryFocusTarget.None;
        if (hasCandidates) return InventoryFocusTarget.Disclosure;
        return refreshEnabled ? InventoryFocusTarget.Refresh : InventoryFocusTarget.None;
    }
}

// UI-thread confined; stale or duplicate callbacks never publish a snapshot.
internal sealed class StorageRefreshGate
{
    internal sealed class Ticket(bool userInitiated)
    {
        internal bool UserInitiated { get; } = userInitiated;
    }
    private Ticket? _active;
    private bool _invalidated, _closed;
    internal bool Stale { get; private set; } = true;
    internal bool Refreshing => _active != null;
    internal bool UserRefreshInProgress => _active?.UserInitiated == true;
    internal StorageRefreshOutcome? UserRefreshOutcome { get; private set; }
    internal bool DetailsExpanded { get; private set; }
    internal void ToggleDetails(bool hasDetails)
    {
        if (!_closed) DetailsExpanded = hasDetails && !DetailsExpanded;
    }
    internal static bool CanRefresh(bool busy, bool workspaceOpen, bool ownsLease, bool restored) =>
        !busy && workspaceOpen && ownsLease && restored;
    internal Ticket? Begin(bool userInitiated = false)
    {
        if (_closed || _active != null) return null;
        _invalidated = false;
        Stale = true;
        UserRefreshOutcome = null;
        return _active = new Ticket(userInitiated);
    }
    internal void Invalidate()
    {
        _invalidated = true;
        Stale = true;
        UserRefreshOutcome = null;
    }
    internal bool Owns(Ticket ticket) => !_closed && ReferenceEquals(_active, ticket);
    internal bool Complete(Ticket ticket, bool sameManifest, bool success)
    {
        if (!Owns(ticket)) return false;
        _active = null;
        Stale = _invalidated || !sameManifest || !success;
        if (ticket.UserInitiated)
        {
            if (!success) UserRefreshOutcome = StorageRefreshOutcome.Failed;
            else if (Stale) UserRefreshOutcome = StorageRefreshOutcome.ManifestChanged;
            else UserRefreshOutcome = StorageRefreshOutcome.Refreshed;
        }
        if (!Stale) DetailsExpanded = false;
        return !Stale;
    }
    internal void Close()
    {
        _closed = true;
        _active = null;
        Stale = true;
        UserRefreshOutcome = null;
    }
}

internal static class StorageManifestSnapshot
{
    internal const int MaxBytes = 4 * 1024 * 1024;
    // Missing is distinct from an empty file. Other failures propagate.
    internal static byte[]? Read(string path)
    {
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                int n = input.Read(buffer, 0, Math.Min(buffer.Length, MaxBytes + 1 - (int)output.Length));
                if (n == 0) return output.ToArray();
                output.Write(buffer, 0, n);
                if (output.Length > MaxBytes) throw new IOException("Manifest read budget exceeded.");
            }
        }
        catch (FileNotFoundException) { return null; }
    }
    internal static bool Same(byte[]? before, byte[]? after) =>
        before == null ? after == null : after != null && before.AsSpan().SequenceEqual(after);

    internal static string[] Lines(byte[]? snapshot)
    {
        if (snapshot == null) return Array.Empty<string>();
        var text = new System.Text.UTF8Encoding(false, true).GetString(snapshot);
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        var lines = new List<string>();
        while (reader.ReadLine() is string line) lines.Add(line);
        return lines.ToArray();
    }
}

// Optimistic compare immediately before rename; external writers can still race it.
internal sealed class ManifestWriteGuard
{
    private byte[]? _expected;
    internal bool Blocked { get; private set; }
    internal ManifestWriteGuard(byte[]? initial) { _expected = initial?.ToArray(); }
    internal void Observe(byte[]? current) { if (!StorageManifestSnapshot.Same(_expected, current)) Blocked = true; }
    internal void Fail() { Blocked = true; }
    internal void Commit(string target, string stage)
    {
        if (Blocked) throw new IOException("Manifest save blocked; reopen workspace.");
        try
        {
            var next = StorageManifestSnapshot.Read(stage) ?? throw new IOException("Missing staged manifest.");
            if (!StorageManifestSnapshot.Same(_expected, StorageManifestSnapshot.Read(target)))
                throw new IOException("Manifest changed; reopen workspace.");
            File.Move(stage, target, true);
            _expected = next;
        }
        catch { Blocked = true; throw; }
    }
}

// No file contents opened; only bounded metadata observations.
internal static class UnreferencedOriginalInventory
{
    internal sealed record Candidate(string Name, long Bytes, string State, string? Sha256 = null);
    internal sealed record Result(int Count, long Bytes, bool Incomplete, IReadOnlyList<Candidate>? Details = null)
    {
        internal int Observed => Details?.Count(x => x.Sha256 != null) ?? 0;
        internal string DetailText(bool tr) => string.Join("\n", (Details ?? Array.Empty<Candidate>()).Take(16).Select(candidate =>
        {
            string status = candidate.State switch
            {
                "observed" => tr ? "Gözlendi" : "Observed",
                "oversize" => tr ? "Boyut sınırı" : "Size limit",
                "budget" => tr ? "Okuma bütçesi" : "Read budget",
                "linked" => tr ? "Bağlantı" : "Linked",
                _ => tr ? "Belirsiz" : "Unknown"
            };
            return $"{candidate.Name} — {candidate.Bytes} B — {status} — {candidate.Sha256 ?? "—"}";
        }));
    }
    internal static Result Inspect(string root, IEnumerable<string> manifest)
    {
        int count = 0; long bytes = 0; bool incomplete = false;
        var details = new List<Candidate>();
        long budget = 32L * 1024 * 1024;
        try
        {
            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long manifestBytes = 0;
            foreach (var row in manifest)
            {
                if (row.Length > 4 * 1024 * 1024) return new Result(0, 0, true);
                manifestBytes += System.Text.Encoding.UTF8.GetByteCount(row) + 1L;
                if (manifestBytes > 4 * 1024 * 1024) return new Result(0, 0, true);
                if (string.IsNullOrWhiteSpace(row)) continue;
                string name;
                if (row.StartsWith(RetiredAssetJournal.Prefix, StringComparison.Ordinal))
                {
                    if (!RetiredAssetJournal.TryParse(row, out name, out _)) return new Result(0, 0, true);
                }
                else
                {
                    var fields = row.Split(':');
                    if (fields.Length is not (2 or 3 or 4) ||
                        !RetiredAssetJournal.TryParse(RetiredAssetJournal.Prefix + fields[0] + ":" + fields[1], out name, out _) ||
                        !PageRotationRecipe.TryParse(fields.Length >= 3 ? fields[2] : null, out _) ||
                        !PageQuadRecipe.TryParse(fields.Length == 4 ? fields[3] : null, out _)) return new Result(0, 0, true);
                }
                referenced.Add(Path.GetFileNameWithoutExtension(name));
            }
            for (DirectoryInfo? dir = new(Path.GetFullPath(root)); dir != null; dir = dir.Parent)
                if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return new Result(0, 0, true);
            int visited = 0;
            foreach (var path in Directory.EnumerateFileSystemEntries(root))
            {
                if (++visited > 512) { incomplete = true; break; }
                var name = Path.GetFileName(path);
                if (!RetiredAssetJournal.TryParse(RetiredAssetJournal.Prefix + name + ":" + new string('0', 64), out _, out _) ||
                    referenced.Contains(Path.GetFileNameWithoutExtension(name))) continue;
                var attr = File.GetAttributes(path);
                if ((attr & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0)
                {
                    incomplete = true;
                    if (details.Count < 16) details.Add(new Candidate(name, 0, attr.HasFlag(FileAttributes.ReparsePoint) ? "linked" : "unknown"));
                    continue;
                }
                var before = new FileInfo(path);
                long size = before.Length;
                var modified = before.LastWriteTimeUtc;
                bytes = checked(bytes + size);
                count++;
                if (details.Count >= 16) { incomplete = true; continue; }
                string state = "unknown";
                string? sha = null;
                if (size > 8L * 1024 * 1024) state = "oversize";
                else if (size > budget) state = "budget";
                else
                {
                    budget -= size;
                    try
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        using var digest = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                        var buffer = new byte[8192];
                        long remaining = size;
                        while (remaining > 0)
                        {
                            int n = stream.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                            if (n == 0) break;
                            remaining -= n;
                            digest.AppendData(buffer, 0, n);
                        }
                        var after = new FileInfo(path);
                        if (remaining == 0 && stream.Length == size && after.Length == size &&
                            after.LastWriteTimeUtc == modified && (after.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) == 0)
                        {
                            sha = Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
                            state = "observed";
                        }
                    }
                    catch { state = "unknown"; sha = null; }
                }
                if (sha == null) incomplete = true;
                details.Add(new Candidate(name, size, state, sha));
            }
            return new Result(count, bytes, incomplete, details.AsReadOnly());
        }
        catch { return new Result(count, bytes, true, details.AsReadOnly()); }
    }
}
