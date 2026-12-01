"""Lectura de un territorio preparado; no rellena vacíos automáticamente."""
import gzip
import json
from pathlib import Path
import numpy as np


def load_territory(directory, *, geometry=True):
    directory = Path(directory)
    manifest = json.loads((directory / "manifest.json").read_text(encoding="utf-8"))
    with np.load(directory / "territory.npz", allow_pickle=False) as data:
        arrays = {key: data[key].copy() for key in data.files}
    z, inf = arrays["elevation_m"], arrays["infiltration_mmh"]
    if z.shape != inf.shape or not np.isfinite(z).all() or not np.isfinite(inf).all():
        raise ValueError("Territorio incompleto: revise elevación e infiltración.")
    if not geometry:
        return manifest, arrays, None
    if (directory / "cells.geojson.gz").is_file():
        with gzip.open(directory / "cells.geojson.gz", "rt", encoding="utf8") as stream:
            geo = json.load(stream)
    else:
        geo = json.loads((directory / "cells.geojson").read_text(encoding="utf-8"))
    if len(geo["features"]) != z.size:
        raise ValueError("La malla no coincide con las matrices.")
    return manifest, arrays, geo
