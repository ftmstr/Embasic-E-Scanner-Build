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

    // Caller holds the exclusive workspace lease throughout this operation.
    internal static Dictionary<string, string> Recover(string root, IEnumerable<string> manifest, long maxBytes)
    {
        var pending = RecoveryCandidates(manifest).ToDictionary(pair => pair.Key, pair => pair.Value);
        try
        {
            var rootAttributes = File.GetAttributes(root);
            if ((rootAttributes & System.IO.FileAttributes.ReparsePoint) != 0 ||
                (rootAttributes & System.IO.FileAttributes.Directory) == 0) return pending;
        }
        catch (IOException) { return pending; }
        catch (UnauthorizedAccessException) { return pending; }
        foreach (var candidate in pending.ToArray())
        {
            var path = Path.Combine(root, candidate.Key);
            try
            {
                var attributes = File.GetAttributes(path);
                var before = new FileInfo(path);
                if ((attributes & (System.IO.FileAttributes.ReparsePoint | System.IO.FileAttributes.Directory)) != 0 ||
                    before.Length is <= 0 || before.Length > maxBytes) continue;
                long length = before.Length;
                var modified = before.LastWriteTimeUtc;
                var created = before.CreationTimeUtc;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var digest = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[8192];
                    long total = 0;
                    int count;
                    while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (count > maxBytes - total || count > length - total) break;
                        total += count;
                        digest.AppendData(buffer, 0, count);
                    }
                    if (count != 0 || total != length ||
                        Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant() != candidate.Value) continue;
                }
                var after = new FileInfo(path);
                if ((after.Attributes & (System.IO.FileAttributes.ReparsePoint | System.IO.FileAttributes.Directory)) != 0 ||
                    after.Length != length || after.LastWriteTimeUtc != modified || after.CreationTimeUtc != created) continue;
                File.Delete(path);
                pending.Remove(candidate.Key);
            }
            catch (FileNotFoundException) { if (!File.Exists(path)) pending.Remove(candidate.Key); }
            catch (IOException) { /* retry on next startup */ }
            catch (UnauthorizedAccessException) { /* preserve original */ }
        }
        return pending;
    }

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
