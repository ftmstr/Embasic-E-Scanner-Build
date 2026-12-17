using Embasic.EScanner.Desktop;

static void Require(bool condition, string why)
{
    if (!condition) throw new Exception("FAIL: " + why);
}

// Child uses the production lease, and is killed without disposal by the parent.
if (args.Length == 2 && args[0] == "--lease-child")
{
    using var childLease = WorkspaceLease.Acquire(args[1]);
    if (childLease == null) return 2;
    Console.WriteLine("LOCKED");
    Console.Out.Flush();
    System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
    return 0;
}

static void ExerciseRecovery()
{
    var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        using var lease = WorkspaceLease.Acquire(root);
        Require(lease != null, "recovery owner");
        var bytes = new byte[] { 1, 2, 3, 4 };
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        string Name(int i) => $"00000000-0000-0000-0000-{i:D12}.jpg";
        string Row(int i) => RetiredAssetJournal.Encode(Name(i), sha);
        foreach (var i in new[] { 1, 2, 3, 4 }) File.WriteAllBytes(Path.Combine(root, Name(i)), bytes);
        File.WriteAllBytes(Path.Combine(root, Name(3)), new byte[] { 9 });
        var manifest = new[] { Row(1), Row(2), Row(3), Row(5), Name(2).Replace(".jpg", ".png") + ":" + sha };
        Require(RetiredAssetJournal.DeferRecovery(manifest.Append("broken")).Count == 0, "malformed manifest blocks cleanup");
        Require(File.Exists(Path.Combine(root, Name(1))), "malformed manifest preserved bytes");
        var pending = RetiredAssetJournal.DeferRecovery(manifest);
        var inventory = RetiredStorageInventory.Inspect(root, manifest);
        Require(inventory.Counts.GetValueOrDefault("match") == 1 &&
            inventory.Counts.GetValueOrDefault("changed") == 1 &&
            inventory.Counts.GetValueOrDefault("missing") == 1 &&
            inventory.Bytes == 5 && inventory.Warning, "read-only retirement inventory classifications");
        Require(File.ReadAllBytes(Path.Combine(root, Name(1))).SequenceEqual(bytes), "verified retired file retained");
        Require(File.ReadAllBytes(Path.Combine(root, Name(2))).SequenceEqual(bytes), "active alias original preserved");
        Require(File.ReadAllBytes(Path.Combine(root, Name(3))).SequenceEqual(new byte[] { 9 }), "changed hash preserved");
        Require(File.ReadAllBytes(Path.Combine(root, Name(4))).SequenceEqual(bytes), "unlisted original preserved");
        Require(pending.Keys.Order().SequenceEqual(new[] { Name(1), Name(3), Name(5) }), "all inactive records retained including absent");
        File.Move(Path.Combine(root, Name(1)), Path.Combine(root, "external-original.jpg"));
        File.WriteAllBytes(Path.Combine(root, Name(1)), new byte[] { 9, 8 });
        Require(RetiredAssetJournal.DeferRecovery(manifest).Keys.Order().SequenceEqual(pending.Keys.Order()), "crash replay idempotent");
        Require(File.ReadAllBytes(Path.Combine(root, "external-original.jpg")).SequenceEqual(bytes) && File.ReadAllBytes(Path.Combine(root, Name(1))).SequenceEqual(new byte[] { 9, 8 }), "external rename and replacement preserved");
        Console.WriteLine("PASS: actual retired asset filesystem recovery, preservation and crash replay");
    }
    finally { Directory.Delete(root, true); }
}
ExerciseRecovery();
static void ExerciseRecoveryBoundaries()
{
    var parent = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    var root = Path.Combine(parent, "workspace");
    Directory.CreateDirectory(root);
    try
    {
        var original = Path.Combine(parent, "original.jpg");
        var bytes = new byte[] { 1, 2, 3, 4 };
        File.WriteAllBytes(original, bytes);
        string Name(int i) => $"00000000-0000-0000-0000-{i:D12}.jpg";
        string Row(int i, byte[] b) => RetiredAssetJournal.Encode(Name(i), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)).ToLowerInvariant());
        var oversized = new byte[65];
        File.WriteAllBytes(Path.Combine(root, Name(1)), oversized);
        File.WriteAllBytes(Path.Combine(root, Name(2)), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(root, Name(3)), bytes);
        File.WriteAllBytes(Path.Combine(root, Name(4)), new byte[] { 4, 3, 2, 1 });
        var manifest = new[] { Row(1, oversized), Row(2, Array.Empty<byte>()), Row(3, bytes), Row(4, bytes) };
        var pending = RetiredAssetJournal.DeferRecovery(manifest);
        using (var large = File.Create(Path.Combine(root, Name(7)))) large.SetLength(256L * 1024 * 1024);
        var capacity = RetiredStorageInventory.Inspect(root, new[] { Row(7, bytes) });
        Require(capacity.Bytes == 256L * 1024 * 1024 && capacity.Warning &&
            capacity.Counts.GetValueOrDefault("unknown") == 1, "oversize capacity warning without hashing");
        Require(new FileInfo(Path.Combine(root, Name(7))).Length == capacity.Bytes, "oversize original preserved");
        Require(RetiredStorageInventory.Inspect(root, Enumerable.Range(100, 513).Select(i => Row(i, bytes))).Omitted == 1,
            "inventory entry budget");
        Console.WriteLine("PASS: read-only retirement inventory classifications and bounded capacity warning");
        Require(pending.Keys.Order().SequenceEqual(new[] { Name(1), Name(2), Name(3), Name(4) }), "oversize empty and modified files retained");
        Require(File.ReadAllBytes(Path.Combine(root, Name(3))).SequenceEqual(bytes), "valid file deferred");
        Require(File.ReadAllBytes(Path.Combine(root, Name(4))).SequenceEqual(new byte[] { 4, 3, 2, 1 }), "modified bytes preserved");
        var link = Path.Combine(root, Name(5));
        var alias = Path.Combine(parent, "alias");
        try
        {
            File.CreateSymbolicLink(link, original);
            Directory.CreateSymbolicLink(alias, root);
        }
        catch (Exception e) when (OperatingSystem.IsWindows() && (e is IOException || e is UnauthorizedAccessException))
        {
            Console.WriteLine("SKIP: Windows symlink fixture creation unavailable");
            return;
        }
        Require(RetiredAssetJournal.DeferRecovery(new[] { Row(5, bytes) }).ContainsKey(Name(5)), "symlink retained");
        Require(RetiredStorageInventory.Inspect(root, new[] { Row(5, bytes) }).Counts.GetValueOrDefault("linked") == 1,
            "read-only inventory rejects link");
        Require(RetiredStorageInventory.Inspect(alias, new[] { Row(3, bytes) }).Counts.GetValueOrDefault("unknown") == 1,
            "read-only inventory rejects linked root");
        File.WriteAllBytes(Path.Combine(root, Name(6)), bytes);
        Require(RetiredAssetJournal.DeferRecovery(new[] { Row(6, bytes) }).ContainsKey(Name(6)), "linked root rejected");
        Require(File.Exists(Path.Combine(root, Name(6))), "linked root original preserved");
        Require(File.ReadAllBytes(original).SequenceEqual(bytes) && File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint), "link and target preserved");
        Console.WriteLine("PASS: real deferred recovery symlink, linked root, size and changed bytes preservation");
    }
    finally { Directory.Delete(parent, true); }
}
ExerciseRecoveryBoundaries();


// Same UX contract as Android: canonical persisted 0,90,180,270;
// original image SHA/bytes unchanged; cyclic clockwise and reset.
int angle = 0;
foreach (int expected in new[] { 90, 180, 270, 0 })
{
    angle = PageRotationRecipe.Clockwise(angle);
    Require(angle == expected, "clockwise 90-degree sequence");
    Require(PageRotationRecipe.TryParse(expected.ToString(), out int parsed) &&
            parsed == expected, "strict manifest round trip");
}
Require(PageRotationRecipe.TryParse(null, out int legacy) && legacy == 0,
    "legacy manifest migration");
foreach (string invalid in new[] { "", "45", "-90", "360", "090", "abc", "1.5", " 90" })
    Require(!PageRotationRecipe.TryParse(invalid, out _),
        "reject noncanonical rotation: " + invalid);
try { PageRotationRecipe.Clockwise(12); throw new Exception("invalid angle accepted"); }
catch (InvalidDataException) { /* expected */ }

// PDF unit image matrices must occupy the A4 safe region. Test exact
// axis swaps and clockwise signs for all four angles at unequal geometry.
var zero = PageRotationRecipe.PdfImageCommand(200, 100, 0);
var right = PageRotationRecipe.PdfImageCommand(200, 100, 90);
var half = PageRotationRecipe.PdfImageCommand(200, 100, 180);
var left = PageRotationRecipe.PdfImageCommand(200, 100, 270);
Require(zero.Contains("q 555 0 0 277.5 20 282.25 cm"),
    "PDF 0-degree unrotated matrix");
Require(right.Contains("q 0 -802 401 0 97 822 cm"),
    "PDF 90-degree clockwise/portrait matrix");
Require(half.Contains("q -555 0 0 -277.5 575 559.75 cm"),
    "PDF 180-degree matrix");
Require(left.Contains("q 0 802 -401 0 498 20 cm"),
    "PDF 270-degree counterclockwise matrix");
foreach (int invalid in new[] { -90, 45, 360 })
{
    try { PageRotationRecipe.PdfImageCommand(200, 100, invalid);
          throw new Exception("invalid PDF transform accepted"); }
    catch (InvalidDataException) { /* expected */ }
}
foreach (var (w, h) in new[] { (0u, 100u), (100u, 0u) })
{
    try { PageRotationRecipe.PdfImageCommand(w, h, 90);
          throw new Exception("zero image dimension accepted"); }
    catch (InvalidDataException) { /* expected */ }
}
Require(PageQuadRecipe.TryParse(null, out var legacyQuad) &&
    legacyQuad.IsFullFrame, "legacy quad identity");
Require(PageQuadRecipe.Inset.IsValid() &&
    PageQuadRecipe.TryParse(PageQuadRecipe.Inset.Encode(), out var reloaded) &&
    reloaded == PageQuadRecipe.Inset, "quad persisted roundtrip");
Require(PageQuadRecipe.Full.Moved(0, 120, 150) is { } moved &&
    PageQuadRecipe.TryParse(moved.Encode(), out var saved) &&
    moved == saved, "move/canonical persistence");
foreach (var invalidQuad in new[] {
    "", "0,0;1000,0;1000,1000", "0,0;1000,1000;1000,0;0,1000",
    "0,0;20,0;20,20;0,20", "000,0;1000,0;1000,1000;0,1000",
    "-1,0;1000,0;1000,1000;0,1000", "0,0;1001,0;1000,1000;0,1000"
})
    Require(!PageQuadRecipe.TryParse(invalidQuad, out _), "reject unsafe quad");
Require(PageQuadRecipe.Full.Moved(0, 1000, 1000) is null,
    "folded quad must reject before apply");
// One canonical TSV drives Android JUnit and Windows .NET exact geometry parity.
string fixture = Path.Combine(AppContext.BaseDirectory, "perspective-output-v1.tsv");
Require(File.Exists(fixture), "shared perspective geometry fixture copied");
int sharedCases = 0;
foreach (string row in File.ReadLines(fixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 6, "shared golden TSV field count");
    Require(PageQuadRecipe.TryParse(fields[3], out var quad), "shared golden quad");
    var plan = CropOutputPlan.Measure(int.Parse(fields[1]), int.Parse(fields[2]), quad);
    Require(plan.Width == int.Parse(fields[4]) &&
        plan.Height == int.Parse(fields[5]), "shared golden geometry " + fields[0]);
    Require(plan.Width <= CropOutputPlan.MaxEdge &&
        (long)plan.Width * plan.Height <= CropOutputPlan.MaxPixels,
        "bounded plan " + fields[0]);
    sharedCases++;
}
Require(sharedCases == 5, "shared golden case count");
foreach (var (w0, h0) in new[] { (0, 100), (-1, 200), (100, 0), (20000, 20000) })
{
    try { CropOutputPlan.Measure(w0, h0, PageQuadRecipe.Inset);
        throw new Exception("accepted invalid input geometry"); }
    catch (InvalidDataException) { /* expected */ }
}
Console.WriteLine("PASS: 5 shared Android/Windows 12MP perspective geometry goldens");
// Shared Android JUnit / .NET EXIF tag 0x0112 parity geometry (NOT a WinRT decode).
string exifFixture = Path.Combine(AppContext.BaseDirectory, "exif-orientation-v1.tsv");
Require(File.Exists(exifFixture), "EXIF synthetic fixture copied into .NET test output");
int exifCases = 0;
var exifTags = new HashSet<int>();
foreach (string line in File.ReadLines(exifFixture))
{
    if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
    var fields = line.Split('\t').Select(int.Parse).ToArray();
    Require(fields.Length == 9, "EXIF fixture column count");
    Require(ExifOrientationRecipe.TryParse(fields[0], out var recipe),
        "EXIF supported tag");
    var dims = recipe.OutputSize(fields[1], fields[2]);
    var pixel = recipe.MapPixel(fields[1], fields[2], fields[3], fields[4]);
    Require(dims == (fields[5], fields[6]) &&
            pixel == (fields[7], fields[8]), "EXIF golden tag " + fields[0]);
    exifCases++;
    exifTags.Add(fields[0]);
}
Require(exifCases == 16 && exifTags.SetEquals(Enumerable.Range(1, 8)),
    "all eight EXIF tag geometries and 16 corner goldens executed");
