// Offline, read-only comparison against a local Taskbar v3.1 source tree.
// Optional pinned BatteryHub and HaloBattery source trees. Only table facts
// are parsed. Never run an upstream executable, build step or provider.
import { readFileSync, readdirSync } from 'node:fs';
import { resolve } from 'node:path';
import assert from 'node:assert/strict';

function compare(catalog, known, compx, extra, hub, pulsar, definitions) {
  const rules = [];
  let protocol;
  for (const line of catalog.split(/\r?\n/)) {
    const section = line.match(/^## (\w+)（\d+）/u);
    if (section) protocol = section[1];
    const fields = line.split(' | ');
    if (!protocol || !['有线','2.4G','星闪'].includes(fields[1]?.split(' · ')[0]) || !/^[ABC] /.test(fields[5])) continue;
    rules.push({id: fields[2].slice(0,9), cable: fields[1] === '有线', grade: fields[5][0], protocol});
  }
  assert.equal(rules.length, Number(catalog.match(/^共 (\d+) 条匹配规则/m)[1]));
  const families = {
    Compx: ['CompXPower','CompX','CompXSingle','CompXControl'],
    Bitmouse: ['BitMouse'], BitmouseCable: ['BitMouse'],
    DriverCore: ['DriverCore'], DriverCoreNear: ['DriverCore'],
    Launcher: ['LauncherMouse'], Raigor: ['Raigor'], Sinowealth: ['SinoMouse'],
    NearLink: ['NearMouse'], Icarus: ['Icarus'], Yjx: ['YjxMouse','YjxKeyboard'], EvisionMouse: ['EvisionMouse'],
    Holtek: ['HoltekMouse'], Feature09: ['Eweadn09'], Iqunix: ['Iqunix'], Telink: ['Telink'], DeluxM800: ['DeluxInfo'],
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
  const result = {sharedReceivers:audit(shared), compxProducts:audit(products)};
  if (hub !== undefined) {
    const hubRows = Array.from(hub.matchAll(/^\s*\{\s*0x([a-f0-9]{4}),\s*0x([a-f0-9]{4}),\s*Family::(\w+),\s*(?:L"[^"]+"|nullptr)(,\s*true)?/gmi),
      ([,v,p,family,c]) => ({id:(v+':'+p).toUpperCase(), cable:!!c, family}));
    assert.equal(hubRows.length, 241);
    assert.equal(new Set(hubRows.map(r => r.id)).size, 241);
    result.batteryHubReceivers = audit(hubRows);
  }
  if (definitions !== undefined) {
    // A definition can have arbitrary filters, fallback bindings, shared
    // receivers and multiple transports. Count IDs only, never infer direction
    // from English product strings or claim the same capabilities.
    function intersection(ids, protocols) {
      const unique = [...new Set(ids)];
      const missing = unique.filter(id => !rules.some(r => r.id === id && (!protocols || protocols.includes(r.protocol))));
      return { unique: unique.length, present: unique.length - missing.length, missing };
    }
    const ids = [];
    const hex = n => n.toString(16).padStart(4,'0').toUpperCase();
    assert.equal(definitions.length, 41);
    for (const doc of definitions) {
      for (const group of doc.groups) for (const binding of group.bindings) {
        if (binding.anyPid) continue;
        const vendors = binding.vid === undefined ? binding.vendorIds ?? group.vendorIds ?? doc.vendorIds : [binding.vid];
        for (const vid of vendors) ids.push(hex(vid)+':'+hex(binding.pid));
      }
    }
    assert.equal(ids.length, 190);
    result.haloDefinitionsIdsOnly = intersection(ids);
    const compxIds = [];
    let vendor;
    for (const line of pulsar.split('public static IReadOnlyDictionary<ushort, string> ModelPids')[0].split(/\r?\n/)) {
      const m = line.match(/^\s*\[0x([\da-f]{4})\] = (new Dictionary|"[^"]+")/i);
      if (!m) continue;
      if (m[2].startsWith('new')) vendor = m[1].toUpperCase();
      else compxIds.push(vendor+':'+m[1].toUpperCase());
    }
    assert.equal(compxIds.length, 128);
    result.haloPulsarIdsOnly = intersection(compxIds);
    result.haloPulsarCompX = intersection(compxIds, families.Compx);
  }
  return result;
}

if (!process.argv[2]) throw Error('Usage: node eng/Compare-Taskbar.mjs <Taskbar-v3.1> [hid-catalog.md] [BatteryHub-v1.1.5] [HaloBattery-v2.1.1]');
const read = name => readFileSync(resolve(process.argv[2],'src','drivers',name+'.rs'),'utf8');
const catalog = readFileSync(process.argv[3] ?? new URL('../docs/hid-catalog.md', import.meta.url),'utf8');
const hub = process.argv[4] && readFileSync(resolve(process.argv[4],'src/drivers/known_receivers.cpp'),'utf8');
const halo = process.argv[5] && resolve(process.argv[5],'src/HaloBattery.Core/Providers');
const pulsar = halo && readFileSync(resolve(halo,'Vendors/PulsarProvider.Tables.cs'),'utf8');
const defs = halo && readdirSync(resolve(halo,'Definitions')).filter(n => n.endsWith('.json')).sort()
  .map(n => JSON.parse(readFileSync(resolve(halo,'Definitions',n),'utf8').replace(/^\uFEFF/,'')));
console.log(JSON.stringify(compare(catalog, read('known_receivers'), read('compx'), read('compx_extra'), hub, pulsar, defs), null, 2));
