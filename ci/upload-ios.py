#!/usr/bin/env python3
"""Validate/upload once, reconcile ambiguous failures, retry transient errors only."""
import importlib.util
import json
import os
from pathlib import Path
import re
import subprocess
import time
from asc import Client


def run_tool(action, ipa, client, attempt):
    command = ['xcrun', 'altool', action, '-f', str(ipa), '-t', 'ios', '--apiKey', client.key_id, '--apiIssuer', client.issuer]
    result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, check=False)
    # Jenkins masks bound secrets too; redact them before saving persistent logs.
    output = result.stdout.replace(client.key_id, '[REDACTED_KEY_ID]').replace(client.issuer, '[REDACTED_ISSUER_ID]')
    Path('Logs/Jenkins/altool-' + action.strip('-') + '-' + str(attempt) + '.log').write_text(output)
    print(output, flush=True)
    return result.returncode, output


def upload():
    spec = importlib.util.spec_from_file_location('verify_ipa', Path(__file__).with_name('verify-ipa.py'))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    ipa = module.verify()
    client = Client()
    app = client.app(os.environ['APP_BUNDLE_ID'])
    def found_builds():
        return client.builds(app['id'], os.environ['IOS_BUILD_NUMBER'], os.environ['APP_VERSION'])
    if found_builds():
        raise RuntimeError('Version/build number already exists; refusing to upload an ambiguous duplicate.')
    transient = re.compile(r'timed? out|timeout|temporar|connection (?:reset|refused)|network|service unavailable|HTTP[^\n]*\b(?:429|50[0234])\b', re.I)
    for action in ['--validate-app', '--upload-app']:
        for attempt in range(1, 4):
            code, output = run_tool(action, ipa, client, attempt)
            if code == 0:
                break
            if action == '--upload-app':
                # Avoid uploading the same build again after a lost server response.
                for _ in range(3):
                    time.sleep(20)
                    rows = found_builds()
                    if rows:
                        if rows[0]['attributes']['processingState'] in ('FAILED', 'INVALID'):
                            raise RuntimeError('Apple received the build but processing failed.')
                        receipt(app['id'], rows[0]['id'], 'received-after-ambiguous-response')
                        poll_processing(found_builds, app['id'])
                        return
            if attempt == 3 or not transient.search(output):
                raise RuntimeError(action + ' failed; see archived altool log. Deterministic errors are not retried.')
            print('Transient Apple upload service failure; retrying in 30 seconds.', flush=True)
            time.sleep(30)
    # Upload acceptance and Apple processing are separate facts.
    receipt(app['id'], None, 'uploaded-processing-pending')
    poll_processing(found_builds, app['id'])


def poll_processing(found_builds, app_id):
    for _ in range(10):
        rows = found_builds()
        if rows:
            state = rows[0]['attributes']['processingState']
            receipt(app_id, rows[0]['id'], state)
            if state in ('FAILED', 'INVALID'):
                raise RuntimeError('Apple received the build but processing failed: ' + state)
            if state == 'VALID':
                return
        time.sleep(30)
    print('Upload accepted; Apple processing is still pending. See TestFlight and upload.json.', flush=True)


def receipt(app, build, state):
    Path('Logs/Jenkins/upload.json').write_text(json.dumps({'appId': app, 'bundleId': os.environ['APP_BUNDLE_ID'],
        'version': os.environ['APP_VERSION'], 'buildNumber': os.environ['IOS_BUILD_NUMBER'], 'buildId': build, 'state': state}, indent=2) + '\n')
    print('App Store Connect: app=' + app + ', state=' + state, flush=True)


if __name__ == '__main__':
    upload()
