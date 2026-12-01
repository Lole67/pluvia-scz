"""Prepara la cobertura regional en UTM 20S desde las dos teselas originales."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path

import numpy as np
import rasterio
from pyproj import Transformer
from rasterio.transform import from_origin
from rasterio.warp import Resampling, reproject, transform_bounds
from rasterio.windows import from_bounds, Window
from worldcover import CLASSES, TILE

ROOT = Path(__file__).resolve().parents[1]
WEST, NORTH, ROWS, COLS, CELL = 465000, 8055000, 152, 136, 250
CRS = 'EPSG:32720'


def prepare(raw):
    out = ROOT / 'data/city-v1'
    out.mkdir(exist_ok=True)
    pilot = json.loads((ROOT/'data/pilot-v1/manifest.json').read_text('utf8'))
    dem, land = raw/'S18W064_FABDEM_V1-2.tif', raw/TILE
    for path, expected in [(dem, pilot['source_sha256']), (land, pilot['sources']['land_cover']['sha256'])]:
        with path.open('rb') as f:
            if hashlib.file_digest(f, 'sha256').hexdigest() != expected:
                raise ValueError(f'Tesela distinta de la documentada: {path.name}')
    shape = (ROWS, COLS)
    transform = from_origin(WEST, NORTH, CELL, CELL)
    bounds = (WEST, NORTH-ROWS*CELL, WEST+COLS*CELL, NORTH)
    z = np.full(shape, np.nan)
    with rasterio.open(dem) as src:
        reproject(rasterio.band(src, 1), z, dst_transform=transform, dst_crs=CRS,
                  src_nodata=src.nodata, dst_nodata=np.nan, resampling=Resampling.average)
    if not np.isfinite(z).all():
        raise ValueError('FABDEM no cubre toda la malla.')
    with rasterio.open(land) as src:
        win = from_bounds(*transform_bounds(CRS, src.crs, *bounds), transform=src.transform)
        x, y = int(win.col_off)-2, int(win.row_off)-2
        win = Window(x, y, int(win.width)+5, int(win.height)+5)
        cover = src.read(1, window=win, boundless=True, fill_value=0)
        if not np.isin(cover, list(CLASSES)).all():
            raise ValueError('WorldCover contiene clases desconocidas.')
        pct = {}
        for code in CLASSES:
            result = np.zeros(shape, dtype='float32')
            reproject((cover == code).astype('float32'), result, src_transform=src.window_transform(win),
                      src_crs=src.crs, dst_transform=transform, dst_crs=CRS, resampling=Resampling.average)
            pct[code] = result * 100
        if not np.allclose(sum(pct.values()), 100, atol=0.01) or np.max(pct[0]) > 0:
            raise ValueError('Cobertura incompleta de WorldCover dentro del dominio.')
    mask = np.zeros(shape, dtype=bool)
    mask[4:-4, 4:-4] = True
    dy, dx = np.gradient(z, CELL)
    np.savez_compressed(out/'territory.npz', elevation_m=z, slope=np.hypot(dx, dy),
                        infiltration_mmh=np.full(shape, 5.), report_mask=mask)
    inverse = Transformer.from_crs(CRS, 4326, always_xy=True)
    features = []
    for r, c in np.ndindex(shape):
        x, y = WEST+c*CELL, NORTH-r*CELL
        ring = [list(map(lambda v: round(v, 7), inverse.transform(x+i*CELL, y-j*CELL)))
                for i, j in ((0,0),(1,0),(1,1),(0,1),(0,0))]
        props = dict(row=r, col=c, cell_id=f'UTM20S-{x}-{y}', report=bool(mask[r,c]),
                     elevation_m=round(float(z[r,c]), 4), infiltration_mmh=5,
                     land_cover_pct={str(k):round(float(v[r,c]),3) for k,v in pct.items() if v[r,c] >= .0005})
        features.append(dict(type='Feature', geometry=dict(type='Polygon', coordinates=[ring]), properties=props))
    geometry = json.dumps(dict(type='FeatureCollection', features=features), separators=(',', ':')).encode()
    (out/'cells.geojson.gz').write_bytes(gzip.compress(geometry, compresslevel=6, mtime=0))
    manifest = dict(pilot)
    fingerprint = hashlib.sha256(geometry + z.tobytes() + mask.tobytes()).hexdigest()[:16]
    manifest.update(version='city-v1-'+fingerprint, shape=list(shape), origin_west_north=[WEST,NORTH],
                    domain_area_km2=ROWS*COLS/16, report_area_km2=int(mask.sum())/16,
                    report_bounds_grid=[4,4,COLS-4,ROWS-4], elevation_min_m=float(z.min()), elevation_max_m=float(z.max()),
                    bounds_wgs84=list(transform_bounds(CRS, 4326, *bounds)), landmarks=[
                        dict(name='Puente Mario Foianini · río Piraí', lon=-63.2119167, lat=-17.7499167,
                             source='https://es.wikipedia.org/wiki/Puente_Mario_Foianini')],
                    built_km2_in_report=round(float(pct[50][mask].sum(dtype=float))/1600,3),
                    permanent_water_km2_in_report=round(float(pct[80][mask].sum(dtype=float))/1600,3))
    manifest['sources']['land_cover']['aggregation']='Fracción de superficie de cada clase WorldCover, promediada al reproyectar a la malla UTM.'
    manifest['warnings']=['Cobertura rectangular de Santa Cruz y entorno del Piraí; el límite urbano administrativo no está delimitado.',
                          'La cobertura de suelo corresponde a 2021. La infiltración es provisional y uniforme (5 mm/h).',
                          'Borde cerrado con 1 km de margen alrededor del reporte inicial.',
                          'Simula lluvia local; el caudal del Piraí, sus crecidas y desbordes requieren un modelo fluvial.']
    (out/'manifest.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2),encoding='utf8')
    print(manifest['version'], manifest['bounds_wgs84'], manifest['built_km2_in_report'], manifest['permanent_water_km2_in_report'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--raw', type=Path, default=ROOT/'data/raw')
    prepare(parser.parse_args().raw)
