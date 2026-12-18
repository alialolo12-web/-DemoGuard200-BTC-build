#!/usr/bin/env python3
"""Package V2 immutable evidence; never rerun strategies or select on the holdout."""
import gzip, hashlib, json, os, re, shutil, subprocess, sys, zipfile
from pathlib import Path
from urllib.parse import urljoin
ROOT=Path(__file__).resolve().parents[1]
REPORTS=ROOT/'reports'
RESEARCH=ROOT/'research-v2'
TAG='ultimate-ai-demo-v2-20261218'
REPO='https://github.com/alialolo12-web/-DemoGuard200-BTC-build'
BASELINE='efa48595063e62d66fcdd8a8aa2bdec57391c697'
def sha(data): return hashlib.sha256(data).hexdigest()
def read(path): return json.loads(path.read_text(encoding='utf-8'))
def require(condition,message):
    if not condition: raise ValueError(message)
def validate_research():
    lock=read(REPORTS/'v2_initial_lock.json'); lockhash=sha((REPORTS/'v2_initial_lock.json').read_bytes())
    manifest=read(REPORTS/'v2_run_manifest.json')
    for rel,expected in lock['codeHashes'].items():
        path=(RESEARCH/rel).resolve()
        require(path.is_relative_to(ROOT) and sha(path.read_bytes())==expected,'Frozen research changed: '+rel)
    require(manifest['sourceHashes']==lock['codeHashes'],'Research source manifests differ')
    require(manifest['dataHashes']==lock['dataHashes'],'Quote manifests differ')
    for name,expected in manifest['reports'].items():
        require(sha((REPORTS/name).read_bytes())==expected,'Report hash mismatch: '+name)
    results={}
    for record in manifest['compressedResults']:
        packed=(REPORTS/record['path']).read_bytes()
        require(len(packed)==record['bytes'] and sha(packed)==record['sha256'],'Compressed evidence mismatch')
        raw=gzip.decompress(packed)
        require(sha(raw)==record['uncompressedSha256'],'Raw evidence mismatch')
        value=json.loads(raw)
        require(value['initialLockSha256']==lockhash,'Results do not bind frozen source/data')
        require(value['actualBrokerOrders']==0 and value['nativeCTraderBacktests']==0,'Evidence origins changed')
        results[value['mode']]=(value,sha(raw))
    fit,fit_hash=results['--fit']; holdout,_=results['--holdout']
    selection=read(REPORTS/'v2_selection_lock.json')
    require(selection['initialLockSha256']==lockhash and selection['fitResultsSha256']==fit_hash,'Selection freeze mismatch')
    require(holdout['selectedBeforeHoldout']==selection,'Holdout used different selection')
    require(len(fit['results'])==336 and len(holdout['results'])==168,'Incomplete comparison archive')
    summary=read(REPORTS/'v2_summary.json')
    require(summary['totalCells']==504 and summary['totalPairedSourceCandles']==1505637,'Unexpected experiment')
    require(summary['qualifiedFitCells']==0 and summary['selectedArm'] is None and not summary['selectedHoldoutQualified'],'A new financial acceptance review is required')
    require(summary['applicableCandidateCells']==13 and summary['inapplicableCoverageCells']==11,'Coverage accounting changed')
    require(all(x['arm'].startswith('V1_') for x in summary['monteCarlo']),'Monte Carlo origin changed')
    return summary,manifest

def validate_logs():
    expected={
      'r17_regression.txt':(279,r'ALL 279 FX R17 synthetic checks passed'),
      'r30_regression.txt':(115,r'R30_CHECKS 115 passed'),
      'execution.txt':(124,r'124 checks passed'),
      'core_review.txt':(15,r'PASS: 15 independent core review'),
      'strategies_v2.txt':(165,r'PASS 165 focused V2 strategy checks'),
      'runtime_v2.txt':(152,r'Actual Runtime.cs API simulation: 152 checks passed'),
      'research_v2.txt':(18,r'"status":"PASS","passed":18'),
      'evidence_analyzer.txt':(8,r'Ran 8 tests[\s\S]+\bOK\b')}
    for name,(count,pattern) in expected.items():
        require(re.search(pattern,(REPORTS/'build-v2'/name).read_text()) is not None,'Verification missing: '+name)
    build=(REPORTS/'build-v2/ctrader_compile.txt').read_text()
    require('0 Warning(s)' in build and '0 Error(s)' in build,'Official SDK build not clean')
    counts={name:value[0] for name,value in expected.items()}
    require(sum(counts.values())==876,'Incorrect software-check total')
    return counts

