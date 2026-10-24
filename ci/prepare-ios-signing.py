#!/usr/bin/env python3
"""Ensure an App Store profile matches the bundle, team and local private key."""
import base64
import datetime
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import subprocess
import time
from asc import Client


def local_identities():
    text = subprocess.check_output(['security', 'find-identity', '-v', '-p', 'codesigning'], text=True)
    return {match[1] for line in text.splitlines() if 'CSSMERR' not in line
            for match in [re.search(r'\) ([A-F0-9]{40}) ', line)] if match}


def choose_profile(candidates, bundle, team, identities):
    matches = []
    for candidate in candidates:
        attrs = candidate['attributes']
        if attrs.get('profileState') != 'ACTIVE' or attrs.get('profileType') != 'IOS_APP_STORE':
            continue
        raw = base64.b64decode(attrs['profileContent'])
        decoded = subprocess.run(['security', 'cms', '-D'], input=raw, capture_output=True, check=True).stdout
        profile = plistlib.loads(decoded)
        entitlements = profile['Entitlements']
        if entitlements.get('application-identifier') != team + '.' + bundle or entitlements.get('get-task-allow'):
            continue
        if profile.get('ProvisionedDevices') or profile.get('ProvisionsAllDevices'):
            continue
        expiry = profile['ExpirationDate'].replace(tzinfo=datetime.timezone.utc).timestamp()
        if expiry <= time.time() + 3600:
            continue
        for cert in profile['DeveloperCertificates']:
            fingerprint = hashlib.sha1(cert).hexdigest().upper()
            if fingerprint in identities:
                matches.append((expiry, profile, raw, fingerprint))
    return max(matches, key=lambda row: row[0]) if matches else None


def prepare():
    client = Client()
    bundle, team = os.environ['APP_BUNDLE_ID'], os.environ['APPLE_TEAM_ID']
    app = client.app(bundle)
    if os.environ.get('UPLOAD_APP_STORE') == 'true' and client.builds(app['id'], os.environ['IOS_BUILD_NUMBER'], os.environ['APP_VERSION']):
        raise RuntimeError('This version/build number already exists in App Store Connect; increment IOS_BUILD_NUMBER.')
    identities = local_identities()
    if not identities:
        raise RuntimeError('No valid code signing identity with a private key is available in the unlocked keychain.')
    def profiles():
        return client.list('/v1/profiles', {'filter[profileType]': 'IOS_APP_STORE', 'limit': '200'})
    selected = choose_profile(profiles(), bundle, team, identities)
    if selected is None:
        bundles = client.list('/v1/bundleIds', {'filter[identifier]': bundle, 'limit': '10'})
        if len(bundles) != 1 or bundles[0]['attributes']['identifier'] != bundle:
            raise RuntimeError('Register the explicit iOS bundle identifier in Apple Developer first: ' + bundle)
        certs = client.list('/v1/certificates', {'filter[certificateType]': 'DISTRIBUTION,IOS_DISTRIBUTION', 'limit': '200'})
        matching = [cert for cert in certs if hashlib.sha1(base64.b64decode(cert['attributes']['certificateContent'])).hexdigest().upper() in identities]
        if not matching:
            raise RuntimeError('Apple has no distribution certificate matching a local private key.')
        certificate = max(matching, key=lambda cert: cert['attributes']['expirationDate'])
        payload = {'data': {'type': 'profiles', 'attributes': {'name': 'DreamRoom App Store ' + str(int(time.time())), 'profileType': 'IOS_APP_STORE'},
                            'relationships': {'bundleId': {'data': {'type': 'bundleIds', 'id': bundles[0]['id']}},
                                              'certificates': {'data': [{'type': 'certificates', 'id': certificate['id']}]}}}}
        # A timed-out create can have succeeded. Re-read before reporting failure.
        try:
            created = client.request('/v1/profiles', payload=payload)['data']
            selected = choose_profile([created], bundle, team, identities)
        except RuntimeError:
            selected = choose_profile(profiles(), bundle, team, identities)
            if selected is None:
                raise
    if selected is None:
        raise RuntimeError('No usable App Store profile was returned by Apple.')
    _, profile, raw, certificate = selected
    directory = Path.home() / 'Library/Developer/Xcode/UserData/Provisioning Profiles'
    directory.mkdir(parents=True, exist_ok=True)
    (directory / (profile['UUID'] + '.mobileprovision')).write_bytes(raw)
    options = {'destination': 'export', 'method': 'app-store-connect', 'signingStyle': 'manual',
               'signingCertificate': certificate, 'teamID': team, 'stripSwiftSymbols': True,
               'manageAppVersionAndBuildNumber': False, 'provisioningProfiles': {bundle: profile['UUID']}}
    output = Path('Builds/iOSExportOptions.plist')
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(plistlib.dumps(options))
    Path('Logs/Jenkins').mkdir(parents=True, exist_ok=True)
    Path('Logs/Jenkins/signing.json').write_text(json.dumps({'appId': app['id'], 'bundleId': bundle, 'teamId': team,
        'profileName': profile['Name'], 'profileUuid': profile['UUID'], 'profileExpiry': str(profile['ExpirationDate']),
        'certificateSha1': certificate}, indent=2) + '\n')
    print('App Store signing ready for ' + bundle + '; app ' + app['id'] + '; profile expires ' + str(profile['ExpirationDate'].date()))


if __name__ == '__main__':
    prepare()
