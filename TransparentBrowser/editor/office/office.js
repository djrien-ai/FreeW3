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
  const canvas = Module.canvas, say = text => { if ($('stand').textContent !== text) $('stand').textContent = text; }; // Niet telkens herschrijven: anders leest een schermlezer haar steeds opnieuw.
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
          case 'stand': if (!busy) { changed(m.gewijzigd); if (m.gewijzigd) say('Not saved yet'); else if ($('stand').textContent === 'Not saved yet') say(''); } break;
          case 'bewaard':
          case 'pdf': {
            const pdf = m.cmd === 'pdf';
            try {
              const made = FS.readFile(m.path);
              const ok = await save(made, pdf ? name.replace(/\.[^.]+$/, '') + '.pdf' : name, !pdf);
              say(ok ? pdf ? 'Pdf saved' : 'Saved' : 'Not saved yet');
              if (!pdf && !ok) ask('vuil'); // Gelukt: LibreOffice wist zijn vlagje zelf. Wat je intussen nog typte, blijft zo gemeld.
              if (!pdf && ok) changed(false);
            } catch (error) { say('Not saved yet'); if (!pdf) ask('vuil'); alert(error.message); }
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
