import base64
import datetime
import hashlib
import importlib.util
import io
import json
import os
from pathlib import Path
import plistlib
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch
import urllib.error
import zipfile
import asc


def module(name):
    spec = importlib.util.spec_from_file_location(name.replace('-', '_'), Path(__file__).with_name(name + '.py'))
    result = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(result)
    return result


workspace = module('prepare-workspace')
signing = module('prepare-ios-signing')
ipa_module = module('verify-ipa')
upload_module = module('upload-ios')


class PipelineChecks(unittest.TestCase):
    def test_snapshot_rejects_source_or_ancestor_destination(self):
        source = Path('/tmp/ci-project/source').resolve()
        for destination in [source, source.parent, source / 'build']:
            with patch.dict(os.environ, WORKSPACE=str(destination)):
                with self.assertRaises(ValueError):
                    workspace.workspace_path(source, str(destination))

    def test_snapshot_requires_jenkins_workspace(self):
        with patch.dict(os.environ, WORKSPACE='/tmp/ci-project/workspace'):
            with self.assertRaises(ValueError):
                workspace.workspace_path(Path('/tmp/ci-project/source'), '/tmp/ci-project/different')

    def test_snapshot_excludes_credentials_caches_and_scratch(self):
        for path in ['Library/cache', '.utmp/log', 'private/AuthKey_123.p8', 'a/.env.local', 'folder/.ssh/id_ed25519', 'Assets/signing.p12']:
            self.assertTrue(workspace.excluded(Path(path)), path)
        self.assertFalse(workspace.excluded(Path('Assets/Scripts/Game.cs')))

    def test_api_retries_transient_reads_only(self):
        client = asc.Client.__new__(asc.Client)
        client.token = lambda: 'test'
        response = unittest.mock.MagicMock()
        response.__enter__.return_value = io.BytesIO(b'{"data": []}')
        error = urllib.error.HTTPError('url', 503, 'unavailable', {}, io.BytesIO(b'error'))
        with patch('asc.urllib.request.urlopen', side_effect=[error, response]) as call, patch('asc.time.sleep'):
            self.assertEqual(client.request('/v1/apps'), {'data': []})
            self.assertEqual(call.call_count, 2)
        error = urllib.error.HTTPError('url', 503, 'unavailable', {}, io.BytesIO(b'error'))
        with patch('asc.urllib.request.urlopen', side_effect=error) as call:
            with self.assertRaises(RuntimeError):
                client.request('/v1/profiles', payload={'data': {}})
            self.assertEqual(call.call_count, 1)

    def test_api_rejects_external_pagination(self):
        client = asc.Client.__new__(asc.Client)
        with self.assertRaises(ValueError):
            client.request('https://example.com/v1/apps')

    def test_api_does_not_retry_authentication_error(self):
        client = asc.Client.__new__(asc.Client)
        client.token = lambda: 'test'
        error = urllib.error.HTTPError('url', 403, 'forbidden', {}, io.BytesIO(b'error'))
        with patch('asc.urllib.request.urlopen', side_effect=error) as call:
            with self.assertRaises(RuntimeError):
                client.request('/v1/apps')
            self.assertEqual(call.call_count, 1)

    def test_jwt_ecdsa_der_conversion(self):
        der = bytes([0x30, 6, 2, 1, 1, 2, 1, 2])
        self.assertEqual(asc.jwt_signature(der), bytes(31) + b'\x01' + bytes(31) + b'\x02')
        with self.assertRaises(ValueError):
            asc.jwt_signature(b'bad')

    def test_profile_requires_exact_bundle_team_and_private_key(self):
        certificate = b'test-public-certificate'
        fingerprint = hashlib.sha1(certificate).hexdigest().upper()
        profile = {'Entitlements': {'application-identifier': 'TEAM123456.com.example.app', 'get-task-allow': False},
                   'ExpirationDate': datetime.datetime.now() + datetime.timedelta(days=1), 'DeveloperCertificates': [certificate]}
        candidate = {'attributes': {'profileState': 'ACTIVE', 'profileType': 'IOS_APP_STORE', 'profileContent': base64.b64encode(b'profile').decode()}}
        with patch.object(signing.subprocess, 'run') as run:
            run.return_value.stdout = plistlib.dumps(profile)
            self.assertIsNotNone(signing.choose_profile([candidate], 'com.example.app', 'TEAM123456', {fingerprint}))
            self.assertIsNone(signing.choose_profile([candidate], 'com.other.app', 'TEAM123456', {fingerprint}))
            self.assertIsNone(signing.choose_profile([candidate], 'com.example.app', 'TEAM123456', set()))
            profile['ExpirationDate'] = datetime.datetime.now() - datetime.timedelta(days=1)
            run.return_value.stdout = plistlib.dumps(profile)
            self.assertIsNone(signing.choose_profile([candidate], 'com.example.app', 'TEAM123456', {fingerprint}))

    def test_ambiguous_upload_polls_processing_and_does_not_reupload(self):
        client = unittest.mock.MagicMock()
        client.app.return_value = {'id': 'app-id'}
        client.builds.side_effect = [[], [{'id': 'build-id', 'attributes': {'processingState': 'PROCESSING'}}],
                                    [{'id': 'build-id', 'attributes': {'processingState': 'INVALID'}}]]
        spec = SimpleNamespace(loader=SimpleNamespace(exec_module=lambda value: None))
        fake_verify = SimpleNamespace(verify=lambda: Path('/tmp/test.ipa'))
        with patch.dict(os.environ, APP_BUNDLE_ID='com.example.app', APP_VERSION='1.0', IOS_BUILD_NUMBER='1'), \
             patch.object(upload_module.importlib.util, 'spec_from_file_location', return_value=spec), \
             patch.object(upload_module.importlib.util, 'module_from_spec', return_value=fake_verify), \
             patch.object(upload_module, 'Client', return_value=client), \
             patch.object(upload_module, 'run_tool', side_effect=[(0, 'validated'), (1, 'network timeout')]) as run, \
             patch.object(upload_module.time, 'sleep'), patch.object(upload_module, 'receipt') as receipt:
            with self.assertRaisesRegex(RuntimeError, 'processing failed: INVALID'):
                upload_module.upload()
            self.assertEqual(run.call_count, 2)  # One validation and one upload, even after a lost response.
            receipt.assert_any_call('app-id', 'build-id', 'received-after-ambiguous-response')
            receipt.assert_any_call('app-id', 'build-id', 'INVALID')

    def test_ipa_checks_real_bundle_identity_and_embedded_content(self):
        previous = Path.cwd()
        with tempfile.TemporaryDirectory() as temporary:
            try:
                os.chdir(temporary)
                Path('Builds/iOSIPA').mkdir(parents=True)
                Path('Logs/Jenkins').mkdir(parents=True)
                info = {'CFBundleIdentifier': 'com.example.app', 'CFBundleShortVersionString': '1.0', 'CFBundleVersion': '1', 'ITSAppUsesNonExemptEncryption': False}
                def write(include_content):
                    with zipfile.ZipFile('Builds/iOSIPA/app.ipa', 'w') as archive:
                        archive.writestr('Payload/Test.app/Info.plist', plistlib.dumps(info))
                        archive.writestr('Payload/Test.app/embedded.mobileprovision', b'profile')
                        if include_content:
                            archive.writestr('Payload/Test.app/Data/Raw/aa/test.bundle', b'local-content')
                with patch.dict(os.environ, APP_BUNDLE_ID='com.example.app', APP_VERSION='1.0', IOS_BUILD_NUMBER='1'):
                    write(True)
                    self.assertTrue(ipa_module.verify().exists())
                    info['CFBundleIdentifier'] = 'com.other.app'
                    write(True)
                    with self.assertRaisesRegex(RuntimeError, 'CFBundleIdentifier'):
                        ipa_module.verify()
                    info['CFBundleIdentifier'] = 'com.example.app'
                    write(False)
                    with self.assertRaisesRegex(RuntimeError, 'Addressables'):
                        ipa_module.verify()
            finally:
                os.chdir(previous)


if __name__ == '__main__':
    unittest.main()