def main():
    out=Path(sys.argv[1]).resolve() if len(sys.argv)>1 else ROOT/'dist'
    out.mkdir(parents=True,exist_ok=True)
    binary=ROOT/'bin/Release/net6.0/Ultimate_AI_Trading_Robot_DEMO.algo'
    require(binary.is_file() and 1000<binary.stat().st_size<2000000,'Missing official SDK artifact')
    meta=read(ROOT/'bin/Release/net6.0/ultimate.algo.metadata')
    require(len(meta)==1 and meta[0]['FriendlyName']=='Ultimate_AI_Trading_Robot_DEMO','Unexpected robot metadata')
    parameters={p['PropertyName']:p for p in meta[0]['Parameters']}
    require(len(parameters)==28,'Unexpected parameter surface')
    expected={'EnableOrders':True,'UseLegacyStrategies':False,'ExportEvidenceFiles':True,'SignalMinutes':15,'NonFxSignalMinutes':60,'MaxDaily':300,'MaxWeekly':1500}
    for key,value in expected.items(): require(parameters[key]['DefaultValue']==value,'Default changed: '+key)
    presets=sorted((ROOT/'presets').glob('*.cbotset'))
    require(len(presets)==2,'Missing presets')
    for preset in presets:
        actual=read(preset)['Parameters']
        require(set(actual)==set(parameters),'Preset keys mismatch: '+preset.name)
        require(actual['EnableOrders']=='True' and actual['UseLegacyStrategies']=='False' and actual['ExportEvidenceFiles']=='True','Preset execution/evidence mismatch')
    summary,research=validate_research(); checks=validate_logs()
    commit=os.environ.get('GITHUB_SHA') or subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    require(re.fullmatch(r'[0-9a-f]{40}',commit) is not None,'Invalid build commit')
    standalone=[binary,ROOT/'README_AR.md',ROOT/'RELEASE_NOTES.md',ROOT/'RESUME_V2.md',*presets]
    standalone += [REPORTS/name for name in ['v2_metrics.csv','v2_summary.json','v2_fit_results.json.gz','v2_holdout_results.json.gz']]
    for path in standalone: shutil.copy2(path,out/path.name)
    report=REPORTS/'Ultimate_AI_Trading_Report_AR.md'
    reportbase=f'{REPO}/blob/{commit}/ultimate/UltimateAI/reports/'
    releasebase=f'{REPO}/releases/download/{TAG}/'
    def link(m):
        rel=m.group(1); name=Path(rel).name
        return ']('+(releasebase+name if name in {'v2_fit_results.json.gz','v2_holdout_results.json.gz'} else urljoin(reportbase,rel))+')'
    (out/report.name).write_text(re.sub(r'\]\((?!https?://|#)([^)]+)\)',link,report.read_text()),encoding='utf-8')
    sources=['Core.cs','ExecutionState.cs','StrategiesV2.cs','ExecutionPlanning.cs','EvidenceExport.cs','Runtime.cs','Ultimate_AI_Trading_Robot_DEMO.csproj']
    manifest={'schema':2,'version':'UAI-2.0-fixed-hypotheses','commit':commit,'baseline_commit':BASELINE,'release_tag':TAG,
      'artifact':binary.name,'sha256':sha(binary.read_bytes()),'size_bytes':binary.stat().st_size,
      'demo_only':True,'profitability_qualified':False,'qualified_research_cells':0,'verified_broker_trades':0,'native_broker_backtests':0,
      'software_checks':sum(checks.values()),'check_suites':checks,
      'official_ctrader_build':{'warnings':0,'errors':0,'package':'cTrader.Automate','version':'1.0.21'},
      'production_source_sha256':{name:sha((ROOT/name).read_bytes()) for name in sources},
      'research':{'run':50236941461,'commit':'6c10e39c16c57e7ee8df6ca5a90da573eee32558','paired_source_candles':summary['totalPairedSourceCandles'],
        'comparison_cells':504,'applicable_candidate_cells':13,'declared_candidate_slots':24,'monte_carlo_v1_controls':80,'monte_carlo_v2_qualified_samples':0,'compressed_results':research['compressedResults']},
      'limitations':['Financial qualification failed; positive small diagnostics are not selected policies.',
        'No actual broker or native cTrader backtest validation.','Production mixed FX M15 / other H1 portfolio is not directly replayed.',
        'M1-M30 history covers USDJPY only; H1/H4 covers eight instruments.','Public provider bars and contract/cost proxies are not user-broker execution data.',
        '300 daily / 1500 weekly are caps; achieved trade frequency and 80% win rate are unproven.']}
    (out/'BUILD_MANIFEST.json').write_text(json.dumps(manifest,indent=2)+'\n')
    files={}
    for path in standalone+[out/report.name,out/'BUILD_MANIFEST.json']:
        if not path.name.endswith('_results.json.gz'): files[path.name]=out/path.name
    for folder_name in ['reports','research','research-v2','scripts','presets']:
        folder=ROOT/folder_name
        for path in sorted(folder.rglob('*')):
            rel=path.relative_to(folder)
            if not path.is_file() or any(x in {'data','cache','artifacts','bin','obj','__pycache__'} for x in rel.parts):continue
            if path.suffix=='.json' and 'results' in path.name and path.with_name(path.name+'.gz').exists():continue
            prefix='source/' if folder_name in {'research','research-v2'} else ''
            files[prefix+folder_name+'/'+rel.as_posix()]=path
    for name in sources:files['source/'+name]=ROOT/name
    for folder_name in ['strategy-tests','runtime-sim','execution-tests','review-tests']:
        for path in sorted((ROOT/folder_name).rglob('*')):
            rel=path.relative_to(ROOT)
            if path.is_file() and not any(x in {'bin','obj','__pycache__'} for x in rel.parts):files['source/'+rel.as_posix()]=path
    contents='\n'.join(sha(path.read_bytes())+'  '+name for name,path in sorted(files.items()))+'\n'
    with zipfile.ZipFile(out/'Ultimate_AI_Trading_DEMO_Package.zip','w',zipfile.ZIP_DEFLATED,compresslevel=9) as archive:
        for name,path in sorted(files.items()):archive.write(path,name)
        archive.writestr('PACKAGE_CONTENTS_SHA256.txt',contents)
    released={p.name for p in standalone}|{report.name,'BUILD_MANIFEST.json','Ultimate_AI_Trading_DEMO_Package.zip'}
    (out/'SHA256SUMS.txt').write_text('\n'.join(sha((out/name).read_bytes())+'  '+name for name in sorted(released))+'\n')
    print(json.dumps(manifest,indent=2))
    print(f'Packaged {len(files)} evidence/source entries without raw quotes or broker-private records.')
if __name__=='__main__':main()
