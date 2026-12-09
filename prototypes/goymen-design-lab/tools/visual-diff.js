/* Göymen Design Lab — performans modları arasındaki GERÇEK görsel farkı ölçer (A2b).
   Kullanım (depo kökünden):  python3 -m http.server 8765  &  node prototypes/goymen-design-lab/tools/visual-diff.js <çıktı-klasörü> [--modes=quality,economy,balanced]
   Yöntem: aynı durum (motion=off, aynı URL, aynı viewport) her modda ekran görüntüsüne alınır; ffmpeg ile
     (1) SSIM ve PSNR (Kalite referans), (2) fark görüntüsü (blend=difference, ×4 güçlendirilmiş),
     (3) bölge bazında ortalama mutlak fark (sayfadan okunan yüzey dikdörtgenleriyle) hesaplanır.
   Bağımlılık yok: Playwright (kurulu) + /usr/bin/ffmpeg. Ham pikseller ffmpeg'den rawvideo olarak okunur.
   Not: başsız Chromium yazılımla çizer; görsel sonuç GPU'lu tarayıcıyla piksel düzeyinde aynı olmayabilir. */
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const fs = require('fs'), path = require('path');
const out = process.argv[2] || '.';
const modeArg = process.argv.find(a => a.startsWith('--modes='));
const MODES = modeArg ? modeArg.slice(8).split(',') : ['quality', 'economy', 'balanced'];
const only = (process.argv.find(a => a.startsWith('--only=')) || '').slice(7);
const BASE = process.env.LAB_URL || 'http://localhost:8765/prototypes/goymen-design-lab/index.html';
const W = 1440, H = 900, FONT = '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf';
const ZONES = ['background', 'chrome', 'surfaces', 'overlays'];

