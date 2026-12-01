"""Publica un catálogo y un modelo inmutables tras finalizar entrenamiento y evaluación."""
from pathlib import Path
from tempfile import TemporaryDirectory
import hashlib
import json
import subprocess
import sys
from datetime import datetime, timezone


def train(request):
    folder = Path(request['folder'])
    batch = Path(request['batch']) if request.get('batch') else None
    with TemporaryDirectory(dir=folder, prefix='pending-') as stage:
        out = Path(stage)/'version'
        command = [sys.executable, str(Path(__file__).with_name('train_surrogate.py')),
                   '--territory', request['territory'], '--seed', str(request['seed']), '--out', str(out)]
        if batch:
            command += ['--batch', str(batch)]
        subprocess.run(command, check=True, stdout=sys.stderr)
        model = json.loads((out/'model.json').read_text('utf8'))
        if batch and model['observation_counts']['used_for_training'] == 0:
            return {'training_error': 'Ninguna etiqueta del lote es compatible con la partición de entrenamiento. El lote sigue disponible como evidencia.'}
        digest = hashlib.sha256((out/'catalog.json').read_bytes()+(batch.read_bytes() if batch else b'')+
                                model['version'].encode()).hexdigest()
        dest = folder/('v-'+digest)
        receipt = dict(dataset_version=dest.name, model_version=model['version'], seed=request['seed'],
                       territory=request['territory'], admin=request['admin'], created_at=datetime.now(timezone.utc).isoformat(),
                       batch_id=batch.stem if batch else None, observation_counts=model['observation_counts'],
                       scenarios=len(json.loads((out/'catalog.json').read_text('utf8'))),
                       metrics=model['metrics'], eligible=model['active'])
        (out/'receipt.json').write_text(json.dumps(receipt),encoding='utf8')
        try:
            out.rename(dest)
        except OSError:
            if not (dest/'receipt.json').is_file():
                raise
        return json.loads((dest/'receipt.json').read_text('utf8'))
