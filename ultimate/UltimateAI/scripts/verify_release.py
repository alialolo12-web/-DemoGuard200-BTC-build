#!/usr/bin/env python3
"""Verify downloaded release assets and every file inside the delivered bundle."""
import hashlib,json,sys,zipfile
from pathlib import Path
root=Path(sys.argv[1]);expected_commit=sys.argv[2] if len(sys.argv)>2 else None
count=0
for line in (root/'SHA256SUMS.txt').read_text().splitlines():
    digest,name=line.split('  ',1)
    assert Path(name).name==name,'Unexpected checksum path'
    assert hashlib.sha256((root/name).read_bytes()).hexdigest()==digest,'Release hash mismatch: '+name
    count+=1
manifest=json.loads((root/'BUILD_MANIFEST.json').read_text())
assert manifest['demo_only'] and manifest['profitability_qualified'] is False
assert manifest['verified_broker_trades']==0 and manifest['native_broker_backtests']==0
assert manifest['software_checks']==876
if expected_commit:assert manifest['commit']==expected_commit,'Wrong release commit'
assert hashlib.sha256((root/manifest['artifact']).read_bytes()).hexdigest()==manifest['sha256']
with zipfile.ZipFile(root/'Ultimate_AI_Trading_DEMO_Package.zip') as z:
    assert z.testzip() is None,'Bundle CRC failure'
    assert len(z.namelist())==len(set(z.namelist())),'Duplicate archive paths'
    rows=z.read('PACKAGE_CONTENTS_SHA256.txt').decode().splitlines()
    for line in rows:
        digest,name=line.split('  ',1)
        assert not Path(name).is_absolute() and '..' not in Path(name).parts
        assert hashlib.sha256(z.read(name)).hexdigest()==digest,'Bundle hash mismatch: '+name
    assert len(rows)+1==len(z.namelist()),'Unmanifested bundle entries'
    assert z.read(manifest['artifact'])==(root/manifest['artifact']).read_bytes()
print(json.dumps({'release_assets_verified':count,'bundle_files_verified':len(rows),'commit':manifest['commit'],'algo_sha256':manifest['sha256'],'profitability_qualified':False},indent=2))
