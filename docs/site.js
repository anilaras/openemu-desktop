// GitHub deposu ("kullanici/depo"). Boş bırakılırsa kullanici.github.io/depo adresinden kendiliğinden bulunur; özel alan adında elle yazın.
const REPO = 'anilaras/openemu-desktop';

const SYSTEMS = [
  ['Amiga', 'PUAE'], ['Atari 2600', 'Stella'], ['Atari 5200', 'a5200'], ['Atari 7800', 'ProSystem'], ['Atari Lynx', 'Mednafen Lynx'], ['ColecoVision', 'Gearcoleco'], ['DOS', 'DOSBox Pure'], ['Famicom Disk System', 'Nestopia'],
  ['Game Boy / Game Boy Color', 'Gambatte'], ['Game Boy Advance', 'mGBA'], ['Game Gear', 'Genesis Plus GX'], ['GameCube', 'Dolphin'], ['Intellivision', 'FreeIntv'], ['NeoGeo Pocket', 'Mednafen NeoPop'],
  ['Nintendo (NES) / Famicom', 'Nestopia'], ['Nintendo 3DS', 'Azahar'], ['Nintendo 64', 'Mupen64Plus'], ['Nintendo DS', 'DeSmuME'], ['Odyssey² / Videopac+', 'O2EM'], ['PC-FX', 'Mednafen PC-FX'], ['SG-1000', 'Genesis Plus GX'],
  ['Sega 32X', 'picodrive'], ['Sega CD / Mega-CD', 'Genesis Plus GX'], ['Sega Genesis / Mega Drive', 'Genesis Plus GX'], ['Sega Master System', 'Genesis Plus GX'], ['Sega Saturn', 'Mednafen Saturn'],
  ['Sony PlayStation', 'Mednafen PSX'], ['Sony PSP', 'PPSSPP'], ['Super Nintendo (SNES)', 'SNES9x'], ['TurboGrafx-16 / PC Engine', 'Mednafen PCE'], ['TurboGrafx-CD / PC Engine CD', 'Mednafen PCE'],
  ['Vectrex', 'VecXGL'], ['Virtual Boy', 'Mednafen VB'], ['Wii', 'Dolphin'], ['WonderSwan', 'Mednafen WonderSwan'],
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