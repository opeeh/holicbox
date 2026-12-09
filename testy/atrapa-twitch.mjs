// Atrapa Twitcha do testow: logowanie kodem, Helix i EventSub WebSocket na 127.0.0.1 (bez bibliotek).
import { createServer } from 'node:http';
import { createHash } from 'node:crypto';

export async function atrapaTwitcha() {
  const t = {
    zgoda: false, nagrody: [], subskrypcje: [], wymiany: [], zalegle: [], czat: [], gniazdo: null, odmowaPunktow: false, numer: 0,
    wyslij(wiadomosc) { // ramka tekstowa od serwera (bez maski)
      const d = Buffer.from(JSON.stringify(wiadomosc));
      const n = d.length < 126 ? Buffer.from([0x81, d.length]) : Buffer.from([0x81, 126, d.length >> 8, d.length & 255]);
      t.gniazdo.write(Buffer.concat([n, d]));
    },
    zdarzenie(typ, event) {
      t.wyslij({ metadata: { message_id: 'm' + ++t.numer, message_type: 'notification', subscription_type: typ }, payload: { event } });
    },
  };
  const serwer = createServer(async (q, r) => {
    const u = new URL(q.url, 'http://x');
    let tresc = '';
    for await (const c of q) tresc += c;
    const json = (o, kod = 200) => { r.writeHead(kod, { 'content-type': 'application/json' }); r.end(JSON.stringify(o)); };
    const f = new URLSearchParams(tresc);
    if (u.pathname === '/oauth2/device') return json({ device_code: 'urz', user_code: 'ABCD-EFGH', verification_uri: 'https://www.twitch.tv/activate?device-code=ABCD-EFGH', interval: 1, expires_in: 60 });
    if (u.pathname === '/oauth2/token') {
      if (f.get('grant_type') !== 'refresh_token' && !t.zgoda) return json({ status: 400, message: 'authorization_pending' }, 400);
      return json({ access_token: 'dostep', refresh_token: 'odswiez-' + ++t.numer });
    }
    if (q.headers.authorization !== 'Bearer dostep' || q.headers['client-id'] !== 'testowy') return json({}, 401);
    const cialo = tresc ? JSON.parse(tresc) : null;
    if (u.pathname === '/helix/users') return json({ data: [{ id: '77', login: 'kanal_testowy' }] });
    if (u.pathname === '/helix/channel_points/custom_rewards') {
      if (t.odmowaPunktow) return json({ message: 'The broadcaster must have partner or affiliate status.' }, 403);
      if (q.method === 'GET') return json({ data: t.nagrody });
      if (q.method === 'POST') {
        const n = { id: 'n' + ++t.numer, is_enabled: true, ...cialo };
        t.nagrody.push(n); return json({ data: [n] });
      }
      const n = t.nagrody.find((x) => x.id === u.searchParams.get('id'));
      if (cialo.title === 'Zajeta') return json({ status: 400, message: 'CREATE_CUSTOM_REWARD_DUPLICATE_REWARD' }, 400);
      Object.assign(n, cialo); return json({ data: [n] });
    }
    if (u.pathname === '/helix/channel_points/custom_rewards/redemptions') {
      if (q.method === 'GET') return json({ data: t.zalegle });
      t.wymiany.push({ id: u.searchParams.get('id'), status: cialo.status }); return json({ data: [] });
    }
    if (u.pathname === '/helix/eventsub/subscriptions') { t.subskrypcje.push(cialo); return json({ data: [] }, 202); }
    if (u.pathname === '/helix/chat/messages') { t.czat.push(cialo.message); return json({ data: [] }); }
    json({}, 404);
  });
  serwer.on('upgrade', (q, gniazdo) => {
    const klucz = createHash('sha1').update(q.headers['sec-websocket-key'] + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
    gniazdo.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + klucz + '\r\n\r\n');
    gniazdo.on('error', () => {});
    t.gniazdo = gniazdo;
    t.wyslij({ metadata: { message_id: 'w' + ++t.numer, message_type: 'session_welcome' }, payload: { session: { id: 'sesja' + t.numer, keepalive_timeout_seconds: 60 } } });
  });
  await new Promise((ok) => serwer.listen(0, '127.0.0.1', ok));
  const port = serwer.address().port;
  t.env = { SR_TW_KONTA: `http://127.0.0.1:${port}`, SR_TW_API: `http://127.0.0.1:${port}/helix`, SR_TW_WS: `ws://127.0.0.1:${port}/ws`, SR_TW_CLIENT: 'testowy' };
  t.zamknij = () => { t.gniazdo?.destroy(); serwer.closeAllConnections(); serwer.close(); };
  return t;
}
