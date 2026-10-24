#!/usr/bin/env python3
"""Small App Store Connect client. Private keys and JWTs never enter build logs."""
import base64
import json
import os
from pathlib import Path
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request


def b64(value):
    return base64.urlsafe_b64encode(value).rstrip(b'=').decode()


def jwt_signature(der):
    if len(der) < 8 or der[0] != 0x30 or der[1] != len(der) - 2:
        raise ValueError('Invalid ECDSA signature sequence')
    cursor, parts = 2, []
    for _ in range(2):
        if cursor + 2 > len(der) or der[cursor] != 2:
            raise ValueError('Invalid ECDSA signature integer')
        size = der[cursor + 1]
        part = der[cursor + 2:cursor + 2 + size].lstrip(b'\0')
        if not part or len(part) > 32 or cursor + 2 + size > len(der):
            raise ValueError('Invalid ES256 signature length')
        parts.append(part.rjust(32, b'\0'))
        cursor += 2 + size
    if cursor != len(der):
        raise ValueError('Unexpected ECDSA signature data')
    return b''.join(parts)


class Client:
    def __init__(self):
        self.key_id = os.environ['API_KEY']
        self.issuer = os.environ['API_ISSUER']
        self.key_path = Path.home() / '.appstoreconnect/private_keys' / ('AuthKey_' + self.key_id + '.p8')
        if not self.key_path.is_file():
            raise RuntimeError('Missing App Store Connect private key in ~/.appstoreconnect/private_keys.')

    def token(self):
        header = b64(json.dumps({'alg': 'ES256', 'kid': self.key_id, 'typ': 'JWT'}).encode())
        now = int(time.time())
        payload = b64(json.dumps({'iss': self.issuer, 'iat': now - 30, 'exp': now + 600, 'aud': 'appstoreconnect-v1'}).encode())
        message = (header + '.' + payload).encode()
        signed = subprocess.run(['openssl', 'dgst', '-sha256', '-sign', str(self.key_path)], input=message, capture_output=True, check=True).stdout
        return message.decode() + '.' + b64(jwt_signature(signed))

    def request(self, path, query=None, payload=None):
        url = path if path.startswith('https://') else 'https://api.appstoreconnect.apple.com' + path
        if urllib.parse.urlparse(url).netloc != 'api.appstoreconnect.apple.com':
            raise ValueError('Unexpected App Store Connect pagination host.')
        if query:
            url += '?' + urllib.parse.urlencode(query)
        # Reads retry transient failures; writes are never repeated blindly.
        attempts = 3 if payload is None else 1
        for attempt in range(attempts):
            request = urllib.request.Request(url, headers={'Authorization': 'Bearer ' + self.token(), 'Content-Type': 'application/json'},
                                             data=None if payload is None else json.dumps(payload).encode())
            try:
                with urllib.request.urlopen(request, timeout=60) as response:
                    return json.load(response)
            except urllib.error.HTTPError as error:
                if payload is None and (error.code == 429 or error.code >= 500) and attempt + 1 < attempts:
                    time.sleep(5 * (attempt + 1))
                    continue
                # Apple responses contain useful codes, but never echo request headers.
                body = error.read().decode(errors='replace')
                raise RuntimeError('App Store Connect HTTP ' + str(error.code) + ': ' + body[:2000]) from None
            except (urllib.error.URLError, TimeoutError) as error:
                if payload is None and attempt + 1 < attempts:
                    time.sleep(5 * (attempt + 1))
                    continue
                raise RuntimeError('App Store Connect network request failed: ' + str(error)) from None

    def list(self, path, query=None):
        result = self.request(path, query)
        values = list(result['data'])
        while result.get('links', {}).get('next'):
            result = self.request(result['links']['next'])
            values.extend(result['data'])
        return values

    def app(self, bundle):
        apps = self.list('/v1/apps', {'filter[bundleId]': bundle, 'limit': '10'})
        if len(apps) != 1 or apps[0]['attributes']['bundleId'] != bundle:
            raise RuntimeError('Create the matching iOS app in App Store Connect first: ' + bundle)
        expected = os.environ.get('ASC_APP_ID', '').strip()
        if expected and apps[0]['id'] != expected:
            raise RuntimeError('ASC_APP_ID does not match the configured bundle identifier.')
        return apps[0]

    def builds(self, app, build, version):
        rows = self.list('/v1/builds', {'filter[app]': app, 'filter[version]': build, 'include': 'preReleaseVersion', 'limit': '100'})
        found = []
        for row in rows:
            link = row.get('relationships', {}).get('preReleaseVersion', {}).get('data')
            if not link:
                continue
            release = self.request('/v1/preReleaseVersions/' + link['id'])['data']
            if release['attributes']['version'] == version and release['attributes'].get('platform') == 'IOS':
                found.append(row)
        return found
