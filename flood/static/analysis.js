'use strict';
const el=id=>document.getElementById(id);
const call=(path,options)=>PluviaSession.request(path,options);
const post=(path,data)=>call(path,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
const territory=()=>el('filters').elements.territory.value;
let snapshot, query, user, generation=0, selection=0;
function node(tag,text){const n=document.createElement(tag);n.textContent=text;return n;}
function sectorList(d){
  const seen=new Uint8Array(d.count.length),groups=[];
  function level(i){return d.count[i]<d.min_samples?0:d.hits[i]*2>=d.count[i]?1:-1;}
  for(let start=0;start<seen.length;start++){
    const type=level(start);
    if(seen[start]||!type)continue;
    const cells=[start];seen[start]=1;
    for(let n=0;n<cells.length;n++){
      const i=cells[n],r=Math.floor(i/d.cols),c=i%d.cols;
      for(const [rr,cc] of [[r-1,c],[r+1,c],[r,c-1],[r,c+1]]){
        const j=rr*d.cols+cc;
        if(rr>=0&&rr<d.rows&&cc>=0&&cc<d.cols&&!seen[j]&&level(j)===type){seen[j]=1;cells.push(j);}
      }
    }
    const hits=cells.reduce((n,i)=>n+d.hits[i],0), samples=cells.reduce((n,i)=>n+d.count[i],0);
    groups.push({start,type,size:cells.length,frequency:hits/samples});
  }
  return groups.sort((a,b)=>b.size-a.size);
}
async function inspect(i){
  const d=snapshot,rev=++selection,r=Math.floor(i/d.cols),c=i%d.cols;
  el('row').value=r+1;el('col').value=c+1;
  el('detail').textContent=d.count[i]?`Fila ${r+1}, columna ${c+1}: ${d.hits[i]} de ${d.count[i]} escenarios alcanzaron 50 mm. Máximo medio ${d.mean_mm[i]} mm. Índice medio ${d.mean_index[i]}/100.`:'Sin escenarios con cobertura.';
  el('detail').textContent+=' Centro ('+d.crs+'): '+(d.origin[0]+(c+.5)*d.cell_m)+' E, '+(d.origin[1]-(r+.5)*d.cell_m)+' N.';
  el('evidence').replaceChildren();
  if(!d.count[i])return;
  try{
    const result=await call('/api/analysis?'+query+'&row='+r+'&col='+c);
    if(rev!==selection||d!==snapshot)return;
    for(const s of result.scenarios)el('evidence').append(node('li',s.run_id+' · '+s.maximum_mm.toFixed(2)+' mm'));
  }catch(e){if(rev===selection)el('detail').textContent=e.message;}
}
async function refresh(){
 const revision=++generation;selection++;snapshot=null;el('output').hidden=true;el('status').textContent='Consultando ejecuciones guardadas…';
 const q=new URLSearchParams(new FormData(el('filters')));
 try{
  q.set('grid','true');
  const d=await call('/api/analysis?'+q);
  if(revision!==generation)return;
  snapshot=d;query=q;el('status').textContent=`${d.configs} configuraciones distintas · ${d.runs} ejecuciones · ${d.skipped} resultados incompletos omitidos. Versiones: ${d.versions.join(', ')||'—'}.`;
  if(!d.configs)return;
  el('output').hidden=false;el('detail').textContent='Seleccioná una celda para ver sus ejecuciones.';el('evidence').replaceChildren();
  const canvas=el('grid');canvas.width=d.cols;canvas.height=d.rows;
  const ctx=canvas.getContext('2d');let best=-1;
  d.count.forEach((n,i)=>{
    const f=n?d.hits[i]/n:0;
    ctx.fillStyle=n<d.min_samples?'#bbbfc1':`hsl(197 58% ${94-70*f}%)`;
    ctx.fillRect(i%d.cols,Math.floor(i/d.cols),1,1);
    if(n>=d.min_samples&&(best<0||d.mean_index[i]>d.mean_index[best]))best=i;
  });
  el('bridge').hidden=d.territory!=='city-v1';
  if(!el('bridge').hidden){
    // Celda del puente Foianini en la malla city-v1, proyectada en EPSG:32720.
    ctx.strokeStyle='#c33332';ctx.lineWidth=.6;ctx.strokeRect(49,69,3,3);
    el('bridge').onclick=()=>inspect(70*d.cols+50);
  }
  el('highest').textContent=best<0?'Sin soporte suficiente.':`Fila ${Math.floor(best/d.cols)+1}, columna ${best%d.cols+1}: ${d.mean_index[best]}/100 en ${d.count[best]} escenarios.`;
  el('crossings').replaceChildren(node('span',d.first_crossings.length+' celdas alcanzaron 50 mm por primera vez en su ejecución más reciente con cobertura. '));
  if(d.first_crossings.length){const b=node('button','Consultar primera celda');b.onclick=()=>inspect(d.first_crossings[0]);el('crossings').append(b);}
  el('zones').replaceChildren();const groups=sectorList(d);
  for(const type of [1,-1]){
   el('zones').append(node('p',type===1?'Mayor frecuencia (≥50 %)':'Menor frecuencia (<50 %)'));
   const top=groups.filter(g=>g.type===type).slice(0,3);
   if(!top.length)el('zones').append(node('span','Sin sectores con este criterio.'));
   for(const g of top){const b=node('button',g.size+' celdas · '+Math.round(100*g.frequency)+' % · fila '+(Math.floor(g.start/d.cols)+1)+', col. '+(g.start%d.cols+1));b.onclick=()=>inspect(g.start);el('zones').append(b);}
  }
  el('row').max=d.rows;el('col').max=d.cols;
 }catch(e){if(revision===generation)el('status').textContent=e.message;}
}
el('grid').onclick=e=>{const b=e.target.getBoundingClientRect(),d=snapshot;if(d)inspect(Math.floor((e.clientY-b.top)/b.height*d.rows)*d.cols+Math.floor((e.clientX-b.left)/b.width*d.cols));};
el('inspect').onsubmit=e=>{e.preventDefault();inspect((el('row').value-1)*snapshot.cols+Number(el('col').value)-1);};
el('filters').onsubmit=e=>{e.preventDefault();refresh();};
async function versions(){
 const t=territory(),d=await call('/api/admin/research?territory='+t);if(t!==territory())return;
 el('batch').replaceChildren(new Option('Solo catálogo sintético',''));d.batches.forEach(v=>el('batch').add(new Option(v,v)));
 el('versions').replaceChildren(node('p','Versión activa: '+d.active_version));
 for(const v of d.versions){
  el('versions').append(node('p',v.dataset_version+' · '+v.scenarios+' escenarios · MAE de prueba '+v.metrics.test.tree.mae_mm.toFixed(2)+' mm · '+v.observation_counts.used_for_training+' observaciones usadas'));
  if(v.eligible&&v.dataset_version!==d.active_version){
   const b=node('button','Activar '+v.model_version);b.onclick=()=>action(b,async()=>{await post('/api/admin/research/versions/'+v.dataset_version+'/activate?territory='+t,{});return 'Modelo activado.';});el('versions').append(b);
  }
 }
}
async function action(b,fn){b.disabled=true;el('notice').textContent='Procesando…';try{el('notice').textContent=await fn();await versions();}catch(e){el('notice').textContent=e.message;}finally{b.disabled=false;}}
el('upload').onsubmit=e=>{e.preventDefault();action(e.submitter,async()=>{
 const batch=JSON.parse(await el('file').files[0].text());if(batch.territory!==territory())throw Error('El territorio del archivo debe coincidir con la selección.');
 const r=await post('/api/admin/research/observations',batch);return r.count+' observaciones importadas · '+r.batch_id;
});};
el('training').onsubmit=e=>{e.preventDefault();action(e.submitter,async()=>{
 const r=await post('/api/admin/research/train',{territory:territory(),seed:Number(el('seed').value),batch_id:el('batch').value||null});return 'Versión evaluada: '+r.model_version;
});};
el('filters').elements.territory.onchange=()=>{if(user?.role==='admin')versions().catch(e=>el('notice').textContent=e.message);refresh();};
(async()=>{try{user=await PluviaSession.requireUser();if(user.role==='admin'){el('admin').hidden=false;await versions();}await refresh();}catch(e){el('status').textContent=e.message;}})();
