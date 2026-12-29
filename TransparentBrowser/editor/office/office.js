// Office-bestanden bewerken in dit tabblad, met ZetaOffice (LibreOffice in WebAssembly). Het document staat alleen in het geheugen.
'use strict';
var Module = {
  canvas: document.getElementById('qtcanvas'),
  uno_scripts: ['/office/zeta.js', '/office/draad.js'],
  locateFile: path => '/office/' + path
};
(async () => {
  const { $, source, info, save, changed, fail, send } = await import('/editor/fw3.js');
  let port = null, busy = false, seen = false;
  // LibreOffice zet zijn eigen vlagje soms terug terwijl je al typte, als het na het openen de opmaak afwerkt. Daarom onthouden we het zelf tot het bewaard is.
  let touched = false, dirty = false;
  const canvas = Module.canvas, say = text => { if ($('stand').textContent !== text) $('stand').textContent = text; }; // Niet telkens herschrijven: dan slaat een schermlezer haar over.
  const stop = error => { $('laden').hidden = true; changed(false); fail(error); };
  try {
    const { name } = await info();
    document.title = $('naam').textContent = $('naam').title = name;
    if (!crossOriginIsolated) throw new Error('This page cannot use the memory that ZetaOffice needs.');
    const kind = (name.match(/\.([a-z0-9]+)$/i)?.[1] ?? 'odt').toLowerCase(), path = `/tmp/fw3/document.${kind}`;
    const data = new Uint8Array(await (await fetch(source)).arrayBuffer());
    // Zelf eerst: anders vangt ZetaOffice de toetsen en bewaart het alleen in het geheugen.
    addEventListener('keydown', e => { if ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 's') { e.preventDefault(); e.stopImmediatePropagation(); if (!e.repeat) store(); } }, true);
    canvas.addEventListener('contextmenu', e => e.preventDefault());
    canvas.addEventListener('wheel', e => e.preventDefault(), { passive: false });
    canvas.addEventListener('keydown', e => e.preventDefault());

    const ask = (cmd, more = {}) => port.postMessage({ cmd, ...more });
    for (const kind of ['keydown', 'pointerdown', 'paste', 'drop']) addEventListener(kind, () => { if (!seen) return; touched = true; setTimeout(() => { if (!busy) ask('stand'); }, 100); }, true);
    const store = () => { if (seen && !busy) { busy = true; say('Saving…'); ask('bewaar'); } };
    $('bewaar').onclick = () => { store(); canvas.focus(); };
    $('pdf').onclick = () => { if (seen && !busy) { busy = true; say('Making a pdf…'); ask('pdf'); } };
    const ready = on => { $('bewaar').disabled = $('pdf').disabled = !on; };

    const script = document.createElement('script');
    script.src = '/office/soffice.js';
    script.onerror = () => stop(new Error('ZetaOffice could not start. Remove it in Components and add it again.'));
    script.onload = async () => {
      port = await Module.uno_main;
      port.onmessage = async ({ data: m }) => {
        switch (m.cmd) {
          case 'klaar':
            $('uitleg').textContent = 'Opening the document…';
            try { FS.mkdir('/tmp/fw3'); } catch { }
            FS.writeFile(path, data);
            ask('open', { path });
            break;
          case 'open':
            dispatchEvent(new Event('resize')); // Laat het venster van ZetaOffice de hele ruimte vullen.
            setTimeout(() => { $('laden').hidden = true; canvas.style.visibility = 'visible'; dispatchEvent(new Event('resize')); canvas.focus(); ready(true); seen = window.klaar = true; }, 1000);
            setInterval(() => { if (!busy) ask('stand'); }, 700);
            break;
          case 'stand': if (!busy) { if (m.gewijzigd && touched) dirty = true; else if (dirty) ask('vuil'); const open = dirty || m.gewijzigd; changed(open); if (open) say('Not saved yet'); else if ($('stand').textContent === 'Not saved yet') say(''); } break;
          case 'bewaard':
          case 'pdf': {
            const pdf = m.cmd === 'pdf';
            try {
              const made = FS.readFile(m.path);
              const ok = await save(made, pdf ? name.replace(/\.[^.]+$/, '') + '.pdf' : name, !pdf);
              say(ok ? pdf ? 'Pdf saved' : 'Saved' : 'Not saved yet');
              // Wat je tijdens het bewaren nog typte, ziet de volgende vraag vanzelf: LibreOffice wist het vlagje bij het bewaren zelf.
              if (!pdf) { dirty = !ok; changed(!ok); if (!ok) ask('vuil'); }
            } catch (error) { say('Not saved yet'); if (!pdf) { dirty = true; changed(true); ask('vuil'); } alert(error.message); }
            finally { busy = false; if (pdf) try { FS.unlink(m.path); } catch { } }
            break;
          }
          case 'fout':
            busy = false;
            if (!seen) stop(new Error(m.tekst)); else { say('Not saved yet'); alert(m.tekst); }
            break;
        }
      };
    };
    document.body.append(script);
  } catch (error) { stop(error); }
})();
