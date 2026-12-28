// De vertaalmotor. Draait in een onzichtbare weergave, zonder internet; de taalbestanden komen van FreeW3 zelf.
import { BatchTranslator, TranslatorBacking } from './translator.js';

const host = window.chrome.webview;

// Een onzichtbare pagina mag maar één keer per seconde iets met setTimeout. Zonder wachttijd kan het ook meteen.
const later = window.setTimeout.bind(window), line = new MessageChannel(), queue = [];
line.port1.onmessage = () => queue.shift()?.();
window.setTimeout = (work, ms, ...rest) => ms ? later(work, ms, ...rest) : (queue.push(work), line.port2.postMessage(0));

class Local extends TranslatorBacking {
  async loadModelRegistery() { return (await (await fetch('/talen.json', { cache: 'no-store' })).json()).map(m => ({ ...m, files: {} })); }
  async loadTranslationModel({ from, to }) {
    const { parts } = (await this.registry).find(m => m.from === from && m.to === to);
    const got = Object.fromEntries(await Promise.all(parts.map(async part => {
      const answer = await fetch(`/model/${from}_${to}/${part}`);
      if (!answer.ok) throw new Error('A language file is missing. Remove the language and add it again.');
      return [part, await answer.arrayBuffer()];
    })));
    return { model: got.model, shortlist: got.lex, vocabs: got.vocab ? [got.vocab] : [got.srcvocab, got.trgvocab], qualityModel: null, config: {} };
  }
}

const onerror = e => host.postMessage({ fault: String(e?.message ?? e) });
const local = new Local({ cacheSize: 0, pivotLanguage: 'en' }); // Dit gaat zo naar de worker: een functie kan daar niet in mee.
local.onerror = onerror;
const translator = new BatchTranslator({ onerror, workers: navigator.hardwareConcurrency >= 4 ? 2 : 1, batchSize: 8 }, local);

host.addEventListener('message', async ({ data: { id, from, to, texts } }) => {
  try {
    const done = await Promise.all(texts.map(text => translator.translate({ from, to, text, html: true })));
    host.postMessage({ id, texts: done.map(d => d.target.text) });
  } catch (e) { host.postMessage({ id, error: String(e?.message ?? e) }); }
});
host.postMessage({ ready: true });
