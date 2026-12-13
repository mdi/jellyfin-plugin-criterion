import argparse
import hashlib
import json
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument('--repo', required=True)
parser.add_argument('--asset', type=Path, required=True)
parser.add_argument('--timestamp', required=True)
args = parser.parse_args()
meta = json.loads(Path('meta.json').read_text())
path = Path('manifest.json')
entries = json.loads(path.read_text())
entry = next((x for x in entries if x['guid'].lower() == meta['guid'].lower()), None)
if entry is None:
    entry = {'versions': []}
    entries.append(entry)
entry.update({k: meta[k] for k in ('guid', 'name', 'description', 'overview', 'owner', 'category')})
entry['imageUrl'] = f'https://raw.githubusercontent.com/{args.repo}/main/thumb.png'
version = meta['version']
record = dict(version=version, targetAbi=meta['targetAbi'], sourceUrl=f'https://github.com/{args.repo}/releases/download/v{version}/{args.asset.name}', checksum=hashlib.md5(args.asset.read_bytes()).hexdigest(), timestamp=args.timestamp, changelog='Collection statistics, synchronization controls and film reports.')
entry['versions'] = [record] + [v for v in entry['versions'] if v['version'] != version]
entry['versions'].sort(key=lambda v: tuple(map(int, v['version'].split('.'))), reverse=True)
path.write_text(json.dumps(entries, indent=2) + '\n')
