// GitHub deposu ("kullanici/depo"). Boş bırakılırsa kullanici.github.io/depo adresinden kendiliğinden bulunur; özel alan adında elle yazın.
const REPO = 'anilaras/openemu-desktop';

const SYSTEMS = [
  ['3DO', '4DO'], ['Amiga', 'PUAE'], ['Arcade', 'FinalBurn Neo'], ['Atari 2600', 'Stella'], ['Atari 5200', 'a5200'], ['Atari 7800', 'ProSystem'], ['Atari 8-bit', 'Atari800'], ['Atari Jaguar', 'Virtual Jaguar'], ['Atari Lynx', 'Mednafen Lynx'],
  ['ColecoVision', 'Gearcoleco'], ['Commodore 64', 'VICE'], ['DOS', 'DOSBox Pure'], ['Dreamcast', 'Flycast'], ['Famicom Disk System', 'Nestopia'],
  ['Game Boy / Game Boy Color', 'Gambatte'], ['Game Boy Advance', 'mGBA'], ['Game Gear', 'Genesis Plus GX'], ['GameCube', 'Dolphin'], ['Intellivision', 'FreeIntv'], ['MSX', 'blueMSX'], ['NeoGeo Pocket', 'Mednafen NeoPop'],
  ['Nintendo (NES) / Famicom', 'Nestopia'], ['Nintendo 3DS', 'Azahar'], ['Nintendo 64', 'Mupen64Plus'], ['Nintendo DS', 'DeSmuME'], ['Odyssey² / Videopac+', 'O2EM'], ['PC-FX', 'Mednafen PC-FX'], ['Pokémon mini', 'PokeMini'], ['SG-1000', 'Genesis Plus GX'],
  ['Sega 32X', 'picodrive'], ['Sega CD / Mega-CD', 'Genesis Plus GX'], ['Sega Genesis / Mega Drive', 'Genesis Plus GX'], ['Sega Master System', 'Genesis Plus GX'], ['Sega Saturn', 'Mednafen Saturn'],
  ['Sony PlayStation', 'Mednafen PSX'], ['Sony PlayStation 2', 'LRPS2'], ['Sony PSP', 'PPSSPP'], ['Super Nintendo (SNES)', 'SNES9x'], ['Supervision', 'Potator'], ['TurboGrafx-16 / PC Engine', 'Mednafen PCE'], ['TurboGrafx-CD / PC Engine CD', 'Mednafen PCE'],
  ['Vectrex', 'VecXGL'], ['Virtual Boy', 'Mednafen VB'], ['VMU', 'VeMUlator'], ['Wii', 'Dolphin'], ['WonderSwan', 'Mednafen WonderSwan'],
];

const $$ = s => [...document.querySelectorAll(s)];

// ---- Bağlantılar ----
function repo() {
  if (REPO) return REPO;
  const m = location.hostname.match(/^([^.]+)\.github\.io$/); if (!m) return null;
  return m[1] + '/' + (location.pathname.split('/')[1] || location.hostname);
}
const slug = repo();
if (slug) {
  const base = 'https://github.com/' + slug;
  $$('[data-file]').forEach(a => a.href = `${base}/releases/latest/download/${a.dataset.file}`);
  $$('[data-repo]').forEach(a => a.href = base + a.dataset.repo);
  fetch(`https://api.github.com/repos/${slug}/releases/latest`).then(r => r.ok ? r.json() : null).then(r => { if (r) $$('.version').forEach(e => { e.textContent = r.tag_name; e.href = r.html_url; e.hidden = false; }); }).catch(() => {});
}
// Ziyaretçinin sistemine uyan indirme düğmesi öne çıkar.
if (/linux/i.test(navigator.userAgent) && !/android/i.test(navigator.userAgent)) document.querySelector('.downloads').classList.add('linux');

// ---- Sistem listesi ----
document.querySelector('.systems').innerHTML = SYSTEMS.map(([n, c]) => `<li><b>${n}</b><small>${c}</small></li>`).join('');

// ---- Ekran görüntüleri ----
const main = document.getElementById('shot');
$$('.thumbs button').forEach(b => b.addEventListener('click', () => {
  $$('.thumbs button').forEach(x => x.setAttribute('aria-pressed', x === b)); main.src = b.dataset.src; main.alt = b.getAttribute('aria-label');
}));

// ---- Kaydırınca beliren bölümler ----
if ('IntersectionObserver' in window) {
  const io = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { threshold: 0.2 });
  $$('.controls').forEach(e => { e.classList.add('wait'); io.observe(e); });
}

// ---- Dil (İngilizce metin sayfada, Türkçesi data-tr içinde) ----
const texts = $$('[data-tr]').map(e => [e, e.innerHTML, e.dataset.tr]);
function setLang(l) {
  document.documentElement.lang = l; texts.forEach(([e, en, tr]) => e.innerHTML = l === 'tr' ? tr : en);
  if (slug) $$('[data-repo-tr]').forEach(a => a.href = 'https://github.com/' + slug + (l === 'tr' ? a.dataset.repoTr : a.dataset.repo));
  $$('.lang button').forEach(b => b.setAttribute('aria-pressed', b.dataset.lang === l));
}
let saved = null; try { saved = localStorage.getItem('lang'); } catch {}
setLang(saved || (navigator.language.startsWith('tr') ? 'tr' : 'en'));
$$('.lang button').forEach(b => b.addEventListener('click', () => { setLang(b.dataset.lang); try { localStorage.setItem('lang', b.dataset.lang); } catch {} }));

// ---- Ziyaret istatistikleri ----
// Google Analytics yalnızca ziyaretçi kabul ederse yüklenir; reddederse Google'a istek gitmez. Depoyu kopyalayanların siteleri
// sayılmasın diye yalnızca aşağıdaki adreslerde çalışır.
const GA = { id: 'G-HE22KPQDFC', hosts: ['anilaras.com.tr', 'www.anilaras.com.tr', 'anilaras.github.io'] };
if (GA.hosts.includes(location.hostname)) {
  const bar = document.querySelector('.consent'); let loaded = false, choice = null;
  try { choice = localStorage.getItem('analytics'); } catch {}
  const start = () => {
    window['ga-disable-' + GA.id] = false; if (loaded) return; loaded = true;
    window.dataLayer = window.dataLayer || []; window.gtag = function () { dataLayer.push(arguments); };
    gtag('js', new Date()); gtag('config', GA.id, { allow_google_signals: false, allow_ad_personalization_signals: false });
    const s = document.createElement('script'); s.async = true; s.src = 'https://www.googletagmanager.com/gtag/js?id=' + GA.id; document.head.append(s);
  };
  const stop = () => {
    window['ga-disable-' + GA.id] = true;
    // Google çerezi alan adının tamamına yazar.
    document.cookie.split('; ').map(c => c.split('=')[0]).filter(n => n.startsWith('_ga')).forEach(n => ['', '; domain=' + location.hostname.replace(/^www\./, '')].forEach(d => document.cookie = `${n}=; path=/${d}; max-age=0`));
    if (loaded) location.reload(); // yüklenmiş betik de gitsin
  };
  $$('[data-consent]').forEach(b => b.addEventListener('click', () => { choice = b.dataset.consent; try { localStorage.setItem('analytics', choice); } catch {} bar.hidden = true; choice === 'yes' ? start() : stop(); }));
  document.querySelector('.privacy').hidden = false; document.querySelector('.cookies').addEventListener('click', () => { bar.hidden = false; bar.querySelector('button').focus(); });
  if (choice === 'yes') start(); else if (choice !== 'no') bar.hidden = false;
}