function ff(args, opts) { return execFileSync('ffmpeg', ['-hide_banner', '-loglevel', 'error', '-y', ...args], Object.assign({ maxBuffer: 64 << 20 }, opts || {})); }
function metrics(a, b) {
  const r = require('child_process').spawnSync('ffmpeg', ['-hide_banner', '-i', a, '-i', b, '-filter_complex', '[0:v]split[a0][a1];[1:v]split[b0][b1];[a0][b0]ssim;[a1][b1]psnr', '-f', 'null', '-'], { encoding: 'utf8' });
  const s = r.stderr.match(/SSIM .*All:([0-9.]+)/), p = r.stderr.match(/PSNR .*average:([0-9.inf]+)/);
  return { ssim: s ? +(+s[1]).toFixed(4) : null, psnr: p ? (p[1] === 'inf' ? 'inf' : +(+p[1]).toFixed(2)) : null };
}
function rawDiff(a, b) { return ff(['-i', a, '-i', b, '-filter_complex', '[0:v]format=rgb24[x];[1:v]format=rgb24[y];[x][y]blend=all_mode=difference,format=gray', '-f', 'rawvideo', '-']); }
function zoneStats(buf, zmap) {
  const acc = {}; ZONES.forEach(z => acc[z] = { px: 0, sum: 0, over8: 0 });
  let total = 0;
  for (let i = 0; i < buf.length; i++) { const z = ZONES[zmap[i]], v = buf[i]; acc[z].px++; acc[z].sum += v; if (v > 8) acc[z].over8++; total += v; }
  const o = {};
  ZONES.forEach(z => { const a = acc[z]; if (!a.px) return; o[z] = { areaPct: +(100 * a.px / buf.length).toFixed(1), meanAbsDiff: +(a.sum / a.px).toFixed(2), pctPixelsOver8: +(100 * a.over8 / a.px).toFixed(1), shareOfTotalDiffPct: total ? +(100 * a.sum / total).toFixed(1) : 0 }; });
  return o;
}
function zoneMap(rects) {
  const m = new Uint8Array(W * H); // 0 background
  for (const [zi, list] of [[1, rects.chrome], [2, rects.surfaces], [3, rects.overlays]]) for (const r of list) {
    const x0 = Math.max(0, Math.floor(r.x)), y0 = Math.max(0, Math.floor(r.y)), x1 = Math.min(W, Math.ceil(r.x + r.w)), y1 = Math.min(H, Math.ceil(r.y + r.h));
    for (let y = y0; y < y1; y++) m.fill(zi, y * W + x0, y * W + x1);
  }
  return m;
}
function label(t) { return t.replace(/\\/g, '\\\\').replace(/:/g, '\\:').replace(/'/g, '\u2019').replace(/%/g, '\\%'); }
function sideBySide(files, labels, dest, width) {
  const n = files.length, args = [];
  files.forEach(f => args.push('-i', f));
  let fc = '';
  files.forEach((f, i) => { fc += `[${i}:v]scale=${width}:-1,drawbox=y=0:w=iw:h=34:color=black@0.72:t=fill,drawtext=fontfile=${FONT}:text='${label(labels[i])}':x=12:y=9:fontsize=17:fontcolor=white[v${i}];`; });
  fc += files.map((f, i) => `[v${i}]`).join('') + (n === 4 ? `xstack=inputs=4:layout=0_0|w0_0|0_h0|w0_h0` : `hstack=inputs=${n}`);
  ff([...args, '-filter_complex', fc, '-q:v', '5', dest]);
}

const STATES = [];
for (const backdrop of ['scene', 'mesh']) for (const screen of ['yonetici', 'stok']) for (const layout of ['classic', 'spatial']) for (const glass of ['2', '3']) for (const theme of ['light', 'dark', 'burgundy'])
  STATES.push({ id: `${screen}-${layout}-L${glass}-${theme}-${backdrop}`, screen, layout, glass, theme, backdrop, variant: 'static' });
/* Örtüşme durumları: canlı blur yalnız bir yüzeyin ALTINDAN içerik geçtiğinde farklılaşır */
for (const layout of ['classic', 'spatial']) for (const theme of ['light', 'dark', 'burgundy']) {
  STATES.push({ id: `yonetici-scrolled-${layout}-L3-${theme}-scene`, screen: 'yonetici', layout, glass: '3', theme, backdrop: 'scene', variant: 'scrolled' });
  STATES.push({ id: `stok-overlay-${layout}-L3-${theme}-scene`, screen: 'stok', layout, glass: '3', theme, backdrop: 'scene', variant: 'overlay' });
}

async function prepare(p, st) {
  await p.addStyleTag({ content: '#meter{visibility:hidden!important}' }); // canlı FPS sayacı her çekimde değişir; karşılaştırmadan çıkarılır
  await p.evaluate(() => document.querySelectorAll('[data-axis="perf"]').forEach(b => b.setAttribute('aria-pressed', 'false'))); // seçili mod düğmesi farkı ölçüme girmesin
  if (st.variant === 'scrolled') { await p.evaluate(() => { const v = document.getElementById('view'); v.scrollTop = Math.min(520, v.scrollHeight); }); await p.waitForTimeout(250); }
  if (st.variant === 'overlay') {
    await p.focus('#vt'); for (let i = 0; i < 6; i++) { await p.keyboard.press('ArrowDown'); await p.keyboard.press(' '); }
    await p.click('#colBtn'); await p.waitForTimeout(300);
  }
}
async function rects(p) {
  return p.evaluate(() => {
    const vis = e => { const cs = getComputedStyle(e); if (cs.display === 'none' || cs.visibility === 'hidden' || +cs.opacity === 0) return null; const r = e.getBoundingClientRect(); if (r.width < 2 || r.height < 2 || r.right < 0 || r.bottom < 0 || r.left > innerWidth || r.top > innerHeight) return null; return { x: r.left, y: r.top, w: r.width, h: r.height }; };
    const pick = sel => Array.from(document.querySelectorAll(sel)).map(vis).filter(Boolean);
    const spatial = document.documentElement.dataset.layout === 'spatial';
    return spatial
      ? { chrome: pick('.app'), surfaces: pick('.app .g-nav, .app .g-card, .app .g-table'), overlays: pick('.g-over') }
      : { chrome: pick('.rail, .top, .labbar'), surfaces: pick('#view .g-card, #view .g-table'), overlays: pick('.g-over') };
  });
}

(async () => {
  fs.mkdirSync(path.join(out, 'png'), { recursive: true }); fs.mkdirSync(path.join(out, 'cmp'), { recursive: true });
  const b = await chromium.launch();
  const p = await b.newPage({ viewport: { width: W, height: H }, deviceScaleFactor: 1 });
  const errors = []; p.on('pageerror', e => errors.push(e.message));
  const res = { measuredAt: new Date().toISOString(), browser: b.version(), headless: true, gpu: false, viewport: `${W}x${H}@1x`, reference: 'quality', modes: MODES, note: 'Başsız Chromium yazılımla çizer (GPU yok). SSIM/PSNR aynı durumun Kalite moduna göre benzerliğidir; 1,0 = aynı.', control: null, pairs: [] };
  const list = only ? STATES.filter(s => s.id.includes(only)) : STATES;
  for (const st of list) {
    const shots = {}; let zr = null;
    for (const perf of MODES) {
      await p.goto(`${BASE}?theme=${st.theme}&layout=${st.layout}&glass=${st.glass}&backdrop=${st.backdrop}&perf=${perf}&motion=off&table=opaque#${st.screen}`);
      await p.waitForTimeout(st.screen === 'yonetici' ? 900 : 500);
      await prepare(p, st);
      if (perf === 'quality') zr = await rects(p);
      shots[perf] = path.join(out, 'png', `${st.id}-${perf}.png`);
      await p.screenshot({ path: shots[perf] });
    }
    if (!res.control) { // determinizm kontrolü: aynı durum iki kez çekilir
      const again = path.join(out, 'png', `${st.id}-quality-again.png`);
      await p.goto(`${BASE}?theme=${st.theme}&layout=${st.layout}&glass=${st.glass}&backdrop=${st.backdrop}&perf=quality&motion=off&table=opaque#${st.screen}`);
      await p.waitForTimeout(900); await prepare(p, st); await p.screenshot({ path: again });
      res.control = Object.assign({ state: st.id, pair: 'quality vs quality (yeniden çekim)' }, metrics(shots.quality, again));
    }
    const zmap = zoneMap(zr), row = Object.assign({}, st, { results: {} });
    for (const perf of MODES) {
      if (perf === 'quality') continue;
      const m = metrics(shots.quality, shots[perf]);
      m.zones = zoneStats(rawDiff(shots.quality, shots[perf]), zmap);
      row.results[perf] = m;
      const amp = path.join(out, 'png', `${st.id}-diff-${perf}.png`);
      ff(['-i', shots.quality, '-i', shots[perf], '-filter_complex', '[0:v]format=rgb24[x];[1:v]format=rgb24[y];[x][y]blend=all_mode=difference,lutrgb=r=min(val*4\\,255):g=min(val*4\\,255):b=min(val*4\\,255)', amp]);
    }
    const cmpFiles = [shots.quality], cmpLabels = ['KALİTE · canlı backdrop-filter'];
    if (shots.economy) { cmpFiles.push(shots.economy); cmpLabels.push(`EKONOMİK · SSIM ${row.results.economy.ssim}`); }
    if (shots.balanced) { cmpFiles.push(shots.balanced); cmpLabels.push(`DENGELİ · SSIM ${row.results.balanced.ssim}`); }
    if (shots.economy) { cmpFiles.push(path.join(out, 'png', `${st.id}-diff-economy.png`)); cmpLabels.push('Fark ×4 (Kalite − Ekonomik)'); }
    sideBySide(cmpFiles, cmpLabels, path.join(out, 'cmp', `${st.id}.jpg`), 720);
    res.pairs.push(row);
    process.stdout.write(`${st.id} ${MODES.filter(m => m !== 'quality').map(m => m + ' ssim=' + row.results[m].ssim + ' psnr=' + row.results[m].psnr).join(' ')}\n`);
  }
  res.pageErrors = errors;
  fs.writeFileSync(path.join(out, 'visual-diff.json'), JSON.stringify(res, null, 1));
  await b.close();
})();
