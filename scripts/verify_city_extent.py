"""Mide la cobertura del continuo construido de Santa Cruz con ESA WorldCover 2021."""
import argparse
import json
from pathlib import Path

import numpy as np
import rasterio
from pyproj import Transformer
from rasterio.transform import from_origin
from rasterio.warp import reproject, Resampling, transform_bounds
from rasterio.windows import Window, from_bounds
from collections import deque

from prepare_city import CELL, CRS, ROOT, TILE


def measure(tile):
    # Ventana más amplia que el reporte, con el este limitado por la tesela.
    west, north, rows, cols = 445000, 8090000, 400, 216
    built = np.zeros((rows, cols), 'float32')
    with rasterio.open(tile) as src:
        for start in range(0, rows, 20):
            top = north-start*CELL
            box = (west, top-20*CELL, west+cols*CELL, top)
            win = from_bounds(*transform_bounds(CRS, src.crs, *box), transform=src.transform)
            win = Window(int(win.col_off)-2, int(win.row_off)-2, int(win.width)+5, int(win.height)+5)
            cover = src.read(1, window=win, boundless=True, fill_value=0)
            reproject((cover==50).astype('float32'), built[start:start+20],
                      src_transform=src.window_transform(win), src_crs=src.crs,
                      dst_transform=from_origin(west,top,CELL,CELL), dst_crs=CRS,
                      resampling=Resampling.average)
    manifest = json.loads((ROOT/'data/city-v1/manifest.json').read_text('utf8'))
    x, y = Transformer.from_crs(4326, CRS, always_xy=True).transform(-63.1822, -17.7833)
    r0, c0 = int((north-y)/CELL), int((x-west)/CELL)
    mx, my = manifest['origin_west_north']
    left, top, right, bottom = manifest['report_bounds_grid']
    col, row = (mx-west)//CELL, (north-my)//CELL
    for threshold in (.1,.2,.3):
        connected = built >= threshold
        if not connected[r0,c0]:
            raise ValueError('El centro urbano no pertenece a la clase construida.')
        urban = np.zeros_like(connected)
        urban[r0,c0] = True
        frontier = deque([(r0,c0)])
        while frontier:
            r,c = frontier.popleft()
            for y in range(max(r-1,0), min(r+2,rows)):
                for x in range(max(c-1,0), min(c+2,cols)):
                    if connected[y,x] and not urban[y,x]:
                        urban[y,x] = True
                        frontier.append((y,x))
        touches = any(a.any() for a in (urban[0],urban[-1],urban[:,0],urban[:,-1]))
        area = np.where(urban, built*CELL**2/1e6, 0)
        total = area.sum(dtype=float)
        inside = area[row+top:row+bottom,col+left:col+right].sum(dtype=float)
        print(f'{threshold:.0%}: {inside:.2f}/{total:.2f} km2 = {inside/total:.2%}; toca borde de referencia: {touches}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--raw', type=Path, default=ROOT/'data/raw')
    measure(parser.parse_args().raw/TILE)
