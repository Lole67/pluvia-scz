"""PDF de una ejecución guardada. El mapa y las superficies usan el mismo reporte."""
from io import BytesIO

import numpy as np
from PIL import Image
from reportlab.lib.colors import HexColor
from reportlab.lib.pagesizes import A4
from reportlab.lib.utils import ImageReader, simpleSplit
from reportlab.pdfgen import canvas

from flood.street_page import draw as draw_street_page

COLORS = ['#d3ebee','#81c6ce','#338fa9','#303e80']
NAMES = ['Baja', 'Media', 'Alta', 'Muy alta']


def fmt(n):
    return f'{n:,.3f}'.rstrip('0').rstrip('.').replace(',', '_').replace('.', ',').replace('_', '.')


def render(run, name):
    peak = np.asarray(run['maximum_mm'], dtype=float)
    weights = np.asarray(run['report_weights'], dtype=float)
    if weights.shape != peak.shape or not np.isfinite(weights).all() or not weights.sum():
        raise ValueError('Área de reporte incompleta.')
    summary, scenario = run['summary'], run['scenario']
    area = summary['report_km2'] * 100
    totals = [summary['category_area_km2'][k]*100 for k in ['baja','media','alta','muy_alta']]
    buf = BytesIO()
    c = canvas.Canvas(buf, pagesize=A4, pageCompression=1)
    c.setTitle('Pluvia SCZ · Informe de ejecución ' + run['run_id'])
    draw_street_page(c,run,peak,weights,name)
    def line(x,y,text,size=10,bold=False,color='#183541'):
        c.setFillColor(HexColor(color)); c.setFont('Helvetica-Bold' if bold else 'Helvetica',size)
        c.drawString(x,y,str(text))
    line(42,797,'PLUVIA SCZ   /   INFORME DE EJECUCIÓN',10,True,'#257785')
    for i,part in enumerate(simpleSplit(name or 'Simulación directa','Helvetica-Bold',17,504)[:3]):
        line(42,771-19*i,part,17,True)
    line(42,711,run['run_id']+'   |   '+run['created_at'][:19].replace('T',' ')+' UTC',9)
    city = scenario.get('territory') == 'city-v1'
    line(42,688,'Santa Cruz y río Piraí' if city else 'Piloto histórico de Santa Cruz',13,True)
    motor = 'ML' if run['motor']=='ml' else 'Simulador'
    line(42,669,f"Motor: {motor} · {run['engine_version']}   |   Malla: 250 m",9)
    line(42,654,f"Territorio: {run['territory_version']}   |   Índice: {run['index_version']}",8)
    line(42,627,f"Lluvia {fmt(scenario['rain_mm'])} mm en {fmt(scenario['duration_h'])} h   ·   Saturación {fmt(scenario['saturation'])}   ·   Drenaje general {fmt(scenario['drainage_mmh'])} mm/h")
    profile = scenario.get('rain_profile')
    pattern = 'Uniforme' if profile is None else ' / '.join(fmt(v) for v in profile)+' %'
    for i,part in enumerate(simpleSplit('Distribución temporal: '+pattern,'Helvetica',9,505)):
        line(42,610-i*11,part,9)
    local = scenario.get('local_mmh')
    line(42,550,'Intervención: '+('sin intervención local' if local is None else fmt(local)+' mm/h en el polígono marcado'),9)
    line(42,522,'Acumulación máxima por celda',15,True)
    selected_rows, selected_cols = np.where(weights > 0)
    r0, r1 = selected_rows.min(), selected_rows.max()+1
    c0, c1 = selected_cols.min(), selected_cols.max()+1
    rows, cols = r1-r0, c1-c0
    palette = np.array([tuple(bytes.fromhex(color[1:])) for color in COLORS], dtype=np.uint8)
    img = palette[np.digitize(peak,[25,50,75])]
    img[weights<=0] = [235,238,238]
    unit=min(302/cols,270/rows); w,h=unit*cols,unit*rows
    x0,y0=42,508-h
    c.drawImage(ImageReader(Image.fromarray(img[r0:r1,c0:c1])),x0,y0,w,h,mask='auto')
    c.saveState()
    clip = c.beginPath()
    clip.rect(x0,y0,w,h)
    c.clipPath(clip,stroke=0,fill=0)
    for key,color in [('report_polygon','#142f39'),('drain_polygon','#d15522')]:
        coords=scenario.get(key)
        if coords:
            path=c.beginPath()
            for i,(x,y) in enumerate(coords):
                (path.moveTo if i==0 else path.lineTo)(x0+(x-c0)*unit,y0+h-(y-r0)*unit)
            path.close();c.setStrokeColor(HexColor(color));c.setLineWidth(1.2);c.drawPath(path)
    c.restoreState()
    line(360,490,'Superficie del reporte',9);line(360,469,fmt(area)+' ha',18,True)
    line(360,435,'Superficie con al menos 50 mm',9);line(360,413,fmt(sum(totals[2:]))+' ha',18,True)
    line(360,377,'Mayor acumulación del reporte',9);line(360,355,fmt(summary['max_mm'])+' mm',18,True)
    line(360,318,'Índice medio ponderado',9);line(360,298,fmt(summary['mean_index'])+' / 100',15,True)
    line(42,220,'Gris: fuera del reporte. Contornos dibujados: reporte oscuro, drenaje naranja.',9)
    line(42,196,'Categoría',10,True);line(180,196,'Acumulación',10,True);line(330,196,'Superficie',10,True);line(440,196,'% del reporte',10,True)
    for i,(label,span,ha) in enumerate(zip(NAMES,['0 a <25 mm','25 a <50 mm','50 a <75 mm','75 mm o más'],totals)):
        y=176-i*17
        c.setFillColor(HexColor(COLORS[i]));c.rect(42,y,9,9,stroke=0,fill=1)
        line(58,y,label);line(180,y,span);line(330,y,fmt(ha)+' ha');line(440,y,fmt(100*ha/area)+' %')
    line(42,82,'Las superficies ponderan la fracción de cada celda. Los máximos pueden ocurrir en momentos distintos.',9)
    line(42,65,'Resultado experimental de lluvia local. La crecida y el desborde del río requieren un modelo fluvial.',9)
    line(42,43,'Relieve: FABDEM v1.2 · Neal et al., Universidad de Bristol (CC BY-NC-SA 4.0).',8)
    c.showPage();c.save()
    return buf.getvalue()
