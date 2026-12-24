// Puts the WebAssembly file and the licences beside the bundles.
import { copyFileSync, readFileSync, writeFileSync } from 'node:fs';

const out = '../../ADA-MKII-UI-Shared/wwwroot/lib/modelling/';

copyFileSync('node_modules/manifold-3d/manifold.wasm', `${out}manifold.wasm`);

writeFileSync(`${out}LICENSES.txt`, ['three', 'manifold-3d'].map(name => {
  const { version } = JSON.parse(readFileSync(`node_modules/${name}/package.json`));
  return `== ${name} ${version}\n\n${readFileSync(`node_modules/${name}/LICENSE`, 'utf8').trim()}\n`;
}).join('\n'));
