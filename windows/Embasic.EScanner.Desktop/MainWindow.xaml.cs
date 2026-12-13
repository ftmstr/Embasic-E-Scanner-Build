using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Embasic.EScanner.Desktop;

/// <summary>
/// Unpackaged WinUI3 first vertical slice: local PNG/JPEG originals, thumbnails,
/// ordering, per-page PNG/JPEG, non-destructive rotation and manual crop.
/// No OCR, searchable PDF, or release packaging yet.
/// </summary>
public sealed partial class MainWindow : Window
{
    private sealed record ScanPage(string FileName, string Sha256,
        int RotationDegrees = 0, PageQuadRecipe? Quad = null);
    private readonly List<ScanPage> _pages = [];
    // Held for process lifetime so pending async work cannot outlive the lease.
    private static FileStream? _processLease;
    private readonly bool _ownsWorkspaceLease;
    private WorkspaceHistoryStack _history = new(Array.Empty<WorkspacePageState>());
    private readonly Dictionary<string, ScanPage> _retiredPages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _recoveredRetirements = new(StringComparer.Ordinal);


    // Call only after successful atomic manifest replacement.
    private Task PruneRetiredPagesAsync()
    {
        var active = _pages.Select(p => p.FileName).ToHashSet(StringComparer.Ordinal);
        foreach (var key in active) _retiredPages.Remove(key);
        var retained = _history.RetainedPageIds();
        foreach (var key in _retiredPages.Keys.Where(key => !retained.Contains(key)).ToArray())
        {
            _recoveredRetirements[key] = _retiredPages[key].Sha256;
            _retiredPages.Remove(key);
        }
        return Task.CompletedTask;
    }

    private IEnumerable<WorkspacePageState> EditStates() => _pages.Select(p =>
        new WorkspacePageState(p.FileName, p.RotationDegrees, p.Quad ?? PageQuadRecipe.Full));

    private void RefreshHistoryButtons()
    {
        UndoButton.IsEnabled = CanMutate && _history.CanUndo;
        RedoButton.IsEnabled = CanMutate && _history.CanRedo;
    }

    private void ResetHistory()
    {
        _history = new WorkspaceHistoryStack(EditStates());
        RefreshHistoryButtons();
    }

    private void RecordHistory()
    {
        _history.RecordEdits(EditStates());
        RefreshHistoryButtons();
    }

    private async Task CommitWorkspaceEditAsync(Action edit, string message)
    {
        if (!CanMutate) return;
        SetBusy(true);
        var previous = _pages.ToArray();
        try
        {
            edit();
            try { SaveOrder(); }
            catch
            {
                _pages.Clear();
                _pages.AddRange(previous);
                throw;
            }
            RecordHistory();
            await PruneRetiredPagesAsync();
            await RenderPagesAsync();
            StatusText.Text = message;
        }
        catch (Exception ex) { StatusText.Text = "Workspace: " + ex.GetType().Name; }
        finally { SetBusy(false); }
    }

    private async void Undo_Click(object sender, RoutedEventArgs e) => await ApplyHistoryAsync(true);
    private async void Redo_Click(object sender, RoutedEventArgs e) => await ApplyHistoryAsync(false);

    private async Task ApplyHistoryAsync(bool undo)
    {
        if (!CanMutate || !(undo ? _history.Undo() : _history.Redo())) return;
        SetBusy(true);
        var previous = _pages.ToArray();
        try
        {
            var originals = new Dictionary<string, ScanPage>(_retiredPages, StringComparer.Ordinal);
            foreach (var page in previous) originals[page.FileName] = page;
            var restored = _history.Current.Pages.Select(state => originals[state.PageId] with
            {
                RotationDegrees = state.RotationDegrees,
                Quad = state.EffectiveQuad
            }).ToList();
            _pages.Clear();
            _pages.AddRange(restored);
            var previousRetired = new Dictionary<string, ScanPage>(_retiredPages, StringComparer.Ordinal);
            var activeAfter = _pages.Select(p => p.FileName).ToHashSet(StringComparer.Ordinal);
            foreach (var page in previous)
                if (!activeAfter.Contains(page.FileName)) _retiredPages[page.FileName] = page;
            try { SaveOrder(); }
            catch
            {
                _pages.Clear();
                _pages.AddRange(previous);
                _retiredPages.Clear();
                foreach (var entry in previousRetired) _retiredPages.Add(entry.Key, entry.Value);
                if (undo) _history.Redo(); else _history.Undo();
                throw;
            }
            var active = _pages.Select(p => p.FileName).ToHashSet(StringComparer.Ordinal);
            foreach (var page in previous)
                if (!active.Contains(page.FileName)) _retiredPages[page.FileName] = page;
            await PruneRetiredPagesAsync();
            await RenderPagesAsync();
            StatusText.Text = _uiPrefs.Language == AppLanguage.Tr
                ? (undo ? "Düzenleme geri alındı." : "Düzenleme yinelendi.")
                : (undo ? "Edit undone." : "Edit redone.");
        }
        catch (Exception ex) { StatusText.Text = "Workspace: " + ex.GetType().Name; }
        finally { SetBusy(false); }
    }
    private readonly string _privateRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Embasic", "E-Scanner", "originals");
    private bool _busy;
    private bool _closed;
    private readonly StorageRefreshGate _storageGate = new();
    private ManifestWriteGuard? _manifestGuard;
    private bool CanMutate => !_busy && !_closed && _workspaceRestored && _manifestGuard?.Blocked == false;
    private bool CanRefreshStorage => StorageRefreshGate.CanRefresh(_busy, !_closed, _ownsWorkspaceLease, _workspaceRestored);
    private readonly List<Button> _mutationButtons = new();
    private RetiredStorageInventory.Result? _storageSnapshot;

