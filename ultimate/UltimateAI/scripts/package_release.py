#!/usr/bin/env python3
"""Package the compiled DEMO artifact and complete evidence. Never includes raw quote data."""
import gzip, hashlib, json, os, re, shutil, subprocess, sys, zipfile
from urllib.parse import urljoin
from pathlib import Path
root = Path(__file__).resolve().parents[1]
out = Path(sys.argv[1]).resolve() if len(sys.argv)>1 else root/'dist'
out.mkdir(parents=True,exist_ok=True)
binary = root/'bin/Release/net6.0/Ultimate_AI_Trading_Robot_DEMO.algo'
meta = root/'bin/Release/net6.0/ultimate.algo.metadata'
assert binary.is_file() and 1000 < binary.stat().st_size < 2_000_000, 'Unexpected or missing compiled artifact'
metadata = json.loads(meta.read_text())
assert len(metadata)==1 and metadata[0]['FriendlyName']=='Ultimate_AI_Trading_Robot_DEMO'
params = {p['PropertyName']:p for p in metadata[0]['Parameters']}
for preset in (root/'presets').glob('*.cbotset'):
    actual=json.loads(preset.read_text())['Parameters']; assert set(actual)==set(params), f'Preset keys mismatch: {preset}'
    assert actual['EnableOrders']=='True', 'User-authorized actual demo execution must remain enabled'
assert params['EnableOrders']['DefaultValue'] is True
assert params['NonFxSignalMinutes']['DefaultValue']==60
assert params['MaxDaily']['DefaultValue']==300 and params['MaxWeekly']['DefaultValue']==1500
manifest=json.loads((root/'reports/research_run_manifest.json').read_text())
for rel,digest in manifest.get('files',{}).items():
    source=root/rel
    assert source.is_file() and hashlib.sha256(source.read_bytes()).hexdigest()==digest, f'Research source changed after replay: {rel}'
for pattern in ('research_results*.json','research_results*.json.gz'):
    for result in (root/'reports').glob(pattern):
        if result.suffix=='.gz':
            json.loads(gzip.decompress(result.read_bytes()))
        else: json.loads(result.read_text())
for source in (binary,root/'README_AR.md',*(root/'presets').glob('*.cbotset')):
    assert source.is_file(), str(source)
    shutil.copy2(source,out/source.name)
commit=os.environ.get('GITHUB_SHA') or subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip()
report=root/'reports/Ultimate_AI_Trading_Report_AR.md'
report_base=f'https://github.com/alialolo12-web/-DemoGuard200-BTC-build/blob/{commit}/ultimate/UltimateAI/reports/'
# Standalone report downloads retain working immutable evidence links.
report_text=re.sub(r'\]\((?!https?://|#)([^)]+)\)',lambda m: ']('+urljoin(report_base,m.group(1))+')',report.read_text())
(out/report.name).write_text(report_text)
build={'commit':commit,'artifact':binary.name,'sha256':hashlib.sha256(binary.read_bytes()).hexdigest(),'size_bytes':binary.stat().st_size,
       'demo_only':True,'profitability_qualified':False,'verified_broker_trades':0,'native_broker_backtest_performed':False,
       'evidence':'software tests, production-runtime API simulation, declared-cost historical replay; see full reports'}
(out/'BUILD_MANIFEST.json').write_text(json.dumps(build,indent=2)+'\n')
with zipfile.ZipFile(out/'Ultimate_AI_Trading_DEMO_Package.zip','w',zipfile.ZIP_DEFLATED,compresslevel=9) as z:
    for file in sorted(out.iterdir()):
        if file.is_file() and file.suffix!='.zip' and file.name!='SHA256SUMS.txt':z.write(file,file.name)
    for folder in (root/'reports',root/'research'):
        for file in sorted(folder.rglob('*')):
            if not file.is_file() or any(p in {'data','bin','obj','cache','artifacts'} for p in file.relative_to(folder).parts):continue
            if folder.name=='research' and 'manifest' not in file.name and file.name!='README.md':continue
            # Preserve every result revision in the release even if git stores its gzip form.
            z.write(file,str(Path(folder.name)/file.relative_to(folder)))
    for path in (root/'Core.cs',root/'ExecutionState.cs',root/'Runtime.cs'):
        z.write(path,'source/'+path.name)
lines=[]
for file in sorted(out.iterdir()):
    if file.is_file() and file.name!='SHA256SUMS.txt':lines.append(hashlib.sha256(file.read_bytes()).hexdigest()+'  '+file.name)
(out/'SHA256SUMS.txt').write_text('\n'.join(lines)+'\n')
print(json.dumps(build,indent=2))
print('Release package:',out/'Ultimate_AI_Trading_DEMO_Package.zip')