foreach (int invalidExif in new[] { -1, 0, 9, 255 })
    Require(!ExifOrientationRecipe.TryParse(invalidExif, out _),
        "EXIF malformed orientation tag rejected");
foreach (var (badW, badH) in new[] { (0, 3), (3, 0), (-1, 3), (20000, 20000) })
{
    try { new ExifOrientationRecipe(1).OutputSize(badW, badH);
        throw new Exception("invalid EXIF geometry admitted"); }
    catch (InvalidDataException) { /* expected */ }
}
Console.WriteLine("PASS: 16 shared Android/Windows EXIF golden coordinate cases for eight tags; Windows decoder runtime NOT VERIFIED");

byte[] synthetic = new byte[8 * 8 * 3];
for (int y = 0; y < 8; y++)
    for (int x = 0; x < 8; x++)
    {
        int offset = (y * 8 + x) * 3;
        synthetic[offset] = (byte)(x * 20);
        synthetic[offset + 1] = (byte)(y * 20);
        synthetic[offset + 2] = 17;
    }
var warped = PagePerspective.WarpRgb(synthetic, 8, 8, PageQuadRecipe.Inset);
Require(warped.Width >= 32 && warped.Height >= 32 &&
    warped.Rgb.Length == warped.Width * warped.Height * 3,
    "real CPU projective warp output dimensions");
Require(warped.Rgb[2] == 17, "perspective corner sampling retains synthetic blue");
Require(PagePerspective.WarpRgb(synthetic, 8, 8,
    PageQuadRecipe.Full).Rgb == synthetic, "identity preserves RGB bytes");
try {
    PagePerspective.WarpRgb(new byte[7], 8, 8, PageQuadRecipe.Inset);
    throw new Exception("corrupt pixel buffer accepted");
}
catch (InvalidDataException) { /* expected */ }
Console.WriteLine("PASS: Windows normalized manual crop quad and bounded CPU perspective warp");
Console.WriteLine("PASS: Windows right-angle rotation manifest migration, " +
    "four A4 PDF matrices, corrupt angles and zero dimensions rejected; " +
    "actual WinUI3 visual/PDF-runtime test NOT VERIFIED");
// Windows app-first JPEG/PNG parity: pure output admission and rotation/alpha pixels.
// These are NOT WinRT codec, FileSavePicker, device, or visual acceptance.
var jpg = PageImageOutputPlan.Measure(PageImageFormat.Jpeg,
    "synthetic.jpg", 320, 200, 90, PageQuadRecipe.Full);
Require(jpg.Width == 200 && jpg.Height == 320 && jpg.MimeType == "image/jpeg",
    "Windows JPEG 90-degree output plan");
var png = PageImageOutputPlan.Measure(PageImageFormat.Png,
    "synthetic.png", 320, 200, 270, PageQuadRecipe.Full);
Require(png.Width == 200 && png.Height == 320 && png.MimeType == "image/png",
    "Windows PNG 270-degree output plan");
var zeroImage = PageImageOutputPlan.Measure(PageImageFormat.Png,
    "synthetic.png", 320, 200, 0, PageQuadRecipe.Inset);
Require(zeroImage.Width > 0 && zeroImage.Height > 0,
    "Windows crop output plan");
foreach (var (f, name, w, h, imageAngle) in new[] {
    (PageImageFormat.Jpeg, "bad.png", 320u, 200u, 0),
    (PageImageFormat.Png, "bad.jpg", 320u, 200u, 0),
    (PageImageFormat.Png, "bad.png", 0u, 200u, 0),
    (PageImageFormat.Png, "bad.png", 9000u, 200u, 0),
    (PageImageFormat.Jpeg, "bad.jpg", 320u, 200u, 45)
}) {
    try {
        PageImageOutputPlan.Measure(f, name, w, h, imageAngle, PageQuadRecipe.Full);
        throw new Exception("unsafe Windows image export plan accepted");
    }
    catch (InvalidDataException) { /* expected */ }
}
byte[] alphaPixels = { 255, 0, 0, 0, 0, 0, 255, 255 };
var rotatedPng = PageImageOutputPlan.RotateRgbaToBgra(
    alphaPixels, 2, 1, 90, PageImageFormat.Png);
Require(rotatedPng.SequenceEqual(new byte[] { 0, 0, 255, 0, 255, 0, 0, 255 }),
    "PNG 90-degree clockwise pixel order and original alpha");
var rotatedJpeg = PageImageOutputPlan.RotateRgbaToBgra(
    alphaPixels, 2, 1, 90, PageImageFormat.Jpeg);
Require(rotatedJpeg.SequenceEqual(new byte[] { 255, 255, 255, 255, 255, 0, 0, 255 }),
    "JPEG alpha becomes white, opaque blue retained");
byte[] fourChannel = Enumerable.Repeat((byte)77, 8 * 8 * 4).ToArray();
var alphaWarp = PagePerspective.WarpRgba(fourChannel, 8, 8, PageQuadRecipe.Inset);
Require(alphaWarp.Rgba.Length == alphaWarp.Width * alphaWarp.Height * 4 &&
    alphaWarp.Rgba.All(b => b == 77), "PNG manual crop keeps alpha");
Require(PagePerspective.WarpRgba(fourChannel, 8, 8, PageQuadRecipe.Full).Rgba ==
    fourChannel, "PNG identity preserves original RGBA");
Console.WriteLine("PASS: Windows JPEG/PNG pure output policy, rotate, white JPEG matte and PNG alpha/perspective; WinRT codec/runtime NOT VERIFIED");
// Windows deterministic filter parity (page-filter-v1.tsv) + multi-select Undo/Redo stack.
string filterFixture = Path.Combine(AppContext.BaseDirectory, "page-filter-v1.tsv");
Require(File.Exists(filterFixture), "Filter synthetic fixture copied into .NET test output");
int filterRows = 0;
foreach (string row in File.ReadLines(filterFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 10, "filter fixture columns");
    Require(PageFilterRecipe.TryParse(fields[1], out var mode), "filter wire mode " + fields[1]);
    byte[] src = { byte.Parse(fields[2]), byte.Parse(fields[3]), byte.Parse(fields[4]), byte.Parse(fields[5]) };
    byte[] expected = { byte.Parse(fields[6]), byte.Parse(fields[7]), byte.Parse(fields[8]), byte.Parse(fields[9]) };
    byte[] actual = PageFilterRecipe.ApplyRgba(src, 1, 1, mode);
    Require(actual.SequenceEqual(expected), "filter golden parity " + fields[0] + "/" + fields[1]);
    filterRows++;
}
Require(filterRows == 42, "all 42 deterministic filter golden rows verified");
foreach (var (w0, h0, buf) in new[] { (0, 1, new byte[4]), (1, 1, new byte[3]), (8001, 1, new byte[4]) })
{
    try { PageFilterRecipe.ApplyRgba(buf, w0, h0, PageFilterMode.Document);
          throw new Exception("rejected filter buffer accepted"); }
    catch (InvalidDataException) { /* expected */ }
}
try
{
    _ = new WorkspaceHistoryStack(new[] { new WorkspacePageState("p1"), new WorkspacePageState("p1") });
    throw new Exception("duplicate workspace page ID accepted");
}
catch (InvalidDataException) { }
var uiOriginal = new[] { new WorkspacePageState("u1"), new WorkspacePageState("u2") };
var uiEdited = new[] { uiOriginal[1], uiOriginal[0] with { RotationDegrees = 90, Quad = PageQuadRecipe.Inset } };
var uiHistory = new WorkspaceHistoryStack(uiOriginal, 2);
uiHistory.RecordEdits(uiEdited);
Require(uiHistory.Current.Pages.SequenceEqual(uiEdited), "UI edit records order/rotation/crop");
Require(uiHistory.Undo() && uiHistory.Current.Pages.SequenceEqual(uiOriginal), "UI undo returns exact prior order");
uiHistory.RecordEdits(uiOriginal);
Require(uiHistory.CanRedo && uiHistory.Redo(), "no-op retains redo");
Require(uiHistory.Current.Pages.SequenceEqual(uiEdited), "UI redo restores edit");
try
{
    uiHistory.RecordEdits(uiEdited.Take(1));
    throw new Exception("membership change accepted in UI edit history");
}
catch (InvalidDataException) { }
Require(uiHistory.Current.Pages.SequenceEqual(uiEdited), "rejected UI edit leaves history unchanged");
Console.WriteLine("PASS: workspace UI edit history contract (order, rotation, crop, no-op, membership boundary)");
var deleteHistory = new WorkspaceHistoryStack(uiOriginal, 1);
deleteHistory.RemovePage("u2");
Require(deleteHistory.Current.Pages.Count == 1 && deleteHistory.RetainedPageIds().Contains("u2"),
    "deleted original retained while undo reachable");
Require(deleteHistory.Undo() && deleteHistory.Current.Pages.SequenceEqual(uiOriginal), "undo deletion restores order");
Require(deleteHistory.Redo() && deleteHistory.Current.Pages.Count == 1, "redo deletion");
deleteHistory.RemovePage("missing");
deleteHistory.RecordEdits(new[] { uiOriginal[0] with { RotationDegrees = 90 } });
Require(!deleteHistory.RetainedPageIds().Contains("u2"), "evicted deletion no longer retains original");
Require(deleteHistory.Undo() && deleteHistory.Current.Pages.Count == 1, "evicted deletion cannot be undone");
var deleteBranch = new WorkspaceHistoryStack(uiOriginal);
deleteBranch.RemovePage("u2");
Require(deleteBranch.Undo(), "undo before editing");
deleteBranch.DragMove(0, 1);
Require(!deleteBranch.CanRedo && deleteBranch.RetainedPageIds().Contains("u2"), "new branch keeps active original");
Console.WriteLine("PASS: deletion history retains reachable originals and releases evicted references");
var retiredName = "12345678-1234-1234-1234-123456789abc.jpg";
var retiredSha = new string('a', 64);
Require(RetiredAssetJournal.TryParse(RetiredAssetJournal.Encode(retiredName, retiredSha), out var parsedName, out var parsedSha)
    && parsedName == retiredName && parsedSha == retiredSha, "retirement record roundtrip");
Require(!RetiredAssetJournal.TryParse("#retired:../" + retiredName + ":" + retiredSha, out _, out _), "unsafe retirement name rejected");
Require(!RetiredAssetJournal.CanClean(retiredName, retiredSha, new[] { retiredName.ToUpperInvariant().Replace(".JPG", ".png") }, retiredSha), "active alias protected");
Require(!RetiredAssetJournal.CanClean(retiredName, retiredSha, Array.Empty<string>(), new string('b', 64)), "changed asset protected");
Require(RetiredAssetJournal.CanClean(retiredName, retiredSha, Array.Empty<string>(), retiredSha), "verified inactive candidate");
Console.WriteLine("PASS: durable retirement record validation and active alias/hash guards");
var recoveryRow = RetiredAssetJournal.Encode(retiredName, retiredSha);
Require(RetiredAssetJournal.RecoveryCandidates(new[] { recoveryRow }).Count == 1, "restart retirement recovery");
Require(RetiredAssetJournal.RecoveryCandidates(new[] { recoveryRow, retiredName.Replace(".jpg", ".png") + ":" + retiredSha }).Count == 0, "restart active alias");
Require(RetiredAssetJournal.RecoveryCandidates(new[] { recoveryRow, "invalid" }).Count == 0, "restart malformed manifest");
Require(RetiredAssetJournal.RecoveryCandidates(new[] { recoveryRow, recoveryRow }).Count == 0, "restart duplicated journal");
var leaseRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(leaseRoot);
try
{
    using (var first = WorkspaceLease.Acquire(leaseRoot))
    {
        Require(first != null, "first workspace lease");
        using var contender = WorkspaceLease.Acquire(leaseRoot);
        Require(contender == null, "exclusive workspace lease");
    }
    using var next = WorkspaceLease.Acquire(leaseRoot);
    Require(next != null, "workspace lease reacquired");
}
finally { Directory.Delete(leaseRoot, true); }
var faultRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(faultRoot);
try
{
    var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) {
        UseShellExecute = false, RedirectStandardOutput = true
    };
    if (Path.GetFileNameWithoutExtension(Environment.ProcessPath!).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(typeof(WorkspaceLease).Assembly.Location);
    start.ArgumentList.Add("--lease-child");
    start.ArgumentList.Add(faultRoot);
    using var child = System.Diagnostics.Process.Start(start)!;
    try
    {
        var ready = child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        Require(ready == "LOCKED", "child acquired production lease");
        using var blocked = WorkspaceLease.Acquire(faultRoot);
        Require(blocked == null, "cross-process lease excludes concurrent owner");
    }
    finally
    {
        if (!child.HasExited) child.Kill();
        Require(child.WaitForExit(15000), "child exits after forced kill");
    }
    using var recovered = WorkspaceLease.Acquire(faultRoot);
    Require(recovered != null, "lease recoverable after forced process death");
    Require(File.Exists(Path.Combine(faultRoot, "workspace.lock")), "lock sentinel survives crash");
    Console.WriteLine("PASS: actual cross-process workspace lease and forced-kill recovery");
}
finally { Directory.Delete(faultRoot, true); }


