'use strict';
const coverageId = new URLSearchParams(location.search).get('territory') === 'pilot-v1' ? 'pilot-v1' : 'city-v1';
const cityView = coverageId === 'city-v1';
const coverColors = {10:'#719b72',20:'#b5b584',30:'#bccd88',40:'#ddc285',50:'#b67f70',60:'#e3d7b9',80:'#448cb6',90:'#80b8aa'};
const coverCode = p => Number(Object.entries(p.land_cover_pct).sort((a,b)=>b[1]-a[1])[0]?.[0] || 0);
function gridStep() { return 528 / Math.max(...territory.manifest.shape); }
function reportCorners() { return territory.manifest.report_bounds_grid || [4,4,20,20]; }
function paintCityGrid() {
  const svg = $('map'), image = $('city-raster');
  if (!image) return;
  const [rows, cols] = territory.manifest.shape, size = 5;
  const canvas = document.createElement('canvas');
  canvas.width = cols*size; canvas.height = rows*size;
  const ctx = canvas.getContext('2d');
  for (const f of territory.geojson.features) {
    const p = f.properties;
    ctx.fillStyle = color(p);
    ctx.globalAlpha = overlayOpacity()*((current?.report_weights?.[p.row]?.[p.col]??p.report)?1:.28);
    ctx.fillRect(p.col*size,p.row*size,size,size);
  }
  ctx.globalAlpha = .22;
  if ($('grid-lines').checked) {
    ctx.beginPath(); ctx.strokeStyle = '#59646c'; ctx.lineWidth=.35;
    for(let x=0;x<=canvas.width;x+=size){ctx.moveTo(x,0);ctx.lineTo(x,canvas.height);}
    for(let y=0;y<=canvas.height;y+=size){ctx.moveTo(0,y);ctx.lineTo(canvas.width,y);}
    ctx.stroke();
  }
  if (selected) {
    ctx.globalAlpha=1; ctx.strokeStyle='#111'; ctx.lineWidth=2;
    ctx.strokeRect(selected.col*size,selected.row*size,size,size);
  }
  image.setAttribute('href',canvas.toDataURL());
}
function urbanReference(svg) {
  const landmark = territory.manifest.landmarks[0];
  const bounds = territory.geojson.features;
  // Find the actual projected grid cell containing the bridge coordinates.
  const cell = bounds.find(f => {
    const ring=f.geometry.coordinates[0];
    return landmark.lon>=Math.min(ring[0][0],ring[3][0]) && landmark.lon<=Math.max(ring[1][0],ring[2][0]) &&
      landmark.lat<=Math.max(ring[0][1],ring[1][1]) && landmark.lat>=Math.min(ring[2][1],ring[3][1]);
  });
  if (!cell) return;
  const x=70+(cell.properties.col+.5)*gridStep(), y=42+(cell.properties.row+.5)*gridStep();
  const label=node('text',{x:x+5,y:y-5,'font-size':11,'paint-order':'stroke',stroke:'white','stroke-width':3,fill:'#173442','pointer-events':'none'},'Puente Foianini · Piraí');
  svg.append(node('circle',{cx:x,cy:y,r:3,fill:'#123f5b',stroke:'white','pointer-events':'none'}),label);
}
