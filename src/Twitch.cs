// Twitch bez Streamer.bota: logowanie kodem (Device Code Flow, klient publiczny, bez sekretu),
// nagroda za punkty kanalu, komenda !sr i odpowiedzi na czacie. Zdarzenia przychodza przez EventSub WebSocket.
// Dziala tylko, gdy w ustawieniach droga == "twitch" (inaczej prosby dublowalyby sie ze Streamer.botem).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SongRequest
{
    class BladTwitch : Exception
    {
        public int Kod;
        public BladTwitch(int kod, string tresc) : base(tresc) { Kod = kod; }
    }

    static class Twitch
    {
        // Client ID aplikacji HolicBox w Twitchu (jawny, klient publiczny).
        const string ClientIdProgramu = "an5i5drftysjoy366mcm1m5bpqi0kl";
        const string Zakresy = "channel:manage:redemptions user:read:chat user:write:chat";
        const int CooldownSr = 30; // sekundy na widza dla !sr

        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        static readonly string Konta = Baza("SR_TW_KONTA", "https://id.twitch.tv");
        static readonly string Api = Baza("SR_TW_API", "https://api.twitch.tv/helix");
        static readonly string AdresWs = Baza("SR_TW_WS", "wss://eventsub.wss.twitch.tv/ws");
        static readonly object Zamek = new object();

        static string dostep;
        static string odswiezania;
        static string kanalId = "";
        static string kanal = "";
        static string kodUzytkownika = "";
        static string adresKodu = "";
        static string blad = "";
        static string uwaga = "";
        static bool nasluchuje;
        static volatile int pokolenie; // zmiana = przerwij biezace polaczenie i logowanie
        static readonly Dictionary<string, DateTime> ostatnieSr = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> widziane = new Queue<string>();

        // Adresy testowe tylko na 127.0.0.1, zeby zmienna srodowiskowa nie mogla wyslac tokenu gdzie indziej.
        static string Baza(string zmienna, string domyslna)
        {
            string v = Environment.GetEnvironmentVariable(zmienna);
            Uri u;
            return !string.IsNullOrEmpty(v) && Uri.TryCreate(v, UriKind.Absolute, out u) && u.Host == "127.0.0.1" ? v : domyslna;
        }

        static string ClientId
        {
            get
            {
                string test = Environment.GetEnvironmentVariable("SR_TW_CLIENT");
                return Konta.StartsWith("http://127.0.0.1") && !string.IsNullOrEmpty(test) ? test : ClientIdProgramu;
            }
        }

        public static object Stan()
        {
            return new
            {
                dostepny = ClientId.Length > 0,
                polaczony = odswiezania != null,
                kanal = kanal,
                kod = kodUzytkownika,
                adres = adresKodu,
                nasluchuje = nasluchuje,
                blad = blad,
                uwaga = uwaga
            };
        }

        public static void Start()
        {
            odswiezania = WczytajToken();
            var w = new Thread(Petla) { IsBackground = true };
            w.Start();
        }

        // ---------- logowanie ----------

        public static Wynik Zaloguj()
        {
            if (ClientId.Length == 0) return new Wynik(false, J.T("Ta wersja nie ma jeszcze połączenia z Twitchem.", "This version has no Twitch connection yet."));
            try
            {
                var d = Formularz(Konta + "/oauth2/device", "client_id=" + E(ClientId) + "&scopes=" + E(Zakresy));
                string urzadzenie = (string)d["device_code"];
                int odstep = Math.Max(1, Convert.ToInt32(d["interval"]));
                int wazny = Convert.ToInt32(d["expires_in"]);
                int moje;
                lock (Zamek)
                {
                    moje = ++pokolenie;
                    kodUzytkownika = (string)d["user_code"];
                    adresKodu = (string)d["verification_uri"];
                    blad = "";
                }
                var w = new Thread(delegate() { CzekajNaZgode(moje, urzadzenie, odstep, wazny); }) { IsBackground = true };
                w.Start();
                return new Wynik(true, adresKodu);
            }
            catch (BladTwitch e)
            {
                Dane.Log("Twitch, logowanie: " + e.Kod + " " + e.Message);
                return new Wynik(false, J.T("Twitch nie odpowiada. Spróbuj za chwilę.", "Twitch is not responding. Try again shortly."));
            }
        }

        static void CzekajNaZgode(int moje, string urzadzenie, int odstep, int wazny)
        {
            DateTime koniec = DateTime.UtcNow.AddSeconds(wazny);
            while (moje == pokolenie && DateTime.UtcNow < koniec)
            {
                Thread.Sleep(odstep * 1000);
                try
                {
                    var d = Formularz(Konta + "/oauth2/token", "client_id=" + E(ClientId) + "&scopes=" + E(Zakresy) + "&device_code=" + E(urzadzenie)
                                      + "&grant_type=" + E("urn:ietf:params:oauth:grant-type:device_code"));
                    lock (Zamek)
                    {
                        if (moje != pokolenie) return;
                        Przyjmij(d);
                        kodUzytkownika = adresKodu = "";
                        pokolenie++;
                    }
                    Dane.Log("Twitch: polaczony");
                    return;
                }
                catch (BladTwitch e)
                {
                    if (e.Message.Contains("authorization_pending") || e.Kod == 0) continue;
                    Dane.Log("Twitch, zgoda: " + e.Kod + " " + e.Message);
                    break;
                }
                catch (Exception e) { Dane.Log("Twitch, zgoda: " + e.Message); } // watek w tle nie moze zabic programu
            }
            if (moje != pokolenie) return;
            kodUzytkownika = adresKodu = "";
            blad = J.T("Kod wygasł albo odmówiono dostępu. Połącz jeszcze raz.", "The code expired or access was denied. Connect again.");
        }

        public static void Wyloguj()
        {
            lock (Zamek)
            {
                pokolenie++;
                dostep = odswiezania = null;
                kanal = kanalId = kodUzytkownika = adresKodu = blad = uwaga = "";
                ZapiszToken(null);
            }
        }

        // Po zmianie ustawien (droga, nazwa nagrody, !sr) polaczenie startuje od nowa.
        public static void Odswiez() { lock (Zamek) { if (kodUzytkownika.Length == 0) pokolenie++; blad = uwaga = ""; } }

        static void Przyjmij(Dictionary<string, object> d)
        {
            dostep = (string)d["access_token"];
            odswiezania = (string)d["refresh_token"]; // jednorazowy: zapisujemy od razu
            ZapiszToken(odswiezania);
        }

        static void OdswiezDostep()
        {
            lock (Zamek)
            {
                if (odswiezania == null) throw new BladTwitch(401, "brak logowania");
                try { Przyjmij(Formularz(Konta + "/oauth2/token", "grant_type=refresh_token&refresh_token=" + E(odswiezania) + "&client_id=" + E(ClientId))); }
                catch (BladTwitch e)
                {
                    if (e.Kod == 400 || e.Kod == 401)
                    {
                        Wyloguj();
                        blad = J.T("Logowanie Twitcha wygasło. Połącz jeszcze raz.", "The Twitch login expired. Connect again.");
                    }
                    throw;
                }
            }
        }

        static string WczytajToken()
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(Dane.Folder, "twitch.dat")), null, DataProtectionScope.CurrentUser)); }
            catch { return null; }
        }

        static void ZapiszToken(string t)
        {
            string plik = Path.Combine(Dane.Folder, "twitch.dat");
            if (t == null) { File.Delete(plik); return; }
            File.WriteAllBytes(plik, ProtectedData.Protect(Encoding.UTF8.GetBytes(t), null, DataProtectionScope.CurrentUser));
        }

        // ---------- HTTP ----------

        static string E(string s) { return Uri.EscapeDataString(s ?? ""); }

        static string Wyslij(string metoda, string adres, string typ, string tresc, bool zTokenem)
        {
            var q = (HttpWebRequest)WebRequest.Create(adres);
            q.Method = metoda;
            q.Timeout = 10000;
            if (zTokenem)
            {
                q.Headers["Authorization"] = "Bearer " + dostep;
                q.Headers["Client-Id"] = ClientId;
            }
            try
            {
                if (tresc != null)
                {
                    byte[] b = Encoding.UTF8.GetBytes(tresc);
                    q.ContentType = typ;
                    q.ContentLength = b.Length;
                    using (var s = q.GetRequestStream()) s.Write(b, 0, b.Length);
                }
                using (var o = (HttpWebResponse)q.GetResponse())
                using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8))
                    return r.ReadToEnd();
            }
            catch (WebException e)
            {
                var o = e.Response as HttpWebResponse;
                if (o == null) throw new BladTwitch(0, e.Message);
                using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8))
                    throw new BladTwitch((int)o.StatusCode, r.ReadToEnd());
            }
        }

        static Dictionary<string, object> Formularz(string adres, string tresc)
        {
            return Js.Deserialize<Dictionary<string, object>>(Wyslij("POST", adres, "application/x-www-form-urlencoded", tresc, false));
        }

        static Dictionary<string, object> Helix(string metoda, string sciezka, object cialo)
        {
            if (dostep == null) OdswiezDostep();
            string json = cialo == null ? null : Js.Serialize(cialo);
            string odp;
            try { odp = Wyslij(metoda, Api + sciezka, "application/json", json, true); }
            catch (BladTwitch e)
            {
                if (e.Kod != 401) throw;
                OdswiezDostep();
                odp = Wyslij(metoda, Api + sciezka, "application/json", json, true);
            }
            return string.IsNullOrWhiteSpace(odp) ? null : Js.Deserialize<Dictionary<string, object>>(odp);
        }

        static List<Dictionary<string, object>> Lista(Dictionary<string, object> d)
        {
            var l = new List<Dictionary<string, object>>();
            if (d != null && d.ContainsKey("data"))
                foreach (Dictionary<string, object> x in (System.Collections.IEnumerable)d["data"]) l.Add(x);
            return l;
        }

        // ---------- praca w tle ----------

        static bool Wlaczony { get { return odswiezania != null && Kolejka.U.droga == "twitch" && ClientId.Length > 0; } }

        static void Petla()
        {
            int przerwa = 2;
            while (true)
            {
                int moje = pokolenie;
                if (Wlaczony)
                {
                    try
                    {
                        Przygotuj();
                        // bez nagrody i bez !sr nie ma czego sluchac (Twitch zrywa puste polaczenie)
                        if (Kolejka.U.twitchNagrodaId.Length > 0 || Kolejka.U.komendaSr) { Nasluchuj(moje); przerwa = 2; }
                        else przerwa = 60;
                    }
                    catch (Exception e)
                    {
                        Exception w = e.GetBaseException();
                        if (moje == pokolenie)
                        {
                            Dane.Log("Twitch: " + w.Message);
                            if (nasluchuje) przerwa = 1; // zerwane po udanym polaczeniu: wracamy od razu
                            if (blad.Length == 0) blad = J.T("Brak połączenia z Twitchem. Próbuję ponownie.", "No connection to Twitch. Retrying.");
                            przerwa = Math.Min(60, przerwa * 2);
                        }
                    }
                    nasluchuje = false;
                }
                for (int i = 0; i < przerwa * 4 && moje == pokolenie; i++) Thread.Sleep(250);
            }
        }

        // Kim jestesmy i czy nagroda istnieje.
        static void Przygotuj()
        {
            var ja = Lista(Helix("GET", "/users", null))[0];
            kanalId = (string)ja["id"];
            kanal = (string)ja["login"];
            uwaga = "";
            try { PrzygotujNagrode(); }
            catch (BladTwitch e)
            {
                Dane.Log("Twitch, nagroda: " + e.Kod + " " + e.Message);
                if (e.Kod == 0 || e.Kod == 401 || e.Kod == 429 || e.Kod >= 500) throw; // chwilowe: sprobujemy za chwile
                Kolejka.U.twitchNagrodaId = "";
                if (e.Message.Contains("DUPLICATE_REWARD"))
                    uwaga = J.T("Masz już nagrodę o tej nazwie, założoną gdzie indziej. Zmień nazwę albo usuń tamtą.", "A reward with this name already exists. Change the name or delete that one.");
                else if (e.Kod == 403)
                    uwaga = J.T("Punkty kanału mają tylko Afilianci i Partnerzy. Komenda !sr działa bez nich.", "Channel points need Affiliate or Partner. The !sr command works without them.");
                else uwaga = J.T("Nie udało się założyć nagrody.", "Could not create the reward.");
            }
        }

        static void PrzygotujNagrode()
        {
            var u = Kolejka.U;
            string sciezka = "/channel_points/custom_rewards?broadcaster_id=" + E(kanalId);
            var moje = Lista(Helix("GET", sciezka + "&only_manageable_rewards=true", null));
            foreach (var n in moje)
                if ((string)n["id"] == u.twitchNagrodaId)
                {
                    // nasza nagroda: nazwe i koszt ustawia sie w programie
                    object wstrzymana;
                    if ((string)n["title"] != u.twitchNazwa || Convert.ToInt32(n["cost"]) != u.twitchKoszt || !(bool)n["is_enabled"]
                        || n.TryGetValue("is_paused", out wstrzymana) && wstrzymana is bool && (bool)wstrzymana)
                        try { Helix("PATCH", sciezka + "&id=" + E(u.twitchNagrodaId), new { title = u.twitchNazwa, cost = u.twitchKoszt, is_enabled = true, is_paused = false }); }
                        catch (BladTwitch e)
                        {
                            if (!e.Message.Contains("DUPLICATE_REWARD")) throw;
                            // nowa nazwa zajeta przez inna nagrode: obecna dziala dalej pod stara nazwa
                            uwaga = J.T("Masz już inną nagrodę o tej nazwie. Usuń ją na Twitchu i zapisz nazwę jeszcze raz.", "Another reward already has this name. Delete it on Twitch and save the name again.");
                            Helix("PATCH", sciezka + "&id=" + E(u.twitchNagrodaId), new { cost = u.twitchKoszt, is_enabled = true, is_paused = false });
                        }
                    return;
                }
            foreach (var n in moje)
                if (string.Equals((string)n["title"], u.twitchNazwa, StringComparison.OrdinalIgnoreCase))
                {
                    Helix("PATCH", sciezka + "&id=" + E((string)n["id"]), new { cost = u.twitchKoszt, is_enabled = true, is_paused = false });
                    ZapamietajNagrode((string)n["id"]);
                    return;
                }
            var nowa = Lista(Helix("POST", sciezka, new
            {
                title = u.twitchNazwa,
                cost = u.twitchKoszt,
                prompt = J.T("Wpisz wykonawcę i tytuł albo link ze Spotify", "Type artist and title, or paste a Spotify link"),
                is_user_input_required = true,
                should_redemptions_skip_request_queue = false // inaczej punktow nie da sie oddac
            }));
            ZapamietajNagrode((string)nowa[0]["id"]);
            Dane.Log("Twitch: zalozona nagroda " + u.twitchNazwa);
        }

        // Gdy program przestaje obslugiwac nagrode (Streamer.bot albo odlaczenie), widz nie powinien moc za nia placic.
        public static void WylaczNagrode()
        {
            string id = Kolejka.U.twitchNagrodaId;
            if (odswiezania == null || id.Length == 0) return;
            try
            {
                if (kanalId.Length == 0) kanalId = (string)Lista(Helix("GET", "/users", null))[0]["id"];
                Helix("PATCH", "/channel_points/custom_rewards?broadcaster_id=" + E(kanalId) + "&id=" + E(id), new { is_enabled = false });
                Dane.Log("Twitch: nagroda wylaczona");
            }
            catch (BladTwitch e) { Dane.Log("Twitch, wylaczanie nagrody: " + e.Kod + " " + e.Message); }
        }

        // Program zamykany: widzowie nie powinni placic, gdy nikt nie slucha. Po starcie nagroda wraca.
        public static void Wstrzymaj()
        {
            string id = Kolejka.U.twitchNagrodaId;
            if (!Wlaczony || id.Length == 0 || kanalId.Length == 0) return;
            try { Helix("PATCH", "/channel_points/custom_rewards?broadcaster_id=" + E(kanalId) + "&id=" + E(id), new { is_paused = true }); }
            catch (Exception e) { Dane.Log("Twitch, wstrzymanie nagrody: " + e.Message); }
        }

        // Wymiany, ktorych nie odebralismy (program wylaczony, zerwane lacze): swieze obslugujemy, starym oddajemy punkty.
        static void Zalegle()
        {
            string nagroda = Kolejka.U.twitchNagrodaId;
            if (nagroda.Length == 0) return;
            try
            {
                var lista = Lista(Helix("GET", "/channel_points/custom_rewards/redemptions?broadcaster_id=" + E(kanalId) + "&reward_id=" + E(nagroda) + "&status=UNFULFILLED&first=50", null));
                foreach (var z in lista)
                {
                    DateTimeOffset kiedy;
                    object o;
                    bool swieza = z.TryGetValue("redeemed_at", out o) && DateTimeOffset.TryParse(o as string, out kiedy)
                                  && (DateTimeOffset.UtcNow - kiedy).TotalMinutes < 10;
                    try { Nagroda(z, swieza); }
                    catch (Exception e) { Dane.Log("Twitch, zalegla wymiana: " + e.GetBaseException().Message); }
                }
            }
            catch (Exception e) { Dane.Log("Twitch, zalegle wymiany: " + e.Message); } // nie zrywa nasluchu
        }

        static void ZapamietajNagrode(string id)
        {
            Kolejka.U.twitchNagrodaId = id;
            Dane.ZapiszUstawienia(Kolejka.U);
        }

        static void Subskrybuj(string sesja, string typ, object warunek)
        {
            Helix("POST", "/eventsub/subscriptions", new { type = typ, version = "1", condition = warunek, transport = new { method = "websocket", session_id = sesja } });
        }

        static ClientWebSocket Polacz(string adres)
        {
            var ws = new ClientWebSocket();
            using (var t = new CancellationTokenSource(15000)) ws.ConnectAsync(new Uri(adres), t.Token).Wait();
            return ws;
        }

        // Jedna wiadomosc albo null przy zmianie ustawien. Cisza dluzsza niz limit = zerwane polaczenie.
        static Dictionary<string, object> Odbierz(ClientWebSocket ws, int limitS, int moje)
        {
            var bufor = new byte[8192];
            var calosc = new MemoryStream();
            DateTime koniec = DateTime.UtcNow.AddSeconds(limitS);
            while (true)
            {
                var zadanie = ws.ReceiveAsync(new ArraySegment<byte>(bufor), CancellationToken.None);
                while (!zadanie.Wait(250))
                {
                    if (moje != pokolenie) return null;
                    if (DateTime.UtcNow > koniec) throw new IOException("EventSub milczy");
                }
                if (zadanie.Result.MessageType == WebSocketMessageType.Close) throw new IOException("EventSub zamkniety: " + zadanie.Result.CloseStatus);
                calosc.Write(bufor, 0, zadanie.Result.Count);
                if (zadanie.Result.EndOfMessage) return Js.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(calosc.ToArray()));
            }
        }

        static Dictionary<string, object> D(Dictionary<string, object> d, string klucz) { return (Dictionary<string, object>)d[klucz]; }

        static void Nasluchuj(int moje)
        {
            ClientWebSocket ws = Polacz(AdresWs);
            try
            {
                int limit = 20;
                bool subskrybuj = true;
                while (moje == pokolenie)
                {
                    var m = Odbierz(ws, limit, moje);
                    if (m == null) return;
                    string typ = (string)D(m, "metadata")["message_type"];
                    if (typ == "session_welcome")
                    {
                        var sesja = D(D(m, "payload"), "session");
                        limit = Convert.ToInt32(sesja["keepalive_timeout_seconds"]) + 10;
                        if (subskrybuj) Zapisz((string)sesja["id"]); // mamy na to 10 s
                        nasluchuje = true;
                        blad = "";
                        Zalegle(); // po kazdym polaczeniu, takze po session_reconnect
                    }
                    else if (typ == "session_reconnect")
                    {
                        string adres = (string)D(D(m, "payload"), "session")["reconnect_url"];
                        Uri u = new Uri(adres), domyslny = new Uri(AdresWs);
                        if (u.Host != domyslny.Host && !u.Host.EndsWith(".twitch.tv")) throw new IOException("obcy adres reconnect");
                        var nowy = Polacz(adres);
                        ws.Dispose();
                        ws = nowy;
                        subskrybuj = false; // subskrypcje przechodza same
                    }
                    else if (typ == "revocation") throw new IOException("Twitch cofnal subskrypcje");
                    else if (typ == "notification")
                    {
                        if (Powtorka((string)D(m, "metadata")["message_id"])) continue;
                        var dane = D(D(m, "payload"), "event");
                        string rodzaj = (string)D(m, "metadata")["subscription_type"];
                        try
                        {
                            if (rodzaj == "channel.chat.message") Czat(dane);
                            else Nagroda(dane, true);
                        }
                        catch (Exception e) { Dane.Log("Twitch, zdarzenie: " + e.GetBaseException().Message); }
                    }
                }
            }
            finally { ws.Dispose(); }
        }

        static void Zapisz(string sesja)
        {
            if (Kolejka.U.twitchNagrodaId.Length > 0)
                Subskrybuj(sesja, "channel.channel_points_custom_reward_redemption.add",
                           new { broadcaster_user_id = kanalId, reward_id = Kolejka.U.twitchNagrodaId });
            if (Kolejka.U.komendaSr)
                Subskrybuj(sesja, "channel.chat.message", new { broadcaster_user_id = kanalId, user_id = kanalId });
        }

        static bool Powtorka(string id)
        {
            if (widziane.Contains(id)) return true;
            widziane.Enqueue(id);
            if (widziane.Count > 200) widziane.Dequeue();
            return false;
        }

        // Decyzje dla juz obsluzonych wymian: ta sama nie doda utworu dwa razy, a nieudany zapis na Twitchu ponawiamy.
        static readonly Dictionary<string, bool> rozliczone = new Dictionary<string, bool>();

        static void Nagroda(Dictionary<string, object> z, bool przyjmij)
        {
            string kto = (string)z["user_name"];
            string idWymiany = (string)z["id"];
            Wynik w;
            bool ok;
            if (rozliczone.TryGetValue(idWymiany, out ok)) w = new Wynik(ok, "");
            else
            {
                if (przyjmij)
                {
                    string tekst = ((z["user_input"] as string) ?? "").Trim();
                    if (tekst.StartsWith("!sr ", StringComparison.OrdinalIgnoreCase)) tekst = tekst.Substring(4).Trim();
                    w = Kolejka.Popros(kto, tekst, "twitch");
                }
                else w = new Wynik(false, J.T("Program był wyłączony, punkty wróciły.", "The app was off, your points are back."));
                rozliczone[idWymiany] = w.ok;
                if (w.ok) Kolejka.Sprawdzone();
            }
            string nagroda = (string)D(z, "reward")["id"];
            try
            {
                Helix("PATCH", "/channel_points/custom_rewards/redemptions?id=" + E(idWymiany) + "&broadcaster_id=" + E(kanalId) + "&reward_id=" + E(nagroda),
                      new { status = w.ok ? "FULFILLED" : "CANCELED" });
            }
            catch (BladTwitch e) { Dane.Log("Twitch, " + (w.ok ? "zaliczenie" : "zwrot") + ": " + e.Kod + " " + e.Message); }
            Odpisz(kto, w.tekst);
        }

        static void Czat(Dictionary<string, object> z)
        {
            string tekst = ((string)D(z, "message")["text"]).Trim();
            if (!tekst.Equals("!sr", StringComparison.OrdinalIgnoreCase) && !tekst.StartsWith("!sr ", StringComparison.OrdinalIgnoreCase)) return;
            // wiadomosci z innych czatow (wspolny czat) pomijamy
            object zrodlo;
            if (z.TryGetValue("source_broadcaster_user_id", out zrodlo) && zrodlo != null && (string)zrodlo != kanalId) return;
            // tekst wpisany przy nagrodzie tez przychodzi jako wiadomosc czatu: to obsluguje sciezka nagrody
            object zNagrody;
            if (z.TryGetValue("channel_points_custom_reward_id", out zNagrody) && !string.IsNullOrEmpty(zNagrody as string)) return;
            string kto = (string)z["chatter_user_name"];
            DateTime kiedy;
            if (ostatnieSr.TryGetValue(kto, out kiedy) && (DateTime.UtcNow - kiedy).TotalSeconds < CooldownSr) return;
            ostatnieSr[kto] = DateTime.UtcNow;
            Wynik w = Kolejka.Popros(kto, tekst.Substring(3).Trim(), "twitch");
            if (w.ok) Kolejka.Sprawdzone();
            Odpisz(kto, w.tekst);
        }

        static void Odpisz(string kto, string tekst)
        {
            if (!Kolejka.U.odpisujNaCzacie || tekst.Length == 0) return;
            try { Helix("POST", "/chat/messages", new { broadcaster_id = kanalId, sender_id = kanalId, message = "@" + kto + " " + tekst.Replace("\n", " ") }); }
            catch (BladTwitch e) { Dane.Log("Twitch, czat: " + e.Kod + " " + e.Message); }
        }
    }
}
