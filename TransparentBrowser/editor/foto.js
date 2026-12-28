// Foto's die de browser zelf niet kent: heic, tiff en de ruwe bestanden van camera's. Alles gebeurt in dit tabblad.
import { source } from './fw3.js';
const Raw = /\.(dng|cr2|cr3|nef|nrw|arw|orf|rw2|raf|pef|srw)$/i;
export const special = name => /\.(heic|heif|tiff?)$/i.test(name) || Raw.test(name);

function canvas(w, h) { if (!(w > 0 && h > 0) || w * h > 100e6) throw new Error('This image is too large to open here.'); const c = document.createElement('canvas'); c.width = w; c.height = h; return c; }
function put(w, h, rgba) { const c = canvas(w, h); c.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(rgba.buffer, rgba.byteOffset, w * h * 4), w, h), 0, 0); return c; }

/** @returns de pagina's, elk pas uitgepakt als je erom vraagt. */
export async function pages(name) {
  const data = new Uint8Array(await (await fetch(source)).arrayBuffer());
  if (/\.hei[cf]$/i.test(name)) return heic(data);
  if (Raw.test(name)) return [() => raw(data)];
  return tiff(data);
}

async function heic(data) {
  const lib = await (await import('./foto/libheif.mjs')).default();
  const images = new lib.HeifDecoder().decode(data);
  if (!images?.length) throw new Error('This photo cannot be read.');
  return images.map(image => async () => {
    const w = image.get_width(), h = image.get_height(), c = canvas(w, h), context = c.getContext('2d');
    const out = await new Promise((ok, no) => image.display(context.createImageData(w, h), d => d ? ok(d) : no(new Error('This photo cannot be read.'))));
    context.putImageData(out, 0, 0); return c;
  });
}

async function tiff(data) {
  const { default: UTIF } = await import('./foto/utif.js'), parts = UTIF.decode(data.buffer).filter(p => p.t256 && p.t257);
  if (!parts.length) throw new Error('This image cannot be read.');
  return parts.map(part => () => {
    canvas(part.t256[0], part.t257[0]); // Eerst de maat nakijken.
    UTIF.decodeImage(data.buffer, part);
    return turned(put(part.width, part.height, UTIF.toRGBA8(part)), part.t274?.[0] ?? 1);
  });
}

/** Een raw-bestand bevat ook een gewone jpg van de camera zelf. De grootste daarvan tonen we. */
async function raw(data) {
  const found = [];
  for (let i = 0; i < data.length - 4 && found.length < 40; i++) {
    if (data[i] !== 0xFF || data[i + 1] !== 0xD8 || data[i + 2] !== 0xFF) continue;
    const end = jpegEnd(data, i); if (end) { found.push([i, end.at, end.pixels]); i = end.at - 1; }
  }
  for (const [from, to] of found.sort((a, b) => b[2] - a[2])) {
    const url = URL.createObjectURL(new Blob([data.subarray(from, to)], { type: 'image/jpeg' })), picture = new Image();
    try {
      picture.src = url; await picture.decode();
      const c = canvas(picture.naturalWidth, picture.naturalHeight); c.getContext('2d').drawImage(picture, 0, 0);
      // Staat de draaiing in de jpg zelf, dan heeft de browser ze al toegepast.
      return hasExif(data, from) ? c : turned(c, orientation(data));
    } catch { } finally { URL.revokeObjectURL(url); }
  }
  throw new Error('This raw photo contains no preview that FreeW3 can show.');
}

function jpegEnd(d, at) {
  let i = at + 2, pixels = 0;
  while (i < d.length - 9) {
    if (d[i] !== 0xFF) return null;
    const m = d[i + 1]; if (m === 0xFF) { i++; continue; }
    if (m === 0xD9) return pixels ? { at: i + 2, pixels } : null;
    const size = d[i + 2] << 8 | d[i + 3]; if (size < 2) return null;
    // Alleen gewone jpg: de ruwe gegevens zelf zitten soms in een jpg zonder verlies, en die kan de browser niet tonen.
    if (m >= 0xC0 && m <= 0xCF && ![0xC4, 0xC8, 0xCC].includes(m)) { if (m > 0xC2) return null; pixels = (d[i + 5] << 8 | d[i + 6]) * (d[i + 7] << 8 | d[i + 8]); }
    i += 2 + size;
    if (m === 0xDA) while (i < d.length - 1 && !(d[i] === 0xFF && d[i + 1] !== 0 && !(d[i + 1] >= 0xD0 && d[i + 1] <= 0xD7))) i++;
  }
  return null;
}
function hasExif(d, at) { for (let i = at + 2; i < at + 200000 && d[i] === 0xFF && d[i + 1] >= 0xE0 && d[i + 1] <= 0xEF; i += 2 + (d[i + 2] << 8 | d[i + 3])) if (d[i + 1] === 0xE1 && d[i + 4] === 0x45 && d[i + 5] === 0x78) return true; return false; }
function orientation(d) {
  const v = new DataView(d.buffer, d.byteOffset), small = d[0] === 0x49 && d[1] === 0x49;
  if (!small && !(d[0] === 0x4D && d[1] === 0x4D)) return 1;
  const at = v.getUint32(4, small); if (at + 2 > d.length) return 1;
  for (let n = v.getUint16(at, small), i = 0, p = at + 2; i < n && p + 12 <= d.length; i++, p += 12) if (v.getUint16(p, small) === 274) return v.getUint16(p + 8, small);
  return 1;
}
function turned(from, how) {
  if (!(how > 1 && how < 9)) return from;
  const w = from.width, h = from.height, c = canvas(how > 4 ? h : w, how > 4 ? w : h), context = c.getContext('2d');
  context.setTransform(...{ 2: [-1, 0, 0, 1, w, 0], 3: [-1, 0, 0, -1, w, h], 4: [1, 0, 0, -1, 0, h], 5: [0, 1, 1, 0, 0, 0], 6: [0, 1, -1, 0, h, 0], 7: [0, -1, -1, 0, h, w], 8: [0, -1, 1, 0, 0, w] }[how]);
  context.drawImage(from, 0, 0); return c;
}
