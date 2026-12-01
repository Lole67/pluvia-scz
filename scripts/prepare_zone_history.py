"""Build the chart's initial history from the bundled physical simulation outputs."""
import json
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]


def prepare(directory):
    manifest = json.loads((directory / "manifest.json").read_text("utf8"))
    model = json.loads((directory / "ml/model.json").read_text("utf8"))
    catalog = json.loads((directory / "ml/catalog.json").read_text("utf8"))
    with np.load(directory / "territory.npz") as terrain:
        mask = terrain["report_mask"].astype(bool)
    rows, cols = np.where(mask)
    row_groups = np.array_split(np.arange(rows.min(), rows.max() + 1), 3)
    col_groups = np.array_split(np.arange(cols.min(), cols.max() + 1), 3)
    bounds = [[int(rr[0]), int(rr[-1]) + 1, int(cc[0]), int(cc[-1]) + 1]
              for rr in row_groups for cc in col_groups]
    with np.load(directory / "ml/catalog.npz") as archive:
        peaks = archive["maximum_mm"]
    if model["territory"] != manifest["version"] or peaks.shape != (len(catalog), *mask.shape):
        raise ValueError("El catálogo y el territorio no coinciden.")
    affected = []
    for top, bottom, left, right in bounds:
        if not mask[top:bottom, left:right].all():
            raise ValueError("Se esperaba una zona de reporte rectangular.")
        part = peaks[:, top:bottom, left:right]
        affected.append((np.count_nonzero(part >= 50, axis=(1, 2)) * 10 >= part.shape[1] * part.shape[2]).tolist())
    records = [dict(parameters=s["parameters"], affected=flags)
               for s, flags in zip(catalog, zip(*affected), strict=True)]
    history = dict(territory_version=model["territory"], engine_version=model["simulator"],
                   shape=list(peaks.shape[1:]), bounds=bounds, scenarios=records)
    (directory / "zone-history.json").write_text(json.dumps(history, separators=(",", ":")) + "\n", encoding="utf8")


if __name__ == "__main__":
    for name in ("city-v1", "pilot-v1"):
        prepare(ROOT / "data" / name)
