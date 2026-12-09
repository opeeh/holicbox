// Test programu na atrapie Spotify (bez konta i bez sieci). Najpierw ..\buduj.ps1, potem: node test.mjs [--zostaw]
// Program dostaje wlasny folder danych i port 3043, wiec nie rusza ustawien ani logowania uzytkownika.
import { createServer } from 'node:http';
import { spawn } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { atrapaTwitcha } from './atrapa-twitch.mjs';

const exe = join(dirname(fileURLToPath(import.meta.url)), '..', 'dist', 'SongRequest.exe');
const dane = mkdtempSync(join(tmpdir(), 'sr-test-'));
const id = (n) => String(n).padStart(22, 'A');
const utwor = (n, tytul, min = 3) => ({ id: id(n), uri: 'spotify:track:' + id(n), name: tytul, artists: [{ name: 'Zespol' }], duration_ms: min * 60000, explicit: false });
const baza = { [id(1)]: utwor(1, 'Pierwszy'), [id(2)]: utwor(2, 'Drugi'), [id(3)]: utwor(3, 'Za dlugi', 20), [id(4)]: utwor(4, 'Zakazany') };
let teraz = 'tlo', kolejka = [], pominiecia = 0, urzadzenie = true, postep = 1000;
let raz401 = 0, zakazKolejki = false, wydanie = { tag_name: 'v0.0.1', html_url: 'https://github.com/opeeh/holicbox/releases/tag/v0.0.1' };
baza.tlo = utwor('tlo', 'Z playlisty');
baza[id(5)] = utwor(5, 'Piaty');
// przypadek ze streamu: goscinny udzial stoi w wynikach przed wlasciwym utworem
const z = (n, tytul, ...kto) => ({ ...utwor(n, tytul), artists: kto.map((name) => ({ name })) });
baza[id(6)] = z(6, 'KAMIKAZE', 'Mata', 'Skolim');
baza[id(7)] = z(7, 'Temperatura - Remix', 'Skolim');
baza[id(8)] = z(8, 'Temperatura', 'Skolim');
baza[id(9)] = z(9, 'Źdźbło łąki', 'Żółw');

const atrapa = createServer((q, r) => {
  const u = new URL(q.url, 'http://x');
  const json = (o, kod = 200) => { r.writeHead(kod, { 'content-type': 'application/json' }); r.end(JSON.stringify(o)); };
  if (u.pathname === '/wydanie') return json(wydanie);
  if (u.pathname === '/api/token') return json({ access_token: 'a', refresh_token: 'r', expires_in: 3600 });
  if (u.pathname === '/v1/search') {
    if (raz401 > 0) { raz401--; return json({ error: { status: 401, message: 'The access token expired' } }, 401); }
    // jak Spotify: wystarczy dowolne slowo, kolejnosc z bazy (czyli niekoniecznie najlepsze na poczatku)
    const slowa = u.searchParams.get('q').toLowerCase().replace(/(artist|track):/g, ' ').split(/\s+/);
    const items = Object.values(baza).filter((t) => slowa.some((s) => (t.name + ' ' + t.artists.map((a) => a.name).join(' ')).toLowerCase().includes(s)));
    return json({ tracks: { items: items.slice(0, 10) } });
  }
  if (u.pathname.startsWith('/v1/tracks/')) return json(baza[u.pathname.split('/').pop()] ?? {}, baza[u.pathname.split('/').pop()] ? 200 : 404);
  if (u.pathname === '/v1/me/player/queue') {
    if (q.method === 'GET') return json({ queue: kolejka.map((i) => baza[i]) });
    if (zakazKolejki) return json({ error: { status: 403, message: 'Restriction violated' } }, 403);
    kolejka.push(u.searchParams.get('uri').split(':').pop()); r.writeHead(204); return r.end();
  }
  if (u.pathname === '/v1/me/player/next') { pominiecia++; teraz = kolejka.shift() ?? 'tlo'; postep = 1000; r.writeHead(204); return r.end(); }
  if (u.pathname === '/v1/me/player/currently-playing') {
    if (!urzadzenie || !teraz) { r.writeHead(204); return r.end(); }
    return json({ is_playing: true, progress_ms: postep, item: baza[teraz] });
  }
  json({}, 404);
});
await new Promise((ok) => atrapa.listen(0, '127.0.0.1', ok));
const A = 'http://127.0.0.1:' + atrapa.address().port;
const P = 'http://127.0.0.1:3043';
const tw = await atrapaTwitcha();
const uruchom = () => spawn(exe, ['--bez-ikony'], { env: { ...process.env, SR_DANE: dane, SR_PORT: '3043', SR_API: A + '/v1', SR_KONTA: A, SR_BEZ_PRZEGLADARKI: '1', SR_AKT_URL: A + '/wydanie', ...tw.env } });
let program = uruchom();

