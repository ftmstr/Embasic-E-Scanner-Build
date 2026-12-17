"""Offline synthetic-only tests for PUBLIC source/dependency preflight."""
import hashlib
import importlib.util
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from xml.etree import ElementTree

MODULE = Path(__file__).resolve().parents[1] / 'scripts' / 'public_preflight.py'
spec = importlib.util.spec_from_file_location('escanner_public_preflight', MODULE)
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)


def populate(root):
    for filename in ('LICENSE', 'THIRD-PARTY-NOTICES.md', 'android/settings.gradle.kts',
                     'android/build.gradle.kts', 'android/app/build.gradle.kts', 'android/gradlew'):
        dst = root / filename
        dst.parent.mkdir(parents=True, exist_ok=True)
        dst.write_text('synthetic test placeholder\n')
    wrapper = root / 'android/gradle/wrapper'
    wrapper.mkdir(parents=True)
    (wrapper / 'gradle-wrapper.properties').write_text(
        'distributionUrl=https\\://services.gradle.org/distributions/gradle-8.14.6-bin.zip\n'
        'distributionSha256Sum=' + mod.OFFICIAL_DIST_SHA256 + '\n')
    data = b'synthetic-wrapper-bytes-not-a-real-jar'
    (wrapper / 'gradle-wrapper.jar').write_bytes(data)
    (wrapper / 'gradle-wrapper.jar.sha256').write_text(hashlib.sha256(data).hexdigest() + '\n')
    return wrapper


class TestPreflight(unittest.TestCase):
    def test_missing_repository_gates_blocked(self):
        with TemporaryDirectory() as d:
            result = mod.audit(Path(d))
            self.assertEqual(result['machinePreflight'], 'BLOCKED')
            self.assertFalse(result['releaseApproved'])
            self.assertTrue(all(g['status'] == 'BLOCKED' for g in result['gates']))

    def test_complete_synthetic_structure_still_not_release_approved(self):
        with TemporaryDirectory() as d:
            populate(Path(d))
            result = mod.audit(Path(d))
            # Test bytes are deliberately NOT official Gradle wrapper bytes.
            # A self-consistent synthetic checksum must not count as upstream trust.
            self.assertEqual(result['machinePreflight'], 'BLOCKED')
            self.assertEqual(result['gates'][-2]['status'], 'PASS')
            self.assertEqual(result['gates'][-1]['status'], 'BLOCKED')
            self.assertEqual(result['releaseStatus'], 'NOT_VERIFIED')
            self.assertFalse(result['releaseApproved'])

    def test_wrong_wrapper_checksum_fail_closed(self):
        with TemporaryDirectory() as d:
            wrapper = populate(Path(d))
            (wrapper / 'gradle-wrapper.jar.sha256').write_text('0'*64)
            result = mod.audit(Path(d))
            self.assertEqual(result['gates'][-1]['status'], 'BLOCKED')

    def test_unsafe_distribution_rejected(self):
        with TemporaryDirectory() as d:
            wrapper = populate(Path(d))
            (wrapper / 'gradle-wrapper.properties').write_text(
                'distributionUrl=http://evil.invalid/gradle.zip\n'
                'distributionSha256Sum=' + mod.OFFICIAL_DIST_SHA256 + '\n')
            self.assertEqual(mod.audit(Path(d))['gates'][-2]['status'], 'BLOCKED')

    def test_duplicate_property_rejected(self):
        with TemporaryDirectory() as d:
            wrapper = populate(Path(d))
            with (wrapper / 'gradle-wrapper.properties').open('a') as f:
                f.write('distributionSha256Sum=' + mod.OFFICIAL_DIST_SHA256 + '\n')
            self.assertEqual(mod.audit(Path(d))['gates'][-2]['status'], 'BLOCKED')

    def test_symlink_to_external_file_rejected(self):
        with TemporaryDirectory() as d:
            root = Path(d)
            populate(root)
            (root / 'LICENSE').unlink()
            (root / 'LICENSE').symlink_to('/etc/hosts')
            self.assertEqual(mod.audit(root)['gates'][0]['status'], 'BLOCKED')

    def test_oversized_wrapper_rejected(self):
        with TemporaryDirectory() as d:
            wrapper = populate(Path(d))
            (wrapper / 'gradle-wrapper.jar').write_bytes(b'Z' * (2*1024*1024+1))
            self.assertEqual(mod.audit(Path(d))['gates'][-1]['status'], 'BLOCKED')

    def test_strict_mode_exit_code_is_blocked(self):
        with TemporaryDirectory() as d:
            self.assertEqual(mod.main(['--root', d, '--strict']), 2)


    def test_arbitrary_64_hex_distribution_checksum_not_trusted(self):
        with TemporaryDirectory() as d:
            wrapper = populate(Path(d))
            props = wrapper / 'gradle-wrapper.properties'
            props.write_text(props.read_text().replace(
                mod.OFFICIAL_DIST_SHA256, 'a' * 64))
            self.assertEqual(mod.audit(Path(d))['gates'][-2]['status'], 'BLOCKED')

    def test_forged_jar_with_matching_local_checksum_not_trusted(self):
        with TemporaryDirectory() as d:
            wrapper = populate(Path(d))
            # populate() writes arbitrary synthetic bytes and their own digest.
            # This must NOT match the separately published upstream digest.
            result = mod.audit(Path(d))
            self.assertEqual(result['gates'][-1]['status'], 'BLOCKED')
            self.assertNotEqual(
                (wrapper / 'gradle-wrapper.jar.sha256').read_text().strip(),
                mod.OFFICIAL_WRAPPER_SHA256)

    def test_official_checksum_file_without_jar_is_not_sufficient(self):
        with TemporaryDirectory() as d:
            wrapper = populate(Path(d))
            (wrapper / 'gradle-wrapper.jar').unlink()
            (wrapper / 'gradle-wrapper.jar.sha256').write_text(
                mod.OFFICIAL_WRAPPER_SHA256 + '\\n')
            self.assertEqual(mod.audit(Path(d))['gates'][-1]['status'], 'BLOCKED')



