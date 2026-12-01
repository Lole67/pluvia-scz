'use strict';
window.PluviaComparison = (() => {
  const byId = id => document.getElementById(id);
  const first = byId('compare-a'), second = byId('compare-b'), button = byId('compare-action');
  const message = byId('compare-status'), result = byId('compare-result');
  const deltaColors = ['#25699b', '#a0cce0', '#f4f1e9', '#eeb36e', '#aa4915'];
  let revision = 0, pending = false;

  function reset() {
    revision++;
    pending = false;
    result.hidden = true;
    button.disabled = !first.value || !second.value;
    message.textContent = first.options.length < 2 ? 'El historial todavía no tiene ejecuciones completadas.' :
      'Seleccioná dos resultados y pulsá Comparar.';
  }
  function setRuns(runs) {
    const completed = runs.filter(run => run.status === 'completed');
    const previous = [first.value, second.value];
    for (const select of [first, second]) {
      const selected = select.value;
      select.replaceChildren(new Option('Elegir ejecución', ''));
      for (const run of completed) {
        const date = new Date(run.created_at).toLocaleString('es-BO');
        const label = run.scenario_name || 'Simulación directa';
        select.add(new Option(`${label} · ${run.scenario.rain_mm} mm · ${date} · ${run.run_id.slice(0, 8)}`, run.run_id));
      }
      select.value = selected;
    }
    if (!result.hidden || pending) {
      if (previous[0] === first.value && previous[1] === second.value) return;
    }
    reset();
  }
  function number(value, signed = false) {
    if (value === 0) return '0';
    const abs = Math.abs(value);
    const digits = abs < 0.001 ? abs.toExponential(1).replace('.', ',') : abs.toLocaleString('es-BO', {maximumFractionDigits: 3});
    return (value < 0 ? '−' : signed ? '+' : '') + digits;
  }
  function deltaColor(value) {
    if (value <= -1) return deltaColors[0];
    if (value < 0) return deltaColors[1];
    if (value === 0) return deltaColors[2];
    return value < 1 ? deltaColors[3] : deltaColors[4];
  }
  function legend(title, labels, colors) {
    const line = document.createElement('p'), heading = document.createElement('strong');
    heading.textContent = title;
    line.append(heading);
    labels.forEach((label, i) => {
      const item = document.createElement('span'), swatch = document.createElement('i');
      swatch.className = 'swatch';
      swatch.style.background = colors[i];
      item.append(swatch, label);
      line.append(item);
    });
    return line;
  }

  function render(data) {
    const maps = byId('compare-maps'), info = byId('compare-cell');
    maps.replaceChildren();
    const rows = data.report_weights.length, cols = data.report_weights[0].length;
    function inspect(r, c) {
      maps.querySelectorAll('.raster-selection').forEach(el=>el.remove());
      if(rows*cols>2500)maps.querySelectorAll('svg').forEach(svg=>svg.append(node('rect',{x:c,y:r,width:1,height:1,fill:'none',stroke:'#111','stroke-width':.5,class:'raster-selection','pointer-events':'none'})));
      info.textContent = `Fila ${r + 1}, columna ${c + 1} · A ${number(data.a.maximum_mm[r][c])} mm · B ${number(data.b.maximum_mm[r][c])} mm · B − A ${number(data.delta_mm[r][c], true)} mm · Cobertura ${number(100 * data.report_weights[r][c])} %`;
      maps.querySelectorAll('.comp-selected').forEach(cell => cell.classList.remove('comp-selected'));
      maps.querySelectorAll(`[data-cell="${r}-${c}"]`).forEach(cell => cell.classList.add('comp-selected'));
    }
    const diagnostic = byId('compare-mode').value==='contrast-models';
    for (const [label, matrix, difference] of [
      [diagnostic?'A · Simulador':'A · Referencia', data.a.maximum_mm, false], [diagnostic?'B · ML':'B · Variante', data.b.maximum_mm, false], [diagnostic?'ML − simulador':'B − A · Cambio', data.delta_mm, true]
    ]) {
      const figure = document.createElement('figure'), caption = document.createElement('figcaption');
      caption.textContent = label;
      const svg = node('svg', {viewBox: `0 0 ${cols} ${rows}`, role: 'img', 'aria-label': label + ', acumulación máxima en milímetros'});
      if(rows*cols>2500){
        const canvas=document.createElement('canvas');canvas.width=cols;canvas.height=rows;
        const ctx=canvas.getContext('2d');
        matrix.forEach((row,r)=>row.forEach((value,c)=>{
          if(!data.report_weights[r][c])return;
          ctx.fillStyle=difference?deltaColor(value):P.colors[P.category(value)];ctx.fillRect(c,r,1,1);
        }));
        svg.append(node('image',{width:cols,height:rows,href:canvas.toDataURL(),style:'image-rendering:pixelated'}));
      }else matrix.forEach((row, r) => row.forEach((value, c) => {
        if (!data.report_weights[r][c]) return;
        const cell = node('rect', {x: c, y: r, width: 1, height: 1, 'data-cell': r + '-' + c,
          fill: difference ? deltaColor(value) : P.colors[P.category(value)]});
        cell.append(node('title', {}, `Fila ${r + 1}, columna ${c + 1}: ${number(value, difference)} mm`));
        svg.append(cell);
      }));
      svg.addEventListener('click', event => {
        const coordinate = event.target.getAttribute('data-cell');
        if (coordinate) inspect(...coordinate.split('-').map(Number));
        else if(rows*cols>2500){
          const pt=svg.createSVGPoint();pt.x=event.clientX;pt.y=event.clientY;
          const pos=pt.matrixTransform(svg.getScreenCTM().inverse()),r=Math.floor(pos.y),c=Math.floor(pos.x);
          if(data.report_weights[r]?.[c])inspect(r,c);
        }
      });
      figure.append(caption, svg);
      maps.append(figure);
    }
    byId('compare-legends').replaceChildren(
      legend('A y B (mm)', ['0 a <25', '25 a <50', '50 a <75', '≥75'], P.colors),
      legend('B − A (mm)', ['≤−1', 'entre −1 y 0', 'sin cambio', 'entre 0 y +1', '≥+1'], deltaColors));
    info.textContent = 'Seleccioná una celda para consultar sus tres valores. El gris de fondo queda fuera del reporte.';
    const table = byId('compare-metrics');
    table.replaceChildren();
    for (const [label, a, b, delta] of [
      ['Promedio de los máximos por celda (mm)', data.a.mean_mm, data.b.mean_mm, data.mean_delta_mm],
      ['Superficie que alcanzó 50 mm o más (ha)', data.a.area_ge50_ha, data.b.area_ge50_ha, data.area_ge50_delta_ha]
    ]) {
      const row = table.insertRow(), heading = document.createElement('th');
      heading.scope = 'row'; heading.textContent = label; row.append(heading);
      for (const value of [number(a), number(b), number(delta, true)]) row.insertCell().textContent = value;
    }
    message.textContent = `Reporte común de ${number(data.report_ha)} ha · Malla de ${number(data.cell_m)} m · ${data.motor === 'ml' ? 'ML' : 'Simulador'} ${data.engine_version}. Un cambio positivo indica mayor acumulación máxima en B.`;
    if(diagnostic)message.textContent=`Diagnóstico con las mismas entradas · A: ${data.a.engine_version} · B: ${data.b.engine_version}. Un valor positivo indica que el ML estimó más acumulación que el simulador.`;
    result.hidden = false;
  }
  byId('compare-mode').addEventListener('change',reset);
  first.addEventListener('change', reset);
  second.addEventListener('change', reset);
  button.addEventListener('click', async () => {
    if (!first.value || !second.value || pending) return;
    const request = ++revision;
    pending = true;
    button.disabled = true;
    result.hidden = true;
    message.textContent = 'Comprobando las ejecuciones guardadas…';
    try {
      const values = await api('/api/runs/'+byId('compare-mode').value+'?' + new URLSearchParams({a: first.value, b: second.value}));
      if (request === revision) render(values);
    } catch (error) {
      if (request === revision) message.textContent = error.message + ' Elegí otra ejecución o volvé a simular con parámetros compatibles.';
    } finally {
      if (request === revision) { pending = false; button.disabled = false; }
    }
  });
  return {setRuns};
})();