var history = new WorkspaceHistoryStack(new[] {
    new WorkspacePageState("p1"),
    new WorkspacePageState("p2"),
    new WorkspacePageState("p3")
});
history.DragMove(0, 2);
Require(history.Current.Pages.Select(p => p.PageId).SequenceEqual(new[] { "p2", "p3", "p1" }),
    "drag-drop page reorder");
history.SelectRange(0, 1);
history.SetFilterSelected(PageFilterMode.Document);
Require(history.Current.Pages[1].Filter == PageFilterMode.Document, "batch filter selected");
Require(history.Undo(), "undo filter");
Require(history.Current.Pages[1].Filter == PageFilterMode.Original, "undo restored original filter");
Require(history.Undo(), "undo drag reorder");
Require(history.Current.Pages.Select(p => p.PageId).SequenceEqual(new[] { "p1", "p2", "p3" }),
    "undo restored original order");
Require(history.Redo(), "redo drag reorder");
Require(history.Current.Pages.Select(p => p.PageId).SequenceEqual(new[] { "p2", "p3", "p1" }),
    "redo reapplied order");
Console.WriteLine("PASS: Windows deterministic enhancement filters (42 goldens) and multi-select Undo/Redo parity; WinUI visual QA NOT VERIFIED");


// Windows deterministic document edge & Laplacian quality parity (document-edge-v1.tsv).
static byte[] MakeEdgeTestFrame(int w, int h, string pattern)
{
    var buf = new byte[w * h * 4];
    for (int y = 0; y < h; y++)
    {
        for (int x = 0; x < w; x++)
        {
            byte r, g, b;
            if (pattern == "CRISP_DOC")
            {
                bool inDoc = x >= 4 && x <= w - 5 && y >= 4 && y <= h - 5;
                bool isText = inDoc &&
                    (y == 9 || y == 10 || y == 14 || y == 15 || y == 19 || y == 20) &&
                    x >= 8 && x <= w - 9 &&
                    (x % 3 != 0);
                (r, g, b) = isText ? ((byte)30, (byte)32, (byte)36)
                    : inDoc ? ((byte)238, (byte)238, (byte)240)
                    : ((byte)24, (byte)28, (byte)34);
            }
            else if (pattern == "BLURRY_DOC")
            {
                int dx = (x >= 3 && x <= w - 4) ? Math.Min(x - 3, (w - 4) - x) : -1;
                int dy = (y >= 3 && y <= h - 4) ? Math.Min(y - 3, (h - 4) - y) : -1;
                int d = Math.Min(dx, dy);
                byte v = d < 0 ? (byte)40 : d == 0 ? (byte)80 : d == 1 ? (byte)120 : d == 2 ? (byte)160 : (byte)200;
                (r, g, b) = (v, v, v);
            }
            else if (pattern == "CLIPPED_GLARE")
            {
                bool inBox = x >= 10 && x <= 21 && y >= 10 && y <= 21;
                (r, g, b) = inBox ? ((byte)210, (byte)210, (byte)210) : ((byte)252, (byte)252, (byte)252);
            }
            else if (pattern == "FLAT_GRAY")
            {
                (r, g, b) = (128, 128, 128);
            }
            else if (pattern == "SMALL_INSET")
            {
                bool inDoc = x >= 6 && x <= w - 7 && y >= 7 && y <= h - 6;
                bool isText = inDoc && (y % 4 == 0) && x >= 9 && x <= w - 10;
                (r, g, b) = isText ? ((byte)25, (byte)25, (byte)25)
                    : inDoc ? ((byte)240, (byte)240, (byte)240)
                    : ((byte)30, (byte)35, (byte)40);
            }
            else
            {
                throw new Exception("Unknown edge pattern: " + pattern);
            }
            int idx = (y * w + x) * 4;
            buf[idx] = r;
            buf[idx + 1] = g;
            buf[idx + 2] = b;
            buf[idx + 3] = 255;
        }
    }
    return buf;
}

string edgeFixture = Path.Combine(AppContext.BaseDirectory, "document-edge-v1.tsv");
Require(File.Exists(edgeFixture), "Document edge synthetic fixture copied into .NET test output");
int edgeRows = 0;
foreach (string row in File.ReadLines(edgeFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 11, "edge fixture columns");
    int ew = int.Parse(fields[1]);
    int eh = int.Parse(fields[2]);
    bool expDetected = bool.Parse(fields[4]);
    Require(DocumentEdgeDetector.TryParseVerdict(fields[10], out var expVerdict), "edge verdict " + fields[10]);
    var det = DocumentEdgeDetector.AnalyzeRgba(MakeEdgeTestFrame(ew, eh, fields[3]), ew, eh);
    Require(det.Detected == expDetected, "edge detected " + fields[0]);
    Require(det.ProposedQuad.Encode() == fields[5], "edge quad " + fields[0]);
    Require(det.SharpnessScore == int.Parse(fields[6]), "edge sharpness " + fields[0]);
    Require(det.EdgeContrastScore == int.Parse(fields[7]), "edge contrast " + fields[0]);
    Require(det.HighlightClipPercent == int.Parse(fields[8]), "edge clip " + fields[0]);
    Require(det.QualityScore == int.Parse(fields[9]), "edge quality " + fields[0]);
    Require(det.Verdict == expVerdict, "edge verdict eq " + fields[0]);
    edgeRows++;
}
Require(edgeRows == 6, "all 6 deterministic edge golden rows verified");
foreach (var (w0, h0, buf) in new[] { (0, 1, new byte[4]), (1, 1, new byte[3]), (8001, 1, new byte[4]) })
{
    try { DocumentEdgeDetector.AnalyzeRgba(buf, w0, h0);
          throw new Exception("rejected edge buffer accepted"); }
    catch (InvalidDataException) { /* expected */ }
}
Console.WriteLine("PASS: Windows deterministic IMG-01 document edge & Laplacian quality parity (6 goldens); WinRT camera QA NOT VERIFIED");


string locFixture = Path.Combine(AppContext.BaseDirectory, "localization-v1.tsv");
Require(File.Exists(locFixture), "Localization golden fixture copied into .NET test output");
var seenLocKeys = new HashSet<string>(StringComparer.Ordinal);
foreach (string row in File.ReadLines(locFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 3, "localization golden columns");
    Require(AppLocalizationContract.TryParseWireKey(fields[0], out var sk), "unknown wireKey " + fields[0]);
    Require(AppStrings.Get(sk, AppLanguage.Tr) == fields[1], "TR mismatch " + fields[0]);
    Require(AppStrings.Get(sk, AppLanguage.En) == fields[2], "EN mismatch " + fields[0]);
    seenLocKeys.Add(fields[0]);
}
Require(seenLocKeys.Count == AppLocalizationContract.AllWireKeys.Count, "all UX-02 string keys covered");

string themeFixture = Path.Combine(AppContext.BaseDirectory, "theme-tokens-v1.tsv");
Require(File.Exists(themeFixture), "Theme tokens golden fixture copied into .NET test output");
int themeRows = 0;
foreach (string row in File.ReadLines(themeFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 9, "theme token columns");
    EffectiveTheme eff = fields[0] == "DARK" ? EffectiveTheme.Dark : EffectiveTheme.Light;
    var tok = ThemeColorTokens.ForEffectiveTheme(eff);
    Require(ThemeColorTokens.ToHex(tok.BackgroundArgb) == fields[1], "theme bg " + fields[0]);
    Require(ThemeColorTokens.ToHex(tok.SurfaceArgb) == fields[2], "theme surface " + fields[0]);
    Require(ThemeColorTokens.ToHex(tok.SurfaceVariantArgb) == fields[3], "theme surfaceVariant " + fields[0]);
    Require(ThemeColorTokens.ToHex(tok.PrimaryArgb) == fields[4], "theme primary " + fields[0]);
    Require(ThemeColorTokens.ToHex(tok.OnPrimaryArgb) == fields[5], "theme onPrimary " + fields[0]);
    Require(ThemeColorTokens.ToHex(tok.OnSurfaceArgb) == fields[6], "theme onSurface " + fields[0]);
    Require(ThemeColorTokens.ToHex(tok.OutlineArgb) == fields[7], "theme outline " + fields[0]);
    Require(ThemeColorTokens.ToHex(tok.DangerArgb) == fields[8], "theme danger " + fields[0]);
    themeRows++;
}
Require(themeRows == 2, "light and dark theme token rows verified");
Require(!ThemePreference.System.ResolveIsDark(false) && ThemePreference.System.ResolveIsDark(true), "system theme tracking");
Require(!ThemePreference.Light.ResolveIsDark(true) && ThemePreference.Dark.ResolveIsDark(false), "explicit theme override");
var uiRoundTrip = new UiPreferencesState(AppLanguage.En, ThemePreference.Dark);
Require(UiPreferencesState.Decode(uiRoundTrip.Encode()) == uiRoundTrip, "ui prefs round trip");
Require(AppStrings.Format(StringKey.PageTitle, AppLanguage.Tr, 3) == "Sayfa 3", "TR placeholder format");
Require(AppStrings.Format(StringKey.PageTitle, AppLanguage.En, 3) == "Page 3", "EN placeholder format");
Console.WriteLine($"PASS: Windows UX-02 TR/EN localization ({seenLocKeys.Count} keys) and Light/Dark theme token parity");


static List<OcrWord> ParseOcrWords(string spec)
{
    var list = new List<OcrWord>();
    if (string.IsNullOrWhiteSpace(spec)) return list;
    foreach (string entry in spec.Split(';'))
    {
        int atIdx = entry.LastIndexOf('@');
        string text = entry[..atIdx];
        string rest = entry[(atIdx + 1)..];
        int colonIdx = rest.LastIndexOf(':');
        string[] coords = rest[..colonIdx].Split(',');
        int conf = int.Parse(rest[(colonIdx + 1)..]);
        list.Add(new OcrWord(text, int.Parse(coords[0]), int.Parse(coords[1]), int.Parse(coords[2]), int.Parse(coords[3]), conf));
    }
    return list;
}

static byte[] MakeBandFrame(int w, int h, string pattern)
{
    var outBuf = new byte[w * h * 4];
    for (int y = 0; y < h; y++)
    {
        for (int x = 0; x < w; x++)
        {
            (byte r, byte g, byte b) = pattern switch
            {
                "BLANK_WHITE" => ((byte)248, (byte)248, (byte)248),
                "SOLID_DARK" => ((byte)22, (byte)22, (byte)22),
                "TWO_TEXT_LINES" => (x >= 4 && x <= 27 && ((y >= 6 && y <= 9) || (y >= 18 && y <= 21)))
                    ? ((byte)20, (byte)20, (byte)20)
                    : ((byte)245, (byte)245, (byte)245),
                "SINGLE_HEADER_LINE" => (x >= 4 && x <= 27 && y >= 4 && y <= 7)
                    ? ((byte)20, (byte)20, (byte)20)
                    : ((byte)245, (byte)245, (byte)245),
                _ => throw new Exception("Unknown band pattern: " + pattern),
            };
            int idx = (y * w + x) * 4;
            outBuf[idx] = r; outBuf[idx + 1] = g; outBuf[idx + 2] = b; outBuf[idx + 3] = 255;
        }
    }
    return outBuf;
}

