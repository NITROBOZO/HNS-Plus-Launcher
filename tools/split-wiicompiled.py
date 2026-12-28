"""Create the optional small launcher update and feed fields from the full verified setup."""
from pathlib import Path
import hashlib, json, sys, zipfile, shutil

def digest(stream):
    h = hashlib.sha256()
    for part in iter(lambda: stream.read(1024 * 1024), b''):
        h.update(part)
    return h.hexdigest().upper()

def split(source, dest):
    prefix = 'HNS-Plus/Launcher/artifacts/'
    tree = hashlib.sha256()
    with zipfile.ZipFile(source) as src, zipfile.ZipFile(dest, 'w', zipfile.ZIP_DEFLATED, compresslevel=2) as dst:
        tools = {}
        for file in src.infolist():
            if file.filename.startswith(prefix):
                if not file.is_dir():
                    with src.open(file) as data:
                        tools[file.filename[len(prefix):]] = digest(data)
            else:
                with src.open(file) as data, dst.open(file.filename, 'w') as target:
                    shutil.copyfileobj(data, target)
        assert tools and 'HNS-Plus/Install.ps1' in dst.namelist()
        for path in sorted(tools):
            tree.update((path + '\0' + tools[path] + '\n').encode())
    with dest.open('rb') as data:
        return tree.hexdigest().upper(), digest(data)

if __name__ == '__main__':
    source, feed = map(Path, sys.argv[1:])
    setup = json.loads(feed.read_text(encoding='utf-8-sig'))['Setup']
    with source.open('rb') as data:
        if digest(data) != setup['Sha256'].upper():
            raise ValueError('Setup hash differs from the release feed')
    dest = feed.parent / 'HNS-Plus-Core.zip'
    tree, checksum = split(source, dest)
    print(json.dumps(dict(ToolsTreeSha256=tree, SetupCore=dict(
        Url=setup['Url'].rsplit('/', 1)[0] + '/' + dest.name, Sha256=checksum)), indent=2))
