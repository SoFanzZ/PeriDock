// Offline, read-only comparison against a local Taskbar v3.1 source tree.
// Counts are inclusion in two USB tables, never tested hardware or market share.
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import assert from 'node:assert/strict';

function compare(catalog, known, compx, extra) {
  const rules = [];
  let protocol;
  for (const line of catalog.split(/\r?\n/)) {
    const section = line.match(/^## (\w+)（\d+）/u);
    if (section) protocol = section[1];
    const fields = line.split(' | ');
    if (!['有线','2.4G','星闪'].includes(fields[1]) || !/^[ABC] /.test(fields[5])) continue;
    rules.push({id: fields[2].slice(0,9), cable: fields[1] === '有线', grade: fields[5][0], protocol});
  }
  assert.equal(rules.length, Number(catalog.match(/^共 (\d+) 条匹配规则/m)[1]));
  const families = {
    Compx: ['CompXPower','CompX','CompXSingle','CompXControl'],
    Bitmouse: ['BitMouse'], BitmouseCable: ['BitMouse'],
    DriverCore: ['DriverCore'], DriverCoreNear: ['DriverCore'],
    Launcher: ['LauncherMouse'], Raigor: ['Raigor'], Sinowealth: ['SinoMouse'],
    NearLink: ['NearMouse'], Icarus: ['Icarus'], Yjx: ['YjxMouse'], EvisionMouse: ['EvisionMouse'],
    HecateMouse: ['EvisionG3','HecateG5M'], Evision: ['EvisionKeys'], EvisionAtk: ['EvisionHubKeys'],
    Crociris: ['Crociris'], Scyrox: ['ScyroxCard'], SemicoMouse: ['SemicoMouse'], Semico: ['SemicoKeys'],
    Hecate: ['HecateRadio','HecateCable'], Blk: ['BlkRadio'], Xiberia: ['XiberiaRadio']
  };
  const shared = Array.from(known.matchAll(/^\s*row\(0x([\da-f]{4}), 0x([\da-f]{4}), (\w+), .*?, (true|false)\),/gmi),
    ([,v,p,family,c]) => ({id:(v+':'+p).toUpperCase(), cable:c==='true', family}));
  const products = [];
  for (let source of [compx, extra]) {
    for (const [,key,v,p] of source.matchAll(/const (\w+): \(u16, u16\) = \((0x\w+), (0x\w+)\);/g))
      source = source.replaceAll(key+'.0', v).replaceAll(key+'.1', p);
    for (const [,v,p,c] of source.matchAll(/^\s*(?:p\(|Product \{ vid: )0x([\da-f]{4}), (?:pid: )?0x([\da-f]{4}), .*?(true|false)(?:\s*\}|\)),/gmi))
      products.push({id:(v+':'+p).toUpperCase(), cable:c==='true', family:'Compx'});
  }
  // A change in upstream source layout must not silently shrink the denominator.
  assert.equal(shared.length, 337);
  assert.equal(new Set(shared.map(p => p.id)).size, 337);
  assert.equal(products.length, 150);
  function audit(rows) {
    const result = {unique:0, sameDirection:0, protocol:0, automatic:0, manual:0, different:[], missing:[]};
    for (const id of new Set(rows.map(p => p.id))) {
      result.unique++;
      const candidates = rows.filter(p => p.id===id);
      const matched = rules.filter(p => p.id===id && candidates.some(r => r.cable===p.cable));
      if (!matched.length) {result.missing.push(id); continue;}
      result.sameDirection++;
      const family = matched.filter(p => candidates.some(r => r.cable===p.cable && families[r.family]?.includes(p.protocol)));
      if (!family.length) {result.different.push(id); continue;}
      result.protocol++;
      if (family.some(p => p.grade!=='C')) result.automatic++;
      else result.manual++;
    }
    return result;
  }
  return {sharedReceivers:audit(shared), compxProducts:audit(products)};
}

if (!process.argv[2]) throw Error('Usage: node eng/Compare-Taskbar.mjs <Taskbar-v3.1-repository> [hid-catalog.md]');
const read = name => readFileSync(resolve(process.argv[2],'src','drivers',name+'.rs'),'utf8');
const catalog = readFileSync(process.argv[3] ?? new URL('../docs/hid-catalog.md', import.meta.url),'utf8');
console.log(JSON.stringify(compare(catalog, read('known_receivers'), read('compx'), read('compx_extra')), null, 2));
