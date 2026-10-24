#!/usr/bin/env python3
"""Copy source into this job's workspace without importing caches or credentials.

The source tree is read only. The destination must equal Jenkins WORKSPACE.
No Git directory, remote configuration, or credential material is copied.
"""
import argparse
import fnmatch
import hashlib
import json
import os
import pathlib
import shutil
import subprocess
import sys
import datetime

ROOT_EXCLUDED = {
    'library', 'temp', 'obj', 'logs', 'build', 'builds', 'serverdata',
    'usersettings', 'output', 'artifacts', 'appstoreassets', '.utmp',
}
ANY_EXCLUDED = {
    '.git', '.svn', '.hg', '.aws', '.ssh', '.jenkins', '.codex', '.idea',
    '.vscode', '.venv', 'venv', '__pycache__', 'node_modules', '.gradle',
}
SECRET_FILES = {
    '.env', '.npmrc', '.netrc', '.git-credentials', '.mcp.json', '.upmconfig.toml',
    'local.settings.json', 'credentials', 'credentials.json',
    'service-account.json', 'service_account.json',
}
SECRET_PATTERNS = (
    '.env.*', '*.p8', '*.p12', '*.pfx', '*.pem', '*.key', '*.keystore', '*.jks',
    '*.mobileprovision', '*.provisionprofile', 'id_rsa*', 'id_ed25519*', '*credentials*.json', '*service-account*.json',
    '*service_account*.json', 'authkey_*', '*.pyc', '*.pyo',
    '.ds_store', 'mono_crash.*', 'hs_err_pid*', 'core.*',
)


def excluded(relative):
    parts = relative.parts
    lowered = [part.casefold() for part in parts]
    if not parts or lowered[0] in ROOT_EXCLUDED or any(part in ANY_EXCLUDED for part in lowered):
        return True
    name = lowered[-1]
    return name in SECRET_FILES or any(fnmatch.fnmatch(name, pattern) for pattern in SECRET_PATTERNS)


