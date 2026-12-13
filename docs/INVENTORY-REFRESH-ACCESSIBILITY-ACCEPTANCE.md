# Inventory refresh accessibility acceptance

Use a disposable Android debug installation and a separate Windows test account with synthetic files. Record the checkout SHA, OS and app build before each run. Keep the Android JVM, Windows headless, Android UI and Windows UI results separate. WinUI is the transition preview described in [the migration ADR](ADR-WINDOWS-KOTLIN-MIGRATION-20261209.md).

## Device-independent checks

From the repository root, using the pinned Gradle 8.14.6 distribution verified by the clean-room workflow and a compatible Android SDK:

```sh
python3 -m unittest discover -s tests -p test_public_preflight.py
gradle -p android --no-daemon :app:testDebugUnitTest :app:lintDebug :app:assembleDebug
dotnet run --project windows/Embasic.EScanner.RotationSelfTest/Embasic.EScanner.RotationSelfTest.csproj
```

Both platform tests read [the bilingual UTF-8 trace](../tests/golden/inventory-refresh-journey-v2.tsv) and check it against [the original English trace](../tests/golden/inventory-refresh-journey-v1.tsv). A passing trace covers production text selection and focus-target rules. The Python suite checks source wiring. Neither records an assistive technology announcement or a UI focus event.

## Start an isolated UI session

- Android. Confirm the intended test device with `adb devices -l`. Install the debug build with `adb -s SERIAL install -r android/app/build/outputs/apk/debug/app-debug.apk`. Launch with `adb -s SERIAL shell am start -n com.embasic.escanner.android/.MainActivity`. Use the Compose semantics inspector for the inventory subtree, TalkBack for spoken output and an external keyboard for keyboard focus. Capture these as separate observations.
- Windows. From a Windows x64 test account with the repository's .NET 10, Windows SDK and Windows App SDK prerequisites, build and launch the unpackaged WinUI preview with `dotnet run --project windows/Embasic.EScanner.Desktop/Embasic.EScanner.Desktop.csproj -c Debug -p:Platform=x64`. Use a UI Automation inspector with event capture for the application subtree, Narrator for spoken output and Tab/Shift+Tab for keyboard focus. Record these separately.
- Run each scenario in English and Turkish. Capture only synthetic data. To test expanded details, place a known synthetic PNG under a new UUID filename in the private originals directory of the disposable installation, with no manifest reference. The Android debug app directory is `files/originals` under `run-as com.embasic.escanner.android`. The Windows test account directory is `%LOCALAPPDATA%\Embasic\E-Scanner\originals`. Use a new test workspace and keep a host SHA-256 of the candidate. Confirm the application lists the candidate after refresh and keep the source copy outside the app directory.

| ID | Action | Android and WinUI evidence |
| --- | --- | --- |
| A11Y-01 | Launch and wait for the first load, then inspect the inventory subtree. | One polite inventory status node. Initial load does not announce a user refresh. The disclosure shows its collapsed state and its details are off the keyboard path. |
| A11Y-02 | Expand the candidate details and request refresh. | Verify the disclosure state, detail header/accessible name and keyboard order. A user refresh shows the in-progress text and disables Refresh while active. Observe the matching result text once. |
| A11Y-03 | In an isolated test harness, return one synthetic read error after the refresh starts. | Failure text matches `read-failed`. Existing details remain expanded. A rerender or duplicate callback must not raise a second announcement for the same text. |
| A11Y-04 | In the harness, change the sampled manifest version after the read starts and before the result is checked. | Rejection text matches `manifest-changed`. Open details and the prior snapshot are preserved. Verify the original SHA-256 after rejection. |
| A11Y-05 | Repeat after restoring a stable synthetic manifest. | Success text matches `retry-succeeded`. Details close. When keyboard focus was inside details, it returns to the disclosure if still available, or to enabled Refresh if the disclosure has disappeared. When focus was outside the details, it stays there. |
| A11Y-06 | Close with a user refresh still in flight and deliver the old result in the harness. | No completion announcement or focus change occurs in a closed view. Reopen separately and verify the synthetic original remains intact. |

Keep synthetic manifest changes inside the harness. The public preview has no fault-injection UI for these scenarios. Where the signal is too brief to observe or the needed harness hook is absent, record **NOT RUN** with the reason. The normal refresh action can itself move keyboard focus to Refresh, so controlled setup is required to validate the inside-details fallback. Preserve the synthetic original throughout the run and never modify or clear a real workspace.

## Optional WinUI read-only UI Automation snapshot

In the isolated Windows desktop session, run the preview first. Enter the preview process ID from Task Manager in PowerShell, then take a snapshot:

```powershell
$previewPid = Read-Host 'E-Scanner WinUI preview process ID'
dotnet run --project windows/Embasic.EScanner.InventoryUiaProbe/Embasic.EScanner.InventoryUiaProbe.csproj -c Release -- $previewPid
```

The tool reads the window's inventory status and Refresh button by explicit automation IDs. It prints the current accessible name, live-setting value when exposed, and whether Refresh is enabled, focusable and currently holds keyboard focus. The tool does not move focus, invoke controls or write application data. Use it before and after a manual keyboard action, and record the observations separately from UIA events and Narrator speech. A successful build only verifies the tool compiles.

## Optional Android instrumentation smoke

On the disposable debug device, install both debug APKs from the same commit, then run:

```sh
adb -s SERIAL shell am instrument -w -e inventory_a11y true com.embasic.escanner.android.test/com.embasic.escanner.android.NativePdfSmokeRunner
```

The smoke requires an empty originals directory and no saved workspace manifest. It uses the platform accessibility tree to find Refresh, request and verify input focus, activate it with Enter, and verify the localized result node has a polite live region. Capture the explicit `INVENTORY_A11Y_SMOKE PASS` marker for this case. The default invocation still runs the PDF smoke. This check covers the successful refresh in the empty workspace. A spoken TalkBack announcement, an external keyboard session and the synthetic error scenarios still require separate evidence.

## Synthetic fault evidence

The Android JVM suite and the Windows headless runner reproduce the A11Y-03/04/06 state transitions using temporary directories. They exercise a missing manifest file, a changed manifest file and a close-before-completion sequence through the production refresh gate. Both check that the synthetic original is byte-identical afterward. Android's temporary manifest file is test input. The production Android adapter still reads SharedPreferences. The runners provide no live accessibility event, focus event or device acceptance evidence.

## Record results

For each scenario, record commit SHA, platform and OS, language, build/runner, keyboard focus before and after, expected/observed text, live update count, result and evidence path. Record Compose semantics, UI Automation events, TalkBack speech and Narrator speech in separate entries. Mark unsampled combinations NOT RUN. A prior CI pass does not close these entries. Product acceptance remains subject to the existing release gates.
