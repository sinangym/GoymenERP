/* Göymen Design Lab — kullanıcı incelemesi için ekran görüntüsü ve kısa ekran kaydı üretir (A2b).
   Kullanım (depo kökünden):  python3 -m http.server 8765  &  node prototypes/goymen-design-lab/tools/media.js <medya-klasörü>
   Çıktı depoya GİRMEZ (medya klasörü depo dışında olmalı). Bağımlılık: kurulu Playwright + /usr/bin/ffmpeg.
   Kayıtlar başsız Chromium'da (GPU yok) alınır; akıcılık gerçek cihazı temsil etmez. */
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const fs = require('fs'), path = require('path');
const OUT = process.argv[2]; if (!OUT) { console.error('medya klasörü gerekli'); process.exit(1); }
const BASE = process.env.LAB_URL || 'http://localhost:8765/prototypes/goymen-design-lab/index.html';
const FONT = '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf';
const S = path.join(OUT, 'screens'), V = path.join(OUT, 'video'), RAW = path.join(OUT, 'raw');
[S, V, RAW].forEach(d => fs.mkdirSync(d, { recursive: true }));
const ff = args => execFileSync('ffmpeg', ['-hide_banner', '-loglevel', 'error', '-y', ...args], { maxBuffer: 64 << 20 });
const lbl = t => t.replace(/\\/g, '\\\\').replace(/:/g, '\\:').replace(/'/g, '\u2019').replace(/%/g, '\\%');
const tag = (i, t, w) => `[${i}:v]scale=${w}:-1,drawbox=y=0:w=iw:h=40:color=black@0.72:t=fill,drawtext=fontfile=${FONT}:text='${lbl(t)}':x=14:y=10:fontsize=20:fontcolor=white[v${i}]`;
const jpg = (png, out, q) => ff(['-i', png, '-q:v', String(q || 4), out]);
const errors = [];

async function shots(b) {
  const p = await b.newPage({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2, acceptDownloads: true });
  p.on('pageerror', e => errors.push('shots: ' + e.message));
  const go = async (qs, h, wait) => { await p.goto(`${BASE}?${qs}&motion=off#${h}`); await p.waitForTimeout(wait || 900); };
  const snap = async n => { const f = path.join(RAW, n + '.png'); await p.screenshot({ path: f }); jpg(f, path.join(S, n + '.jpg')); };
  await go('layout=spatial&theme=light&glass=2&backdrop=scene&perf=quality', 'yonetici'); await snap('01-yonetici-spatial-L2-acik-kalite');
  await go('layout=spatial&theme=dark&glass=3&backdrop=scene&perf=quality', 'yonetici'); await snap('01b-yonetici-spatial-L3-koyu-kalite');
  await go('layout=classic&theme=light&glass=2&backdrop=mesh&perf=quality', 'yonetici'); await snap('02-yonetici-klasik-L2-acik');
  await go('layout=classic&theme=light&glass=2&backdrop=mesh&perf=quality', 'stok', 700);
  await p.fill('#q', 'boru'); await p.selectOption('#depot', 'Mamul saha A'); await p.click('[data-status="Serbest"]'); await p.waitForTimeout(300);
  await snap('03-stok-filtreler');
  await p.fill('#viewName', 'Mamul A — serbest boru'); await p.click('#viewSave'); await p.waitForTimeout(300);
  await p.evaluate(() => { const s = document.getElementById('viewSel'); s.size = s.options.length; s.style.height = 'auto'; s.style.position = 'relative'; s.style.zIndex = 9; });
  await p.waitForTimeout(150); await snap('04-stok-kayitli-gorunumler');
  await go('layout=classic&theme=light&glass=2&backdrop=mesh&perf=quality', 'stok', 700);
  await p.click('#colBtn'); await p.waitForTimeout(200); await p.click('[data-col="len"]'); await p.waitForTimeout(300); await snap('05-stok-kolon-secimi');
  await p.keyboard.press('Escape');
  const [dl] = await Promise.all([p.waitForEvent('download'), p.click('#csvBtn')]);
  const csvPath = path.join(OUT, dl.suggestedFilename()); await dl.saveAs(csvPath);
  await go('layout=spatial&theme=light&glass=2&backdrop=scene&perf=quality', 'yanyana', 3500); await snap('07-uc-tema-yan-yana-yonetici');
  await p.click('[data-sbs="stok"]'); await p.waitForTimeout(3500); await snap('07b-uc-tema-yan-yana-stok');
  await go('layout=classic&theme=light&glass=2&backdrop=mesh&perf=quality', 'temalar'); await snap('08-tema-cam-karsilastirma-acik');
  await go('layout=classic&theme=burgundy&glass=2&backdrop=mesh&perf=quality', 'temalar'); await p.evaluate(() => document.querySelector('#view').scrollTop = 9999); await p.waitForTimeout(200); await snap('08b-kontrast-tablolari-bordo');
  await p.close();

  /* CSV ilk satırları metin görüntüsü olarak da */
  const csv = fs.readFileSync(csvPath, 'utf8').replace(/^\ufeff/, '').split(/\r\n/);
  const head = csv.slice(0, 8);
  fs.writeFileSync(path.join(OUT, 'csv-ilk-satirlar.txt'), `${path.basename(csvPath)} — ${csv.length - 1} veri satırı, UTF-8 BOM, ';' ayraç\n` + head.join('\n') + '\n');
  const q = await b.newPage({ viewport: { width: 1200, height: 360 }, deviceScaleFactor: 2 });
  await q.setContent(`<body style="margin:0;padding:18px 22px;background:#0f141b;color:#e8edf4;font:14px/1.55 'DejaVu Sans Mono',monospace"><div style="color:#8fb3ff;margin-bottom:8px">İndirilen dosya: ${path.basename(csvPath)} · ${csv.length - 1} veri satırı · UTF-8 (BOM) · ayraç ";" · sentetik veri</div>${head.map(l => '<div style="white-space:pre">' + l.replace(/&/g, '&amp;').replace(/</g, '&lt;') + '</div>').join('')}</body>`);
  await q.screenshot({ path: path.join(RAW, '06-csv.png') }); jpg(path.join(RAW, '06-csv.png'), path.join(S, '06-csv-disa-aktarim-ilk-satirlar.jpg'));
  await q.close();
  return csvPath;
}

async function grids(b) {
  const p = await b.newPage({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1 });
  p.on('pageerror', e => errors.push('grid: ' + e.message));
  /* Tema × cam seviyesi ızgarası (spatial yönetici) */
  const files = [], labels = [];
  for (const t of [['light', 'Açık'], ['dark', 'Koyu'], ['burgundy', 'Bordo']]) for (const g of ['0', '1', '2', '3', '4']) {
    await p.goto(`${BASE}?layout=spatial&theme=${t[0]}&glass=${g}&backdrop=scene&perf=quality&motion=off#yonetici`); await p.waitForTimeout(700);
    const f = path.join(RAW, `grid-${t[0]}-${g}.png`); await p.screenshot({ path: f }); files.push(f); labels.push(`${t[1]} · L${g}`);
  }
  let fc = files.map((f, i) => tag(i, labels[i], 480)).join(';') + ';';
  fc += files.map((f, i) => `[v${i}]`).join('') + 'xstack=inputs=15:grid=5x3';
  ff([...files.flatMap(f => ['-i', f]), '-filter_complex', fc, '-q:v', '5', path.join(S, '09-tema-x-cam-izgarasi-spatial.jpg')]);
  /* Performans modları 2×2 (aynı durum) */
  const pf = [];
  for (const m of [['quality', 'Kalite (canlı backdrop-filter)'], ['balanced', 'Dengeli (statik buz + yüzen yüzeyde canlı blur)'], ['economy', 'Ekonomik (önceden bulanık zemin)'], ['rdp', 'RDP / ince istemci (opak)']]) {
    for (const [lay2, h] of [['spatial', 'yonetici'], ['classic', 'stok']]) {
      await p.goto(`${BASE}?layout=${lay2}&theme=light&glass=3&backdrop=scene&perf=${m[0]}&motion=off#${h}`); await p.waitForTimeout(800);
      const f = path.join(RAW, `perf-${lay2}-${m[0]}.png`); await p.screenshot({ path: f }); pf.push([lay2, f, m[1]]);
    }
  }
  for (const lay2 of ['spatial', 'classic']) {
    const fs4 = pf.filter(x => x[0] === lay2);
    const fc4 = fs4.map((x, i) => tag(i, x[2], 720)).join(';') + ';' + fs4.map((x, i) => `[v${i}]`).join('') + 'xstack=inputs=4:layout=0_0|w0_0|0_h0|w0_h0';
    ff([...fs4.flatMap(x => ['-i', x[1]]), '-filter_complex', fc4, '-q:v', '5', path.join(S, `10-performans-modlari-${lay2 === 'spatial' ? 'spatial-yonetici' : 'klasik-stok'}-L3.jpg`)]);
  }
  await p.close();
}

async function record(b, name, url, script) {
  const ctx = await b.newContext({ viewport: { width: 1280, height: 800 }, recordVideo: { dir: RAW, size: { width: 1280, height: 800 } }, acceptDownloads: true });
  const p = await ctx.newPage(); p.on('pageerror', e => errors.push(name + ': ' + e.message));
  await p.goto(url); await script(p);
  const vp = await p.video().path(); await ctx.close();
  const webm = path.join(RAW, name + '.webm'); fs.renameSync(vp, webm);
  return webm;
}
function toMp4(webm, mp4, trimStart) { ff(['-ss', String(trimStart || 0), '-i', webm, '-c:v', 'libx264', '-crf', '28', '-preset', 'slow', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', '-an', mp4]); }
function toGif(mp4, gif, width, fps) {
  const pal = gif + '.pal.png';
  ff(['-i', mp4, '-vf', `fps=${fps},scale=${width}:-1:flags=lanczos,palettegen=max_colors=128:stats_mode=diff`, pal]);
  ff(['-i', mp4, '-i', pal, '-lavfi', `fps=${fps},scale=${width}:-1:flags=lanczos[x];[x][1:v]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle`, gif]);
  fs.unlinkSync(pal);
  if (fs.statSync(gif).size > 4 * 1024 * 1024 && width > 420) return toGif(mp4, gif, width - 120, Math.max(6, fps - 2));
  return gif;
}
const wait = (p, ms) => p.waitForTimeout(ms);

async function videos(b) {
  const out = [];
  /* (a) Yönetici, spatial, animasyon açık */
  let w = await record(b, 'a-yonetici-spatial-animasyon', `${BASE}?layout=spatial&theme=light&glass=2&backdrop=scene&perf=quality&motion=on#yonetici`, async p => {
    await wait(p, 3200);
    for (const sel of ['.dock [data-go="stok"]', '.dock [data-go="finans"]', '.dock [data-go="temalar"]']) { await p.hover(sel); await wait(p, 450); }
    await p.mouse.move(700, 450);
    for (let i = 0; i < 24; i++) { await p.mouse.wheel(0, 60); await wait(p, 60); }
    await wait(p, 500); for (let i = 0; i < 24; i++) { await p.mouse.wheel(0, -60); await wait(p, 50); } await wait(p, 600);
  });
  out.push(['a-yonetici-spatial-animasyon', w, 0.3]);
  /* (b) Stok 10.000 satır kaydırma: Kalite / Ekonomik / Dengeli, aynı betik */
  const scrollClip = async p => {
    await wait(p, 600); await p.click('[data-n="10000"]'); await wait(p, 700);
    await p.evaluate(() => new Promise(done => { const vt = document.getElementById('vt'); const t0 = performance.now(); (function s(t) { vt.scrollTop += 60; if (t - t0 < 7000) requestAnimationFrame(s); else done(); })(t0); }));
    await wait(p, 300);
  };
  const bw = {};
  for (const m of ['quality', 'economy', 'balanced']) bw[m] = await record(b, `b-stok-kaydirma-${m}`, `${BASE}?layout=spatial&theme=light&glass=2&backdrop=scene&perf=${m}&motion=off&table=opaque#stok`, scrollClip);
  /* yan yana: ortak başlangıç noktası, 640 genişlik, etiketli */
  const sbs = path.join(RAW, 'b-stok-kaydirma-kalite-vs-ekonomik.webm');
  ff(['-ss', '1.4', '-t', '8', '-i', bw.quality, '-ss', '1.4', '-t', '8', '-i', bw.economy, '-filter_complex',
    `[0:v]scale=640:-1,drawbox=y=0:w=iw:h=30:color=black@0.75:t=fill,drawtext=fontfile=${FONT}:text='${lbl('KALİTE · spatial L2 · başsız Chromium, GPU yok')}':x=10:y=7:fontsize=15:fontcolor=white[a];` +
    `[1:v]scale=640:-1,drawbox=y=0:w=iw:h=30:color=black@0.75:t=fill,drawtext=fontfile=${FONT}:text='${lbl('EKONOMİK · aynı betik · aynı süre')}':x=10:y=7:fontsize=15:fontcolor=white[b];[a][b]hstack=inputs=2`, '-c:v', 'libvpx', '-b:v', '3M', '-an', sbs]);
  out.push(['b-stok-kaydirma-kalite-vs-ekonomik', sbs, 0]);
  out.push(['b2-stok-kaydirma-dengeli', bw.balanced, 1.4]);
  /* (c) Kayıtlı görünüm + filtre + CSV */
  w = await record(b, 'c-gorunum-filtre-csv', `${BASE}?layout=classic&theme=light&glass=2&backdrop=mesh&perf=balanced&motion=on#stok`, async p => {
    await p.evaluate(() => localStorage.removeItem('goymen-design-lab-views-v1'));
    await wait(p, 800);
    await p.click('#q'); await p.keyboard.type('boru', { delay: 110 }); await wait(p, 500);
    await p.selectOption('#depot', 'Mamul saha A'); await wait(p, 600);
    await p.click('[data-status="Serbest"]'); await wait(p, 700);
    await p.click('#viewName'); await p.keyboard.type('Mamul A serbest', { delay: 70 }); await wait(p, 300);
    await p.click('#viewSave'); await wait(p, 800);
    await p.selectOption('#viewSel', 'b:Kalite bekleyenler'); await wait(p, 1100);
    await p.selectOption('#viewSel', 'u:Mamul A serbest'); await wait(p, 900);
    await p.click('#colBtn'); await wait(p, 500); await p.click('[data-col="len"]'); await wait(p, 400); await p.click('[data-col="pcs"]'); await wait(p, 600);
    await p.click('#colBtn'); await wait(p, 300);
    const [dl] = await Promise.all([p.waitForEvent('download'), p.click('#csvBtn')]);
    const f = path.join(RAW, 'c-' + dl.suggestedFilename()); await dl.saveAs(f);
    const lines = fs.readFileSync(f, 'utf8').replace(/^\ufeff/, '').split(/\r\n/);
    await p.evaluate(([name, n, head]) => {
      const d = document.createElement('div');
      d.style.cssText = 'position:fixed;left:50%;bottom:24px;transform:translateX(-50%);z-index:99;background:#0f141bee;color:#e8edf4;padding:12px 16px;border-radius:12px;font:12px/1.5 monospace;max-width:92vw;box-shadow:0 12px 40px #0006';
      d.innerHTML = '<div style="color:#8fb3ff">[kayıt betiği gösterimi] İndirilen: ' + name + ' · ' + n + ' satır</div>' + head.map(l => '<div style="white-space:pre;overflow:hidden;text-overflow:ellipsis">' + l.replace(/</g, '&lt;') + '</div>').join('');
      document.body.appendChild(d);
    }, [dl.suggestedFilename(), lines.length - 1, lines.slice(0, 5)]);
    await wait(p, 2600);
  });
  out.push(['c-gorunum-filtre-csv', w, 0.3]);
  /* (d) Kompozisyon klasik ↔ spatial ve tema geçişi */
  w = await record(b, 'd-kompozisyon-tema', `${BASE}?layout=classic&theme=light&glass=2&backdrop=scene&perf=balanced&motion=on#yonetici`, async p => {
    await wait(p, 1500);
    const click = async (axis, val, ms) => { await p.click(`[data-axis="${axis}"][data-val="${val}"]`); await wait(p, ms || 1200); };
    await click('layout', 'spatial', 1600); await click('theme', 'dark'); await click('theme', 'burgundy'); await click('glass', '3');
    await click('theme', 'light'); await click('layout', 'classic', 1400); await click('theme', 'dark', 1200); await click('glass', '2'); await click('theme', 'light', 1000);
  });
  out.push(['d-kompozisyon-tema', w, 0.3]);
  const res = [];
  for (const [n, webm, trim] of out) {
    const mp4 = path.join(V, n + '.mp4'); toMp4(webm, mp4, trim);
    const gif = toGif(mp4, path.join(V, n + '.gif'), n.startsWith('b-') ? 900 : 720, 10);
    res.push({ name: n, mp4, mp4Bytes: fs.statSync(mp4).size, gif, gifBytes: fs.statSync(gif).size });
  }
  return res;
}

(async () => {
  const b = await chromium.launch();
  const csv = await shots(b);
  await grids(b);
  const vids = await videos(b);
  await b.close();
  const list = fs.readdirSync(S).map(f => ({ file: path.join(S, f), bytes: fs.statSync(path.join(S, f)).size }));
  fs.writeFileSync(path.join(OUT, 'media.json'), JSON.stringify({ createdAt: new Date().toISOString(), csv, screenshots: list, videos: vids, pageErrors: errors }, null, 1));
  console.log(JSON.stringify({ csv, screenshots: list.length, videos: vids, pageErrors: errors }, null, 1));
})();
