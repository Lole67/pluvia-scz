"""First page of a saved-run report: map and ranked, locatable street sections."""
from math import dist, floor, ceil
import numpy as np
from PIL import Image
from reportlab.lib.colors import HexColor
from reportlab.lib.utils import ImageReader, simpleSplit

from flood.street_report import analyze

INK = '#183541'
COLORS = ['#9c2e1f','#155b83','#703fa0','#166652','#9a5212']


def draw(c,run,peak,weights,name):
    result = analyze(run,peak,weights)
    covered,leaders = result or (False,[])
    def label(x,y,text,size=10,bold=False,color=INK):
        c.setFont('Helvetica-Bold' if bold else 'Helvetica',size)
        c.setFillColor(HexColor(color))
        c.drawString(x,y,text)
    label(42,800,'PLUVIA SCZ   /   RESULTADO VIAL',10,True,'#236b76')
    label(42,770,'Calles y avenidas potencialmente afectadas',20,True)
    label(42,747,simpleSplit(name or 'Simulación directa','Helvetica',11,500)[0],11)
    label(42,729,f"{run['run_id']}   |   {run['created_at'][:10]}   |   "+('ML' if run['motor']=='ml' else 'Simulador físico'),9)
    label(42,703,'Tramos continuos ordenados por metros dentro de celdas con acumulación máxima de 50 mm o más.',9)
    rr,cc = np.where(weights>0)
    left,right,top,bottom = cc.min(),cc.max()+1,rr.min(),rr.max()+1
    if leaders:
        # The full report area is shown on the hydrological summary page.
        vertices = [p for item in leaders for p in item['coords']]
        xs,ys = zip(*vertices)
        left,right = max(left,floor(min(xs))-3), min(right,ceil(max(xs))+3)
        top,bottom = max(top,floor(min(ys))-3), min(bottom,ceil(max(ys))+3)
    scale = min(500/(right-left),242/(bottom-top))
    w,h = (right-left)*scale,(bottom-top)*scale
    x0,y0 = (595-w)/2,441+(242-h)/2
    def xy(pt):
        return x0+(pt[0]-left)*scale,y0+h-(pt[1]-top)*scale
    rgb = np.full((*peak.shape,3), [242,246,244],dtype=np.uint8)
    rgb[peak>=50]=[152,200,209]
    rgb[weights<=0]=[224,226,227]
    c.drawImage(ImageReader(Image.fromarray(rgb[top:bottom,left:right])),x0,y0,w,h)
    def path(coords,color,width,closed=False):
        p = c.beginPath()
        p.moveTo(*xy(coords[0]))
        for pt in coords[1:]:
            p.lineTo(*xy(pt))
        if closed:
            p.close()
        c.setStrokeColor(HexColor(color));c.setLineWidth(width);c.drawPath(p)
    c.saveState()
    clip = c.beginPath()
    clip.rect(x0,y0,w,h)
    c.clipPath(clip,stroke=0,fill=0)
    if run['scenario'].get('report_polygon'):
        path(run['scenario']['report_polygon'],'#5a6b71',.6,True)
    for i,item in enumerate(leaders):
        points=item['coords']
        path(points,'#ffffff',3.4)
        path(points,COLORS[i],1.8)
    c.restoreState()
    placed = []
    for i,item in enumerate(leaders):
        mid=xy(item['middle'])
        options=[(mid[0]+dx,mid[1]+dy) for dx,dy in ((0,0),(12,10),(-12,10),(13,-12),(-13,-12),(0,25),(0,-26))]
        marker=next((p for p in options if all(dist(p,other)>15 for other in placed)),options[-1])
        placed.append(marker)
        c.setStrokeColor(HexColor(COLORS[i]));c.line(*mid,*marker)
        c.setFillColor(HexColor(COLORS[i]));c.circle(*marker,7,fill=1,stroke=0)
        label(marker[0]-2.7,marker[1]-3.2,str(i+1),9,True,'#ffffff')
    label(42,418,'Vista de detalle. Norte arriba. Celeste: celdas con 50 mm o más. Gris: sin reporte. Los números identifican los tramos.',9)
    label(42,389,'Tramo y referencia de sus extremos',12,True)
    label(487,389,'Longitud',11,True)
    for i,item in enumerate(leaders):
        y = 363-i*44
        label(42,y,str(i+1),11,True,COLORS[i])
        title = item['name'] + ('   ·   '+item['district'] if item.get('district') else '')
        label(62,y,simpleSplit(title,'Helvetica-Bold',11,414)[0],11,True)
        for j,line in enumerate(simpleSplit('Desde '+item['ends'][0]+' hasta '+item['ends'][1],'Helvetica',9,415)[:2]):
            label(62,y-13-j*10,line,9)
        meters=item['length']
        label(488,y,(str(round(meters))+' m') if meters>=1 else '<1 m',10,True)
    if not leaders:
        message = ('La versión de esta malla carece de una capa vial compatible.' if result is None else
                   'Las vías cartografiadas dentro del reporte quedan por debajo de 50 mm.' if covered else
                   'El área elegida carece de tramos con nombre en la cartografía disponible.')
        label(42,356,message,10)
    label(42,124,'Cómo leer el resultado',10,True)
    for j,line in enumerate(simpleSplit(
        'Cada tramo recorre celdas de 250 m. El distrito corresponde al punto medio. Calzadas separadas pueden compartir nombre. La longitud se mide sobre el trazado de la vía y se recorta al área '
        'seleccionada. Los máximos pueden ocurrir en momentos distintos. La transitabilidad requiere verificación '
        'en campo. El inventario cubre vías principales y una selección de calles locales en el área central.',
        'Helvetica',9,505)):
        label(42,108-12*j,line,9)
    label(42,46,'Cartografía vial: © colaboradores de OpenStreetMap · ODbL 1.0 · openstreetmap.org/copyright',8)
    c.showPage()