string ocrFixture = Path.Combine(AppContext.BaseDirectory, "offline-ocr-v1.tsv");
Require(File.Exists(ocrFixture), "Offline OCR golden fixture copied into .NET test output");
int ocrRows = 0;
foreach (string row in File.ReadLines(ocrFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 11, "ocr golden columns");
    Require(OfflineOcrContract.TryParseLanguageHint(fields[2], out var langHint), "ocr lang " + fields[2]);
    Require(DocumentEdgeDetector.TryParseVerdict(fields[3], out var edgeVerdict), "ocr edge " + fields[3]);
    bool strict = bool.Parse(fields[4]);
    var words = ParseOcrWords(fields[5]);
    Require(OfflineOcrContract.TryParseAdmissionStatus(fields[6], out var expStatus), "ocr status " + fields[6]);
    var actual = OfflineOcrContract.EvaluatePageOcr(fields[1], langHint, edgeVerdict, words, strict);
    Require(actual.Status == expStatus, "ocr status mismatch " + fields[0]);
    Require(actual.MeanConfidencePercent == int.Parse(fields[7]), "ocr meanConf " + fields[0]);
    Require(actual.AdmittedWordCount == int.Parse(fields[8]), "ocr admitted " + fields[0]);
    Require(actual.RejectedWordCount == int.Parse(fields[9]), "ocr rejected " + fields[0]);
    Require(actual.PlainText == fields[10].Replace("\\n", "\n"), "ocr plainText " + fields[0]);
    ocrRows++;
}
Require(ocrRows == 8, "all 8 offline OCR golden cases verified");

string bandFixture = Path.Combine(AppContext.BaseDirectory, "ocr-text-bands-v1.tsv");
Require(File.Exists(bandFixture), "OCR text band golden fixture copied into .NET test output");
int bandRows = 0;
foreach (string row in File.ReadLines(bandFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 6, "band golden columns");
    int bw = int.Parse(fields[1]);
    int bh = int.Parse(fields[2]);
    var bands = OfflineOcrContract.EstimateCandidateTextBands(MakeBandFrame(bw, bh, fields[3]), bw, bh);
    Require(bands.Count == int.Parse(fields[4]), "band count " + fields[0]);
    string encoded = string.Join(";", bands.Select(b => $"{b.TopRow}-{b.BottomRow}:{b.TopNorm}-{b.BottomNorm}:{b.InkDensityPercent}"));
    Require(encoded == fields[5], "band spec " + fields[0]);
    bandRows++;
}
Require(bandRows == 4, "all 4 OCR text band golden rows verified");
Console.WriteLine($"PASS: Windows IMG-03 offline OCR ({ocrRows} traces) & RGBA text-band projection ({bandRows} frames) parity; native WinRT/ML OCR engine NOT VERIFIED");


string spdfFixture = Path.Combine(AppContext.BaseDirectory, "searchable-pdf-v1.tsv");
Require(File.Exists(spdfFixture), "Searchable PDF golden fixture copied into .NET test output");
int spdfRows = 0;
foreach (string row in File.ReadLines(spdfFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 11, "searchable-pdf columns");
    Require(OfflineOcrContract.TryParseLanguageHint(fields[2], out var spLang), "spdf lang");
    Require(DocumentEdgeDetector.TryParseVerdict(fields[3], out var spEdge), "spdf edge");
    var eval = OfflineOcrContract.EvaluatePageOcr(
        fields[1], spLang, spEdge, ParseOcrWords(fields[5]), bool.Parse(fields[4]));
    var layer = SearchablePdfTextLayerContract.BuildInvisibleTextContentStream(eval);
    bool expEmit = bool.Parse(fields[6]);
    Require(layer.Emitted == expEmit, "spdf emitted " + fields[0]);
    Require(layer.EmittedWordCount == int.Parse(fields[7]), "spdf wordCount " + fields[0]);
    if (expEmit)
    {
        Require(layer.ContentStreamAscii.StartsWith("BT\n3 Tr\n", StringComparison.Ordinal), "Tr 3 header " + fields[0]);
        Require(layer.ContentStreamAscii.EndsWith("ET\n", StringComparison.Ordinal), "ET footer " + fields[0]);
        if (fields[8].Length > 0) Require(layer.ContentStreamAscii.Contains(fields[8], StringComparison.Ordinal), "sub1 " + fields[0]);
        if (fields[9].Length > 0) Require(layer.ContentStreamAscii.Contains(fields[9], StringComparison.Ordinal), "sub2 " + fields[0]);
        if (fields[10].Length > 0) Require(layer.ContentStreamAscii.Contains(fields[10], StringComparison.Ordinal), "matrix " + fields[0]);
    }
    else
    {
        Require(layer.ContentStreamAscii.Length == 0, "empty stream on rejected OCR " + fields[0]);
    }
    spdfRows++;
}
Require(spdfRows == 5, "all 5 searchable PDF text layer traces verified");

string budgetFixture = Path.Combine(AppContext.BaseDirectory, "searchable-pdf-budget-v1.tsv");
Require(File.Exists(budgetFixture), "Searchable PDF budget fixture copied into .NET test output");
int budgetRows = 0;
foreach (string row in File.ReadLines(budgetFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 8, "budget columns");
    Require(SearchablePdfTextLayerContract.TryParseBudgetVerdict(fields[5], out var expVerdict), "budget verdict");
    var actual = SearchablePdfTextLayerContract.PlanStreamingExportBudget(
        int.Parse(fields[1]), long.Parse(fields[2]), int.Parse(fields[3]));
    Require(actual.Admitted == bool.Parse(fields[4]), "budget admitted " + fields[0]);
    Require(actual.Verdict == expVerdict, "budget verdict eq " + fields[0]);
    Require(actual.EstimatedPdfBytes == long.Parse(fields[6]), "budget pdf bytes " + fields[0]);
    Require(actual.EstimatedPeakMemoryBytes == long.Parse(fields[7]), "budget mem bytes " + fields[0]);
    budgetRows++;
}
Require(budgetRows == 7, "all 7 1/20/100/500/1000p budget traces verified");
Console.WriteLine($"PASS: Windows IMG-04 Searchable PDF invisible text layer ({spdfRows} traces) & streaming 1..1000p budgets ({budgetRows} traces)");

string rel3Fixture = Path.Combine(AppContext.BaseDirectory, "release-isolation-signing-v1.tsv");
Require(File.Exists(rel3Fixture), "REL-03 isolation & signing golden fixture copied into .NET test output");
int rel3Rows = 0;
foreach (string row in File.ReadLines(rel3Fixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 17, "rel3 golden columns");
    Require(ReleaseIsolationAndSigningContract.TryParsePlatform(fields[1], out var relPlatform), "rel3 platform");
    Require(ReleaseIsolationAndSigningContract.TryParseVerdict(fields[15], out var expRelVerdict), "rel3 verdict");
    var relActual = ReleaseIsolationAndSigningContract.EvaluateGate(new ReleaseGateInput(
        Platform: relPlatform,
        IsReleaseVariant: bool.Parse(fields[2]),
        IsDebuggable: bool.Parse(fields[3]),
        AllowBackup: bool.Parse(fields[4]),
        AdSdkInCoreGraph: bool.Parse(fields[5]),
        DocPayloadSharedWithAdContext: bool.Parse(fields[6]),
        TelemetryInOfflineCore: bool.Parse(fields[7]),
        InternetPermissionInOfflineCore: bool.Parse(fields[8]),
        SignatureSchemeV2V3OrAuthenticode: bool.Parse(fields[9]),
        NonTestSigningCertificate: bool.Parse(fields[10]),
        SigningCertSha256: fields[11],
        PublisherMatched: bool.Parse(fields[12])));
    Require(relActual.IsolatedOfflineCore == bool.Parse(fields[13]), "rel3 isolated " + fields[0]);
    Require(relActual.SignedPackageValid == bool.Parse(fields[14]), "rel3 signed " + fields[0]);
    Require(relActual.Verdict == expRelVerdict, "rel3 verdict eq " + fields[0]);
    Require(relActual.ReleaseApproved == bool.Parse(fields[16]), "rel3 releaseApproved " + fields[0]);
    Require(!relActual.ReleaseApproved, "rel3 always fail-closed");
    rel3Rows++;
}
Require(rel3Rows == 8, "all 8 REL-03 isolation & signing golden rows verified");
Console.WriteLine($"PASS: Windows REL-03 SBOM isolation & signed package precheck ({rel3Rows} traces); signing keys & Windows installer NOT VERIFIED");

string rel2Fixture = Path.Combine(AppContext.BaseDirectory, "physical-device-acceptance-v1.tsv");
Require(File.Exists(rel2Fixture), "REL-02 physical device acceptance golden fixture copied into .NET test output");
int rel2Rows = 0;
foreach (string row in File.ReadLines(rel2Fixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 13, "rel2 golden columns");
    Require(PhysicalDeviceAcceptanceContract.TryParsePlatform(fields[1], out var devPlatform), "rel2 platform");
    Require(PhysicalDeviceAcceptanceContract.TryParseProbeId(fields[2], out var devProbe), "rel2 probeId");
    Require(PhysicalDeviceAcceptanceContract.TryParseVerdict(fields[11], out var expRel2Verdict), "rel2 verdict");
    var rel2Actual = PhysicalDeviceAcceptanceContract.EvaluateProbe(new PhysicalProbeEvidence(
        Platform: devPlatform,
        ProbeId: devProbe,
        DeviceModelPresent: bool.Parse(fields[3]),
        OsBuildPresent: bool.Parse(fields[4]),
        IsPhysicalHardware: bool.Parse(fields[5]),
        TargetGateId: fields[6],
        ProbePassed: bool.Parse(fields[7]),
        EvidenceSha256: fields[8],
        MetricValue: long.Parse(fields[9]),
        MetricLimit: long.Parse(fields[10])));
    Require(rel2Actual.Verdict == expRel2Verdict, "rel2 verdict eq " + fields[0]);
    Require(rel2Actual.ReleaseApproved == bool.Parse(fields[12]), "rel2 releaseApproved " + fields[0]);
    Require(!rel2Actual.ReleaseApproved, "rel2 always fail-closed");
    rel2Rows++;
}
Require(rel2Rows == 12, "all 12 REL-02 physical acceptance golden rows verified");
Console.WriteLine($"PASS: Windows REL-02 physical device acceptance protocol ({rel2Rows} traces); physical hardware QA NOT EXECUTED");

string fltFixture = Path.Combine(AppContext.BaseDirectory, "storage-pdf-fault-injection-v1.tsv");
Require(File.Exists(fltFixture), "AND-04 / WIN-04 fault injection golden fixture copied into .NET test output");
int fltRows = 0;
foreach (string row in File.ReadLines(fltFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 13, "flt golden columns");
    Require(StorageAndPdfFaultInjectionContract.TryParseDomain(fields[1], out var fltDomain), "flt domain");
    Require(StorageAndPdfFaultInjectionContract.TryParsePlatform(fields[2], out var fltPlatform), "flt platform");
    Require(StorageAndPdfFaultInjectionContract.TryParseFault(fields[6], out var fltFault), "flt fault");
    Require(StorageAndPdfFaultInjectionContract.TryParseVerdict(fields[9], out var expFltVerdict), "flt verdict");
    var fltActual = StorageAndPdfFaultInjectionContract.EvaluateFaultSimulation(new FaultSimulationInput(
        Domain: fltDomain,
        Platform: fltPlatform,
        PageCount: int.Parse(fields[3]),
        PeakHeapMb: int.Parse(fields[4]),
        HeapLimitMb: int.Parse(fields[5]),
        InjectedFault: fltFault,
        StageShaMatched: bool.Parse(fields[7]),
        OrphanSwept: bool.Parse(fields[8])));
    Require(fltActual.Verdict == expFltVerdict, "flt verdict eq " + fields[0]);
    Require(fltActual.TargetPreserved == bool.Parse(fields[10]), "flt targetPreserved " + fields[0]);
    Require(fltActual.TokenRegrantBlocked == bool.Parse(fields[11]), "flt tokenBlocked " + fields[0]);
    Require(fltActual.ReleaseApproved == bool.Parse(fields[12]), "flt releaseApproved " + fields[0]);
    Require(!fltActual.ReleaseApproved, "flt always fail-closed");
    fltRows++;
}
Require(fltRows == 14, "all 14 AND-04 / WIN-04 fault-injection golden rows verified");
Console.WriteLine($"PASS: Windows AND-04/WIN-04 SAF, hostile rename, owner-kill & 1000p PDF fault-injection ({fltRows} traces)");

string strFixture = Path.Combine(AppContext.BaseDirectory, "imaging-quad-workspace-stress-v1.tsv");
Require(File.Exists(strFixture), "IMG-01 / IMG-02 / UX-01 stress golden fixture copied into .NET test output");
int strRows = 0;
foreach (string row in File.ReadLines(strFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 12, "str golden columns");
    Require(ImagingQuadAndWorkspaceStressContract.TryParseDomain(fields[1], out var strDomain), "str domain");
    Require(ImagingQuadAndWorkspaceStressContract.TryParsePlatform(fields[2], out var strPlatform), "str platform");
    Require(ImagingQuadAndWorkspaceStressContract.TryParseEdgeVerdict(fields[7], out var strEdge), "str edge");
    Require(ImagingQuadAndWorkspaceStressContract.TryParseVerdict(fields[10], out var expStrVerdict), "str verdict");
    var strActual = ImagingQuadAndWorkspaceStressContract.EvaluateStressCase(new StressCaseInput(
        Domain: strDomain,
        Platform: strPlatform,
        QuadSpec: fields[3],
        InputWidth: int.Parse(fields[4]),
        InputHeight: int.Parse(fields[5]),
        FilterMode: fields[6],
        EdgeVerdict: strEdge,
        MutationCount: int.Parse(fields[8])));
    Require(strActual.Valid == bool.Parse(fields[9]), "str valid " + fields[0]);
    Require(strActual.Verdict == expStrVerdict, "str verdict eq " + fields[0]);
    Require(strActual.ReleaseApproved == bool.Parse(fields[11]), "str releaseApproved " + fields[0]);
    Require(!strActual.ReleaseApproved, "str always fail-closed");
    strRows++;
}
Require(strRows == 15, "all 15 IMG-01/IMG-02/UX-01 stress golden rows verified");

