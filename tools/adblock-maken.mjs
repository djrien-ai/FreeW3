// Maakt de map TransparentBrowser/adblock uit een kopie van uBlock Origin (GPL-3.0):
//   git clone --depth 1 https://github.com/gorhill/uBlock
//   node tools/adblock-maken.mjs <map van uBlock>
// De functies blijven letterlijk zoals uBlock Origin ze schreef; alleen de verpakking is van ons.
import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { execSync } from 'node:child_process';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const source = resolve(process.argv[2]), target = join(dirname(fileURLToPath(import.meta.url)), '..', 'TransparentBrowser', 'adblock');
const js = name => import(pathToFileURL(join(source, 'src/js', name)));
await js('resources/scriptlets.js');
const { registeredScriptlets } = await js('resources/base.js');
const { default: redirects } = await js('redirect-resources.js');

rmSync(target, { recursive: true, force: true });
mkdirSync(join(target, 'bestanden'), { recursive: true });

const functions = {}, scriptlets = {};
for (const s of registeredScriptlets) {
  const code = s.fn.toString();
  functions[s.name] = { fn: s.fn.name, code, needs: s.dependencies ?? [] };
  if (!s.name.endsWith('.fn')) scriptlets[s.name] = { trust: s.requiresTrust === true, aliases: s.aliases ?? [] };
}
const files = {};
for (const [name, details] of redirects) {
  if (details.params) continue; // Heeft een eigen pagina van de extensie nodig.
  cpSync(join(source, 'src/web_accessible_resources', name), join(target, 'bestanden', name));
  files[name] = { aliases: [details.alias ?? []].flat(), trust: details.requiresTrust === true, script: name.endsWith('.js') && details.data === 'text' };
}
const version = execSync('git log -1 --format=%H', { cwd: source }).toString().trim();
writeFileSync(join(target, 'scriptlets.json'), JSON.stringify({ version, functions, scriptlets, files }));
cpSync(join(source, 'LICENSE.txt'), join(target, 'uBlock-LICENSE.txt'));
writeFileSync(join(target, 'README.txt'), `The files in this folder come from uBlock Origin by Raymond Hill and contributors, commit ${version}.\nhttps://github.com/gorhill/uBlock, GNU General Public License v3.0.\nscriptlets.json holds the unchanged functions from src/js/resources; tools/adblock-maken.mjs made it.\n`);
console.log(Object.keys(scriptlets).length, 'scripts,', Object.keys(files).length, 'bestanden');
