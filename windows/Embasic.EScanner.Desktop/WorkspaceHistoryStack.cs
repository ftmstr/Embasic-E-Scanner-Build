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