var historySummary = ImagingQuadAndWorkspaceStressContract.RunLiveHistoryStress(pageCount: 20, mutations: 65);
Require(historySummary.UndoStepsExecuted == 50, "live history undo capped at depth 50");
Require(historySummary.RedoStepsExecuted == 50, "live history redo roundtrips depth 50");
Require(historySummary.AllPagesIntactAfterRoundtrip, "live history pages intact after 65 mutations + roundtrip");
Require(historySummary.OutOfRangeDragRejected, "live history out-of-range drag rejected");

Require(!PageQuadRecipe.TryParse("100,100;900,900;900,100;100,900", out _), "bowtie quad rejected");
Require(!PageQuadRecipe.TryParse("100,100;250,100;250,250;100,250", out _), "tiny <5% quad rejected");
Require(!PageQuadRecipe.TryParse("0,0;1005,0;1000,1000;0,1000", out _), "oob quad rejected");
var capSize = CropOutputPlan.Measure(8000, 6000, PageQuadRecipe.Full);
Require(capSize.Width <= 6000 && capSize.Height <= 6000 && (long)capSize.Width * capSize.Height <= 12_000_000L, "8000x6000 crop downsampled inside 6000px/12MP cap");

byte[] sampleRgba = {
    32, 48, 90, 200,
    210, 212, 215, 155,
    120, 125, 130, 255,
    245, 246, 248, 88
};
foreach (var fMode in ImagingQuadAndWorkspaceStressContract.EnhancementModes)
{
    byte[] filtered = PageFilterRecipe.ApplyRgba(sampleRgba, 2, 2, fMode);
    Require(filtered.Length == sampleRgba.Length, "filter length parity");
    for (int px = 0; px < 4; px++)
        Require(filtered[px * 4 + 3] == sampleRgba[px * 4 + 3], "alpha preserved " + fMode);
}
Console.WriteLine($"PASS: Windows IMG-01/IMG-02/UX-01 quad/edge/6-filter/history-65 stress ({strRows} traces + live depth-50 roundtrip)");

string ospdfFixture = Path.Combine(AppContext.BaseDirectory, "ocr-searchable-pdf-stress-v1.tsv");
Require(File.Exists(ospdfFixture), "IMG-03 / IMG-04 WinAnsi/OCR/1000p stress fixture copied into .NET test output");
int ospdfRows = 0;
foreach (string row in File.ReadLines(ospdfFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 13, "ospdf golden columns");
    Require(OcrAndSearchablePdfStressContract.TryParseDomain(fields[1], out var oDomain), "ospdf domain");
    Require(OcrAndSearchablePdfStressContract.TryParsePlatform(fields[2], out var oPlatform), "ospdf platform");
    Require(OcrAndSearchablePdfStressContract.TryParseVerdict(fields[11], out var expOspdfVerdict), "ospdf verdict");
    int[] confs = fields[8].Split(',').Select(s => int.Parse(s.Trim())).ToArray();
    var oActual = OcrAndSearchablePdfStressContract.EvaluateCase(new OcrPdfStressInput(
        Domain: oDomain,
        Platform: oPlatform,
        PageCount: int.Parse(fields[3]),
        ImgBytesPerPage: long.Parse(fields[4]),
        WordsPerPage: int.Parse(fields[5]),
        RawText: fields[6],
        ExpectedAscii: fields[7],
        WordConfidences: confs,
        StrictMode: bool.Parse(fields[9])));
    Require(oActual.Admitted == bool.Parse(fields[10]), "ospdf admitted " + fields[0]);
    Require(oActual.Verdict == expOspdfVerdict, "ospdf verdict eq " + fields[0]);
    Require(oActual.ReleaseApproved == bool.Parse(fields[12]), "ospdf releaseApproved " + fields[0]);
    Require(!oActual.ReleaseApproved, "ospdf always fail-closed");
    ospdfRows++;
}
Require(ospdfRows == 15, "all 15 IMG-03/IMG-04 stress golden rows verified");

var streamBench = OcrAndSearchablePdfStressContract.RunLive1000PageStreamBenchmark();
Require(streamBench.PagesStreamed == 1000, "1000 pages streamed");
Require(streamBench.TotalWordsEmitted == 6000, "6000 TR/EN invisible words emitted");
Require(streamBench.AllPagesInvisibleTr3, "all 1000 pages use Tr 3 invisible text");
Require(streamBench.AllPagesAsciiClean, "all 1000 pages contain pure ASCII literals");
Require(streamBench.WorkingSetSlopeBytesPerPage == SearchablePdfTextLayerContract.PerPageIndexOverheadBytes, "constant O(1) working-set slope");
Require(streamBench.PeakMemoryUnder128Mb, "1000p peak memory strictly within 128 MB");
Console.WriteLine($"PASS: Windows IMG-03/IMG-04 TR/EN WinAnsi, low-confidence & 1000p O(1) memory stress ({ospdfRows} traces + 6000 words)");


string ceepFixture = Path.Combine(AppContext.BaseDirectory, "capture-exif-export-parity-v1.tsv");
Require(File.Exists(ceepFixture), "AND-01..03 / WIN-01..03 capture/EXIF/export parity fixture copied");
int ceepRows = 0;
foreach (string row in File.ReadLines(ceepFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 12, "ceep golden columns");
    Require(CrossPlatformCaptureExportParityContract.TryParseDomain(fields[1], out var cDomain), "ceep domain");
    Require(CrossPlatformCaptureExportParityContract.TryParsePlatform(fields[2], out var cPlatform), "ceep platform");
    Require(CrossPlatformCaptureExportParityContract.TryParseFormat(fields[7], out var cFormat), "ceep format");
    Require(CrossPlatformCaptureExportParityContract.TryParseVerdict(fields[11], out var expCeepVerdict), "ceep verdict");
    var cActual = CrossPlatformCaptureExportParityContract.EvaluateCase(new ParityCaseInput(
        Domain: cDomain,
        Platform: cPlatform,
        ExifTag: int.Parse(fields[3]),
        Width: int.Parse(fields[4]),
        Height: int.Parse(fields[5]),
        RotationDegrees: int.Parse(fields[6]),
        Format: cFormat,
        PayloadValid: bool.Parse(fields[8]),
        MimeOk: bool.Parse(fields[9])));
    Require(cActual.Admitted == bool.Parse(fields[10]), "ceep admitted " + fields[0]);
    Require(cActual.Verdict == expCeepVerdict, "ceep verdict eq " + fields[0]);
    Require(cActual.OriginalShaPreserved, "ceep original sha preserved " + fields[0]);
    Require(!cActual.ReleaseApproved, "ceep always fail-closed");
    ceepRows++;
}
Require(ceepRows == 16, "all 16 AND-01..03 / WIN-01..03 parity rows verified");
var ceepMatrix = CrossPlatformCaptureExportParityContract.RunLiveCrossPlatformMatrixCheck();
Require(ceepMatrix.ExifTagsVerified == 8, "all 8 EXIF orientations verified");
Require(ceepMatrix.OriginalShasPreserved, "original RGBA SHA preserved across EXIF transforms");
Require(ceepMatrix.PngAlphaPreserved, "PNG straight alpha preserved across 90deg export");
Require(ceepMatrix.JpegWhiteMatteMatched, "JPEG opaque white matte (255) applied across 270deg export");
Require(ceepMatrix.StagedPdfReopenAccepted, "staged 3-page PDF reopen verified");
Require(ceepMatrix.CorruptPdfReopenRejected, "truncated staged PDF reopen fail-closed rejected");
Require(!ceepMatrix.ReleaseApproved, "matrix always fail-closed");
Console.WriteLine($"PASS: Windows AND-01..03/WIN-01..03 EXIF 1..8, JPEG matte, PNG alpha & PDF reopen ({ceepRows} traces)");


string rcbFixture = Path.Combine(AppContext.BaseDirectory, "release-closure-bundle-v1.tsv");
Require(File.Exists(rcbFixture), "REL-01 / REL-02 / REL-03 release closure bundle fixture copied");
int rcbRows = 0;
foreach (string row in File.ReadLines(rcbFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 13, "rcb golden columns");
    Require(ReleaseClosureAndBundleValidatorContract.TryParseDomain(fields[1], out var rDomain), "rcb domain");
    Require(ReleaseClosureAndBundleValidatorContract.TryParsePlatform(fields[2], out var rPlatform), "rcb platform");
    Require(ReleaseClosureAndBundleValidatorContract.TryParseVerdict(fields[12], out var expRcbVerdict), "rcb verdict");
    var rActual = ReleaseClosureAndBundleValidatorContract.EvaluateCase(new BundleCaseInput(
        Domain: rDomain,
        Platform: rPlatform,
        NoticeCount: int.Parse(fields[3]),
        PomCount: int.Parse(fields[4]),
        RedistSeparate: bool.Parse(fields[5]),
        HashPinsAndCounselComplete: bool.Parse(fields[6]),
        ProbeCount: int.Parse(fields[7]),
        DeviceFingerprint: fields[8],
        ManifestToken: fields[9],
        CertOk: bool.Parse(fields[10])));
    Require(rActual.Admitted == bool.Parse(fields[11]), "rcb admitted " + fields[0]);
    Require(rActual.Verdict == expRcbVerdict, "rcb verdict eq " + fields[0]);
    Require(!rActual.ReleaseApproved, "rcb always fail-closed");
    rcbRows++;
}
Require(rcbRows == 16, "all 16 REL-01/REL-02/REL-03 release closure bundle traces verified");
Require(ReleaseClosureAndBundleValidatorContract.IsEmulatorOrSpoofFingerprint("sdk_gphone64_x86_64-ranchu"), "emulator guard");
Require(ReleaseClosureAndBundleValidatorContract.HasOfflinePrivacyLeakToken("android.permission.INTERNET"), "privacy leak guard");
Console.WriteLine($"PASS: Windows REL-01/REL-02/REL-03 85 NOTICE/42 POM, device bundle & SBOM validator ({rcbRows} traces)");


string uxsFixture = Path.Combine(AppContext.BaseDirectory, "ux-localization-theme-stress-v1.tsv");
Require(File.Exists(uxsFixture), "UX-02 localization/WCAG/theme stress fixture copied");
int uxsRows = 0;
foreach (string row in File.ReadLines(uxsFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 11, "uxs golden columns");
    Require(UiLocalizationThemeStressContract.TryParseDomain(fields[1], out var uDomain), "uxs domain");
    Require(UiLocalizationThemeStressContract.TryParsePlatform(fields[2], out var uPlatform), "uxs platform");
    Require(UiLocalizationThemeStressContract.TryParseVerdict(fields[10], out var expUxsVerdict), "uxs verdict");
    var uActual = UiLocalizationThemeStressContract.EvaluateCase(new UxStressCaseInput(
        Domain: uDomain,
        Platform: uPlatform,
        Language: AppLocalizationContract.ParseLanguage(fields[3]),
        ThemePref: AppLocalizationContract.ParseTheme(fields[4]),
        SystemDark: bool.Parse(fields[5]),
        WireInput: fields[6],
        ArgValue: fields[7],
        ContrastOverride: fields[8]));
    Require(uActual.Admitted == bool.Parse(fields[9]), "uxs admitted " + fields[0]);
    Require(uActual.Verdict == expUxsVerdict, "uxs verdict eq " + fields[0]);
    Require(!uActual.ReleaseApproved, "uxs always fail-closed");
    uxsRows++;
}
Require(uxsRows == 16, "all 16 UX-02 stress rows verified");
var uxBench = UiLocalizationThemeStressContract.RunLiveUxStressBenchmark();
Require(uxBench.KeyCount == 34, "34 TR/EN keys");
Require(uxBench.LightSurfaceContrast >= 7.0 && uxBench.DarkSurfaceContrast >= 7.0, "WCAG AAA light & dark contrast");
Require(uxBench.RoundtripCycles == 100 && uxBench.ExpansionRatioBounded, "100-cycle roundtrip & expansion bounded");
Require(!uxBench.ReleaseApproved, "ux benchmark always fail-closed");
Console.WriteLine($"PASS: Windows UX-02 WCAG AAA, 100-cycle prefs & 34-key TR/EN stress ({uxsRows} traces)");

