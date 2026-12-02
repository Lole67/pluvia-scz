"""Intersect named street centerlines with saved simulation cells, in 250 m grid coordinates."""
import gzip
import json
from math import ceil, dist, floor
from pathlib import Path

from pyproj import Transformer

DATA = Path(__file__).resolve().parents[1] / 'data'


def _at(a, b, t):
    if t == 0:
        return tuple(a)
    if t == 1:
        return tuple(b)
    return a[0]+t*(b[0]-a[0]), a[1]+t*(b[1]-a[1])


def _polygon_parts(a, b, polygon):
    """Split at the exact boundary, then select intervals whose midpoint is inside."""
    dx, dy = b[0]-a[0], b[1]-a[1]
    cuts = {0., 1.}
    edges = list(zip(polygon, polygon[1:] + polygon[:1]))
    for p,q in edges:
        ex, ey = q[0]-p[0], q[1]-p[1]
        den = dx*ey - dy*ex
        px, py = p[0]-a[0], p[1]-a[1]
        if abs(den) > 1e-12:
            t, u = (px*ey-py*ex)/den, (px*dy-py*dx)/den
            if 0 < t < 1 and -1e-10 <= u <= 1+1e-10:
                cuts.add(t)
        elif abs(px*dy-py*dx) < 1e-10:
            for v in (p,q):
                t = (v[0]-a[0])/dx if abs(dx)>abs(dy) else (v[1]-a[1])/dy
                if 0 < t < 1:
                    cuts.add(t)
    limits = sorted(cuts)
    for t,u in zip(limits,limits[1:]):
        if u-t < 1e-10:
            continue
        x,y = _at(a,b,(t+u)/2)
        inside = False
        for p,q in edges:
            ex,ey = q[0]-p[0],q[1]-p[1]
            if (abs((x-p[0])*ey-(y-p[1])*ex)<1e-10 and
                min(p[0],q[0])-1e-10<=x<=max(p[0],q[0])+1e-10 and min(p[1],q[1])-1e-10<=y<=max(p[1],q[1])+1e-10):
                inside = True
                break
            if (p[1]>y)!=(q[1]>y) and x < p[0]+(y-p[1])*ex/ey:
                inside = not inside
        if inside:
            yield _at(a,b,t), _at(a,b,u)


def _pieces(a,b,weights,polygon):
    cuts = {0.,1.}
    for start,end in zip(a,b):
        if start != end:
            cuts.update((k-start)/(end-start) for k in range(floor(min(start,end))+1, ceil(max(start,end))))
    limits = sorted(cuts)
    for t,u in zip(limits,limits[1:]):
        if u-t < 1e-10:
            continue
        x,y = _at(a,b,(t+u)/2)
        row,col = floor(y),floor(x)
        if not (0<=row<weights.shape[0] and 0<=col<weights.shape[1] and weights[row,col]>0):
            continue
        start,end = _at(a,b,t),_at(a,b,u)
        if polygon and weights[row,col]<1-1e-9:
            for p,q in _polygon_parts(start,end,polygon):
                yield p,q,row,col
        else:
            yield start,end,row,col


def rank(roads, peaks, weights, polygon, cell_m):
    """Return the five longest continuous affected sections. Keep disconnected stretches separate."""
    leaders = []
    covered = False
    for name,points,refs in roads:
        sections = []
        for a,b in zip(points,points[1:]):
            if a == b:
                continue
            for p,q,r,c in _pieces(a,b,weights,polygon):
                covered = True
                if peaks[r,c] < 50:
                    continue
                if sections and dist(sections[-1][-1],p)<1e-8:
                    sections[-1].append(q)
                else:
                    sections.append([p,q])
        if len(sections)>1 and points[0]==points[-1] and dist(sections[-1][-1],sections[0][0])<1e-8:
            sections[0] = sections.pop()[:-1]+sections[0]
        for coords in sections:
            length = cell_m*sum(dist(p,q) for p,q in zip(coords,coords[1:]))
            if length <= 0 or (len(leaders)==5 and length<leaders[-1]['length']):
                continue
            near = []
            for end in (coords[0],coords[-1]):
                closest = min(((dist(points[i],end)*cell_m,label) for i,label in refs),default=(float('inf'),''))
                near.append(closest if closest[0] <= 350 else None)
            leaders.append(dict(name=name, coords=coords, length=length, near=near))
            leaders.sort(key=lambda item:(-item['length'],item['name'],item['coords'][0]))
            del leaders[5:]
    return covered,leaders


def analyze(run,peak,weights):
    area = run['scenario'].get('territory') or 'pilot-v1'
    if area not in ('city-v1','pilot-v1'):
        return None
    folder = DATA/area
    manifest = json.loads((folder/'manifest.json').read_text('utf8'))
    if manifest['version']!=run['territory_version'] or list(peak.shape)!=manifest['shape']:
        return None
    with gzip.open(folder/'streets.json.gz','rt',encoding='utf8') as handle:
        data = json.load(handle)
    if data['territory_version']!=manifest['version']:
        return None
    cell = manifest['cell_m']
    covered,leaders = rank(data['roads'],peak,weights,run['scenario'].get('report_polygon'),cell)
    lonlat = Transformer.from_crs(manifest['crs'],4326,always_xy=True)
    west,north = manifest['origin_west_north']
    districts = json.loads((folder/'district-history.json').read_text('utf8'))
    by_cell = {index:label for label,cells in zip(districts['labels'],districts['cells']) for index in cells}
    for item in leaders:
        coords = item['coords']
        remaining = item['length'] / (2*cell)
        for p,q in zip(coords,coords[1:]):
            step = dist(p,q)
            if remaining <= step:
                x,y = _at(p,q,remaining/step)
                item['middle'] = (x,y)
                item['district'] = by_cell.get(floor(y)*peak.shape[1]+floor(x))
                break
            remaining -= step
        item['ends'] = []
        for (x,y),crossing in zip((item['coords'][0],item['coords'][-1]),item['near']):
            lon,lat = lonlat.transform(west+x*cell,north-y*cell)
            if crossing is None:
                reference = f'{lat:.5f}, {lon:.5f}'
            elif crossing[0] < 25:
                reference = crossing[1]
            else:
                reference = f'a {round(crossing[0])} m de {crossing[1]}'
            item['ends'].append(reference)
    return covered,leaders