const czekaj = (ms) => new Promise((ok) => setTimeout(ok, ms));
const post = async (sciezka, f = {}, naglowki = { 'X-SR': '1' }) => {
  const o = await fetch(P + sciezka, { method: 'POST', headers: naglowki, body: new URLSearchParams(f) });
  const t = await o.text();
  try { return { kod: o.status, ...JSON.parse(t) }; } catch { return { kod: o.status, surowe: t }; }
};
const doczekaj = async (warunek) => { for (let i = 0; i < 60; i++) { if (await warunek()) return true; await czekaj(200); } return false; };
const stan = async () => (await fetch(P + '/api/stan')).json();
let bledy = 0;
const sprawdz = (nazwa, warunek, szczegol) => {
  console.log((warunek ? 'OK   ' : 'BLAD ') + nazwa + (warunek ? '' : '  ' + JSON.stringify(szczegol)));
  if (!warunek) bledy++;
};
const prosba = (tekst, kto = 'widz1') => post('/api/prosba', { kto, tekst });

try {
  for (let i = 0; i < 50; i++) { try { await stan(); break; } catch { await czekaj(100); } }
  sprawdz('panel odpowiada', await fetch(P + '/').then((o) => o.text()).then((t) => t.includes('class="autor"') && t.includes('https://www.twitch.tv/opeh') && !t.includes('{{NAZWA}}')));
  sprawdz('ikona okna', (await fetch(P + '/favicon.ico')).headers.get('content-type') === 'image/x-icon');
  sprawdz('bez logowania odmawia', (await prosba('Pierwszy')).ok === false);
  sprawdz('POST bez naglowka X-SR = 403', (await post('/api/pomin', {}, {})).kod === 403);
  sprawdz('zly Client ID odrzucony', (await post('/api/ustawienia', { clientId: 'krotki', jezyk: 'pl' })).ok === false);
  await post('/api/ustawienia', { clientId: 'a'.repeat(32), maxNaOsobe: '2', zablokowane: 'zakazany', jezyk: 'pl' });
  const adres = new URL((await post('/api/zaloguj')).tekst);
  sprawdz('adres logowania z PKCE i 127.0.0.1', adres.searchParams.get('code_challenge_method') === 'S256' && adres.searchParams.get('redirect_uri') === P + '/callback', adres.href);
  sprawdz('obcy state odrzucony', (await (await fetch(P + '/callback?code=x&state=zly')).text()).includes('od nowa'));
  await fetch(P + '/callback?code=x&state=' + adres.searchParams.get('state'));
  sprawdz('po powrocie zalogowany, ok. 6 miesiecy', await stan().then((s) => s.zalogowany && s.dni > 175));
  sprawdz('token nie lezy jawnie', !readFileSync(join(dane, 'token.dat')).toString('latin1').includes('odswiezania'));

  urzadzenie = false;
  let w = await prosba('Pierwszy');
  sprawdz('brak odtwarzacza: czytelna odmowa', !w.ok && w.tekst.includes('Włącz odtwarzanie'), w);
  urzadzenie = true;
  sprawdz('pierwsza prosba od razu staje sie nastepnym w Spotify', (w = await prosba('Pierwszy')).ok && kolejka.join() === id(1), { w, kolejka });
  sprawdz('duplikat odrzucony', !(w = await prosba('Pierwszy', 'widz2')).ok, w);
  sprawdz('link z intl-pl dziala', (w = await prosba(`https://open.spotify.com/intl-pl/track/${id(2)}?si=x`)).ok, w);
  sprawdz('limit na osobe', !(w = await prosba('Za dlugi')).ok && w.tekst.includes('w kolejce'), w);
  sprawdz('za dlugi odrzucony', !(w = await prosba('Za dlugi', 'widz3')).ok && w.tekst.includes('dłuższy'), w);
  sprawdz('zablokowany odrzucony', !(w = await prosba('Zakazany', 'widz3')).ok && w.tekst.includes('zablokowany'), w);
  sprawdz('link do playlisty odrzucony', !(w = await prosba('https://open.spotify.com/playlist/abc', 'widz3')).ok, w);
  sprawdz('nieznany tytul odrzucony', !(w = await prosba('nie ma takiego', 'widz3')).ok && w.tekst.includes('Nie znalazłem'), w);
  w = await post('/api/prosba', { kto: 'widz3', tekst: 'nie ma', format: 'sb' });
  sprawdz('format dla Streamer.bota, czat domyslnie wylaczony', w.surowe === 'NIE\n', w);

  const szukaj = async (tekst) => (await post('/api/szukaj', { tekst })).tekst;
  for (const [fraza, oczekiwane] of [
    ['Skolim Temperatura', 'Skolim – Temperatura'], ['temperatura skolim', 'Skolim – Temperatura'],
    ['Skolim - Temperatura', 'Skolim – Temperatura'], ['Temperatura - Skolim', 'Skolim – Temperatura'],
    ['skolim temperatra', 'Skolim – Temperatura'], ['skolim temperatura remix', 'Skolim – Temperatura - Remix'],
    ['mata kamikaze', 'Mata – KAMIKAZE'], ['zolw zdzblo laki', 'Żółw – Źdźbło łąki'],
    ['skolim cos zupelnie innego', 'Nie znalazłem'],
  ]) { const wynik = await szukaj(fraza); sprawdz('szukanie: ' + fraza, wynik.startsWith(oczekiwane), wynik); }

  const tytuly = async () => (await stan()).kolejka.map((p) => p.tytul).join(',');
  await prosba('Piaty', 'widz4');
  let s = await stan();
  sprawdz('kolejka: 3 pozycje z autorami', s.kolejka.length === 3 && s.kolejka[2].kto === 'widz4', s.kolejka);
  await post('/api/przesun', { nr: s.kolejka[2].nr, krok: '0' });
  sprawdz('na poczatek czekajacych (za tym w Spotify)', (await tytuly()) === 'Pierwszy,Piaty,Drugi', await tytuly());
  await post('/api/przesun', { nr: s.kolejka[2].nr, krok: '1' });
  sprawdz('nizej', (await tytuly()) === 'Pierwszy,Drugi,Piaty', await tytuly());
  await post('/api/usun', { nr: s.kolejka[2].nr });
  sprawdz('usuniety znika od razu', (await tytuly()) === 'Pierwszy,Drugi', await tytuly());

  program.kill(); await czekaj(500); program = uruchom();
  for (let i = 0; i < 50; i++) { try { await stan(); break; } catch { await czekaj(100); } }
  sprawdz('kolejka przetrwala restart', (await tytuly()) === 'Pierwszy,Drugi', await tytuly());

  s = await stan();
  sprawdz('Spotify ma zawsze tylko jeden nastepny, bez dublowania po restarcie', kolejka.join() === id(1) && s.kolejka[0].wSpotify && !s.kolejka[1].wSpotify, { kolejka, s: s.kolejka });
  sprawdz('podanego nie da sie przesunac', (await post('/api/przesun', { nr: s.kolejka[0].nr, krok: '1' })).ok === false);
  teraz = kolejka.shift(); postep = 1000;
  await czekaj(4000);
  s = await stan();
  sprawdz('teraz gra Pierwszy od widz1', s.teraz?.tytul === 'Pierwszy' && s.teraz?.kto === 'widz1' && s.kolejka.length === 1, s);
  await post('/api/pomin');
  await czekaj(4000);
  s = await stan();
  sprawdz('Pomin: gra nastepny od widzow', s.teraz?.tytul === 'Drugi' && pominiecia === 1, s);
  sprawdz('historia: pominiety i usuniety', s.historia[0]?.status === 'pominięty' && s.historia[1]?.status === 'usunięty', s.historia);

  await prosba('Piaty', 'widz4');
  await post('/api/usun', { nr: (await stan()).kolejka[0].nr });  // juz podany do Spotify
  teraz = kolejka.shift(); postep = 1000;
  await czekaj(4000);
  sprawdz('usuniety po podaniu zostaje pominiety', pominiecia === 2 && teraz === 'tlo', { pominiecia, teraz });

  await prosba('Pierwszy', 'widz5');
  await prosba('Drugi', 'widz6');
  await post('/api/usun', { nr: (await stan()).kolejka[0].nr });
  teraz = kolejka.shift(); postep = 1000;          // usuniety zaczyna grac
  await czekaj(4000);
  sprawdz('po usunietym gra nastepny od widzow, nie playlista', teraz === id(2) && pominiecia === 3, { teraz, kolejka });

  await czekaj(3500);                               // program widzi, ze gra juz Drugi
  await prosba('Piaty', 'widz7');
  kolejka = [];                                     // Spotify zgubilo swoja kolejke
  for (const inny of [id(6), id(7), id(8)]) { teraz = inny; await czekaj(3500); }
  sprawdz('zgubiony utwor podany jeszcze raz', kolejka.join() === id(5), kolejka);
  teraz = kolejka.shift(); postep = 1000;
  await czekaj(4000);
  teraz = 'tlo';
  await czekaj(4000);

  // ---------- aktualizacje ----------
  await czekaj(1500);
  s = await stan();
  sprawdz('aktualizacje: starsze wydanie nie wyswietla paska, wersja znana', s.aktualizacja === null && /^\d+\.\d+\.\d+$/.test(s.wersja), s);
  wydanie = { tag_name: 'v9.1.0', html_url: 'https://github.com/opeeh/holicbox/releases/tag/v9.1.0' };
  await post('/api/ustawienia', { sprawdzajAktualizacje: '0' });
  await post('/api/ustawienia', { sprawdzajAktualizacje: '1' });
  sprawdz('aktualizacje: nowsze wydanie daje pasek z linkiem do GitHuba', await doczekaj(async () => (await stan()).aktualizacja?.wersja === '9.1.0'), (await stan()).aktualizacja);
  await post('/api/ustawienia', { sprawdzajAktualizacje: '0' });
  sprawdz('aktualizacje: wylaczone nie pokazuja paska', (await stan()).aktualizacja === null);
  wydanie = { tag_name: 'v9.2.0', html_url: 'https://zlosliwa.example/x' };
  await post('/api/ustawienia', { sprawdzajAktualizacje: '1' });
  await czekaj(1500);
  sprawdz('aktualizacje: obcy adres odrzucony', (await stan()).aktualizacja === null, (await stan()).aktualizacja);
  await post('/api/ustawienia', { sprawdzajAktualizacje: '0' });

  // ---------- awarie ----------
  sprawdz('panelu nie da sie osadzic w ramce', (await fetch(P + '/')).headers.get('x-frame-options') === 'DENY');
  raz401 = 1;
  sprawdz('wygasly dostep: odswieza i ponawia', (await post('/api/szukaj', { tekst: 'Piaty' })).tekst.includes('Piaty') && raz401 === 0);
  sprawdz('same emotki nie biora przypadkowego utworu', (await post('/api/szukaj', { tekst: '🔥🔥' })).tekst.startsWith('Nie znalazłem'));
  zakazKolejki = true;
  w = await prosba('Pierwszy', 'pechowy');
  sprawdz('Spotify odmawia kolejki: prosba odrzucona, nic nie zostaje', !w.ok && (await stan()).kolejka.length === 0, w);
  zakazKolejki = false;
  await prosba('Pierwszy', 'a1');
  await prosba('Drugi', 'a2');
  await post('/api/pomin');
  await post('/api/pomin');
  s = await stan();
  sprawdz('dwa razy Pomin z rzedu: gra drugi od widzow', s.teraz?.tytul === 'Drugi' && s.teraz?.kto === 'a2' && s.kolejka.length === 0, s);
  teraz = 'tlo'; await czekaj(3500);
  await prosba('Piaty', 'a3');
  baza.lokalny = { id: null, uri: 'spotify:local:x', name: 'Plik z dysku', artists: [{ name: 'Ja' }], duration_ms: 60000, explicit: false };
  teraz = 'lokalny'; await czekaj(3500);
  s = await stan();
  sprawdz('plik lokalny nie udaje utworu od widza', s.teraz?.tytul === 'Plik z dysku' && !s.teraz?.kto && s.kolejka.length === 1, s);
  teraz = kolejka.shift(); await czekaj(3500);
  teraz = 'tlo'; await czekaj(3500);

  // ---------- Twitch wprost ----------
  s = await stan();
  sprawdz('Twitch: dostepny, domyslnie bez drogi', s.twitch.dostepny && !s.twitch.polaczony && s.ustawienia.droga === '', s.twitch);
  w = await post('/api/twitch/zaloguj');
  sprawdz('Twitch: kod i adres do potwierdzenia', w.ok && w.tekst.startsWith('https://www.twitch.tv/activate') && (await stan()).twitch.kod === 'ABCD-EFGH', w);
  tw.zgoda = true;
  sprawdz('Twitch: po zgodzie polaczony', await doczekaj(async () => (await stan()).twitch.polaczony));
  sprawdz('Twitch: token nie lezy jawnie', !readFileSync(join(dane, 'twitch.dat')).toString('latin1').includes('odswiez-'));
  sprawdz('Twitch: bez wybranej drogi nic nie zaklada', tw.nagrody.length === 0);
  await post('/api/ustawienia', { droga: 'twitch', odpisujNaCzacie: '1', maxNaOsobe: '0' });
  sprawdz('Twitch: nasluchuje', await doczekaj(async () => (await stan()).twitch.nasluchuje), (await stan()).twitch);
  const n = tw.nagrody[0];
  sprawdz('Twitch: nagroda z tekstem i kolejka nagrod', n?.title === 'Song Request' && n.cost === 50 && n.is_user_input_required && n.should_redemptions_skip_request_queue === false, n);
  sprawdz('przed pierwsza prosba: niesprawdzone', (await stan()).ustawienia.sprawdzone === false);
  sprawdz('Twitch: dwie subskrypcje', tw.subskrypcje.map((x) => x.type).sort().join() === 'channel.channel_points_custom_reward_redemption.add,channel.chat.message', tw.subskrypcje);
  const odbior = (idw, tekst) => tw.zdarzenie('channel.channel_points_custom_reward_redemption.add', { id: idw, user_name: 'Kupujacy', user_input: tekst, reward: { id: n.id } });
  odbior('r1', 'Skolim Temperatura');
  sprawdz('Twitch: nagroda dodaje utwor i zalicza', await doczekaj(() => tw.wymiany.some((x) => x.id === 'r1' && x.status === 'FULFILLED')) && (await tytuly()).includes('Temperatura'), tw.wymiany);
  sprawdz('po udanej prosbie: sprawdzone', (await stan()).ustawienia.sprawdzone === true);
  odbior('r2', 'nie ma takiego');
  sprawdz('Twitch: nieudana prosba oddaje punkty', await doczekaj(() => tw.wymiany.some((x) => x.id === 'r2' && x.status === 'CANCELED')), tw.wymiany);
  const pisze = (tekst, extra = {}) => tw.zdarzenie('channel.chat.message', { chatter_user_name: 'Piszacy', message: { text: tekst }, ...extra });
  const przed = tw.czat.length;
  pisze('!srebro to nie komenda');
  pisze('!sr mata kamikaze', { source_broadcaster_user_id: 'obcy' });
  pisze('!sr mata kamikaze');
  sprawdz('Twitch: !sr dodaje i odpisuje', await doczekaj(async () => (await tytuly()).includes('KAMIKAZE')) && tw.czat.length === przed + 1 && tw.czat.at(-1).startsWith('@Piszacy '), tw.czat);
  pisze('!sr zolw zdzblo');
  await czekaj(800);
  sprawdz('Twitch: !sr ma przerwe na osobe', !(await tytuly()).includes('łąki'));
  const przedPodwojna = tw.czat.length;
  await post('/api/prosba', { kto: 'Podwojny', tekst: 'skolim temperatura remix', format: 'sb' });
  tw.zdarzenie('channel.chat.message', { chatter_user_name: 'Podwojny', message: { text: '!sr skolim temperatura remix' } });
  await czekaj(800);
  sprawdz('ta sama wiadomosc ze Streamer.bota i Twitcha: raz, bez odmowy na czacie', (await tytuly()).split(',').filter((t) => t.includes('Remix')).length === 1 && tw.czat.length === przedPodwojna, tw.czat);

  await post('/api/ustawienia', { twitchNazwa: 'Muzyka', twitchKoszt: '120' });
  sprawdz('Twitch: zmiana nazwy i kosztu poprawia te sama nagrode', await doczekaj(() => tw.nagrody.length === 1 && tw.nagrody[0].title === 'Muzyka' && tw.nagrody[0].cost === 120), tw.nagrody);
  await post('/api/ustawienia', { twitchNazwa: 'Zajeta' });
  sprawdz('Twitch: zajeta nazwa nie odcina obecnej nagrody', await doczekaj(async () => { const x = (await stan()); return x.twitch.nasluchuje && x.twitch.uwaga.includes('inną nagrodę') && x.ustawienia.twitchNagrodaId === tw.nagrody[0].id; }) && tw.nagrody[0].title === 'Muzyka', (await stan()).twitch);
  await post('/api/ustawienia', { twitchNazwa: 'Muzyka' });
  sprawdz('Twitch: po powrocie do wolnej nazwy bez uwag', await doczekaj(async () => { const x = (await stan()).twitch; return x.nasluchuje && x.uwaga === ''; }), (await stan()).twitch);
  await post('/api/ustawienia', { droga: 'sb' });
  sprawdz('Twitch: przejscie na Streamer.bota wylacza nagrode', tw.nagrody[0].is_enabled === false, tw.nagrody);
  sprawdz('zmiana drogi zeruje sprawdzenie', (await stan()).ustawienia.sprawdzone === false);
  await post('/api/prosba', { kto: 'sbowy', tekst: 'Piaty', format: 'sb' });
  sprawdz('kreator widzi, ze Streamer.bot sie odezwal', /^\d\d:\d\d:\d\d$/.test((await stan()).sbOstatnio));
  tw.odmowaPunktow = true;
  await post('/api/ustawienia', { droga: 'twitch' });
  sprawdz('Twitch: bez punktow kanalu dziala samo !sr', await doczekaj(async () => { const x = (await stan()).twitch; return x.nasluchuje && x.uwaga.includes('!sr'); }), (await stan()).twitch);
  tw.odmowaPunktow = false;
  await post('/api/ustawienia', { droga: 'sb' });
  tw.nagrody[0].is_paused = true;
  const wymiana = (idw, tekst, minutTemu) => ({ id: idw, reward: { id: tw.nagrody[0].id }, user_name: 'Zalegly_' + idw, user_input: tekst, redeemed_at: new Date(Date.now() - minutTemu * 60000).toISOString() });
  tw.zalegle = [wymiana('z1', '!sr zolw zdzblo', 1), wymiana('z2', 'Piaty', 60)];
  await post('/api/ustawienia', { droga: 'twitch' });
  sprawdz('Twitch: swieza zalegla wymiana dodana, stara zwrocona', await doczekaj(async () => tw.wymiany.some((x) => x.id === 'z1' && x.status === 'FULFILLED') && tw.wymiany.some((x) => x.id === 'z2' && x.status === 'CANCELED') && (await tytuly()).includes('łąki')), tw.wymiany);
  sprawdz('Twitch: wstrzymana nagroda wraca po starcie', tw.nagrody[0].is_paused === false, tw.nagrody);
  const ile = async () => (await stan()).kolejka.length;
  const przedPowtorka = await ile();
  odbior('z1', 'Skolim Temperatura');
  tw.zdarzenie('channel.chat.message', { chatter_user_name: 'Nagrodowy', message: { text: '!sr pierwszy' }, channel_points_custom_reward_id: tw.nagrody[0].id });
  await czekaj(1000);
  sprawdz('Twitch: ta sama wymiana i tekst nagrody na czacie nie dodaja drugi raz', (await ile()) === przedPowtorka, await tytuly());
  tw.zalegle = [];
  tw.gniazdo.destroy();
  await czekaj(500);
  sprawdz('Twitch: po zerwaniu wraca w kilka sekund', await doczekaj(async () => (await stan()).twitch.nasluchuje), (await stan()).twitch);
  await post('/api/twitch/wyloguj');
  sprawdz('Twitch: odlaczenie', !(await stan()).twitch.polaczony);
  await post('/api/ustawienia', { gotowe: '1' });
  sprawdz('kreator: zapamietane zakonczenie', (await stan()).ustawienia.gotowe === true);

  await post('/api/ustawienia', { jezyk: 'en' });
  sprawdz('angielski: stan', (await stan()).jezyk === 'en');
  const poEn = await prosba('', 'widz9');
  sprawdz('angielski: odpowiedz dla widza', poEn.tekst === 'Type a title or paste a Spotify link.', poEn);
  sprawdz('angielski: instrukcja startuje po angielsku', (await (await fetch(P + '/instrukcja')).text()).includes("ustaw('en')"));
  await post('/api/ustawienia', { jezyk: 'pl' });
  sprawdz('widok doku', (await fetch(P + '/dok')).status === 200);
  const instr = await (await fetch(P + '/instrukcja')).text();
  sprawdz('instrukcja z adresem powrotnym', instr.includes(new URL('/callback', P).href) && !instr.includes('{{'));
  const zrzuty = [...instr.matchAll(/src="(\/instrukcja\/[^"]+)"/g)].map(m => m[1]);
  const typy = await Promise.all(zrzuty.map(async z => (await fetch(P + z)).headers.get('content-type')));
  sprawdz('zrzuty instrukcji', zrzuty.length === 12 && typy.every(t => t.startsWith('image/jpeg')));
  sprawdz('kod akcji dla Streamer.bota', (await (await fetch(P + '/akcja-sb')).text()).includes('CPHInline'));
  sprawdz('obcy plik instrukcji', (await fetch(P + '/instrukcja/../ustawienia.json')).status === 404);

  if (process.argv.includes('--zostaw')) {
    await prosba('Pierwszy', 'kasia_k');
    await prosba('Drugi', 'marek');
    console.log('Program dziala dalej na ' + P + ' (Ctrl+C konczy).');
    await new Promise(() => {});
  }
} finally {
  program.kill();
  atrapa.close();
  tw.zamknij();
  await czekaj(300);
  rmSync(dane, { recursive: true, force: true });
}
console.log(bledy ? `NIEUDANE: ${bledy}` : 'WSZYSTKO OK');
process.exitCode = bledy ? 1 : 0;
