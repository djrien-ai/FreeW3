import { $, id, info, fail, send, sizeText } from './fw3.js';
try {
  const { name, size } = await info();
  document.title = $('naam').textContent = name;
  const zip = /\.(zip|nupkg|vsix|apk|epub)$/i.test(name), other = zip ? null : await import('./archief.js');
  let files;
  if (zip) { const answer = await fetch(`/inhoud/${id}`); if (!answer.ok) throw new Error('This archive cannot be read.'); files = await answer.json(); }
  else { $('aantal').textContent = 'Reading…'; files = await other.list(name, size); }
  let busy = false;
  const take = async (f, button) => {
    if (zip) { send({ pdf: 'zip', nummer: f.nummer }); return; }
    if (busy) return; busy = button.disabled = true; button.textContent = 'Busy…';
    try { await other.open(f); } catch (error) { alert(error.message); } finally { busy = button.disabled = false; button.textContent = 'Open'; }
  };
  const show = () => {
    const word = $('filter').value.toLowerCase(), found = files.filter(f => f.naam.toLowerCase().includes(word));
    $('aantal').textContent = `${found.length} of ${files.length} files`;
    $('lijst').replaceChildren(...found.slice(0, 3000).map(f => {
      const row = document.createElement('tr'), cells = [f.naam, f.grootte === null ? '' : sizeText(f.grootte), ''].map(t => { const c = document.createElement('td'); c.textContent = t; return c; });
      const open = document.createElement('button'); open.textContent = 'Open'; open.setAttribute('aria-label', `Open ${f.naam}`); open.onclick = () => take(f, open);
      cells[2].append(open); row.append(...cells); return row;
    }));
  };
  $('filter').oninput = show; show(); window.klaar = true;
} catch (error) { $('aantal').textContent = ''; fail(error); }