    private void RenderStorageInventory()
    {
        if (_closed) return;
        bool tr = _uiPrefs.Language == AppLanguage.Tr;
        StorageInventoryText.Text = (_storageSnapshot?.LocalizedSummary(tr) ??
            (tr ? "Depolama özeti henüz yok." : "No storage snapshot yet.")) +
            (_manifestGuard?.Blocked == true ? (tr ? " Salt okunur mod: kayıt engellendi; çalışma alanını yeniden açın." : " Read-only mode: saving blocked; reopen workspace.") : "");
        bool refreshAvailable = CanRefreshStorage;
        var freshnessText = StorageFreshness.Warning(
            tr, _storageSnapshot != null, _storageGate.Stale, refreshAvailable, _busy,
            _storageGate.UserRefreshInProgress, _storageGate.UserRefreshOutcome);
        if (StorageFreshnessText.Text != freshnessText) StorageFreshnessText.Text = freshnessText;
        var detail = _storageSnapshot?.Unreferenced?.DetailText(tr) ?? "";
        var detailLabel = tr ? "Aday ayrıntıları (salt okunur)" : "Candidate details (read-only)";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StorageDetailScroll, detailLabel);
        StorageDetailText.Text = detail.Length == 0 ? "" : detailLabel + "\n" + detail;
        ToggleStorageDetailsButton.Visibility = detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ToggleStorageDetailsButton.Content = tr
            ? (_storageGate.DetailsExpanded ? "Aday ayrıntılarını gizle" : "Aday ayrıntılarını göster")
            : (_storageGate.DetailsExpanded ? "Hide candidate details" : "Show candidate details");
        RefreshStorageButton.Content = tr ? "Depolamayı yenile" : "Refresh storage";
        RefreshStorageButton.IsEnabled = refreshAvailable;
        bool showDetails = detail.Length != 0 && _storageGate.DetailsExpanded;
        if (!showDetails && StorageDetailScroll.Visibility == Visibility.Visible &&
            StorageDetailScroll.XamlRoot is XamlRoot root)
        {
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) as DependencyObject;
            while (focused is UIElement element && !ReferenceEquals(element, StorageDetailScroll))
                focused = VisualTreeHelper.GetParent(element);
            switch (InventoryFocus.Target(ReferenceEquals(focused, StorageDetailScroll),
                ToggleStorageDetailsButton.Visibility == Visibility.Visible, RefreshStorageButton.IsEnabled))
            {
                case InventoryFocusTarget.Disclosure:
                    ToggleStorageDetailsButton.Focus(FocusState.Keyboard);
                    break;
                case InventoryFocusTarget.Refresh:
                    RefreshStorageButton.Focus(FocusState.Keyboard);
                    break;
            }
        }
        StorageDetailScroll.Visibility = showDetails ? Visibility.Visible : Visibility.Collapsed;
        AddImagesButton.IsEnabled = CanMutate;
        if (_manifestGuard?.Blocked != false) foreach (var button in _mutationButtons) button.IsEnabled = false;
    }

    private void ToggleStorageDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_closed || ToggleStorageDetailsButton.Visibility != Visibility.Visible) return;
        _storageGate.ToggleDetails(true);
        RenderStorageInventory();
    }

    private async void RefreshStorage_Click(object sender, RoutedEventArgs e)
    {
        if (!CanRefreshStorage) return;
        var ticket = _storageGate.Begin(userInitiated: true);
        if (ticket == null) return;
        SetBusy(true);
        bool ownsCompletion = false;
        try
        {
            var result = await Task.Run(() =>
            {
                var before = StorageManifestSnapshot.Read(ManifestPath);
                var inventory = RetiredStorageInventory.Inspect(_privateRoot, StorageManifestSnapshot.Lines(before));
                return (Inventory: inventory, Before: before, Same: StorageManifestSnapshot.Same(before, StorageManifestSnapshot.Read(ManifestPath)));
            });
            if (_closed || !_storageGate.Owns(ticket)) return;
            ownsCompletion = true;
            _manifestGuard?.Observe(result.Before);
            if (!result.Same) _manifestGuard?.Fail();
            if (_storageGate.Complete(ticket, result.Same, true))
            {
                _storageSnapshot = result.Inventory;
            }
        }
        catch
        {
            if (_closed || !_storageGate.Owns(ticket)) return;
            ownsCompletion = true;
            _manifestGuard?.Fail();
            _storageGate.Complete(ticket, false, false);
        }
        finally { if (ownsCompletion && !_closed) SetBusy(false); }
    }
    private bool _workspaceRestored;
    private UiPreferencesState _uiPrefs = new();
    private const long MaxBytes = 64L * 1024L * 1024L;
    private const int MaxPages = 100;

    public MainWindow()
    {
        InitializeComponent();
        Closed += (_, _) => { _closed = true; _storageGate.Close(); };
        Directory.CreateDirectory(_privateRoot);
        if (_processLease != null || (_processLease = WorkspaceLease.Acquire(_privateRoot)) == null)
        {
            SetBusy(true, "Çalışma alanı başka bir oturumda açık.");
            AddImagesButton.IsEnabled = false;
            return;
        }
        _ownsWorkspaceLease = true;
        LoadUiPreferences();
        ApplyLocalizationAndTheme();
        PageStack.Loaded += async (_, _) => await RestoreAsync();
    }

    private string ManifestPath => Path.Combine(_privateRoot, "workspace-v1.txt");
    private string UiPrefsPath => Path.Combine(_privateRoot, "ui-prefs-v1.txt");

    private void LoadUiPreferences()
    {
        try
        {
            if (File.Exists(UiPrefsPath))
                _uiPrefs = UiPreferencesState.Decode(File.ReadAllText(UiPrefsPath, Encoding.UTF8));
        }
        catch { _uiPrefs = new UiPreferencesState(); }
    }

    private void SaveUiPreferences()
    {
        try
        {
            File.WriteAllText(UiPrefsPath, _uiPrefs.Encode(), Encoding.UTF8);
        }
        catch { /* non-fatal preference write */ }
    }

    private EffectiveTheme CurrentEffectiveTheme() =>
        _uiPrefs.Theme.Resolve(RootGrid.ActualTheme == ElementTheme.Dark);

    private static Windows.UI.Color ArgbToWinUiColor(uint argb) => Windows.UI.Color.FromArgb(
        (byte)((argb >> 24) & 0xFF),
        (byte)((argb >> 16) & 0xFF),
        (byte)((argb >> 8) & 0xFF),
        (byte)(argb & 0xFF));

    private void ApplyLocalizationAndTheme()
    {
        var lang = _uiPrefs.Language;
        RenderStorageInventory();
        RootGrid.RequestedTheme = _uiPrefs.Theme switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        var tokens = ThemeColorTokens.ForEffectiveTheme(CurrentEffectiveTheme());
        BrandText.Foreground = new SolidColorBrush(ArgbToWinUiColor(tokens.PrimaryArgb));
        BrandText.Text = AppStrings.Get(StringKey.AppBrand, lang);
        TitleText.Text = AppStrings.Get(StringKey.WorkspaceTitle, lang);
        SubtitleText.Text = AppStrings.Get(StringKey.WorkspaceSubtitle, lang);
        AddImagesButton.Content = AppStrings.Get(StringKey.AddImages, lang);
        SavePdfButton.Content = AppStrings.Get(StringKey.SavePdf, lang);
        UndoButton.Content = lang == AppLanguage.Tr ? "Geri al" : "Undo";
        RedoButton.Content = lang == AppLanguage.Tr ? "Yinele" : "Redo";
        LanguageToggleButton.Content = $"{AppStrings.Get(StringKey.LanguageLabel, lang)}: {lang.Code().ToUpperInvariant()}";
        ThemeToggleButton.Content = AppStrings.Format(
            StringKey.ThemeModeCycle, lang, AppStrings.ThemeDisplayName(_uiPrefs.Theme, lang));
        PageCount.Text = AppStrings.Format(StringKey.PageCount, lang, _pages.Count);
    }

    private async void LanguageToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _uiPrefs = _uiPrefs with { Language = _uiPrefs.Language.Toggle() };
        SaveUiPreferences();
        ApplyLocalizationAndTheme();
        await RenderPagesAsync();
    }

    private async void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _uiPrefs = _uiPrefs with { Theme = _uiPrefs.Theme.Next() };
        SaveUiPreferences();
        ApplyLocalizationAndTheme();
        await RenderPagesAsync();
    }

    private async Task RestoreAsync()
    {
        if (_busy || _workspaceRestored) return;
        var ticket = _storageGate.Begin();
        if (ticket == null) return;
        SetBusy(true, "Yerel sayfalar doğrulanıyor…");
        try
        {
            var before = await Task.Run(() => StorageManifestSnapshot.Read(ManifestPath));
            var startupInventory = before == null
                ? await Task.Run(() => RetiredStorageInventory.Inspect(_privateRoot, Array.Empty<string>()))
                : new RetiredStorageInventory.Result(new Dictionary<string, int>(), 0, 0);
            if (before != null)
            {
                var restoredIds = _pages.Select(p => Path.GetFileNameWithoutExtension(p.FileName))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var manifest = StorageManifestSnapshot.Lines(before);
                foreach (var entry in manifest)
                {
                    if (entry.StartsWith(RetiredAssetJournal.Prefix, StringComparison.Ordinal))
                    {
                        if (RetiredAssetJournal.TryParse(entry, out var name, out var sha))
                            _recoveredRetirements[name] = sha;
                        continue;
                    }
                    if (_pages.Count == MaxPages) continue;
                    var chunks = entry.Split(':');
                    if (chunks.Length is not (2 or 3 or 4) ||
                        !System.Text.RegularExpressions.Regex.IsMatch(
                            chunks[0], @"^[0-9a-fA-F-]{36}\.(jpg|png)$") ||
                        !System.Text.RegularExpressions.Regex.IsMatch(
                            chunks[1], @"^[0-9a-f]{64}$") ||
                        !PageRotationRecipe.TryParse(chunks.Length >= 3 ? chunks[2] : null,
                            out int rotation) ||
                        !PageQuadRecipe.TryParse(chunks.Length == 4 ? chunks[3] : null,
                            out var quad)) continue;
                    var identity = Path.GetFileNameWithoutExtension(chunks[0]);
                    if (restoredIds.Contains(identity)) continue;
                    var path = Path.Combine(_privateRoot, chunks[0]);
                    if (File.Exists(path) && new FileInfo(path).Length is > 0 and <= MaxBytes &&
                        await DigestAsync(path) == chunks[1])
                    {
                        _pages.Add(new ScanPage(chunks[0], chunks[1], rotation, quad));
                        restoredIds.Add(identity);
                    }
                }
                // Do not carry ambiguous/active-alias journal records into a later rewritten manifest.
                _recoveredRetirements.Clear();
                var pending = RetiredAssetJournal.DeferRecovery(manifest);
                var inventory = await Task.Run(() => RetiredStorageInventory.Inspect(_privateRoot, manifest));
                startupInventory = inventory;
                foreach (var candidate in pending) _recoveredRetirements[candidate.Key] = candidate.Value;
            }
            var same = await Task.Run(() => StorageManifestSnapshot.Same(before, StorageManifestSnapshot.Read(ManifestPath)));
            if (_closed) return;
            _manifestGuard = new ManifestWriteGuard(before);
            if (!same) _manifestGuard.Fail();
            if (_storageGate.Complete(ticket, same, true)) _storageSnapshot = startupInventory;
            ResetHistory();
            _workspaceRestored = true;
            await RenderPagesAsync();
            StatusText.Text = $"{_pages.Count} sayfa hazır (yerel çalışma alanı).";
        }
        catch (Exception e) { _storageGate.Complete(ticket, false, false); if (!_closed) StatusText.Text = "Çalışma alanı okunamadı: " + e.GetType().Name; }
        finally { if (!_closed) SetBusy(false); }
    }

    private async void AddImages_Click(object sender, RoutedEventArgs e)
    {
        if (!CanMutate) return;
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".png");
        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var picked = await picker.PickMultipleFilesAsync();
        if (picked is null || picked.Count == 0 || !CanMutate) return;
        SetBusy(true, "Görseller uygulama içine kopyalanıyor…");
        int imported = 0, refused = 0;
        var previous = _pages.ToArray();
        try
        {
            foreach (var source in picked.Take(MaxPages - _pages.Count))
            {
                try
                {
                    var result = await CopyPrivateAsync(source);
                    _pages.Add(result);
                    imported++;
                }
                catch (Exception) { refused++; }
            }
            try { SaveOrder(); }
            catch { _pages.Clear(); _pages.AddRange(previous); throw; }
            if (imported > 0) ResetHistory();
            await PruneRetiredPagesAsync();
            await RenderPagesAsync();
            StatusText.Text = $"{imported} görsel eklendi, {refused} reddedildi.";
        }
        catch (Exception ex) { StatusText.Text = "Workspace: " + ex.GetType().Name; }
        finally { SetBusy(false); }
    }

    private async void SavePdf_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _pages.Count == 0) return;
        var picker = new FileSavePicker();
        picker.FileTypeChoices.Add("PDF dosyası", new List<string> { ".pdf" });
        picker.SuggestedFileName = "Embasic-Scan";
        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        SetBusy(true, "PDF geçici dosyada oluşturuluyor ve yeniden açılarak doğrulanıyor…");
        try
        {
            // Validate immutable private images before writing anything.
            var pagesToExport = new List<RasterPdfPage>();
            foreach (var page in _pages)
            {
                string image = Path.Combine(_privateRoot, page.FileName);
                if (await DigestAsync(image) != page.Sha256)
                    throw new InvalidDataException("Orijinal dosya SHA-256 uyuşmuyor");
                if (!PageRotationRecipe.IsValid(page.RotationDegrees) ||
                    !(page.Quad ?? PageQuadRecipe.Full).IsValid())
                    throw new InvalidDataException("Invalid non-destructive transform recipe");
                pagesToExport.Add(new RasterPdfPage(image, page.RotationDegrees,
                    page.Quad ?? PageQuadRecipe.Full));
            }
            if (string.IsNullOrWhiteSpace(file.Path))
                throw new InvalidDataException("Bu konumdaki dosya doğrudan yazılamıyor");
            int count = await RasterPdfWriter.ExportVerifiedPagesAsync(pagesToExport, file.Path);
            StatusText.Text = $"A4 PDF kaydedildi: {count} sayfa. (OCR yok.)";
        }
        catch (Exception error)
        {
            StatusText.Text = "PDF kaydedilemedi: " + error.GetType().Name +
                ". Doğrulama başarısızsa mevcut hedef korunur.";
        }
        finally { SetBusy(false); }
    }

    private async Task ExportPageImageAsync(int index, PageImageFormat format)
    {
        if (_busy || index < 0 || index >= _pages.Count) return;
        var page = _pages[index];
        var picker = new FileSavePicker();
        string extension = format == PageImageFormat.Jpeg ? ".jpg" : ".png";
        picker.FileTypeChoices.Add(format == PageImageFormat.Jpeg
            ? "JPEG görüntüsü" : "PNG görüntüsü", new List<string> { extension });
        picker.SuggestedFileName = $"Embasic-Scan-{index + 1:D3}";
        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        SetBusy(true, "Görüntü geçici dosyaya kodlanıyor ve doğrulanıyor…");
        try
        {
            if (string.IsNullOrWhiteSpace(file.Path))
                throw new InvalidDataException("Yalnız yerel dosya hedefi destekleniyor");
            string original = Path.Combine(_privateRoot, page.FileName);
            if (!File.Exists(original) || await DigestAsync(original) != page.Sha256)
                throw new InvalidDataException("Orijinal SHA-256 uyuşmuyor");
            await PageImageExporter.ExportVerifiedAsync(
                new RasterPdfPage(original, page.RotationDegrees, page.Quad),
                file.Path, format);
            StatusText.Text = $"{(format == PageImageFormat.Jpeg ? "JPG" : "PNG")} " +
                $"kaydedildi: sayfa {index + 1}. Yerel dosya staging doğrulandı.";
        }
        catch (Exception error)
        {
            StatusText.Text = "Görsel kaydedilemedi: " + error.GetType().Name +
                ". Yayımlama öncesi hata varsa mevcut hedef korunur.";
        }
        finally { SetBusy(false); }
    }

    private async Task<ScanPage> CopyPrivateAsync(StorageFile source)
    {
        var path = source.Path;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new IOException("Yalnız yerel dosyalar destekleniyor");
        var length = new FileInfo(path).Length;
        if (length < 1 || length > MaxBytes) throw new IOException("64MiB dosya sınırı");
        var temporary = Path.Combine(_privateRoot, "in-" + Guid.NewGuid().ToString("N") + ".tmp");
        string? permanent = null;
        try
        {
            await using (var input = File.OpenRead(path))
            await using (var output = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                FileOptions.WriteThrough | FileOptions.Asynchronous))
            {
                await input.CopyToAsync(output);
                await output.FlushAsync();
            }
            string ext = SniffExtension(temporary)
                ?? throw new IOException("Yalnız geçerli JPEG/PNG");
            string id = Guid.NewGuid().ToString("D");
            string name = $"{id}.{ext}";
            permanent = Path.Combine(_privateRoot, name);
            File.Move(temporary, permanent); // same-private-directory, no overwrite
            string digest = await DigestAsync(permanent);
            return new ScanPage(name, digest);
        }
        catch
        {
            if (permanent is not null && File.Exists(permanent)) File.Delete(permanent);
            throw;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static string? SniffExtension(string file)
    {
        Span<byte> prefix = stackalloc byte[8];
        using var fs = File.OpenRead(file);
        if (fs.Read(prefix) != prefix.Length) return null;
        if (prefix[0] == 0xFF && prefix[1] == 0xD8) return "jpg";
        if (prefix.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return "png";
        return null;
    }

    private static async Task<string> DigestAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        var bytes = await SHA256.HashDataAsync(fs);
        return Convert.ToHexStringLower(bytes);
    }

    private async Task RenderPagesAsync()
    {
        PageStack.Children.Clear();
        _mutationButtons.Clear();
        var lang = _uiPrefs.Language;
        var cardTokens = ThemeColorTokens.ForEffectiveTheme(CurrentEffectiveTheme());
        PageCount.Text = AppStrings.Format(StringKey.PageCount, lang, _pages.Count);
        SavePdfButton.IsEnabled = !_busy && _pages.Count > 0;
        for (int index = 0; index < _pages.Count; index++)
        {
            var page = _pages[index];
            var card = new Border {
                Background = new SolidColorBrush(ArgbToWinUiColor(cardTokens.SurfaceVariantArgb)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            var thumbnail = new Image {
                // Square preview allocation prevents 90° render transforms
                // spilling into adjacent workspace controls.
                Width = 120, Height = 120, Stretch = Stretch.Uniform,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
                RenderTransform = new RotateTransform { Angle = page.RotationDegrees }
            };
            var bitmap = new BitmapImage { DecodePixelWidth = 240 };
            var file = await StorageFile.GetFileFromPathAsync(
                Path.Combine(_privateRoot, page.FileName));
            using (var stream = await file.OpenReadAsync())
                await bitmap.SetSourceAsync(stream);
            thumbnail.Source = bitmap;
            row.Children.Add(thumbnail);
            var controls = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            controls.Children.Add(new TextBlock {
                Text = $"{AppStrings.Format(StringKey.PageTitle, lang, index + 1)} · {page.FileName[(page.FileName.LastIndexOf('.') + 1)..].ToUpperInvariant()}",
                FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });
            controls.Children.Add(new TextBlock {
                Text = $"Döndürme: {page.RotationDegrees}° · " +
                    ((page.Quad ?? PageQuadRecipe.Full).IsFullFrame ?
                    "Kırpma yok" : "4-köşe kırpma") + " · Orijinal korunur",
                Opacity = 0.7
            });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            int selected = index;
            var up = new Button { Content = "↑", IsEnabled = _manifestGuard?.Blocked == false && index > 0 };
            up.Click += async (_, _) => await MovePageAsync(selected, selected - 1);
            var down = new Button { Content = "↓", IsEnabled = _manifestGuard?.Blocked == false && index < _pages.Count - 1 };
            down.Click += async (_, _) => await MovePageAsync(selected, selected + 1);
            var delete = new Button { Content = AppStrings.Get(StringKey.DeletePage, lang), IsEnabled = _manifestGuard?.Blocked == false };
            delete.Click += async (_, _) => await RemovePageAsync(selected);
            buttons.Children.Add(up);
            buttons.Children.Add(down);
            buttons.Children.Add(delete);
            controls.Children.Add(buttons);
            var editButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var rotate = new Button { Content = AppStrings.Get(StringKey.Rotate90, lang), IsEnabled = _manifestGuard?.Blocked == false };
            rotate.Click += async (_, _) => await RotatePageAsync(selected);
            var reset = new Button { Content = AppStrings.Get(StringKey.ResetRotation, lang), IsEnabled = _manifestGuard?.Blocked == false && page.RotationDegrees != 0 };
            reset.Click += async (_, _) => await ResetPageRotationAsync(selected);
            editButtons.Children.Add(rotate);
            editButtons.Children.Add(reset);
            var crop = new Button { Content = AppStrings.Get(StringKey.Crop4Corners, lang), IsEnabled = _manifestGuard?.Blocked == false };
            crop.Click += async (_, _) => await EditQuadAsync(selected);
            editButtons.Children.Add(crop);
            _mutationButtons.AddRange(new[] { up, down, delete, rotate, reset, crop });
            controls.Children.Add(editButtons);
            var exportButtons = new StackPanel {
                Orientation = Orientation.Horizontal, Spacing = 8
            };
            var saveJpg = new Button { Content = AppStrings.Get(StringKey.ExportJpeg, lang) };
            saveJpg.Click += async (_, _) =>
                await ExportPageImageAsync(selected, PageImageFormat.Jpeg);
            var savePng = new Button { Content = AppStrings.Get(StringKey.ExportPng, lang) };
            savePng.Click += async (_, _) =>
                await ExportPageImageAsync(selected, PageImageFormat.Png);
            exportButtons.Children.Add(saveJpg);
            exportButtons.Children.Add(savePng);
            controls.Children.Add(exportButtons);
            row.Children.Add(controls);
            card.Child = row;
            PageStack.Children.Add(card);
        }
    }

    private async Task EditQuadAsync(int index)
    {
        if (!CanMutate || index < 0 || index >= _pages.Count) return;
        var page = _pages[index];
        var file = await StorageFile.GetFileFromPathAsync(
            Path.Combine(_privateRoot, page.FileName));
        var bitmap = new BitmapImage { DecodePixelWidth = 500 };
        using (var stream = await file.OpenReadAsync())
            await bitmap.SetSourceAsync(stream);
        if (bitmap.PixelWidth < 1 || bitmap.PixelHeight < 1)
        {
            StatusText.Text = "Görüntü geometrisi okunamadı; kırpma uygulanmadı.";
            return;
        }
        double scale = Math.Min(360.0 / bitmap.PixelWidth, 440.0 / bitmap.PixelHeight);
        double viewW = bitmap.PixelWidth * scale, viewH = bitmap.PixelHeight * scale;
        var image = new Image {
            Width = viewW, Height = viewH, Source = bitmap, Stretch = Stretch.Fill
        };
        var canvas = new Canvas {
            Width = viewW, Height = viewH,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };
        var frame = new Grid { Width = viewW, Height = viewH };
        frame.Children.Add(image);
        frame.Children.Add(canvas);
        PageQuadRecipe draft = page.Quad ?? PageQuadRecipe.Full;
        int active = -1;
        void RenderHandles()
        {
            canvas.Children.Clear();
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Line {
                    X1 = draft.X(i) * viewW, Y1 = draft.Y(i) * viewH,
                    X2 = draft.X(j) * viewW, Y2 = draft.Y(j) * viewH,
                    Stroke = new SolidColorBrush(Microsoft.UI.Colors.DeepSkyBlue),
                    StrokeThickness = 3
                });
                var knob = new Microsoft.UI.Xaml.Shapes.Ellipse {
                    Width = 22, Height = 22,
                    Fill = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue),
                    Stroke = new SolidColorBrush(Microsoft.UI.Colors.White),
                    StrokeThickness = 2
                };
                Canvas.SetLeft(knob, draft.X(i) * viewW - 11);
                Canvas.SetTop(knob, draft.Y(i) * viewH - 11);
                canvas.Children.Add(knob);
            }
        }
        RenderHandles();
        canvas.PointerPressed += (_, args) =>
        {
            var p = args.GetCurrentPoint(canvas).Position;
            double best = 45.0 * 45.0;
            active = -1;
            for (int i = 0; i < 4; i++)
            {
                double dx = p.X - draft.X(i) * viewW;
                double dy = p.Y - draft.Y(i) * viewH;
                double d2 = dx * dx + dy * dy;
                if (d2 < best) { best = d2; active = i; }
            }
            if (active >= 0) canvas.CapturePointer(args.Pointer);
        };
        canvas.PointerMoved += (_, args) =>
        {
            if (active < 0) return;
            var pos = args.GetCurrentPoint(canvas).Position;
            int nx = (int)Math.Round(Math.Clamp(pos.X / viewW * 1000.0, 0, 1000));
            int ny = (int)Math.Round(Math.Clamp(pos.Y / viewH * 1000.0, 0, 1000));
            var candidate = draft.Moved(active, nx, ny);
            if (candidate is not null)
            {
                draft = candidate;
                RenderHandles();
            }
        };
        canvas.PointerReleased += (_, args) =>
        {
            active = -1;
            canvas.ReleasePointerCapture(args.Pointer);
        };
        canvas.PointerCanceled += (_, _) => { active = -1; };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock {
            Text = "Mavi köşeleri sürükleyin. Katlanan veya çok küçük alanlar reddedilir.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(frame);
        var dialog = new ContentDialog {
            XamlRoot = Content.XamlRoot,
            Title = "Manuel 4-köşe kırpma",
            Content = panel,
            PrimaryButtonText = "Uygula",
            SecondaryButtonText = "Sıfırla",
            CloseButtonText = "İptal",
            DefaultButton = ContentDialogButton.Primary
        };
        var result = await dialog.ShowAsync();
        if (result is not (ContentDialogResult.Primary or ContentDialogResult.Secondary))
            return;
        if (result == ContentDialogResult.Secondary)
            draft = PageQuadRecipe.Full;
        if (!draft.IsValid())
        {
            StatusText.Text = "Geçersiz kırpma reddedildi.";
            return;
        }
        int current = _pages.FindIndex(p => p.FileName == page.FileName);
        if (current < 0 || !CanMutate) return;
        await CommitWorkspaceEditAsync(
            () => _pages[current] = _pages[current] with { Quad = draft },
            draft.IsFullFrame ? "Dört-köşe kırpma sıfırlandı."
                : "Dört köşe kaydedildi; orijinal değişmedi, PDF'de uygulanır.");
    }

    private async Task MovePageAsync(int from, int to)
    {
        if (!CanMutate || from < 0 || from >= _pages.Count || to < 0 || to >= _pages.Count || from == to) return;
        await CommitWorkspaceEditAsync(() =>
        {
            var page = _pages[from];
            _pages.RemoveAt(from);
            _pages.Insert(to, page);
        }, "Sayfa sırası güncellendi.");
    }

    private async Task RotatePageAsync(int index)
    {
        if (!CanMutate || index < 0 || index >= _pages.Count) return;
        var rotation = PageRotationRecipe.Clockwise(_pages[index].RotationDegrees);
        await CommitWorkspaceEditAsync(
            () => _pages[index] = _pages[index] with { RotationDegrees = rotation },
            $"Sayfa {index + 1}: {rotation}° döndürüldü.");
    }

    private async Task ResetPageRotationAsync(int index)
    {
        if (!CanMutate || index < 0 || index >= _pages.Count) return;
        await CommitWorkspaceEditAsync(
            () => _pages[index] = _pages[index] with { RotationDegrees = 0 },
            $"Sayfa {index + 1}: orijinal yönde.");
    }

    private async Task RemovePageAsync(int index)
    {
        if (!CanMutate || index < 0 || index >= _pages.Count) return;
        SetBusy(true);
        var page = _pages[index];
        try
        {
            _pages.RemoveAt(index);
            _retiredPages[page.FileName] = page;
            try { SaveOrder(); }
            catch
            {
                _pages.Insert(index, page);
                _retiredPages.Remove(page.FileName);
                throw;
            }
            _history.RemovePage(page.FileName);
            await PruneRetiredPagesAsync();
            await RenderPagesAsync();
            StatusText.Text = _uiPrefs.Language == AppLanguage.Tr
                ? "Sayfa silindi; oturumda geri alınabilir." : "Page removed; undo available in this session.";
        }
        catch (Exception ex) { StatusText.Text = "Workspace: " + ex.GetType().Name; }
        finally { SetBusy(false); }
    }

    private void SaveOrder()
    {
        var stage = Path.Combine(_privateRoot, "workspace-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var activeIds = _pages.Select(p => Path.GetFileNameWithoutExtension(p.FileName))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var retirements = new Dictionary<string, string>(_recoveredRetirements, StringComparer.Ordinal);
            foreach (var page in _retiredPages.Values) retirements[page.FileName] = page.Sha256;
            var rows = retirements.Where(pair => !activeIds.Contains(Path.GetFileNameWithoutExtension(pair.Key)))
                .Select(pair => RetiredAssetJournal.Prefix + pair.Key + ":" + pair.Value)
                .Where(row => RetiredAssetJournal.TryParse(row, out _, out _));
            File.WriteAllLines(stage, _pages.Select(p =>
                p.FileName + ":" + p.Sha256 + ":" + p.RotationDegrees + ":" +
                (p.Quad ?? PageQuadRecipe.Full).Encode()).Concat(rows), Encoding.UTF8);
            if (_manifestGuard == null) throw new IOException("Workspace manifest baseline unavailable.");
            _manifestGuard.Commit(ManifestPath, stage);
            _storageGate.Invalidate();
            RenderStorageInventory();
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    private void SetBusy(bool value, string? message = null)
    {
        _busy = value;
        RenderStorageInventory();
        RefreshHistoryButtons();
        SavePdfButton.IsEnabled = !value && _pages.Count > 0;
        if (message is not null) StatusText.Text = message;
    }
}
