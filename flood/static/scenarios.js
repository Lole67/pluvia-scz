'use strict';
const scenarioFields = {
  rain_mm: 'lluvia (mm)', duration_h: 'duración (h)', saturation: 'saturación',
  drainage_mmh: 'drenaje general (mm/h)', local_mmh: 'drenaje local (mm/h)',
  rain_profile: 'perfil de lluvia', report_polygon: 'área de reporte',
  drain_polygon: 'polígono de drenaje', prefer_ml: 'preferencia de ML'
};
function describeOrigin(saved) {
  const origin = $('scenario-origin');
  origin.hidden = !saved?.source_scenario_id;
  if (origin.hidden) return;
  const source = PluviaScenarios.items.find(item => item.id === saved.source_scenario_id);
  const changes = Object.entries(saved.parameter_changes).map(([key, change]) => {
    const label = scenarioFields[key] || key;
    if (typeof change.from === 'number' && typeof change.to === 'number')
      return label + ': ' + change.from.toLocaleString('es-BO') + ' → ' + change.to.toLocaleString('es-BO');
    return label;
  });
  origin.textContent = 'Copia de ' + (source?.name || saved.source_scenario_id) + '. ' +
    (changes.length ? 'Cambios: ' + changes.join(', ') + '.' : 'Parámetros idénticos.');
}
window.PluviaScenarios = {
  items: [],
  loadedId: null,
  copying: false,
  updateControls() {
    const selected = $('saved-scenarios').value;
    $('load-scenario').disabled = busy || !selected;
    $('duplicate-scenario').disabled = busy || !selected || selected !== this.loadedId || this.copying;
    $('save-scenario').disabled = busy || Boolean(selected && selected !== this.loadedId);
    $('save-scenario').textContent = this.loadedId ? 'Guardar copia' : 'Guardar escenario';
  },
  resetSelection() {
    this.loadedId = null;
    this.copying = false;
    describeOrigin(null);
    $('saved-scenarios').value = '';
    $('scenario-name').value = '';
    this.updateControls();
  },
  async refresh() {
    const chosen = $('saved-scenarios').value;
    this.items = await api('/api/scenarios?territory='+coverageId);
    $('saved-scenarios').replaceChildren(new Option('Nuevo escenario',''));
    this.items.forEach(s => $('saved-scenarios').add(new Option(s.name,s.id)));
    $('saved-scenarios').value = chosen;
    this.updateControls();
  },
  executionUrl(parameters) {
    const saved = this.items.find(s=>s.id === this.loadedId);
    return !this.copying && saved && P.sameScenario(saved.parameters,parameters) ? `/api/scenarios/${saved.id}/simulate` : '/api/simulate';
  }
};
$('saved-scenarios').addEventListener('change', () => {
  if (!$('saved-scenarios').value) PluviaScenarios.resetSelection();
  else PluviaScenarios.updateControls();
});
$('load-scenario').addEventListener('click', () => {
  const saved = PluviaScenarios.items.find(item => item.id === $('saved-scenarios').value);
  if (busy || !saved) return;
  putConfig(saved.parameters);
  PluviaScenarios.loadedId = saved.id;
  PluviaScenarios.copying = false;
  describeOrigin(saved);
  $('scenario-name').value = saved.name;
  PluviaScenarios.updateControls();
  status('Configuración cargada. Pulsa «Simular» para calcular.');
});
$('duplicate-scenario').addEventListener('click', () => {
  const source = PluviaScenarios.items.find(item => item.id === PluviaScenarios.loadedId);
  if (busy || !source || source.id !== $('saved-scenarios').value) return;
  PluviaScenarios.copying = true;
  $('scenario-name').value = ('Copia de ' + source.name).slice(0, 100);
  $('scenario-origin').textContent = 'Origen: ' + source.name;
  $('scenario-origin').hidden = false;
  PluviaScenarios.updateControls();
  $('scenario-name').focus();
  status('Copia en preparación. Ajusta sus parámetros y pulsa «Guardar copia».');
});
$('save-scenario').addEventListener('click', async () => {
  if (busy || !$('scenario').reportValidity()) return;
  const name = $('scenario-name').value.trim();
  if (!name) { status('Escribe un nombre para el escenario.',true); $('scenario-name').focus(); return; }
  const sourceId = PluviaScenarios.loadedId;
  const selected = $('saved-scenarios').value;
  if (selected && selected !== sourceId) return;
  const parameters = config();
  const source = PluviaScenarios.items.find(item => item.id === sourceId);
  if (!PluviaScenarios.copying && source?.name === name && P.sameScenario(source.parameters, parameters)) {
    status('Escenario ya guardado. Para crear una copia idéntica, pulsa «Duplicar como nuevo».');
    return;
  }
  lock(true);
  try {
    const saved = await api('/api/scenarios', {
      method:'POST', headers:{'Content-Type':'application/json'},
      body:JSON.stringify({name, parameters, source_scenario_id:sourceId})
    });
    PluviaScenarios.items.unshift(saved);
    const picker = $('saved-scenarios');
    picker.add(new Option(saved.name, saved.id), 1);
    picker.value = saved.id;
    PluviaScenarios.loadedId = saved.id;
    PluviaScenarios.copying = false;
    describeOrigin(saved);
    status(sourceId ? 'Copia guardada. Puedes simularla o volver a cargar el original.' : 'Escenario guardado.');
  } catch(error) { status(error.message,true); } finally { lock(false); }
});
PluviaScenarios.refresh().catch(error=>status(error.message,true));
