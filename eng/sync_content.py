#!/usr/bin/env python3
"""Verify locked content snapshot, then stage resources for the MAUI implementation."""
import argparse, hashlib, json, shutil, subprocess, sys
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
LOCK=ROOT/'eng/content.lock.json'
def sha(path): return hashlib.sha256(path.read_bytes()).hexdigest()
def main():
    p=argparse.ArgumentParser()
    p.add_argument('source',type=Path,help='Good.Puzzles.Content checkout')
    p.add_argument('--verify-bytes-only',action='store_true',help='Scratch verification only; does not attest Git commit or copy')
    p.add_argument('--destination',type=Path,default=ROOT/'src/Good.Puzzles.App/Resources/Raw/puzzles')
    args=p.parse_args()
    lock=json.loads(LOCK.read_text()); source=args.source.resolve(); dest=args.destination.resolve()
    if not args.verify_bytes_only:
        head=subprocess.check_output(['git','-C',str(source),'rev-parse','HEAD'],text=True).strip()
        if head!=lock['commit']: raise ValueError('Wrong content checkout commit')
        if dest.exists() and any(dest.iterdir()): raise ValueError('Destination not empty; inspect before replacing bundled assets')
    catalog=source/lock['catalogPath']
    if sha(catalog)!=lock['catalogSha256']: raise ValueError('Catalog checksum mismatch')
    c=json.loads(catalog.read_text())
    if c['revision']!=lock['catalogRevision'] or len(c['entries'])!=len(lock['packages']): raise ValueError('Catalog revision/count mismatch')
    for item,e in zip(lock['packages'],c['entries']):
        expected={'path':e['packagePath'],'id':e['id'],'version':e['version'],'sha256':e['sha256'],'bytes':e['bytes']}
        if item!=expected: raise ValueError('Lock/catalog mismatch')
        f=source/item['path']
        if f.stat().st_size!=item['bytes'] or sha(f)!=item['sha256']: raise ValueError(f'Package mismatch: {item["path"]}')
    if not args.verify_bytes_only:
        dest.mkdir(parents=True,exist_ok=True)
        shutil.copy2(catalog,dest/'catalog.json')
        for item in lock['packages']:
            f=dest/item['path'];f.parent.mkdir(parents=True,exist_ok=True)
            shutil.copy2(source/item['path'],f)
    print(f'Verified {len(lock["packages"])} packages; '+('byte-only check, no commit verification or copy' if args.verify_bytes_only else 'exact commit and copy'))
if __name__=='__main__':
    try:main()
    except Exception as e:print(f'ERROR: {e}',file=sys.stderr);sys.exit(1)
