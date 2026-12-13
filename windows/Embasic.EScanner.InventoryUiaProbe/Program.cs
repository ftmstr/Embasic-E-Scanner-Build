using System.Diagnostics;
using System.Text.Json;
using System.Windows.Automation;

if (args.Length != 1 || !int.TryParse(args[0], out int processId) || processId <= 0)
{
    Console.Error.WriteLine("Usage: Embasic.EScanner.InventoryUiaProbe <WinUI preview process id>");
    return 2;
}

try
{
    using var process = Process.GetProcessById(processId);
    if (!string.Equals(process.ProcessName, "Embasic.EScanner.Desktop", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("The requested process is not the E-Scanner WinUI preview.");
    var windowHandle = process.MainWindowHandle;
    if (windowHandle == IntPtr.Zero)
        throw new InvalidOperationException("The preview has no visible main window.");

    var window = AutomationElement.FromHandle(windowHandle);
    if (window.Current.ProcessId != processId)
        throw new InvalidOperationException("The window no longer belongs to the requested process.");

    var status = FindUnique(window, processId, "StorageFreshnessText");
    var refresh = FindUnique(window, processId, "RefreshStorageButton");
    var liveSetting = status.GetCurrentPropertyValue(AutomationElementIdentifiers.LiveSettingProperty, true);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        processId,
        statusName = status.Current.Name,
        statusLiveSetting = liveSetting == AutomationElement.NotSupported ? null : liveSetting?.ToString(),
        refreshName = refresh.Current.Name,
        refreshEnabled = refresh.Current.IsEnabled,
        refreshKeyboardFocusable = refresh.Current.IsKeyboardFocusable,
        refreshHasKeyboardFocus = refresh.Current.HasKeyboardFocus
    }));
    return 0;
}
catch (Exception error) when (error is ArgumentException or InvalidOperationException
    or System.Runtime.InteropServices.COMException)
{
    Console.Error.WriteLine($"UIA observation unavailable: {error.Message}");
    return 1;
}

static AutomationElement FindUnique(AutomationElement window, int processId, string automationId)
{
    var matches = window.FindAll(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
        new PropertyCondition(AutomationElement.AutomationIdProperty, automationId)));
    if (matches.Count != 1)
        throw new InvalidOperationException($"Expected one exposed node for {automationId}; found {matches.Count}.");
    return matches[0];
}