def git(source, *arguments):
    result = subprocess.run(['git', '-C', str(source), *arguments], check=False,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if result.returncode:
        raise ValueError('Unable to read source Git metadata; source must be an existing Git checkout.')
    return result.stdout


def source_files(source):
    # Honor .gitignore as well as explicit exclusions. Uncommitted source files
    # are included, so the local mode can build changes that are not pushed yet.
    paths = git(source, 'ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', '.')
    selected = []
    omitted_links = 0
    for raw in sorted(set(paths.split(b'\0'))):
        if not raw:
            continue
        relative = pathlib.PurePosixPath(os.fsdecode(raw))
        if relative.is_absolute() or any(part in ('.', '..') for part in relative.parts):
            raise ValueError('Source contains a path outside the project.')
        if excluded(relative):
            continue
        path = source.joinpath(*relative.parts)
        # Never follow a source link into another checkout, account or secret directory.
        if path.is_symlink() or any(parent.is_symlink() for parent in path.parents if parent != source):
            omitted_links += 1
            continue
        if not path.is_file():
            continue  # A tracked deletion is represented by the absent file.
        selected.append(relative)
    return selected, omitted_links


def digest(path):
    value = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            value.update(block)
    return value.hexdigest()


def metadata(source):
    version_file = source / 'ProjectSettings/ProjectVersion.txt'
    if not version_file.is_file() or not (source / 'Assets').is_dir() or not (source / 'Packages/manifest.json').is_file():
        raise ValueError('Source must contain a Unity project with Assets, Packages and ProjectSettings.')
    unity = next((line.split(':', 1)[1].strip() for line in version_file.read_text().splitlines()
                  if line.startswith('m_EditorVersion:')), None)
    return {'unityVersion': unity}



def workspace_path(source, value):
    supplied = pathlib.Path(value).expanduser()
    if supplied.is_symlink():
        raise ValueError('Destination workspace cannot be a symbolic link.')
    destination = supplied.resolve()
    expected = os.environ.get('WORKSPACE')
    if not expected or pathlib.Path(expected).expanduser().resolve() != destination:
        raise ValueError('Destination must equal the Jenkins WORKSPACE environment value.')
    if destination in (pathlib.Path('/'), pathlib.Path.home()) or len(destination.parts) < 4:
        raise ValueError('Refusing to clear a root or home directory.')
    if destination == source or destination in source.parents or source in destination.parents:
        raise ValueError('Source and destination must be separate, non-overlapping directories.')
    return destination


def clear_workspace(destination, preserve_library):
    destination.mkdir(parents=True, exist_ok=True)
    for path in destination.iterdir():
        if preserve_library and path.name == 'Library' and path.is_dir() and not path.is_symlink():
            continue
        if path.is_symlink() or path.is_file():
            path.unlink()
        elif path.is_dir():
            shutil.rmtree(path)
        else:
            raise ValueError('Workspace contains an unsupported filesystem entry.')


def prepare(args):
    source = args.source.expanduser().resolve()
    revision = git(source, 'rev-parse', 'HEAD').decode('ascii').strip()
    status_before = git(source, 'status', '--porcelain=v1', '-z', '--untracked-files=all')
    project = metadata(source)
    paths, skipped_links = source_files(source)
    destination = None if args.inspect_only else workspace_path(source, args.workspace)
    receipt_root = source if args.inspect_only else destination
    receipt_path = receipt_root / args.receipt
    if args.receipt.is_absolute() or '..' in args.receipt.parts or not receipt_path.resolve().is_relative_to(receipt_root):
        raise ValueError('Receipt must be a relative path inside the workspace.')
    required = {'ProjectSettings/ProjectVersion.txt', 'Packages/manifest.json',
                'Assets/Editor/EnvTestIOSBuild.cs'}
    if not required.issubset({path.as_posix() for path in paths}):
        raise ValueError('Required Unity source files must be Git-visible regular files inside the project.')
    if destination is not None:
        clear_workspace(destination, args.preserve_library)
    entries = []
    for relative in paths:
        source_path = source.joinpath(*relative.parts)
        checksum = digest(source_path)
        mode = source_path.stat().st_mode & 0o777
        if destination is not None:
            target = destination.joinpath(*relative.parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source_path, target)
            if digest(target) != checksum:
                raise ValueError('Source changed while preparing the workspace; retry with stable source files.')
        entries.append({'path': relative.as_posix(), 'sha256': checksum, 'mode': mode})
    # Check the selected source bytes again before calling the snapshot complete.
    paths_after, _ = source_files(source)
    if paths_after != paths or git(source, 'rev-parse', 'HEAD').decode('ascii').strip() != revision:
        raise ValueError('Source checkout changed during the snapshot; retry.')
    if any(digest(source.joinpath(*pathlib.PurePosixPath(entry['path']).parts)) != entry['sha256'] or
           source.joinpath(*pathlib.PurePosixPath(entry['path']).parts).stat().st_mode & 0o777 != entry['mode']
           for entry in entries):
        raise ValueError('Source files changed during the snapshot; retry.')
    if metadata(source) != project or (destination is not None and metadata(destination) != project):
        raise ValueError('Unity version changed during the snapshot; retry.')
    status_after = git(source, 'status', '--porcelain=v1', '-z', '--untracked-files=all')
    if status_after != status_before:
        raise ValueError('Source working tree changed during the snapshot; retry.')
    tree_hash = hashlib.sha256(json.dumps(entries, sort_keys=True, separators=(',', ':')).encode()).hexdigest()
    dirty = bool(status_after)
    receipt = {'formatVersion': 1, 'mode': 'git-checkout' if args.inspect_only else 'local-snapshot',
               'createdUtc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
               'sourceGitRevision': revision, 'sourceDirty': dirty,
               'sourceDirtyHash': tree_hash if dirty else None, 'sourceTreeSha256': tree_hash,
               'fileCount': len(entries), 'omittedSymlinks': skipped_links, **project}
    receipt_path.parent.mkdir(parents=True, exist_ok=True)
    receipt_path.write_text(json.dumps(receipt, indent=2) + '\n', encoding='utf-8')
    print('Prepared ' + receipt['mode'] + ': Unity ' + str(project['unityVersion']) +
          ', files ' + str(len(entries)) + ', source ' + revision + (' + dirty ' + tree_hash[:16] if dirty else ' (clean)') + '.')
    return receipt


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=pathlib.Path, required=True)
    parser.add_argument('--workspace', type=pathlib.Path)
    parser.add_argument('--receipt', type=pathlib.Path, default=pathlib.Path('Logs/Jenkins/source-snapshot.json'))
    parser.add_argument('--preserve-library', action='store_true')
    parser.add_argument('--inspect-only', action='store_true', help='Record provenance for an existing job Git checkout without copying it.')
    args = parser.parse_args()
    if not args.inspect_only and args.workspace is None:
        parser.error('--workspace is required for a local snapshot.')
    try:
        prepare(args)
    except (ValueError, OSError, json.JSONDecodeError) as error:
        print('Workspace preparation stopped: ' + str(error), file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