string pdpFixture = Path.Combine(AppContext.BaseDirectory, "physical-device-packager-v1.tsv");
Require(File.Exists(pdpFixture), "REL-02 physical device packager fixture copied");
int pdpRows = 0;
foreach (string row in File.ReadLines(pdpFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 11, "pdp golden columns");
    Require(PhysicalDeviceEvidenceGeneratorContract.TryParseDomain(fields[1], out var pDomain), "pdp domain");
    Require(PhysicalDeviceAcceptanceContract.TryParsePlatform(fields[2], out var pPlatform), "pdp platform");
    Require(PhysicalDeviceEvidenceGeneratorContract.TryParseVerdict(fields[10], out var expPdpVerdict), "pdp verdict");
    var pActual = PhysicalDeviceEvidenceGeneratorContract.EvaluateCase(new PackagerCaseInput(
        Domain: pDomain,
        Platform: pPlatform,
        ProbesCollected: int.Parse(fields[3]),
        PreflightFlags: fields[4],
        FailureSeverity: fields[5],
        ManifestShaOk: bool.Parse(fields[6]),
        EmulatorDetected: bool.Parse(fields[7])));
    Require(pActual.Admitted == bool.Parse(fields[8]), "pdp admitted " + fields[0]);
    Require(pActual.BundleReady == bool.Parse(fields[9]), "pdp bundleReady " + fields[0]);
    Require(pActual.Verdict == expPdpVerdict, "pdp verdict eq " + fields[0]);
    Require(!pActual.ReleaseApproved, "pdp always fail-closed");
    pdpRows++;
}
Require(pdpRows == 16, "all 16 REL-02 packager/preflight/failure-log rows verified");
var pdpTpl = PhysicalDeviceEvidenceGeneratorContract.BuildDryRunTemplateSummary();
Require(pdpTpl.MandatoryProbeCount == 10 && pdpTpl.ProbesExecuted == 0 && !pdpTpl.PhysicalHardwareExecuted && !pdpTpl.ReleaseApproved, "sandbox dry-run invariant");
Require(PhysicalDeviceEvidenceGeneratorContract.ContainsSensitiveSecretToken("Authorization: Bearer secret"), "failure log secret guard");
Console.WriteLine($"PASS: Windows REL-02 physical device preflight, 10-probe packager & failure-log schema ({pdpRows} traces)");
string e2eFixture = Path.Combine(AppContext.BaseDirectory, "e2e-pipeline-gate-closure-v1.tsv");
Require(File.Exists(e2eFixture), "E2E pipeline & 11-gate closure fixture copied");
int e2eRows = 0;
foreach (string row in File.ReadLines(e2eFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 12, "e2e golden columns");
    Require(EndToEndPipelineAndGateClosureContract.TryParseDomain(fields[1], out var eDomain), "e2e domain");
    Require(EndToEndPipelineAndGateClosureContract.TryParsePlatform(fields[2], out var ePlatform), "e2e platform");
    Require(EndToEndPipelineAndGateClosureContract.TryParseVerdict(fields[11], out var expE2eVerdict), "e2e verdict");
    var eActual = EndToEndPipelineAndGateClosureContract.EvaluateCase(new E2eScenarioInput(
        Domain: eDomain,
        Platform: ePlatform,
        PageCount: int.Parse(fields[3]),
        ExifTag: int.Parse(fields[4]),
        FilterName: fields[5],
        OcrLang: fields[6],
        PinOk: bool.Parse(fields[7]),
        SafOrJournalOk: bool.Parse(fields[8]),
        ExternalPillarsCsv: fields[9]));
    Require(eActual.PipelinePassed == bool.Parse(fields[10]), "e2e pass " + fields[0]);
    Require(eActual.Verdict == expE2eVerdict, "e2e verdict eq " + fields[0]);
    Require(!eActual.LiveRepoReleaseApproved, "e2e live repo always fail-closed");
    e2eRows++;
}
Require(e2eRows == 16, "all 16 E2E pipeline & gate closure traces verified");
var e2eBase = EndToEndPipelineAndGateClosureContract.EvaluateLiveRepoBaseline();
Require(e2eBase.HardGateCount == 11 && e2eBase.ExternalPillarsSatisfied == 0 && !e2eBase.CandidateForReview && !e2eBase.ReleaseApproved, "live repo stays hard no-go");
Console.WriteLine($"PASS: Windows E2E cross-pipeline & 11-hard-gate closure verifier ({e2eRows} traces)");
string lhspFixture = Path.Combine(AppContext.BaseDirectory, "legal-handoff-signing-precheck-v1.tsv");
Require(File.Exists(lhspFixture), "REL-01/REL-03 legal handoff & signing precheck fixture copied");
int lhspRows = 0;
foreach (string row in File.ReadLines(lhspFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 11, "lhsp golden columns");
    Require(LegalCounselHandoffAndSigningPrecheckContract.TryParseDomain(fields[1], out var lDomain), "lhsp domain");
    Require(LegalCounselHandoffAndSigningPrecheckContract.TryParsePlatform(fields[2], out var lPlatform), "lhsp platform");
    Require(LegalCounselHandoffAndSigningPrecheckContract.TryParseVerdict(fields[10], out var expLhspVerdict), "lhsp verdict");
    var lActual = LegalCounselHandoffAndSigningPrecheckContract.EvaluateCase(new HandoffSigningInput(
        Domain: lDomain,
        Platform: lPlatform,
        RootLicenseState: fields[3],
        NoticePomState: fields[4],
        SigningState: fields[5],
        HashPinsVerified: bool.Parse(fields[6]),
        CounselSigned: bool.Parse(fields[7])));
    Require(lActual.BundleComplete == bool.Parse(fields[8]), "lhsp bundleComplete " + fields[0]);
    Require(lActual.SigningReady == bool.Parse(fields[9]), "lhsp signingReady " + fields[0]);
    Require(lActual.Verdict == expLhspVerdict, "lhsp verdict eq " + fields[0]);
    Require(!lActual.LiveRepoReleaseApproved, "lhsp live repo always fail-closed");
    lhspRows++;
}
Require(lhspRows == 16, "all 16 REL-01/REL-03 handoff & signing precheck traces verified");
var lhspBase = LegalCounselHandoffAndSigningPrecheckContract.EvaluateLiveRepoBaseline();
Require(lhspBase.NoticeTotal == 85 && lhspBase.PomTotal == 42 && !lhspBase.RootLicensePresentInRepo && !lhspBase.HashPinsVerified && !lhspBase.ReleaseApproved, "legal handoff baseline fails closed");
Console.WriteLine($"PASS: Windows REL-01/REL-03 legal handoff, root LICENSE & signing precheck ({lhspRows} traces)");
string heigFixture = Path.Combine(AppContext.BaseDirectory, "hardware-evidence-ingest-v1.tsv");
Require(File.Exists(heigFixture), "REL-02 hardware evidence ingest fixture copied");
int heigRows = 0;
foreach (string row in File.ReadLines(heigFixture))
{
    if (string.IsNullOrWhiteSpace(row) || row.StartsWith('#')) continue;
    string[] fields = row.Split('\t');
    Require(fields.Length == 11, "heig golden columns");
    Require(HardwareEvidenceIngestAndGateClosureContract.TryParseDomain(fields[1], out var hDomain), "heig domain");
    Require(HardwareEvidenceIngestAndGateClosureContract.TryParseVerdict(fields[10], out var expHeigVerdict), "heig verdict");
    var hActual = HardwareEvidenceIngestAndGateClosureContract.EvaluateCase(new HardwareIngestCaseInput(
        Domain: hDomain,
        ProbesCollected: int.Parse(fields[2]),
        DigestAndSymlinkState: fields[3],
        TimestampState: fields[4],
        LogSecurityState: fields[5],
        ExternalPillarsCsv: fields[6]));
    Require(hActual.Admitted == bool.Parse(fields[7]), "heig admitted " + fields[0]);
    Require(hActual.BundleSealed == bool.Parse(fields[8]), "heig sealed " + fields[0]);
    Require(hActual.GatesClosedCount == int.Parse(fields[9]), "heig gatesClosed " + fields[0]);
    Require(hActual.Verdict == expHeigVerdict, "heig verdict eq " + fields[0]);
    Require(!hActual.LiveRepoReleaseApproved, "heig live repo always fail-closed");
    heigRows++;
}
Require(heigRows == 16, "all 16 REL-02 hardware evidence ingest & gate closure traces verified");
var heigBase = HardwareEvidenceIngestAndGateClosureContract.EvaluateLiveRepoBaseline();
Require(heigBase.MandatoryProbes == 10 && heigBase.ProbesCollected == 0 && heigBase.HardGateCount == 11 && heigBase.GatesClosedCount == 0 && !heigBase.HashPinsVerified && !heigBase.ReleaseApproved, "hardware ingest baseline fails closed");
Require(HardwareEvidenceIngestAndGateClosureContract.HasLogSecretOrPii("Authorization: Bearer leaked"), "pii secret scrub check");
Console.WriteLine($"PASS: Windows REL-02 10-probe hardware evidence ingest & 11-gate closure ({heigRows} traces)");

var localizedInventory = new RetiredStorageInventory.Result(new Dictionary<string, int> { ["changed"] = 2, ["linked"] = 1 }, 42, 3);
Require(localizedInventory.LocalizedSummary(true).Contains("Değişmiş: 2") &&
    localizedInventory.LocalizedSummary(true).Contains("Eksik: 0") &&
    localizedInventory.LocalizedSummary(false).Contains("Linked: 1") &&
    localizedInventory.LocalizedSummary(false).Contains("not scanned=3") &&
    localizedInventory.LocalizedSummary(false).Contains("No deletion.") && localizedInventory.Warning,
    "TUR074 bilingual inventory includes zero states");
