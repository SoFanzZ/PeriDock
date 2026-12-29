// Dev/CI only. Run the packaged guide's own script against its generated catalog.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

const read = path => readFileSync(new URL('../' + path, import.meta.url), 'utf8');
const version = read('Directory.Build.props').match(/<Version>([^<]+)<\/Version>/)[1];
const html = read('artifacts/PeriDock-' + version + '-compatibility.html');
assert.match(html, /default-src 'none'/);
assert.doesNotMatch(html, /<script[^>]*\ssrc=/i);
class Element {
  value = '';
  children = [];
  text = '';
  set textContent(value) { this.text = value; this.children = []; }
  get textContent() { return this.text + this.children.map(c => c.textContent).join(''); }
  append(...entries) { this.children.push(...entries); }
  replaceChildren() { this.children = []; }
  focus() {}
}
const elements = new Map([...html.matchAll(/ id="([^"]+)"/g)].map(([, id]) => [id, new Element()]));
const element = id => elements.get(id);
element('index').textContent = html.match(/id="index"[^>]*>([\s\S]+?)<\/script>/)[1];
const document = { createElement: () => new Element(), getElementById: element, querySelectorAll: () => [] };
const script = html.match(/<script>([\s\S]+?)<\/script>/)[1];
runInNewContext(script, { document }, { timeout: 3000 });

const results = () => element('results').textContent;
const search = query => { element('q').value = query; element('q').oninput(); };
assert.equal(element('more').hidden, false);
const first = results();
element('more').onclick();
assert.ok(results().length > first.length);
search('Node 75 lp');
assert.match(results(), /19F5:2620/);
assert.match(results(), /19F5:1030/);
element('scope').value = 'D 仅识别';
element('scope').onchange();
assert.doesNotMatch(results(), /暂受阻/);
assert.match(results(), /D 仅识别/);
element('reset').onclick();
assert.equal(results(), first);
const ledger = JSON.parse(element('index').textContent).rows;
const grades=['A 默认读取','B 自动监听','B 自动查询','C 需确认','D 仅识别'];
for (const state of ['read','通过对照','暂受阻','B',...grades]){
  element('scope').value = state;
  element('scope').onchange();
  const count = ledger.filter(r => state === 'read' ? ['曾读到','通过对照'].includes(r.state) :
      state==='B' ? r.state.startsWith('B ') : r.state===state).length;
  if (count) assert.ok(element('count').textContent.includes('找到 '+count+' 条记录'));
  else assert.equal(results(),'');
}
assert.deepEqual(grades.map(g=>ledger.filter(r=>r.state===g).length),[2,174,1018,181,18]);
assert.match(element('about').textContent,/B 级自动尝试 1192 条/);
assert.match(element('about').textContent,/2\.4G 查询 542 条/);
assert.match(element('about').textContent,/有线 查询 437 条/);
assert.match(element('about').textContent,/星闪 查询 39 条/);
assert.equal(ledger.filter(r=>r.layout?.includes('仅活动后查询')).length,569);
element('scope').value='C 需确认';
for(const id of ['0ECB:206B','0ECB:2115','0ECB:205C','0ECB:2069']) {
  search(id);
  assert.match(results(),/JBL Quantum.*GET Feature 68/);
}
for(const id of ['0951:16C4','0951:1723','0951:1749','03F0:0E90']) {
  search(id);
  assert.match(results(),/Cloud Flight Wireless.*仅电压/);
}
for(const id of ['0951:1743','0951:1765','03F0:08BE']) {
  search(id);
  assert.match(results(),/Cloud Alpha/);
}
element('scope').value='B';
search('320F:5048');
assert.match(results(),/IQUNIX.*Shift/);
assert.doesNotMatch(results(),/移动这只鼠标/);
for (const id of ['A8A6:3353','0C45:FEFC','320F:5088']) {
  search(id);
  assert.match(results(),/轻按 Shift/);
  assert.doesNotMatch(results(),/移动这只鼠标/);
}
search('248A:FF4C');
assert.match(results(),/Feature 51.*21 字节/);
search('0ECB:2126');
assert.match(results(),/Feature 88.*IN 86/);
search('1915:AE8A');
assert.match(results(),/Sora V2 8K.*仅活动后查询/);
search('TYPE33ES');
assert.match(results(),/373E:0084/);
assert.match(results(),/373E:0054/);
assert.match(results(),/仅活动后查询/);
assert.doesNotMatch(results(),/373E:B0(54|84)/);
for(const id of ['1038:2270','1038:2290','1038:226D','1038:22A7']) {
  search(id);
  assert.match(results(),/B 自动监听.*仅监听独立 FF00 事件接口/);
}
for(const id of ['291D:385D','391D:2A03','391D:2A04','3837:600A','3837:600D','7768:6426']) {
  search(id);
  assert.match(results(),/B 自动监听.*不发送查询/);
}
search('19F5:A011');
assert.match(results(),/B 自动查询.*7 个集合/);
search('1532:056E');
assert.match(results(),/B 自动查询.*自动仅查电量/);
search('03F0:0D97');
assert.match(results(),/B 自动查询.*两个方向均须独占/);
for(const id of ['1915:AE12','1915:AE16','3434:D09D','3837:2015','1B1C:2B11']) {
  search(id);
  assert.equal(results(),'');
}
search('046D:C539');
assert.match(results(),/B 自动查询.*请移动这只鼠标.*核实单槽鼠标/);
search('046D:C09B');
assert.match(results(),/HID\+\+ 报告通道/);
search('1532:00C1');
assert.match(results(),/B 自动查询.*请移动这只鼠标.*雷蛇自动读取只查电量/);
for (const id of ['046D:C548','046D:C52B','046D:C532','046D:C534','1532:0095']) {
  search(id);
  assert.equal(results(),'');
}
search('3554:F508');
assert.match(results(),/Pulsar X2 V2.*请移动这只鼠标/);
assert.match(results(),/X2H Mini.*B 自动查询.*请移动这只鼠标/);
search('3434:D028');
assert.match(results(),/B 自动监听.*Keychron M6 8K 的单鼠标/);
search('2DC8:2028');
assert.match(results(),/OUT 81 → IN 02/);
search('1915:AE11');
assert.match(results(),/Ninjutso Sora V2.*B 自动查询.*32 字节.*05/);
search('1915:AE1C');
assert.match(results(),/Ninjutso Sora V2.*B 自动查询.*32 字节.*05/);
search('0B05:1A94');
assert.match(results(),/B 自动查询.*无编号报告/);
search('1915:AE8A');
assert.match(results(),/B 自动查询.*32 字节.*05/);
for(const id of ['0B05:1A83','0B05:1B63','0B05:1947']){
 search(id);
 assert.match(results(),/B 自动查询.*无编号报告.*电量档位/);
 assert.doesNotMatch(results(),/报告 ID 08/);
}
search('0B05:1A85');
assert.equal(results(),'');
search('373B:1015');
assert.match(results(),/B 自动查询.*报告 ID 08/);
element('link').value='2.4G';
search('373B:1015');
assert.equal(results(),'');
search('雷柏');
assert.match(results(),/B 自动监听.*不发送查询/);
assert.doesNotMatch(results(),/B 自动查询/);
element('link').value='';
for(const id of ['3554:F50F','3554:F5F6','373B:10C7']){
 search(id);
 assert.match(results(),/B 自动查询.*报告 ID 08/);
}
search('373B:10C7');
assert.match(results(),/不同的报告编号/);
search('24AE:1244');
assert.match(results(),/B 自动监听.*不同的报告编号/);
search('373B:10C9');
assert.equal(results(),'');
element('scope').value='C 需确认';
search('373B:10C9');
assert.match(results(),/C 需确认/);
element('scope').value='B';
search('Node 75 LP');
assert.equal(results(),'');
element('scope').value='暂受阻';
element('link').value='2.4G';
search('Node 75 LP');
assert.match(results(), /19F5:2620/);
assert.doesNotMatch(results(), /19F5:1030|仅识别|曾读到/);
element('reset').onclick();
assert.equal(results(), first);

let prevented = false;
element('q').onpaste({
  clipboardData: { getData: () => 'HID\\VID_19f5&PID_2620&REV_0043&MI_01&Col01\\private\r\nUSB\\VID_0001&PID_0002' },
  preventDefault() { prevented = true; }
});
assert.equal(prevented, true);
assert.equal(element('q').value, '19F5:2620 · 0043');
assert.match(results(), /暂受阻/);
assert.match(results(), /D 仅识别/);
assert.doesNotMatch(results(), /private|19F5:1030/);

search('USB\\VID_373B&PID_1303&REV_FFF0');
assert.doesNotMatch(results(), /曾读到|默认/);
assert.match(element('usb').textContent, /匹配 0 条/);
element('usb').children[0].onclick();
assert.match(results(), /曾读到/);
assert.match(results(), /默认/);
search('373b:1303-0120');
assert.match(results(), /曾读到/);
search('黑爵');
assert.match(results(), /AK820/i);
search('罗技');
assert.match(results(), /Logitech/);
search('HID++');
assert.match(results(), /HidPlus/);
search('<img onerror>');
assert.equal(results(), '');
console.log('Offline compatibility guide passed search, filters, reset, paging, ID paste and revision checks.');
