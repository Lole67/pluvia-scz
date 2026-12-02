"use strict";
const el = id => document.getElementById(id);
const call = (path, options) => PluviaSession.request(path, options);
const post = (path, data) => call(path, {method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify(data)});
const territory = () => el('territory').value;
const percent = new Intl.NumberFormat('es-BO', {style:'percent',maximumFractionDigits:1});
let generation = 0;

function node(tag, text) {
  const item = document.createElement(tag);
  item.textContent = text;
  return item;
}

async function refresh() {
  const revision = ++generation;
  el('zones').replaceChildren();
  el('status').textContent = 'Consultando simulaciones…';
  try {
    const data = await call('/api/analysis/zones?districts=true&territory=' + territory());
    if (revision !== generation) return;
    el('status').textContent = data.total + ' escenarios distintos · ' + data.reference +
      ' del catálogo sintético' + (data.saved ? ' + ' + data.saved + ' del historial guardado' : '');
    for (const zone of data.zones) {
      const fraction = data.total ? zone.affected / data.total : 0;
      const item = document.createElement('li');
      const track = document.createElement('span');
      track.className = 'track';
      track.setAttribute('aria-hidden', 'true');
      const bar = document.createElement('span');
      bar.style.width = (fraction * 100) + '%';
      track.append(bar);
      item.append(node('strong', zone.name), track,
        node('span', percent.format(fraction) + ' · ' + zone.affected + '/' + data.total));
      el('zones').append(item);
    }
  } catch (error) {
    if (revision === generation) el('status').textContent = error.message;
  }
}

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

(async () => {
  try {
    const user = await PluviaSession.requireUser();
    el('admin').hidden = user.role !== 'admin';
    const reload = () => {
      refresh();
      if (!el('admin').hidden) versions().catch(error => { el('notice').textContent = error.message; });
    };
    el('territory').addEventListener('change', reload);
    reload();
  } catch (error) { el('status').textContent = error.message; }
})();
