#!/usr/bin/env python3
"""Restore only the two frozen compressed result archives from the verified CI artifact."""
import hashlib,json,sys,zipfile
from pathlib import Path
root=Path(__file__).resolve().parents[1]
receipt=json.loads((root/'research-v2/financial_artifact_receipt.json').read_text())
archive=Path(sys.argv[1]).read_bytes()
assert hashlib.sha256(archive).hexdigest()==receipt['archive_sha256'],'Financial artifact digest mismatch'
manifest=json.loads((root/'reports/v2_run_manifest.json').read_text())
import io
with zipfile.ZipFile(io.BytesIO(archive)) as z:
    assert z.testzip() is None,'Corrupt financial artifact'
    for entry in manifest['compressedResults']:
        matches=[n for n in z.namelist() if Path(n).name==entry['path']]
        assert len(matches)==1,'Missing or ambiguous evidence file'
        data=z.read(matches[0])
        assert hashlib.sha256(data).hexdigest()==entry['sha256'],'Frozen result mismatch'
        (root/'reports'/entry['path']).write_bytes(data)
        print('Restored verified frozen evidence:',entry['path'],len(data))
