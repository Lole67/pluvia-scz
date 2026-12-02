"""Prepare offline street geometry and municipal district statistics from three public extracts."""
import argparse
from collections import defaultdict
import gzip
import json
from pathlib import Path

import numpy as np
from pyproj import Transformer
from rasterio.features import rasterize
from rasterio.transform import from_origin
from rasterio.warp import transform_geom

ROOT = Path(__file__).resolve().parents[1]
NAMES = {1:"Piraí", 2:"Norte Interno", 3:"Estación Argentina", 4:"El Pari", 5:"Norte",
         6:"Pampa de la Isla", 7:"Villa Primero de Mayo", 8:"Plan 3000", 9:"Palmasola",
         10:"El Bajío", 11:"Centro", 12:"Nuevo Palmar", 13:"El Palmar del Oratorio",
         14:"Paurito", 15:"Montero Hoyos", 16:"Parque Industrial"}


def load(path):
    return json.loads(path.read_text(encoding="utf8"))


def street_chains(major, minor):
    # Non-overlapping classes: wider snapshot for arterials, detailed central snapshot for local roads.
    lines = [(way['nombre'], way['puntos']) for way in major if way['nombre'].strip()]
    nodes = {e['id']: (e['lon'], e['lat']) for e in minor['elements'] if e['type'] == 'node'}
    for way in minor['elements']:
        tags = way.get('tags', {})
        if (way['type'] == 'way' and tags.get('name') and
                tags.get('highway') in {'residential','living_street','unclassified'}):
            lines.append((tags['name'], [nodes[n] for n in way['nodes']]))
    graphs = defaultdict(lambda: defaultdict(set))
    streets_at = defaultdict(set)
    for name, vertices in lines:
        points = [(round(x,5),round(y,5)) for x,y in vertices]
        for a,b in zip(points,points[1:]):
            if a == b:
                continue
            graphs[name][a].add(b)
            graphs[name][b].add(a)
            streets_at[a].add(name)
            streets_at[b].add(name)
    for name, graph in sorted(graphs.items()):
        junctions = {p for p, links in graph.items() if len(links) != 2}
        for start in sorted(junctions) + sorted(graph.keys()-junctions):
            while graph[start]:
                points = [start]
                p = start
                while graph[p]:
                    q = min(graph[p])
                    graph[p].remove(q)
                    graph[q].remove(p)
                    points.append(q)
                    p = q
                    if p in junctions or p == start:
                        break
                refs = [(i, min(streets_at[pt]-{name})) for i,pt in enumerate(points) if len(streets_at[pt])>1]
                yield name,points,refs


def prepare(directory, chains, districts):
    manifest = load(directory/'manifest.json')
    west,north = manifest['origin_west_north']
    cell = manifest['cell_m']
    rows,cols = manifest['shape']
    crs = manifest['crs']
    project = Transformer.from_crs(4326,crs,always_xy=True)
    roads = []
    for name,points,refs in chains:
        east,south = project.transform(*zip(*points))
        coords = [(round((x-west)/cell,5),round((north-y)/cell,5)) for x,y in zip(east,south)]
        xs,ys = zip(*coords)
        if max(xs)>=0 and min(xs)<=cols and max(ys)>=0 and min(ys)<=rows:
            roads.append([name,coords,refs])
    content = dict(territory_version=manifest['version'],roads=roads)
    (directory/'streets.json.gz').write_bytes(gzip.compress(json.dumps(content,ensure_ascii=False,separators=(',',':')).encode(),mtime=0))
    polygons = [(transform_geom("EPSG:4326",crs,f['geometry']), f['properties']['dm_id']) for f in districts['features']]
    grid = rasterize(polygons,out_shape=(rows,cols),transform=from_origin(west,north,cell,cell),dtype='uint8')
    with np.load(directory/'territory.npz') as t:
        grid[~t['report_mask'].astype(bool)] = 0
    ids = [int(i) for i in np.unique(grid) if i]
    cells = [np.flatnonzero(grid.ravel()==i) for i in ids]
    with np.load(directory/'ml/catalog.npz') as archive:
        peak = archive['maximum_mm'].reshape(-1,rows*cols)
    flags = [(np.count_nonzero(peak[:,group]>=50,axis=1)*10>=group.size).tolist() for group in cells]
    catalog = load(directory/'ml/catalog.json')
    model = load(directory/'ml/model.json')
    if model['territory'] != manifest['version'] or len(catalog)!=len(peak):
        raise ValueError("El catálogo no coincide con el territorio")
    summary = dict(territory_version=model['territory'], engine_version=model['simulator'],shape=[rows,cols],
                   bounds=[], labels=[("Parque Industrial (DI)" if i == 16 else f"{NAMES[i]} (DM {i})") for i in ids],cells=[g.tolist() for g in cells],
                   scenarios=[dict(parameters=s['parameters'],affected=a) for s,a in zip(catalog,zip(*flags),strict=True)])
    (directory/'district-history.json').write_text(json.dumps(summary,ensure_ascii=False,separators=(',',':')),encoding='utf8')
    print(directory.name, len(roads), 'tramos cartografiados;', len(ids), 'distritos representados')


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('major','minor','districts'):
        parser.add_argument(name,type=Path)
    args = parser.parse_args()
    chains = list(street_chains(load(args.major),load(args.minor)))
    for area in ('city-v1','pilot-v1'):
        prepare(ROOT/'data'/area, chains, load(args.districts))
