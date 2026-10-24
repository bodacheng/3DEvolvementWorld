#!/usr/bin/env python3
"""Verify identity and local content in the actual IPA before upload."""
import hashlib
import json
import os
from pathlib import Path
import plistlib
import zipfile


def verify():
    files = list(Path('Builds/iOSIPA').glob('*.ipa'))
    if len(files) != 1:
        raise RuntimeError('Expected exactly one exported IPA.')
    ipa = files[0]
    with zipfile.ZipFile(ipa) as archive:
        names = archive.namelist()
        infos = [name for name in names if name.startswith('Payload/') and name.endswith('.app/Info.plist') and name.count('/') == 2]
        if len(infos) != 1:
            raise RuntimeError('Expected exactly one app Info.plist in the IPA.')
        info = plistlib.loads(archive.read(infos[0]))
        for field, variable in [('CFBundleIdentifier', 'APP_BUNDLE_ID'), ('CFBundleShortVersionString', 'APP_VERSION'), ('CFBundleVersion', 'IOS_BUILD_NUMBER')]:
            if info.get(field) != os.environ[variable]:
                raise RuntimeError('Exported IPA has the wrong ' + field)
        if info.get('ITSAppUsesNonExemptEncryption') is not False:
            raise RuntimeError('Missing encryption export declaration.')
        prefix = infos[0][:-len('Info.plist')]
        bundles = [name for name in names if name.startswith(prefix + 'Data/Raw/aa/') and name.endswith('.bundle')]
        if not bundles:
            raise RuntimeError('IPA has no embedded local Addressables bundles.')
        if prefix + 'embedded.mobileprovision' not in names:
            raise RuntimeError('IPA is missing its distribution provisioning profile.')
    digest = hashlib.sha256()
    with ipa.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(block)
    receipt = {'ipa': str(ipa), 'sha256': digest.hexdigest(), 'bundleId': info['CFBundleIdentifier'],
               'version': info['CFBundleShortVersionString'], 'build': info['CFBundleVersion'], 'localBundles': len(bundles)}
    Path('Logs/Jenkins/ipa.json').write_text(json.dumps(receipt, indent=2) + '\n')
    print('Verified IPA: ' + receipt['bundleId'] + ' ' + receipt['version'] + ' (' + receipt['build'] + '), local bundles=' + str(len(bundles)))
    return ipa


if __name__ == '__main__':
    verify()