Console.WriteLine("PASS: TUR074 bilingual retirement inventory summary");
var refreshGate = new StorageRefreshGate();
var firstRefresh = refreshGate.Begin()!;
Require(refreshGate.Begin() == null, "duplicate refresh");
refreshGate.Invalidate();
Require(refreshGate.Refreshing && !refreshGate.Complete(firstRefresh, true, true), "invalidated callback");
var secondRefresh = refreshGate.Begin()!;
Require(!refreshGate.Complete(firstRefresh, true, true) && refreshGate.Refreshing, "old callback cannot release new scan");
Require(!refreshGate.Complete(secondRefresh, false, true), "external manifest change");
var thirdRefresh = refreshGate.Begin()!;
Require(refreshGate.Complete(thirdRefresh, true, true) && !refreshGate.Stale, "current result accepted");
var failedRefresh = refreshGate.Begin()!;
Require(!refreshGate.Complete(failedRefresh, true, false), "failed refresh");
var closingRefresh = refreshGate.Begin()!;
refreshGate.Close();
Require(!refreshGate.Complete(closingRefresh, true, true) && refreshGate.Begin() == null && refreshGate.Stale, "closed refresh");
var refreshRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(refreshRoot);
try
{
    var mp = Path.Combine(refreshRoot, "manifest.txt");
    Require(StorageManifestSnapshot.Read(mp) == null, "missing manifest");
    File.WriteAllText(mp, "");
    var emptyManifest = StorageManifestSnapshot.Read(mp);
    Require(!StorageManifestSnapshot.Same(null, emptyManifest), "missing differs from empty");
    File.WriteAllText(mp, "abc");
    var beforeManifest = StorageManifestSnapshot.Read(mp);
    File.WriteAllText(mp, "xyz");
    Require(!StorageManifestSnapshot.Same(beforeManifest, StorageManifestSnapshot.Read(mp)), "same-size external change");
    File.Move(mp, mp + ".retained");
    Require(!StorageManifestSnapshot.Same(beforeManifest, StorageManifestSnapshot.Read(mp)), "external rename");
    Require(File.ReadAllText(mp + ".retained") == "xyz", "original retained");
    using (var largeManifest = File.Create(mp)) largeManifest.SetLength(StorageManifestSnapshot.MaxBytes + 1);
    bool rejected = false;
    try { StorageManifestSnapshot.Read(mp); } catch (IOException) { rejected = true; }
    Require(rejected, "manifest budget");
}
finally { Directory.Delete(refreshRoot, true); }
Console.WriteLine("PASS: TUR075 refresh gate and real manifest change boundaries");
var saveRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(saveRoot);
try
{
    var target = Path.Combine(saveRoot, "manifest.txt");
    var stage = Path.Combine(saveRoot, "staged.txt");
    var guard = new ManifestWriteGuard(StorageManifestSnapshot.Read(target));
    File.WriteAllText(stage, "first");
    guard.Commit(target, stage);
    Require(File.ReadAllText(target) == "first", "initial save");
    File.WriteAllText(stage, "second");
    guard.Commit(target, stage);
    Require(File.ReadAllText(target) == "second", "baseline advanced");
    File.WriteAllText(target, "extern");
    File.WriteAllText(stage, "third");
    bool refusedSave = false;
    try { guard.Commit(target, stage); } catch (IOException) { refusedSave = true; }
    Require(refusedSave && guard.Blocked && File.ReadAllText(target) == "extern" && File.ReadAllText(stage) == "third", "external change preserved");
    File.WriteAllText(target, "second");
    refusedSave = false;
    try { guard.Commit(target, stage); } catch (IOException) { refusedSave = true; }
    Require(refusedSave && File.ReadAllText(target) == "second", "blocked session never rebases");
}
finally { Directory.Delete(saveRoot, true); }
Console.WriteLine("PASS: TUR076 optimistic manifest save conflict preservation");
var orphanRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(orphanRoot);
try
{
    string a = "00000000-0000-0000-0000-000000000001.jpg";
    string b = "00000000-0000-0000-0000-000000000002.png";
    string c = "00000000-0000-0000-0000-000000000003.jpg";
    string sha = new string('0', 64);
    foreach (var name in new[] { a, b, c, "other.jpg" }) File.WriteAllBytes(Path.Combine(orphanRoot, name), new byte[] { 1, 2, 3 });
    var result = UnreferencedOriginalInventory.Inspect(orphanRoot, new[] { a + ":" + sha, RetiredAssetJournal.Encode(b, sha) });
    Require(result.Count == 1 && result.Bytes == 3 && !result.Incomplete, "unreferenced original candidate");
    Require(UnreferencedOriginalInventory.Inspect(orphanRoot, new[] { "broken" }).Incomplete &&
        UnreferencedOriginalInventory.Inspect(orphanRoot, new[] { "broken" }).Count == 0, "malformed manifest fails closed");
    Require(File.Exists(Path.Combine(orphanRoot, c)), "candidate preserved");
}
finally { Directory.Delete(orphanRoot, true); }
Console.WriteLine("PASS: TUR077 read-only unreferenced original inventory");
var hashRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(hashRoot);
try
{
    string Name(int i) => $"00000000-0000-0000-0000-{i:D12}.jpg";
    File.WriteAllBytes(Path.Combine(hashRoot, Name(1)), new byte[] { 1, 2, 3 });
    File.WriteAllBytes(Path.Combine(hashRoot, Name(2)), new byte[] { 4 });
    using (var large = File.Create(Path.Combine(hashRoot, Name(3)))) large.SetLength(8L * 1024 * 1024 + 1);
    Directory.CreateDirectory(Path.Combine(hashRoot, Name(4)));
    var manifest = new[] { Name(2).Replace(".jpg", ".png") + ":" + new string('0', 64) };
    var observation = UnreferencedOriginalInventory.Inspect(hashRoot, manifest);
    Require(observation.Count == 2 && observation.Incomplete, "bounded candidate count");
    Require(observation.Details!.Single(x => x.Name == Name(1)).Sha256 == "039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81", "observed SHA");
    Require(observation.Details!.Single(x => x.Name == Name(3)).State == "oversize", "oversize");
    Require(observation.Details!.Single(x => x.Name == Name(4)).State == "unknown", "nonregular");
    Require(!observation.Details!.Any(x => x.Name == Name(2)), "alias excluded");
    for (int i = 5; i <= 520; i++) File.WriteAllBytes(Path.Combine(hashRoot, Name(i)), Array.Empty<byte>());
    var bounded = UnreferencedOriginalInventory.Inspect(hashRoot, manifest);
    Require(bounded.Incomplete && bounded.Count <= 512 && bounded.Details!.Count <= 16, "entry and detail budget");
    Require(File.ReadAllBytes(Path.Combine(hashRoot, Name(1))).SequenceEqual(new byte[] { 1, 2, 3 }), "original unchanged");
}
finally { Directory.Delete(hashRoot, true); }
Console.WriteLine("PASS: TUR078 bounded unreferenced SHA observations");
var budgetRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(budgetRoot);
try
{
    for (int i = 1; i <= 5; i++)
    {
        using var file = File.Create(Path.Combine(budgetRoot, $"00000000-0000-0000-0000-{i:D12}.jpg"));
        file.SetLength(8L * 1024 * 1024);
    }
    var observed = UnreferencedOriginalInventory.Inspect(budgetRoot, Array.Empty<string>());
    Require(observed.Count == 5 && observed.Observed == 4 && observed.Incomplete, "aggregate read budget");
    Require(observed.Details!.Count(x => x.State == "budget" && x.Sha256 == null) == 1, "budget skipped hash");
    Require(observed.DetailText(true).Contains("Okuma bütçesi") && observed.DetailText(false).Contains("Read budget"), "localized details");
    Require(UnreferencedOriginalInventory.Inspect(budgetRoot, new[] { new string(' ', 4 * 1024 * 1024 + 1) }).Incomplete, "manifest bound");
    Require(Directory.GetFiles(budgetRoot).Length == 5, "originals preserved");
}
finally { Directory.Delete(budgetRoot, true); }
Console.WriteLine("PASS: TUR079 aggregate SHA budget and localized details");
var boundaryRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(boundaryRoot);
try
{
    var multibyteRow = new string('\u3000', 100);
    var paddingRow = new string(' ', StorageManifestSnapshot.MaxBytes - 302);
    foreach (var separator in new[] { "\n", "\r\n" })
    {
        var atLimit = multibyteRow + separator + paddingRow;
        var snapshotPath = Path.Combine(boundaryRoot, "sample.manifest");
        File.WriteAllBytes(snapshotPath, System.Text.Encoding.UTF8.GetBytes(atLimit));
        Require(!UnreferencedOriginalInventory.Inspect(boundaryRoot, StorageManifestSnapshot.Lines(StorageManifestSnapshot.Read(snapshotPath))).Incomplete, "multiline UTF-8 at limit");
        Require(UnreferencedOriginalInventory.Inspect(boundaryRoot, StorageManifestSnapshot.Lines(System.Text.Encoding.UTF8.GetBytes(atLimit + " "))).Incomplete, "multiline UTF-8 over normalized limit");
        var terminal = atLimit[..^2] + separator;
        Require(!UnreferencedOriginalInventory.Inspect(boundaryRoot, StorageManifestSnapshot.Lines(System.Text.Encoding.UTF8.GetBytes(terminal))).Incomplete, "terminal separator does not add a row");
    }
    Console.WriteLine("PASS: TUR081 multiline UTF-8 LF/CRLF manifest boundaries");
    Require(!UnreferencedOriginalInventory.Inspect(boundaryRoot, new[] { new string(' ', 4 * 1024 * 1024 - 1) }).Incomplete, "exact normalized manifest limit");
    Require(UnreferencedOriginalInventory.Inspect(boundaryRoot, new[] { new string(' ', 4 * 1024 * 1024) }).Incomplete, "normalized manifest limit exceeded");
}
finally { Directory.Delete(boundaryRoot, true); }
Console.WriteLine("PASS: TUR080 normalized manifest boundary");
var disclosureGate = new StorageRefreshGate();
disclosureGate.ToggleDetails(false);
Require(!disclosureGate.DetailsExpanded, "empty inventory cannot expand");
disclosureGate.ToggleDetails(true);
Require(disclosureGate.DetailsExpanded, "details open");
Require(!disclosureGate.Complete(disclosureGate.Begin()!, true, false) && disclosureGate.DetailsExpanded, "failed refresh preserves details");
var invalidatedDisclosure = disclosureGate.Begin()!;
disclosureGate.Invalidate();
Require(!disclosureGate.Complete(invalidatedDisclosure, true, true) && disclosureGate.DetailsExpanded, "invalidated refresh preserves details");
Require(disclosureGate.Complete(disclosureGate.Begin()!, true, true) && !disclosureGate.DetailsExpanded, "accepted refresh closes details");
Console.WriteLine("PASS: TUR083 inventory disclosure refresh parity");
var freshnessGate = new StorageRefreshGate();
Require(freshnessGate.Complete(freshnessGate.Begin()!, true, true) && !freshnessGate.Stale, "accepted inventory is current");
var pendingFreshness = freshnessGate.Begin()!;
Require(freshnessGate.Stale, "pending refresh marks prior inventory stale");
Require(!freshnessGate.Complete(pendingFreshness, false, true) && freshnessGate.Stale, "manifest change keeps prior inventory stale");
Require(freshnessGate.Complete(freshnessGate.Begin()!, true, true) && !freshnessGate.Stale, "accepted refresh clears stale state");
Console.WriteLine("PASS: TUR084 inventory freshness transitions");
foreach (bool hasCandidates in new[] { false, true })
    foreach (bool refreshEnabled in new[] { false, true })
        Require(InventoryFocus.Target(false, hasCandidates, refreshEnabled) == InventoryFocusTarget.None,
            "focus outside inventory details stays in place");