class TestInventoryAccessibilityWiring(unittest.TestCase):
    """Source checks. Keyboard and assistive technology acceptance require a device."""

    ROOT = Path(__file__).resolve().parents[1]

    def test_android_inventory_warning_and_disclosure_semantics(self):
        source = (self.ROOT / 'android/app/src/main/kotlin/com/embasic/escanner/android/MainActivity.kt').read_text(encoding='utf-8')
        start = source.index('Text(storageSnapshot?.summary(')
        end = source.index('if (busy) Text(AppStrings.get(StringKey.STATUS_BUSY', start)
        inventory = source[start:end]
        self.assertEqual(inventory.count('liveRegion = LiveRegionMode.Polite'), 1)
        self.assertLess(inventory.index('liveRegion = LiveRegionMode.Polite'),
                        inventory.index('storageGate.toggleDetails('))
        self.assertIn('storageFreshnessWarning(lang == AppLanguage.TR, storageSnapshot != null,', inventory)
        self.assertIn('userRefreshInProgress = busy && storageGate.userRefreshInProgress', inventory)
        self.assertIn('outcome = storageGate.userRefreshOutcome', inventory)
        self.assertIn('stateDescription =', inventory)
        self.assertIn('candidateDetail.isNotEmpty() && candidateDetailsExpanded', inventory)
        self.assertIn('heading()', inventory)
        self.assertIn('candidateDetailsFocused = it.hasFocus', inventory)
        self.assertIn('Modifier.focusRequester(disclosureFocus)', inventory)
        self.assertIn('Modifier.focusRequester(refreshFocus)', inventory)
        self.assertIn('if (returnCandidateFocus && !busy)', inventory)
        self.assertIn('val refreshAvailable = canRefreshStorage', inventory)
        self.assertIn('enabled = refreshAvailable', inventory)
        self.assertIn('returnCandidateFocus, candidateDetail.isNotEmpty(), refreshAvailable', inventory)
        self.assertIn('inventoryFocusTarget(', inventory)
        self.assertIn('InventoryFocusTarget.DISCLOSURE -> disclosureFocus.requestFocus()', inventory)
        self.assertIn('InventoryFocusTarget.REFRESH -> refreshFocus.requestFocus()', inventory)
        self.assertIn('.verticalScroll(rememberScrollState()).focusable()', inventory)
        compose_order = (
            'liveRegion = LiveRegionMode.Polite',
            'modifier = Modifier.focusRequester(disclosureFocus)',
            '.verticalScroll(rememberScrollState()).focusable()',
            'modifier = Modifier.focusRequester(refreshFocus)',
        )
        self.assertEqual(list(compose_order), sorted(compose_order, key=inventory.index))
        refresh = source[source.index('private fun refreshStorageInventory()'):source.index('private var uiPrefs')]
        eligibility = source[source.index('private val canRefreshStorage get()'):source.index('private fun refreshStorageInventory()')]
        self.assertIn('ownsLease = workspaceLease != null', eligibility)
        self.assertIn('restored = manifestGuard != null', eligibility)
        self.assertNotIn('manifestWriteBlocked', eligibility)
        self.assertIn('if (!canRefreshStorage) return', refresh)
        self.assertIn('storageGate.begin(userInitiated = true)', refresh)
        self.assertIn('val startupTicket = checkNotNull(storageGate.begin())', source)
        self.assertLess(refresh.index('!storageGate.owns(ticket)'), refresh.index('manifestGuard?.permits'))
        self.assertLess(refresh.index('if (accepted)'), refresh.index('returnCandidateFocus ='))

    def test_winui_inventory_warning_and_keyboard_order(self):
        desktop = self.ROOT / 'windows/Embasic.EScanner.Desktop'
        xaml_ns = '{http://schemas.microsoft.com/winfx/2006/xaml}'
        tree = ElementTree.parse(desktop / 'MainWindow.xaml')
        warning, toggle, details, refresh = (
            'StorageFreshnessText', 'ToggleStorageDetailsButton',
            'StorageDetailScroll', 'RefreshStorageButton',
        )
        elements = {node.attrib[xaml_ns + 'Name']: node for node in tree.iter()
                    if xaml_ns + 'Name' in node.attrib}
        names = list(elements)
        self.assertEqual(sorted((warning, toggle, details, refresh), key=names.index),
                         [warning, toggle, details, refresh])
        self.assertEqual(elements[warning].get('AutomationProperties.LiveSetting'), 'Polite')
        self.assertEqual([node for node in tree.iter() if node.get('AutomationProperties.LiveSetting')], [elements[warning]])
        self.assertEqual(elements[details].get('IsTabStop'), 'True')
        self.assertEqual(elements[details].get('Visibility'), 'Collapsed')
        code = (desktop / 'MainWindow.xaml.cs').read_text(encoding='utf-8')
        self.assertIn('SetName(StorageDetailScroll, detailLabel)', code)
        self.assertIn('bool refreshAvailable = CanRefreshStorage;', code)
        self.assertIn('_storageGate.UserRefreshInProgress, _storageGate.UserRefreshOutcome);', code)
        self.assertIn('if (StorageFreshnessText.Text != freshnessText)', code)
        self.assertIn('FocusManager.GetFocusedElement(root)', code)
        self.assertIn('InventoryFocus.Target(ReferenceEquals(focused, StorageDetailScroll)', code)
        self.assertLess(code.index('ToggleStorageDetailsButton.Focus(FocusState.Keyboard)'),
                        code.index('StorageDetailScroll.Visibility = showDetails'))
        self.assertIn('RefreshStorageButton.Focus(FocusState.Keyboard)', code)
        self.assertIn('StorageRefreshGate.CanRefresh(_busy, !_closed, _ownsWorkspaceLease, _workspaceRestored)', code)
        self.assertIn('RefreshStorageButton.IsEnabled = refreshAvailable;', code)
        self.assertIn('ToggleStorageDetailsButton.Visibility == Visibility.Visible, RefreshStorageButton.IsEnabled', code)
        refresh = code[code.index('private async void RefreshStorage_Click'):code.index('private bool _workspaceRestored;')]
        self.assertIn('if (!CanRefreshStorage) return;', refresh)
        self.assertIn('_storageGate.Begin(userInitiated: true)', refresh)
        self.assertEqual(code.count('_storageGate.Begin(userInitiated: true)'), 1)
        self.assertLess(refresh.index('!_storageGate.Owns(ticket)'), refresh.index('_manifestGuard?.Observe'))
        self.assertIn('finally { if (ownsCompletion && !_closed) SetBusy(false); }', refresh)

if __name__ == '__main__':
    unittest.main()
