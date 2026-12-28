// 7z, rar, tar en gz: uitpakken gebeurt in dit tabblad, in het geheugen. Er wordt niets uitgevoerd.
import { source, id } from './fw3.js';
import { Archive } from './archief/libarchive.js';
const Most = 1e9;
export async function list(name, size) {
  if (size > Most) throw new Error('This archive is too large to look inside here. You can export it.');
  const data = await (await fetch(source)).blob();
  if (/\.gz$/i.test(name) && !/\.tar\.gz$/i.test(name)) return [{ naam: name.replace(/\.gz$/i, ''), grootte: null, haal: () => unzip(data) }];
  Archive.init({ workerUrl: new URL('./archief/worker-bundle.js', import.meta.url).href });
  const archive = await Archive.open(new File([data], name));
  if (await archive.hasEncryptedData()) {
    const word = prompt('This archive is protected. What is its password?'); if (!word) throw new Error('Without the password this archive stays closed.');
    await archive.usePassword(word);
  }
  let files; try { files = await archive.getFilesArray(); } catch { throw new Error('This archive cannot be read, or the password is wrong.'); }
  if (!files.length) throw new Error('This archive is empty, or it is locked in a way FreeW3 cannot open. You can export it.');
  return files.map(({ file, path }) => ({ naam: path + file.name, grootte: file.size, haal: async () => {
    if (file.size > Most) throw new Error('This file is too large to take out here.');
    try { return await file.extract(); } catch { throw new Error('This file cannot be taken out. The archive may be damaged or locked with a password.'); }
  } }));
}
async function unzip(data) {
  const parts = [], reader = data.stream().pipeThrough(new DecompressionStream('gzip')).getReader(); let total = 0;
  for (;;) { const { done, value } = await reader.read(); if (done) return new Blob(parts); if ((total += value.length) > Most) { await reader.cancel(); throw new Error('This file is too large to take out here.'); } parts.push(value); }
}
/** FreeW3 bewaart het versleuteld in Files en opent het. */
export async function open(file) {
  const answer = await fetch(`/bewaar/${id}?naam=${encodeURIComponent(file.naam.split('/').pop())}&uit=1`, { method: 'POST', headers: { 'Content-Type': 'application/octet-stream' }, body: await (await file.haal()).arrayBuffer() });
  const result = await answer.json(); if (!result.ok) throw new Error(result.fout || 'Could not open this file.');
}