Require(InventoryFocus.Target(true, true, false) == InventoryFocusTarget.Disclosure, "disclosure survives without refresh");
Require(InventoryFocus.Target(true, true, true) == InventoryFocusTarget.Disclosure, "disclosure precedes refresh");
Require(InventoryFocus.Target(true, false, true) == InventoryFocusTarget.Refresh, "refresh is the fallback");
Require(InventoryFocus.Target(true, false, false) == InventoryFocusTarget.None, "disabled refresh is not a target");
Console.WriteLine("PASS: TUR087 inventory collapse focus target matrix (8 cases)");
{
    var refreshOwnership = new StorageRefreshGate();
    refreshOwnership.ToggleDetails(true);
    var earlierRefresh = refreshOwnership.Begin()!;
    Require(refreshOwnership.Owns(earlierRefresh), "initial refresh owns completion");
    Require(!refreshOwnership.Complete(earlierRefresh, false, true) && refreshOwnership.DetailsExpanded &&
        refreshOwnership.Stale, "manifest mismatch preserves stale expanded details");
    var currentRefresh = refreshOwnership.Begin()!;
    Require(!refreshOwnership.Owns(earlierRefresh) && !refreshOwnership.Complete(earlierRefresh, true, true),
        "late completion is rejected");
    Require(refreshOwnership.Owns(currentRefresh) && refreshOwnership.Refreshing && refreshOwnership.DetailsExpanded,
        "late completion does not consume current refresh or collapse details");
    Require(refreshOwnership.Complete(currentRefresh, true, true) && !refreshOwnership.DetailsExpanded &&
        InventoryFocus.Target(true, true, true) == InventoryFocusTarget.Disclosure,
        "accepted refresh collapses and keeps the disclosure focus priority");
    refreshOwnership.ToggleDetails(true);
    var closingOwnershipRefresh = refreshOwnership.Begin()!;
    refreshOwnership.Close();
    Require(!refreshOwnership.Owns(closingOwnershipRefresh) && !refreshOwnership.Complete(closingOwnershipRefresh, true, true) &&
        refreshOwnership.DetailsExpanded, "closed view rejects completion");
    Console.WriteLine("PASS: TUR088 rejected and late inventory refresh ownership");
}
{
    var eligibilityCases = new (bool Busy, bool Open, bool Owned, bool Restored, bool Expected)[]
    {
        (false, true, true, true, true),
        (true, true, true, true, false),
        (false, false, true, true, false),
        (false, true, false, true, false),
        (false, true, true, false, false)
    };
    foreach (var state in eligibilityCases)
    {
        bool inventoryRefreshAvailable = StorageRefreshGate.CanRefresh(state.Busy, state.Open, state.Owned, state.Restored);
        Require(inventoryRefreshAvailable == state.Expected, "refresh availability");
        var inventoryFallbackTarget = state.Expected ? InventoryFocusTarget.Refresh : InventoryFocusTarget.None;
        Require(InventoryFocus.Target(true, false, inventoryRefreshAvailable) == inventoryFallbackTarget, "refresh focus follows availability");
    }
    Console.WriteLine("PASS: TUR089 inventory refresh availability and focus (5 cases)");
}
{
    var freshnessCases = new (bool CanRefresh, bool Busy, string Tr, string En)[]
    {
        (true, false, "Gösterilen envanter eski olabilir. Depolamayı yenileyin.", "The displayed inventory may be out of date. Refresh storage."),
        (false, true, "Gösterilen envanter eski olabilir. Bir işlem sürüyor.", "The displayed inventory may be out of date. An operation is in progress."),
        (false, false, "Gösterilen envanter eski olabilir. Depolama şu anda yenilenemiyor.", "The displayed inventory may be out of date. Storage refresh is currently unavailable.")
    };
    foreach (bool turkish in new[] { true, false })
    {
        Require(StorageFreshness.Warning(turkish, false, true, true, false) == "", "missing snapshot has no warning");
        Require(StorageFreshness.Warning(turkish, true, false, true, false) == "", "current snapshot has no warning");
        foreach (var freshnessCase in freshnessCases)
            Require(StorageFreshness.Warning(turkish, true, true, freshnessCase.CanRefresh, freshnessCase.Busy) ==
                (turkish ? freshnessCase.Tr : freshnessCase.En), "localized stale inventory guidance");
    }
    Console.WriteLine("PASS: TUR090 localized inventory freshness guidance (10 cases)");
}
{
    var notificationGate = new StorageRefreshGate();
    var initialTicket = notificationGate.Begin()!;
    Require(!notificationGate.UserRefreshInProgress, "startup does not announce refresh");
    Require(notificationGate.Complete(initialTicket, true, true), "startup completes");
    var userTicket = notificationGate.Begin(userInitiated: true)!;
    Require(!notificationGate.Complete(initialTicket, true, true), "late startup completion is rejected");
    Require(StorageFreshness.Warning(true, false, true, false, true, notificationGate.UserRefreshInProgress) ==
        "Depolama envanteri yenileniyor.", "Turkish active refresh status without a snapshot");
    Require(StorageFreshness.Warning(false, true, true, false, true, notificationGate.UserRefreshInProgress) ==
        "Refreshing storage inventory.", "English active refresh status with a snapshot");
    notificationGate.Invalidate();
    Require(notificationGate.UserRefreshInProgress && !notificationGate.Complete(userTicket, true, true) &&
        !notificationGate.UserRefreshInProgress, "invalidation holds until the active ticket completes");
    Require(StorageFreshness.Warning(false, true, true, false, true, notificationGate.UserRefreshInProgress) ==
        "The displayed inventory may be out of date. An operation is in progress.", "unrelated operation uses generic guidance");
    var closingTicket = notificationGate.Begin(userInitiated: true)!;
    notificationGate.Close();
    Require(!notificationGate.Complete(closingTicket, true, true) && !notificationGate.UserRefreshInProgress,
        "closed session does not announce late completion");
    Console.WriteLine("PASS: TUR091 user refresh live status and ticket transitions");
}
{
    var outcomeGate = new StorageRefreshGate();
    Require(outcomeGate.Complete(outcomeGate.Begin()!, true, true) && outcomeGate.UserRefreshOutcome == null,
        "opening has no user outcome");
    var completedOutcomeTicket = outcomeGate.Begin(userInitiated: true)!;
    Require(outcomeGate.Complete(completedOutcomeTicket, true, true) &&
        outcomeGate.UserRefreshOutcome == StorageRefreshOutcome.Refreshed, "successful user outcome");
    Require(!outcomeGate.Complete(completedOutcomeTicket, false, false) &&
        outcomeGate.UserRefreshOutcome == StorageRefreshOutcome.Refreshed, "duplicate cannot overwrite success");
    var failingOutcomeTicket = outcomeGate.Begin(userInitiated: true)!;
    Require(!outcomeGate.Complete(completedOutcomeTicket, true, true) &&
        outcomeGate.UserRefreshOutcome == null, "late completion while next user ticket runs");
    outcomeGate.ToggleDetails(true);
    Require(!outcomeGate.Complete(failingOutcomeTicket, false, false) &&
        outcomeGate.UserRefreshOutcome == StorageRefreshOutcome.Failed && outcomeGate.DetailsExpanded,
        "failed refresh retains details");
    Require(!outcomeGate.Complete(outcomeGate.Begin(userInitiated: true)!, false, true) &&
        outcomeGate.UserRefreshOutcome == StorageRefreshOutcome.ManifestChanged && outcomeGate.DetailsExpanded,
        "manifest mismatch retains details");
    var invalidatedOutcomeTicket = outcomeGate.Begin(userInitiated: true)!;
    outcomeGate.Invalidate();
    Require(!outcomeGate.Complete(invalidatedOutcomeTicket, true, true) &&
        outcomeGate.UserRefreshOutcome == StorageRefreshOutcome.ManifestChanged, "invalidated read is discarded");
    outcomeGate.Invalidate();
    Require(outcomeGate.UserRefreshOutcome == null, "invalidation clears prior outcome");
    var closeOutcomeTicket = outcomeGate.Begin(userInitiated: true)!;
    outcomeGate.Close();
    Require(!outcomeGate.Complete(closeOutcomeTicket, true, true) && outcomeGate.UserRefreshOutcome == null,
        "closed view rejects late result");
    var outcomeExamples = new (StorageRefreshOutcome Outcome, string Tr, string En)[]
    {
        (StorageRefreshOutcome.Refreshed, "Depolama envanteri yenilendi.", "Storage inventory refreshed."),
        (StorageRefreshOutcome.Failed, "Depolama envanteri yenilenemedi.", "Storage inventory refresh failed."),
        (StorageRefreshOutcome.ManifestChanged, "Manifest değiştiği için yenileme uygulanmadı.", "Refresh discarded because the manifest changed.")
    };
    foreach (var example in outcomeExamples)
    {
        Require(StorageFreshness.Warning(true, false, true, false, false, outcome: example.Outcome) == example.Tr,
            "Turkish refresh outcome without snapshot");
        Require(StorageFreshness.Warning(false, false, true, false, false, outcome: example.Outcome) == example.En,
            "English refresh outcome without snapshot");
    }
    foreach (bool otherBusy in new[] { false, true })
        Require(StorageFreshness.Warning(false, true, true, !otherBusy, otherBusy, outcome: StorageRefreshOutcome.Failed) ==
            "Storage inventory refresh failed. The displayed inventory may be out of date.", "busy change leaves the same outcome message");
    Console.WriteLine("PASS: TUR092 localized refresh outcomes and ticket ownership");
}
{
    List<string> ReplayInventoryRefreshJourney(bool turkish)
    {
        var journeyGate = new StorageRefreshGate();
        var publishedStatuses = new List<string>();
        var previousStatus = "";
        void RenderJourneyStatus(string step, bool hasSnapshot, bool otherBusy = false)
        {
            bool busy = journeyGate.Refreshing || otherBusy;
            var current = StorageFreshness.Warning(turkish, hasSnapshot, journeyGate.Stale, !busy, busy,
                journeyGate.UserRefreshInProgress, journeyGate.UserRefreshOutcome);
            if (current != previousStatus) publishedStatuses.Add($"{step}\t{current}");
            previousStatus = current;
        }
        var openingJourneyTicket = journeyGate.Begin()!;
        RenderJourneyStatus("opening", false);
        Require(journeyGate.Complete(openingJourneyTicket, true, true), "opening completes");
        journeyGate.ToggleDetails(true);
        RenderJourneyStatus("opened", true);
        var failingJourneyTicket = journeyGate.Begin(userInitiated: true)!;
        RenderJourneyStatus("read-start", true);
        RenderJourneyStatus("read-repeat", true);
        Require(!journeyGate.Complete(failingJourneyTicket, true, false) && journeyGate.DetailsExpanded,
            "read failure keeps details open");
        RenderJourneyStatus("read-failed", true);
        RenderJourneyStatus("read-failed-busy", true, otherBusy: true);

        var changedJourneyTicket = journeyGate.Begin(userInitiated: true)!;
        RenderJourneyStatus("manifest-check-start", true);
        Require(!journeyGate.Complete(failingJourneyTicket, true, true), "late ticket cannot publish");
        RenderJourneyStatus("late-result", true);
        Require(!journeyGate.Complete(changedJourneyTicket, false, true) && journeyGate.DetailsExpanded,
            "changed manifest keeps details open");
        RenderJourneyStatus("manifest-changed", true);

        var retryJourneyTicket = journeyGate.Begin(userInitiated: true)!;
        RenderJourneyStatus("retry-start", true);
        bool journeyWasExpanded = journeyGate.DetailsExpanded;
        Require(journeyWasExpanded && journeyGate.Complete(retryJourneyTicket, true, true) &&
            !journeyGate.DetailsExpanded, "successful retry closes details");
        Require(InventoryFocus.Target(journeyWasExpanded, true, true) == InventoryFocusTarget.Disclosure &&
            InventoryFocus.Target(journeyWasExpanded, false, true) == InventoryFocusTarget.Refresh &&
            InventoryFocus.Target(false, true, true) == InventoryFocusTarget.None, "accepted retry focus priority");
        RenderJourneyStatus("retry-succeeded", true);
        RenderJourneyStatus("retry-succeeded-busy", true, otherBusy: true);
        return publishedStatuses;
    }

    var journeyFixture = Path.Combine(AppContext.BaseDirectory, "inventory-refresh-journey-v2.tsv");
    Require(File.Exists(journeyFixture), "shared bilingual inventory refresh fixture copied");
    var expectedJourney = File.ReadAllLines(journeyFixture, System.Text.Encoding.UTF8);
    Require(expectedJourney.Length == 7 && expectedJourney[0] == "# step\tstatus-en\tstatus-tr", "fixture schema and row count");
    var rows = expectedJourney.Skip(1).Select(row => row.Split('\t')).ToArray();
    Require(rows.All(row => row.Length == 3 && row.All(field => !string.IsNullOrWhiteSpace(field))), "nonempty fixture fields");
    string[] english = rows.Select(row => $"{row[0]}\t{row[1]}").ToArray();
    string[] turkish = rows.Select(row => $"{row[0]}\t{row[2]}").ToArray();
    var priorEnglishPath = Path.Combine(AppContext.BaseDirectory, "inventory-refresh-journey-v1.tsv");
    Require(File.ReadAllLines(priorEnglishPath, System.Text.Encoding.UTF8).SequenceEqual(new[] { "# step\tstatus" }.Concat(english)),
        "v2 English retains the v1 contract");
    Require(ReplayInventoryRefreshJourney(false).SequenceEqual(english), "English refresh journey matches six fixture rows");
    Require(ReplayInventoryRefreshJourney(true).SequenceEqual(turkish), "Turkish refresh journey matches six fixture rows");
    Console.WriteLine("PASS: TUR095 shared inventory-refresh-journey-v2.tsv (TR/EN, 6 transitions each)");
    Console.WriteLine("PASS: TUR093 complete inventory refresh journey and focus priority (6 status transitions)");
}
{
    var evidenceRoot = Path.Combine(Path.GetTempPath(), $"escanner-refresh-evidence-{Guid.NewGuid():N}");
    Directory.CreateDirectory(evidenceRoot);
    try
    {
        var original = Path.Combine(evidenceRoot, "01234567-89ab-4def-8123-456789abcdef.png");
        byte[] originalBytes = [1, 4, 9, 16];
        File.WriteAllBytes(original, originalBytes);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(originalBytes)).ToLowerInvariant();
        var manifest = Path.Combine(evidenceRoot, "synthetic-manifest.txt");
        File.WriteAllText(manifest, "");
        var before = StorageManifestSnapshot.Read(manifest);
        Require(RetiredStorageInventory.Inspect(evidenceRoot, StorageManifestSnapshot.Lines(before)).Unreferenced?.Count == 1,
            "synthetic candidate is visible in the original snapshot");

        var evidenceGate = new StorageRefreshGate();
        Require(evidenceGate.Complete(evidenceGate.Begin()!, true, true), "synthetic initial snapshot accepted");
        evidenceGate.ToggleDetails(true);
        var failedTicket = evidenceGate.Begin(userInitiated: true)!;
        bool readSucceeded = true;
        try { _ = File.ReadAllText(Path.Combine(evidenceRoot, "missing-manifest.txt")); }
        catch (FileNotFoundException) { readSucceeded = false; }
        Require(!readSucceeded && !evidenceGate.Complete(failedTicket, true, readSucceeded) &&
            evidenceGate.UserRefreshOutcome == StorageRefreshOutcome.Failed && evidenceGate.DetailsExpanded && evidenceGate.Stale,
            "real missing-file read retains details and marks failure");
        Require(!evidenceGate.Complete(failedTicket, true, true) && evidenceGate.UserRefreshOutcome == StorageRefreshOutcome.Failed,
            "duplicate cannot overwrite a read failure");

        var changedTicket = evidenceGate.Begin(userInitiated: true)!;
        var snapshot = RetiredStorageInventory.Inspect(evidenceRoot, StorageManifestSnapshot.Lines(before));
        Require(snapshot.Unreferenced?.Count == 1, "read sees the original synthetic manifest version");
        File.WriteAllText(manifest, $"{Path.GetFileName(original)}:{sha}");
        bool same = StorageManifestSnapshot.Same(before, StorageManifestSnapshot.Read(manifest));
        Require(!same && !evidenceGate.Complete(changedTicket, same, true) &&
            evidenceGate.UserRefreshOutcome == StorageRefreshOutcome.ManifestChanged && evidenceGate.DetailsExpanded && evidenceGate.Stale,
            "real manifest change rejects the old snapshot");

        var closingEvidenceTicket = evidenceGate.Begin(userInitiated: true)!;
        evidenceGate.Close();
        Require(!evidenceGate.Complete(closingEvidenceTicket, true, true) && evidenceGate.UserRefreshOutcome is null,
            "closed gate rejects the late completion");
        Require(File.ReadAllBytes(original).SequenceEqual(originalBytes), "synthetic original is byte-identical");
        Console.WriteLine("PASS: TUR097 storage fault evidence (A11Y-03/04/06 model only)");
    }
    finally { Directory.Delete(evidenceRoot, true); }
}
return 0;
