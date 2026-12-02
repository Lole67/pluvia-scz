import numpy as np
import pytest

from flood.street_report import rank


def test_measured_length_uses_polygon_intersection_and_keeps_dry_gaps():
    roads = [('Avenida de prueba', [(-1,.5),(5,.5)], [])]
    peaks = np.array([[50., 5., 80., 70.]])
    polygon = [[.75,0],[3.5,0],[3.5,1],[.75,1]]
    weights = np.array([[.25,1,1,.5]])
    covered, sections = rank(roads,peaks,weights,polygon,250)
    assert covered
    assert [s['length'] for s in sections] == pytest.approx([375,62.5])
    assert sections[0]['coords'][0] == (2,.5)
    assert sections[0]['coords'][-1] == (3.5,.5)


def test_empty_inventory_dry_and_oblique_partial_cell():
    polygon = [[0,0],[1,0],[0,1]]
    weights = np.array([[.5]])
    peak = np.array([[100.]])
    assert rank([('Fuera',[(.7,.9),(.9,.9)],[])],peak,weights,polygon,250) == (False,[])
    road = [('Calle',[(0,.25),(1,.25)],[(0,'Cruce')])]
    assert rank(road,peak*0,weights,polygon,250) == (True,[])
    _,(section,) = rank(road,peak,weights,polygon,250)
    assert section['length'] == pytest.approx(187.5)
    assert section['near'][0] == (0, 'Cruce')
