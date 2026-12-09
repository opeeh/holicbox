// Song Request: prosby widzow o utwory -> kolejka Spotify.
// Jeden plik exe bez zaleznosci (kompilator z .NET Framework 4.x, wiec skladnia C# 5). Budowanie: ..\buduj.ps1
// Nazwa widoczna dla uzytkownika: ..\nazwa.txt (Nazwa.Produkt, w panelu {{NAZWA}}).
// Slucha tylko na 127.0.0.1. Panel (dok w OBS): http://127.0.0.1:3042/
// Logowanie Spotify: Authorization Code z PKCE, bez client secret. Token odswiezania jest szyfrowany DPAPI.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SongRequest
{
    public class Ustawienia
    {
        public string clientId = "";
        public bool przyjmuj = true;
        public int maxMinut = 8;
        public int maxNaOsobe = 2;
        public bool bezExplicit = false;
        public string zablokowane = "";
        public bool odpisujNaCzacie = false;
        public string jezyk = ""; // "pl" albo "en"; puste = jak Windows
        public string droga = ""; // skad przychodza prosby: "twitch" (wprost) albo "sb" (Streamer.bot)
        public string twitchNazwa = "Song Request";
        public int twitchKoszt = 50;
        public string twitchNagrodaId = "";
        public bool komendaSr = true; // tylko droga "twitch"
        public bool gotowe = false;   // ustawianie zakonczone: okno startuje od kolejki
        public bool sprawdzajAktualizacje = true; // raz na 12 h pyta GitHub o nowsze wydanie
        public bool sprawdzone = false; // przyszla udana prosba z wybranej drogi
    }

    // Jezyk napisow programu i odpowiedzi na czacie.
    public static class J
    {
        public static string Kod
        {
            get
            {
                string j = Kolejka.U == null ? "" : Kolejka.U.jezyk;
                if (j == "pl" || j == "en") return j;
                return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pl" ? "pl" : "en";
            }
        }

        public static string T(string pl, string en) { return Kod == "en" ? en : pl; }
    }

    public class Token
    {
        public string odswiezania;
        public string zalogowano; // ISO 8601, moment zgody uzytkownika
    }

    public class Utwor
    {
        public string id;
        public string uri;
        public string tytul;
        public string wykonawca;
        public string pierwszyWykonawca;
        public int dlugoscMs;
        public bool wulgarny;
        public string podpietyId; // linked_from: Spotify potrafi podmienic wydanie pod rynek
    }

    public class Pozycja
    {
        public int nr;
        public Utwor utwor;
        public string kto;
        public bool usunieta;
    }

    // Ocena, ktory wynik wyszukiwania odpowiada temu, co wpisal widz.
    public static class Dopasowanie
    {
        static readonly string[] Pomijane = { "feat", "ft" };
        static readonly string[] Wersje = { "remix", "sped", "slowed", "karaoke", "instrumental", "live", "nightcore", "cover", "reverb" };

        // male litery, bez ogonkow i znakow przestankowych
        public static List<string> Slowa(string tekst)
        {
            var sb = new StringBuilder();
            foreach (char c in (tekst ?? "").ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c == '\'' || c == '’') continue;
                sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
            }
            var wynik = new List<string>(sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            wynik.RemoveAll(delegate(string s) { return Array.IndexOf(Pomijane, s) >= 0; });
            return wynik;
        }

        public static double Pokrycie(Utwor u, List<string> slowa)
        {
            if (slowa.Count == 0) return 1;
            var tytul = Slowa(u.tytul);
            var wykonawca = Slowa(u.wykonawca);
            int trafione = 0;
            foreach (string s in slowa) if (Jest(tytul, s) || Jest(wykonawca, s)) trafione++;
            return (double)trafione / slowa.Count;
        }

        // Kolejnosc waznosci: ile slow widza pasuje, czy pasuje sam tytul, czy to nie przerobka, potem kolejnosc Spotify.
        public static Utwor Najlepszy(List<Utwor> kandydaci, List<string> slowa)
        {
            Utwor najlepszy = null;
            double najwiecej = double.MinValue;
            for (int i = 0; i < kandydaci.Count; i++)
            {
                Utwor u = kandydaci[i];
                var podstawa = Slowa(Regex.Replace(u.tytul, @"\(.*?\)|\[.*?\]| - .*$", " "));
                int wTytule = 0;
                foreach (string s in podstawa) if (Jest(slowa, s)) wTytule++;
                double ocena = Pokrycie(u, slowa) * 100;
                if (podstawa.Count > 0) ocena += 30.0 * wTytule / podstawa.Count;
                var pelny = Slowa(u.tytul);
                foreach (string w in Wersje) if (pelny.Contains(w) && !slowa.Contains(w)) { ocena -= 15; break; }
                ocena -= i * 0.1;
                if (ocena > najwiecej) { najwiecej = ocena; najlepszy = u; }
            }
            return najlepszy;
        }

        static bool Jest(List<string> gdzie, string slowo)
        {
            foreach (string s in gdzie)
            {
                if (s == slowo) return true;
                if (slowo.Length >= 4 && s.Length >= 4 && (s.StartsWith(slowo) || JednaLiterowka(s, slowo))) return true;
            }
            return false;
        }

        static bool JednaLiterowka(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 1) return false;
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            int j = 0;
            while (j < a.Length - i && j < b.Length - i && a[a.Length - 1 - j] == b[b.Length - 1 - j]) j++;
            return Math.Max(a.Length, b.Length) - i - j <= 1;
        }
    }

    public class BladSpotify : Exception
    {
        public int Kod;
        public BladSpotify(int kod, string tresc) : base(tresc) { Kod = kod; }
    }

    static class Dane
    {
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        public static string Folder;

        static string Plik(string n) { return Path.Combine(Folder, n); }

        public static void Start()
        {
            Folder = Environment.GetEnvironmentVariable("SR_DANE");
            if (string.IsNullOrEmpty(Folder))
                Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SongRequest");
            Directory.CreateDirectory(Folder);
        }

        public static Ustawienia WczytajUstawienia()
        {
            try { return Js.Deserialize<Ustawienia>(File.ReadAllText(Plik("ustawienia.json"), Encoding.UTF8)) ?? new Ustawienia(); }
            catch (FileNotFoundException) { return new Ustawienia(); }
            catch (Exception e) { Log("Nie wczytalem ustawien: " + e.Message); return new Ustawienia(); }
        }

        public static void ZapiszUstawienia(Ustawienia u)
        {
            File.WriteAllText(Plik("ustawienia.json"), Js.Serialize(u), Encoding.UTF8);
        }

        public static Token WczytajToken()
        {
            try
            {
                byte[] jawne = ProtectedData.Unprotect(File.ReadAllBytes(Plik("token.dat")), null, DataProtectionScope.CurrentUser);
                return Js.Deserialize<Token>(Encoding.UTF8.GetString(jawne));
            }
            catch { return null; }
        }

        public static void ZapiszToken(Token t)
        {
            if (t == null) { File.Delete(Plik("token.dat")); return; }
            byte[] tajne = ProtectedData.Protect(Encoding.UTF8.GetBytes(Js.Serialize(t)), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(Plik("token.dat"), tajne);
        }

        public static ZapisKolejki WczytajKolejke()
        {
            try { return Js.Deserialize<ZapisKolejki>(File.ReadAllText(Plik("kolejka.json"), Encoding.UTF8)) ?? new ZapisKolejki(); }
            catch (FileNotFoundException) { return new ZapisKolejki(); }
            catch (Exception e) { Log("Nie wczytalem kolejki: " + e.Message); return new ZapisKolejki(); }
        }

        public static void ZapiszKolejke(ZapisKolejki k)
        {
            File.WriteAllText(Plik("kolejka.json"), Js.Serialize(k), Encoding.UTF8);
        }

        static readonly object ZamekLogu = new object();
        public static void Log(string tekst)
        {
            lock (ZamekLogu)
            {
                try
                {
                    var f = new FileInfo(Plik("dziennik.log"));
                    if (f.Exists && f.Length > 1000000) f.Delete();
                    File.AppendAllText(f.FullName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + tekst + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    static class Spotify
    {
        // Podmiana adresow tylko dla testow i tylko na 127.0.0.1, zeby token nie wyszedl poza komputer.
        static string Baza(string zmienna, string domyslna)
        {
            string v = Environment.GetEnvironmentVariable(zmienna);
            return v != null && v.StartsWith("http://127.0.0.1:") ? v : domyslna;
        }
        public static readonly string Api = Baza("SR_API", "https://api.spotify.com/v1");
        public static readonly string Konta = Baza("SR_KONTA", "https://accounts.spotify.com");
        public const string Zakres = "user-modify-playback-state user-read-playback-state user-read-currently-playing";

        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        static readonly object ZamekTokenu = new object();
        static string dostep;
        static DateTime dostepDo;
        static Token token;
        static string weryfikator;
        static string stanLogowania;

        public static void Start() { token = Dane.WczytajToken(); }
        public static bool Zalogowany { get { return token != null; } }

        // Spotify uniewaznia token odswiezania 6 miesiecy po zgodzie; odswiezanie nie przesuwa terminu.
        public static int DniDoWygasniecia
        {
            get
            {
                DateTime od;
                if (token == null || !DateTime.TryParse(token.zalogowano, null, System.Globalization.DateTimeStyles.RoundtripKind, out od)) return 0;
                return Math.Max(0, (int)Math.Floor((od.AddMonths(6) - DateTime.UtcNow).TotalDays));
            }
        }

        static string Losowy()
        {
            byte[] b = new byte[48];
            using (var r = new RNGCryptoServiceProvider()) r.GetBytes(b);
            return Url64(b);
        }
        static string Url64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        public static string AdresLogowania(string clientId, string powrot)
        {
            weryfikator = Losowy();
            stanLogowania = Losowy();
            string wyzwanie;
            using (var sha = SHA256.Create()) wyzwanie = Url64(sha.ComputeHash(Encoding.ASCII.GetBytes(weryfikator)));
            return Konta + "/authorize?response_type=code&client_id=" + Uri.EscapeDataString(clientId)
                + "&scope=" + Uri.EscapeDataString(Zakres) + "&redirect_uri=" + Uri.EscapeDataString(powrot)
                + "&state=" + stanLogowania + "&code_challenge_method=S256&code_challenge=" + wyzwanie;
        }

        public static void DokonczLogowanie(string clientId, string powrot, string kod, string stan)
        {
            if (stanLogowania == null || stan != stanLogowania) throw new BladSpotify(400, J.T("Zacznij logowanie od nowa z panelu.", "Start the login again from the app."));
            var d = PobierzToken("grant_type=authorization_code&code=" + Uri.EscapeDataString(kod)
                + "&redirect_uri=" + Uri.EscapeDataString(powrot) + "&client_id=" + Uri.EscapeDataString(clientId)
                + "&code_verifier=" + weryfikator);
            stanLogowania = null;
            lock (ZamekTokenu)
            {
                token = new Token { odswiezania = (string)d["refresh_token"], zalogowano = DateTime.UtcNow.ToString("o") };
                Dane.ZapiszToken(token);
                Ustaw(d);
            }
        }

        public static void Wyloguj()
        {
            lock (ZamekTokenu) { token = null; dostep = null; Dane.ZapiszToken(null); }
        }

        static void Ustaw(Dictionary<string, object> d)
        {
            dostep = (string)d["access_token"];
            dostepDo = DateTime.UtcNow.AddSeconds(Convert.ToInt32(d["expires_in"]) - 60);
        }

        static Dictionary<string, object> PobierzToken(string tresc)
        {
            string odp = Wyslij("POST", Konta + "/api/token", null, tresc);
            return Js.Deserialize<Dictionary<string, object>>(odp);
        }

        static string Dostep(string clientId)
        {
            lock (ZamekTokenu)
            {
                if (token == null) throw new BladSpotify(401, J.T("Brak logowania do Spotify.", "Not logged in to Spotify."));
                if (dostep != null && DateTime.UtcNow < dostepDo) return dostep;
                Dictionary<string, object> d;
                try
                {
                    d = PobierzToken("grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(token.odswiezania)
                        + "&client_id=" + Uri.EscapeDataString(clientId));
                }
                catch (BladSpotify e)
                {
                    if (e.Kod == 400 && e.Message.Contains("invalid_grant"))
                    {
                        Dane.Log("Spotify uniewaznil logowanie (invalid_grant).");
                        Wyloguj();
                        throw new BladSpotify(401, J.T("Logowanie do Spotify wygasło.", "The Spotify login has expired."));
                    }
                    throw;
                }
                object nowy;
                if (d.TryGetValue("refresh_token", out nowy) && !string.IsNullOrEmpty(nowy as string))
                {
                    token.odswiezania = (string)nowy;
                    Dane.ZapiszToken(token);
                }
                Ustaw(d);
                return dostep;
            }
        }

        static string Wyslij(string metoda, string adres, string bearer, string tresc)
        {
            var q = (HttpWebRequest)WebRequest.Create(adres);
            q.Method = metoda;
            q.Timeout = 10000;
            if (bearer != null) q.Headers["Authorization"] = "Bearer " + bearer;
            try
            {
                if (metoda == "POST")
                {
                    byte[] b = Encoding.UTF8.GetBytes(tresc ?? "");
                    q.ContentType = "application/x-www-form-urlencoded";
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
                if (o == null) throw new BladSpotify(0, J.T("Brak połączenia ze Spotify.", "No connection to Spotify."));
                using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8))
                    throw new BladSpotify((int)o.StatusCode, r.ReadToEnd());
            }
        }

        static string Zapytaj(string clientId, string metoda, string sciezka)
        {
            try { return Wyslij(metoda, Api + sciezka, Dostep(clientId), null); }
            catch (BladSpotify e)
            {
                if (e.Kod != 401) throw;
                lock (ZamekTokenu) dostep = null;
            }
            try { return Wyslij(metoda, Api + sciezka, Dostep(clientId), null); }
            catch (BladSpotify e)
            {
                if (e.Kod != 401) throw;
                throw new BladSpotify(401, J.T("Spotify odrzuciło logowanie. Zaloguj się ponownie.", "Spotify rejected the login. Log in again."));
            }
        }

        static Utwor ZUtworu(Dictionary<string, object> t)
        {
            var artysci = new List<string>();
            foreach (Dictionary<string, object> a in (System.Collections.IEnumerable)t["artists"]) artysci.Add((string)a["name"]);
            object x;
            var u = new Utwor
            {
                id = t["id"] as string,
                uri = (string)t["uri"],
                tytul = (string)t["name"],
                wykonawca = string.Join(", ", artysci.ToArray()),
                pierwszyWykonawca = artysci.Count > 0 ? artysci[0] : "",
                dlugoscMs = Convert.ToInt32(t["duration_ms"]),
                wulgarny = t.TryGetValue("explicit", out x) && x is bool && (bool)x
            };
            if (t.TryGetValue("linked_from", out x) && x is Dictionary<string, object>)
                u.podpietyId = ((Dictionary<string, object>)x)["id"] as string;
            return u;
        }

        public static Utwor PoId(string clientId, string id)
        {
            return ZUtworu(Js.Deserialize<Dictionary<string, object>>(Zapytaj(clientId, "GET", "/tracks/" + id)));
        }

        // Pierwszy wynik Spotify bywa nie tym utworem (np. goscinny udzial zamiast tytulu), wiec bierzemy kilka i oceniamy sami.
        public static Utwor Szukaj(string clientId, string fraza)
        {
            var slowa = Dopasowanie.Slowa(fraza);
            if (slowa.Count == 0) return null;
            var kandydaci = new List<Utwor>();
            Zbierz(clientId, fraza, kandydaci);
            string[] strony = Regex.Split(fraza, @"\s+[-–—|]\s+");
            if (strony.Length == 2) // "wykonawca - tytul" albo odwrotnie
            {
                Zbierz(clientId, Pola(strony[0], strony[1]), kandydaci);
                Zbierz(clientId, Pola(strony[1], strony[0]), kandydaci);
            }
            Utwor najlepszy = Dopasowanie.Najlepszy(kandydaci, slowa);
            if ((najlepszy == null || Dopasowanie.Pokrycie(najlepszy, slowa) < 1) && slowa.Count >= 2 && strony.Length != 2)
            {
                // Bez myslnika: wykonawca to zwykle pierwsze albo ostatnie slowo.
                string pierwsze = slowa[0], ostatnie = slowa[slowa.Count - 1];
                Zbierz(clientId, Pola(pierwsze, string.Join(" ", slowa.GetRange(1, slowa.Count - 1).ToArray())), kandydaci);
                Zbierz(clientId, Pola(ostatnie, string.Join(" ", slowa.GetRange(0, slowa.Count - 1).ToArray())), kandydaci);
                najlepszy = Dopasowanie.Najlepszy(kandydaci, slowa);
            }
            // Mniej niz polowa slow = to nie to; lepiej odmowic i oddac punkty niz zagrac cos innego.
            return najlepszy != null && Dopasowanie.Pokrycie(najlepszy, slowa) >= 0.5 ? najlepszy : null;
        }

        static string Pola(string wykonawca, string tytul)
        {
            return "artist:" + wykonawca.Replace(":", " ") + " track:" + tytul.Replace(":", " ");
        }

        static void Zbierz(string clientId, string q, List<Utwor> lista)
        {
            var d = Js.Deserialize<Dictionary<string, object>>(
                Zapytaj(clientId, "GET", "/search?type=track&limit=10&q=" + Uri.EscapeDataString(q)));
            var tracks = (Dictionary<string, object>)d["tracks"];
            foreach (Dictionary<string, object> t in (System.Collections.IEnumerable)tracks["items"])
            {
                Utwor u = ZUtworu(t);
                if (!lista.Exists(delegate(Utwor x) { return x.id == u.id; })) lista.Add(u);
            }
        }

        public static bool CzekaWKolejce(string clientId, string uri)
        {
            return Zapytaj(clientId, "GET", "/me/player/queue").Contains("\"" + uri + "\"");
        }

        public static void DoKolejki(string clientId, string uri) { Zapytaj(clientId, "POST", "/me/player/queue?uri=" + Uri.EscapeDataString(uri)); }
        public static void Nastepny(string clientId) { Zapytaj(clientId, "POST", "/me/player/next"); }

        public static Utwor TerazGra(string clientId, out bool gra, out int zostaloMs)
        {
            gra = false;
            zostaloMs = 0;
            string odp = Zapytaj(clientId, "GET", "/me/player/currently-playing");
            if (string.IsNullOrWhiteSpace(odp)) return null;
            var d = Js.Deserialize<Dictionary<string, object>>(odp);
            object item;
            if (!d.TryGetValue("item", out item) || !(item is Dictionary<string, object>)) return null;
            var t = (Dictionary<string, object>)item;
            if (!t.ContainsKey("artists")) return null; // podcast
            gra = d.ContainsKey("is_playing") && (bool)d["is_playing"];
            Utwor u = ZUtworu(t);
            object postep;
            zostaloMs = u.dlugoscMs - (d.TryGetValue("progress_ms", out postep) && postep != null ? Convert.ToInt32(postep) : 0);
            return u;
        }
    }

    public class Wynik
    {
        public bool ok;
        public string tekst;
        public Wynik(bool ok, string tekst) { this.ok = ok; this.tekst = tekst; }
    }

    public class Wpis
    {
        public string tytul;
        public string wykonawca;
        public string kto;
        public string status; // zagrany, pominięty, usunięty
    }

    public class ZapisKolejki
    {
        public int licznik;
        public List<Pozycja> czekajace = new List<Pozycja>();
        public Pozycja podana;
        public List<Wpis> historia = new List<Wpis>();
    }

    // Kolejka widzow mieszka u nas. Spotify dostaje zawsze tylko jeden nastepny utwor, od razu gdy jest wolne
    // miejsce: wtedy gra on po obecnym takze po przeskoczeniu w samym Spotify. Reszte mozna usuwac i przestawiac,
    // bo swojej kolejki Spotify nie pozwala zmieniac.
    static class Kolejka
    {
        const int ZmianDoPonowienia = 3; // tyle innych utworow bez podanego = Spotify go zgubilo
        static int zmianBezPodanego;
        class Ostatnia { public string klucz, zrodlo; public DateTime kiedy; public bool ok; }
        static readonly List<Ostatnia> ostatnie = new List<Ostatnia>();
        static string ostatniUri;
        static int nieudanePodania;

        static readonly object Zamek = new object();
        static ZapisKolejki k = new ZapisKolejki();
        public static Ustawienia U;
        static Utwor teraz;
        static Pozycja terazOdWidza;
        static bool terazGra;
        static bool terazPominiety;
        static string problem = "";
        public static string SbOstatnio = ""; // godzina ostatniej prosby ze Streamer.bota (test w kreatorze)

        public static void Wczytaj() { k = Dane.WczytajKolejke(); }
        public static void Sprawdzone()
        {
            if (U.sprawdzone) return;
            U.sprawdzone = true;
            Dane.ZapiszUstawienia(U);
        }
        static void Zapisz() { Dane.ZapiszKolejke(k); }

        static bool TenSam(Utwor a, Utwor b)
        {
            if (a == null || b == null) return false;
            if (a.id != null && (a.id == b.id || a.id == b.podpietyId)) return true;
            if (b.id != null && b.id == a.podpietyId) return true;
            return a.tytul == b.tytul && a.pierwszyWykonawca == b.pierwszyWykonawca;
        }

        static string Nazwisko(Utwor t) { return t.pierwszyWykonawca + " – " + t.tytul; }

        static IEnumerable<Pozycja> Wszystkie()
        {
            if (k.podana != null && !k.podana.usunieta) yield return k.podana;
            foreach (var p in k.czekajace) yield return p;
        }

        static void DoHistorii(Pozycja p, string status)
        {
            k.historia.Insert(0, new Wpis { tytul = p.utwor.tytul, wykonawca = p.utwor.wykonawca, kto = p.kto, status = status });
            if (k.historia.Count > 20) k.historia.RemoveRange(20, k.historia.Count - 20);
        }

        public static Wynik Sprawdz(string tekst)
        {
            if (!Spotify.Zalogowany) return new Wynik(false, J.T("Spotify nie jest podłączone.", "Spotify is not connected."));
            tekst = (tekst ?? "").Trim();
            if (tekst.Length == 0) return new Wynik(false, J.T("Wpisz tytuł.", "Type a title."));
            try
            {
                Utwor t = Spotify.Szukaj(U.clientId, tekst.Length > 200 ? tekst.Substring(0, 200) : tekst);
                return t == null ? new Wynik(false, J.T("Nie znalazłem takiego utworu.", "I could not find that song.")) : new Wynik(true, Nazwisko(t));
            }
            catch (BladSpotify e) { return new Wynik(false, Opis(e)); }
        }

        static Wynik Odmowa(string kto, string powod)
        {
            Dane.Log("Odmowa dla " + kto + ": " + powod);
            return new Wynik(false, powod);
        }

        // Gdy Streamer.bot i wlasne polaczenie z Twitchem widza te sama wiadomosc, druga kopia nie robi nic.
        // Pusty tekst odpowiedzi = nic nie pisac na czacie.
        public static Wynik Popros(string kto, string tekst, string zrodlo)
        {
            lock (Zamek)
            {
                string klucz = ((kto ?? "").Trim() + "|" + (tekst ?? "").Trim()).ToLowerInvariant();
                ostatnie.RemoveAll(delegate(Ostatnia o) { return (DateTime.UtcNow - o.kiedy).TotalSeconds > 15; });
                Ostatnia para = ostatnie.Find(delegate(Ostatnia o) { return o.klucz == klucz && o.zrodlo != zrodlo && o.zrodlo != "panel" && zrodlo != "panel"; });
                if (para != null)
                {
                    ostatnie.Remove(para);
                    return new Wynik(para.ok, "");
                }
                int przed = k.licznik;
                Wynik w;
                try { w = Dodaj(kto, tekst); }
                catch (Exception e)
                {
                    // kazda prosba musi skonczyc sie zaliczeniem albo zwrotem
                    Dane.Log("Prosba, blad: " + e.Message);
                    w = k.licznik != przed ? new Wynik(true, "") : new Wynik(false, J.T("Coś poszło nie tak. Spróbuj ponownie.", "Something went wrong. Try again."));
                }
                ostatnie.Add(new Ostatnia { klucz = klucz, zrodlo = zrodlo, kiedy = DateTime.UtcNow, ok = w.ok });
                return w;
            }
        }

        static Wynik Dodaj(string kto, string tekst)
        {
            kto = string.IsNullOrWhiteSpace(kto) ? "widz" : kto.Trim();
            tekst = (tekst ?? "").Trim();
            lock (Zamek)
            {
                if (!U.przyjmuj) return Odmowa(kto, J.T("Prośby o utwory są teraz wyłączone.", "Song requests are turned off right now."));
                if (!Spotify.Zalogowany) return Odmowa(kto, J.T("Spotify nie jest podłączone.", "Spotify is not connected."));
                if (tekst.Length == 0) return Odmowa(kto, J.T("Wpisz tytuł albo wklej link ze Spotify.", "Type a title or paste a Spotify link."));
                int moje = 0;
                foreach (var p in Wszystkie()) if (string.Equals(p.kto, kto, StringComparison.OrdinalIgnoreCase)) moje++;
                if (U.maxNaOsobe > 0 && moje >= U.maxNaOsobe) return Odmowa(kto, J.T("Masz już " + moje + " w kolejce. Poczekaj, aż zagrają.", "You already have " + moje + " in the queue. Wait for them to play."));
                try
                {
                    Utwor t;
                    Match m = Regex.Match(tekst, @"(?:open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?track/|spotify:track:)([A-Za-z0-9]{22})");
                    if (m.Success) t = Spotify.PoId(U.clientId, m.Groups[1].Value);
                    else if (Regex.IsMatch(tekst, @"https?://|spotify:|open\.spotify\.com|spotify\.link", RegexOptions.IgnoreCase))
                        return Odmowa(kto, J.T("Wklej link do jednego utworu ze Spotify albo wpisz tytuł.", "Paste a link to a single Spotify track or type a title."));
                    else t = Spotify.Szukaj(U.clientId, tekst.Length > 200 ? tekst.Substring(0, 200) : tekst);

                    if (t == null) Dane.Log("Bez trafienia, wpisane: " + Regex.Replace(tekst.Length > 100 ? tekst.Substring(0, 100) : tekst, @"\s+", " "));
                    if (t == null || t.id == null) return Odmowa(kto, J.T("Nie znalazłem takiego utworu. Wpisz: wykonawca - tytuł albo wklej link ze Spotify.", "I could not find that song. Type: artist - title, or paste a Spotify link."));
                    if (U.maxMinut > 0 && t.dlugoscMs > U.maxMinut * 60000) return Odmowa(kto, J.T("Utwór jest dłuższy niż " + U.maxMinut + " min.", "The song is longer than " + U.maxMinut + " min."));
                    if (U.bezExplicit && t.wulgarny) return Odmowa(kto, J.T("Utwory z wulgaryzmami są wyłączone.", "Explicit songs are turned off."));
                    string pelna = (t.wykonawca + " – " + t.tytul).ToLowerInvariant();
                    foreach (string wiersz in (U.zablokowane ?? "").Split('\n'))
                    {
                        string b = wiersz.Trim();
                        if (b.Length > 0 && (pelna.Contains(b.ToLowerInvariant()) || b.Contains(t.id)))
                            return Odmowa(kto, J.T("Ten utwór jest zablokowany.", "This song is blocked."));
                    }

                    // Bez odtwarzacza utwor nigdy by nie zagral, wiec lepiej od razu oddac punkty.
                    bool gra;
                    int zostalo;
                    Utwor obecny = Spotify.TerazGra(U.clientId, out gra, out zostalo);
                    if (obecny == null) return Odmowa(kto, J.T("Włącz odtwarzanie w Spotify i spróbuj ponownie.", "Start playback in Spotify and try again."));
                    if (gra && TenSam(obecny, t)) return Odmowa(kto, J.T("Ten utwór właśnie gra.", "This song is playing right now."));
                    foreach (var p in Wszystkie()) if (TenSam(p.utwor, t)) return Odmowa(kto, J.T("Ten utwór już czeka w kolejce.", "This song is already in the queue."));

                    var pozycja = new Pozycja { nr = ++k.licznik, utwor = t, kto = kto };
                    k.czekajace.Add(pozycja);
                    Zapisz();
                    try { PodajNastepny(); }
                    catch (BladSpotify e)
                    {
                        Dane.Log("Spotify " + e.Kod + " przy podawaniu: " + e.Message);
                        if (e.Kod >= 400 && e.Kod < 500 && e.Kod != 429 && k.czekajace.Count > 0 && k.czekajace[0] == pozycja)
                        {
                            k.czekajace.RemoveAt(0);
                            Zapisz();
                            return Odmowa(kto, Opis(e));
                        }
                    } // brak sieci albo 429: utwor czeka, ponowi petla
                    Dane.Log("Dodane dla " + kto + ": " + Nazwisko(t));
                    return new Wynik(true, J.T("Dodane do kolejki: ", "Added to the queue: ") + Nazwisko(t));
                }
                catch (BladSpotify e)
                {
                    Dane.Log("Spotify " + e.Kod + ": " + e.Message);
                    return Odmowa(kto, Opis(e));
                }
            }
        }

        // Wolac tylko pod zamkiem.
        static void PodajNastepny()
        {
            if (k.podana != null || k.czekajace.Count == 0) return;
            Pozycja p = k.czekajace[0];
            try { Spotify.DoKolejki(U.clientId, p.utwor.uri); }
            catch (BladSpotify e)
            {
                // utwor, ktorego Spotify uparcie nie przyjmuje, nie moze blokowac nastepnych
                if (e.Kod == 400 && ++nieudanePodania >= 3)
                {
                    DoHistorii(p, "nieudany");
                    k.czekajace.RemoveAt(0);
                    nieudanePodania = 0;
                    Zapisz();
                }
                throw;
            }
            nieudanePodania = 0;
            k.czekajace.RemoveAt(0);
            k.podana = p;
            zmianBezPodanego = 0;
            Zapisz();
            Dane.Log("Do Spotify jako nastepny: " + Nazwisko(p.utwor));
        }

        public static string Opis(BladSpotify e)
        {
            if (e.Kod == 404 && e.Message.Contains("NO_ACTIVE_DEVICE")) return J.T("Włącz odtwarzanie w Spotify i spróbuj ponownie.", "Start playback in Spotify and try again.");
            if (e.Kod == 403) return J.T("Spotify odmówiło. Sprawdź konto Premium.", "Spotify refused. Check your Premium account.");
            if (e.Kod == 429) return J.T("Spotify prosi o chwilę przerwy.", "Spotify asks for a short break.");
            if (e.Kod == 401 || e.Kod == 0) return e.Message;
            return J.T("Spotify zwróciło błąd ", "Spotify returned error ") + e.Kod + ".";
        }

        public static Wynik Pomin()
        {
            lock (Zamek)
            {
                try
                {
                    PodajNastepny(); // zeby po przeskoczeniu zagral nastepny od widzow, a nie z playlisty
                    string przed = teraz == null ? null : teraz.uri;
                    Spotify.Nastepny(U.clientId);
                    terazPominiety = true;
                    // czekamy na nowy utwor, zeby drugie klikniecie widzialo juz nowy stan
                    for (int i = 0; i < 10; i++)
                    {
                        Thread.Sleep(250);
                        bool gra;
                        int zostalo;
                        Utwor t = Spotify.TerazGra(U.clientId, out gra, out zostalo);
                        if (t == null || t.uri == przed) continue;
                        Zauwaz(t, gra);
                        break;
                    }
                    return new Wynik(true, J.T("Pominięte", "Skipped"));
                }
                catch (BladSpotify e) { Dane.Log("Pomin: " + e.Kod + " " + e.Message); return new Wynik(false, Opis(e)); }
            }
        }

        public static Wynik Usun(int nr)
        {
            lock (Zamek)
            {
                int i = k.czekajace.FindIndex(delegate(Pozycja p) { return p.nr == nr; });
                if (i >= 0)
                {
                    DoHistorii(k.czekajace[i], "usunięty");
                    k.czekajace.RemoveAt(i);
                }
                else if (k.podana != null && k.podana.nr == nr && !k.podana.usunieta)
                {
                    k.podana.usunieta = true; // juz jest w Spotify: pominiemy, gdy zacznie grac
                    DoHistorii(k.podana, "usunięty");
                }
                else return new Wynik(false, J.T("Tej pozycji już nie ma.", "That entry is gone."));
                Zapisz();
                return new Wynik(true, J.T("Usunięte", "Removed"));
            }
        }

        // krok: -1 wyzej, 1 nizej, 0 na poczatek
        public static Wynik Przesun(int nr, int krok)
        {
            lock (Zamek)
            {
                int i = k.czekajace.FindIndex(delegate(Pozycja p) { return p.nr == nr; });
                if (i < 0) return new Wynik(false, J.T("Tej pozycji nie da się już przesunąć.", "That entry can no longer be moved."));
                int j = krok == 0 ? 0 : Math.Max(0, Math.Min(k.czekajace.Count - 1, i + Math.Sign(krok)));
                Pozycja x = k.czekajace[i];
                k.czekajace.RemoveAt(i);
                k.czekajace.Insert(j, x);
                Zapisz();
                return new Wynik(true, J.T("Przesunięte", "Moved"));
            }
        }

        public static void Odswiez()
        {
            if (!Spotify.Zalogowany) { lock (Zamek) { teraz = null; terazOdWidza = null; problem = ""; } return; }
            try
            {
                lock (Zamek)
                {
                    bool gra;
                    int zostalo;
                    Utwor t = Spotify.TerazGra(U.clientId, out gra, out zostalo);
                    problem = "";
                    Zauwaz(t, gra);
                }
            }
            catch (BladSpotify e)
            {
                lock (Zamek) problem = Opis(e);
                if (e.Kod == 429) Thread.Sleep(30000);
            }
            catch (Exception e) { Dane.Log("Odswiezanie: " + e.Message); }
        }

        // Przyjmuje to, co teraz gra w Spotify. Wolac tylko pod zamkiem.
        static void Zauwaz(Utwor t, bool gra)
        {
            terazGra = gra;
            bool nowy = t != null && (teraz == null || teraz.uri != t.uri);
            bool inny = t != null && t.uri != ostatniUri; // zniknecie i powrot odtwarzacza to nie zmiana utworu
            if (nowy || t == null)
            {
                if (terazOdWidza != null) DoHistorii(terazOdWidza, terazPominiety ? "pominięty" : "zagrany");
                bool bylo = terazOdWidza != null;
                terazOdWidza = null;
                terazPominiety = false;
                if (bylo) Zapisz();
            }
            teraz = t;
            if (t != null) ostatniUri = t.uri;
            if (nowy && k.podana != null && TenSam(k.podana.utwor, t))
            {
                Pozycja p = k.podana;
                k.podana = null;
                Zapisz();
                if (p.usunieta)
                {
                    PodajNastepny(); // najpierw nastepny od widzow, zeby przeskok nie trafil w playliste
                    Spotify.Nastepny(U.clientId);
                    Dane.Log("Pominiety usuniety utwor: " + Nazwisko(t));
                    return;
                }
                terazOdWidza = p;
            }
            else if (inny && k.podana != null && ++zmianBezPodanego >= ZmianDoPonowienia)
            {
                if (Spotify.CzekaWKolejce(U.clientId, k.podana.utwor.uri)) zmianBezPodanego = 0;
                else
                {
                    if (!k.podana.usunieta) k.czekajace.Insert(0, k.podana);
                    k.podana = null;
                    Zapisz();
                }
            }
            if (t != null) PodajNastepny();
        }

        public static object Stan(string powrot)
        {
            lock (Zamek)
            {
                var lista = new List<object>();
                foreach (var p in Wszystkie())
                    lista.Add(new { nr = p.nr, tytul = p.utwor.tytul, wykonawca = p.utwor.wykonawca, kto = p.kto,
                                    dlugosc = p.utwor.dlugoscMs / 1000, wSpotify = p == k.podana });
                return new
                {
                    zalogowany = Spotify.Zalogowany,
                    dni = Spotify.DniDoWygasniecia,
                    powrot = powrot,
                    teraz = teraz == null ? null : new { tytul = teraz.tytul, wykonawca = teraz.wykonawca,
                                                         kto = terazOdWidza == null ? null : terazOdWidza.kto, gra = terazGra },
                    kolejka = lista,
                    historia = k.historia.ToArray(),
                    jezyk = J.Kod,
                    twitch = Twitch.Stan(),
                    wersja = Aktualizacje.Obecna,
                    aktualizacja = Aktualizacje.Stan(),
                    sbOstatnio = SbOstatnio,
                    problem = problem,
                    ustawienia = U
                };
            }
        }
    }

    static class Serwer
    {
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        public static int Port = 3042;
        public static string Adres { get { return "http://127.0.0.1:" + Port + "/"; } }
        static string Powrot { get { return Adres + "callback"; } }
        static HttpListener nasluch;

        public static void Start()
        {
            nasluch = new HttpListener();
            nasluch.Prefixes.Add(Adres);
            nasluch.Start();
            var w = new Thread(delegate()
            {
                while (nasluch.IsListening)
                {
                    HttpListenerContext k;
                    try { k = nasluch.GetContext(); } catch { break; }
                    ThreadPool.QueueUserWorkItem(delegate { Obsluz(k); });
                }
            });
            w.IsBackground = true;
            w.Start();
        }

        static void Obsluz(HttpListenerContext k)
        {
            try
            {
                var q = k.Request;
                // Obca strona w przegladarce nie moze sterowac programem: zly Host (DNS rebinding) albo brak
                // wlasnego naglowka przy zmianach konczy sie odmowa. CORS celowo nie jest wlaczony.
                if (q.UserHostName != "127.0.0.1:" + Port) { Odpowiedz(k, 403, "text/plain", "zly host"); return; }
                string s = q.Url.AbsolutePath;
                if (q.HttpMethod == "GET")
                {
                    if (s == "/" || s == "/dok") Odpowiedz(k, 200, "text/html", Zasob("panel.html"));
                    else if (s == "/instrukcja") Odpowiedz(k, 200, "text/html", Zasob("instrukcja.html").Replace("{{POWROT}}", Powrot).Replace("{{JEZYK}}", J.Kod).Replace("{{DOK}}", Powrot.Replace("/callback", "/dok")));
                    else if (s == "/akcja-sb") Odpowiedz(k, 200, "text/plain", Zasob("akcja-sb.cs"));
                    else if (s.StartsWith("/instrukcja/")) Obraz(k, s.Substring("/instrukcja/".Length));
                    else if (s == "/favicon.ico") Ikona(k);
                    else if (s == "/api/stan") Json(k, Kolejka.Stan(Powrot));
                    else if (s == "/callback") Powracajacy(k);
                    else Odpowiedz(k, 404, "text/plain", "brak");
                    return;
                }
                if (q.HttpMethod != "POST" || q.Headers["X-SR"] != "1") { Odpowiedz(k, 403, "text/plain", "odmowa"); return; }
                var f = Formularz(q);
                if (s == "/api/prosba")
                {
                    Wynik w = Kolejka.Popros(Pole(f, "kto"), Pole(f, "tekst"), Pole(f, "format") == "sb" ? "sb" : "panel");
                    if (Pole(f, "format") == "sb")
                    {
                        Kolejka.SbOstatnio = DateTime.Now.ToString("HH:mm:ss");
                        if (w.ok) Kolejka.Sprawdzone();
                        string czat = Kolejka.U.odpisujNaCzacie ? w.tekst.Replace("\n", " ") : "";
                        Odpowiedz(k, 200, "text/plain", (w.ok ? "OK" : "NIE") + "\n" + czat);
                    }
                    else Json(k, w);
                }
                else if (s == "/api/szukaj") Json(k, Kolejka.Sprawdz(Pole(f, "tekst"))); // co by weszlo, bez dodawania
                else if (s == "/api/pomin") Json(k, Kolejka.Pomin());
                else if (s == "/api/usun") { int nr; int.TryParse(Pole(f, "nr"), out nr); Json(k, Kolejka.Usun(nr)); }
                else if (s == "/api/przesun")
                {
                    int nr, krok;
                    int.TryParse(Pole(f, "nr"), out nr);
                    int.TryParse(Pole(f, "krok"), out krok);
                    Json(k, Kolejka.Przesun(nr, krok));
                }
                else if (s == "/api/ustawienia") Json(k, Zapisz(f));
                else if (s == "/api/zaloguj")
                {
                    if (Kolejka.U.clientId.Length == 0) { Json(k, new Wynik(false, J.T("Najpierw wklej Client ID.", "Paste the Client ID first."))); return; }
                    string adres = Spotify.AdresLogowania(Kolejka.U.clientId, Powrot);
                    if (Environment.GetEnvironmentVariable("SR_BEZ_PRZEGLADARKI") == "1") Json(k, new Wynik(true, adres));
                    else { Process.Start(adres); Json(k, new Wynik(true, J.T("Dokończ logowanie w przeglądarce", "Finish logging in in your browser"))); }
                }
                else if (s == "/api/wyloguj") { Spotify.Wyloguj(); Json(k, new Wynik(true, J.T("Wylogowane", "Logged out"))); }
                else if (s == "/api/twitch/zaloguj")
                {
                    Wynik w = Twitch.Zaloguj(); // przy sukcesie tekst = strona Twitcha z kodem
                    if (w.ok && Environment.GetEnvironmentVariable("SR_BEZ_PRZEGLADARKI") != "1")
                    {
                        Uri u;
                        if (Uri.TryCreate(w.tekst, UriKind.Absolute, out u) && u.Scheme == "https" && (u.Host == "twitch.tv" || u.Host.EndsWith(".twitch.tv"))) Process.Start(u.AbsoluteUri);
                        w = new Wynik(true, J.T("Potwierdź dostęp w przeglądarce", "Confirm access in your browser"));
                    }
                    Json(k, w);
                }
                else if (s == "/api/twitch/wyloguj") { Twitch.WylaczNagrode(); Twitch.Wyloguj(); Json(k, new Wynik(true, J.T("Twitch odłączony", "Twitch disconnected"))); }
                else Odpowiedz(k, 404, "text/plain", "brak");
            }
            catch (Exception e)
            {
                Dane.Log("Blad serwera: " + e);
                try { Odpowiedz(k, 500, "text/plain", "blad"); } catch { }
            }
        }

        static void Powracajacy(HttpListenerContext k)
        {
            string tekst;
            var q = k.Request.QueryString;
            try
            {
                if (q["code"] == null) tekst = J.T("Logowanie przerwane. Wróć do panelu.", "Login cancelled. Go back to the app.");
                else
                {
                    Spotify.DokonczLogowanie(Kolejka.U.clientId, Powrot, q["code"], q["state"]);
                    tekst = J.T("Spotify podłączone. Możesz zamknąć tę kartę.", "Spotify connected. You can close this tab.");
                }
            }
            catch (BladSpotify e)
            {
                Dane.Log("Logowanie: " + e.Kod + " " + e.Message);
                tekst = e.Message == J.T("Zacznij logowanie od nowa z panelu.", "Start the login again from the app.") ? e.Message : J.T("Spotify odrzuciło logowanie. Sprawdź Client ID i adres powrotny.", "Spotify rejected the login. Check the Client ID and the redirect address.");
            }
            Odpowiedz(k, 200, "text/html", "<!doctype html><meta charset=utf-8><title>" + Nazwa.Produkt + "</title><body style=\"font:18px sans-serif;background:#14121f;color:#f5f3ff;padding:3rem\">" + tekst);
        }

        static Wynik Zapisz(Dictionary<string, string> f)
        {
            var u = Kolejka.U;
            int n;
            if (f.ContainsKey("clientId"))
            {
                string id = f["clientId"].Trim();
                if (id.Length > 0 && !Regex.IsMatch(id, "^[A-Za-z0-9]{32}$")) return new Wynik(false, J.T("Client ID ma 32 znaki.", "A Client ID has 32 characters."));
                u.clientId = id;
            }
            if (f.ContainsKey("przyjmuj")) u.przyjmuj = f["przyjmuj"] == "1";
            if (f.ContainsKey("bezExplicit")) u.bezExplicit = f["bezExplicit"] == "1";
            if (f.ContainsKey("odpisujNaCzacie")) u.odpisujNaCzacie = f["odpisujNaCzacie"] == "1";
            if (f.ContainsKey("maxMinut") && int.TryParse(f["maxMinut"], out n)) u.maxMinut = Math.Max(0, Math.Min(60, n));
            if (f.ContainsKey("maxNaOsobe") && int.TryParse(f["maxNaOsobe"], out n)) u.maxNaOsobe = Math.Max(0, Math.Min(50, n));
            if (f.ContainsKey("zablokowane")) u.zablokowane = f["zablokowane"].Replace("\r", "");
            if (f.ContainsKey("jezyk") && (f["jezyk"] == "pl" || f["jezyk"] == "en")) u.jezyk = f["jezyk"];
            string drogaPrzed = u.droga;
            string przed = u.droga + "|" + u.twitchNazwa + "|" + u.twitchKoszt + "|" + u.komendaSr;
            if (f.ContainsKey("droga") && (f["droga"] == "" || f["droga"] == "twitch" || f["droga"] == "sb")) u.droga = f["droga"];
            if (f.ContainsKey("twitchNazwa"))
            {
                string nazwa = f["twitchNazwa"].Trim();
                if (nazwa.Length == 0 || nazwa.Length > 45) return new Wynik(false, J.T("Nazwa nagrody ma od 1 do 45 znaków.", "The reward name has 1 to 45 characters."));
                u.twitchNazwa = nazwa;
            }
            if (f.ContainsKey("twitchKoszt") && int.TryParse(f["twitchKoszt"], out n)) u.twitchKoszt = Math.Max(1, Math.Min(1000000, n));
            if (f.ContainsKey("komendaSr")) u.komendaSr = f["komendaSr"] == "1";
            if (f.ContainsKey("sprawdzajAktualizacje"))
            {
                bool bylo = u.sprawdzajAktualizacje;
                u.sprawdzajAktualizacje = f["sprawdzajAktualizacje"] == "1";
                if (u.sprawdzajAktualizacje && !bylo) Aktualizacje.SprawdzWTle();
            }
            if (f.ContainsKey("gotowe")) u.gotowe = f["gotowe"] == "1";
            if (drogaPrzed != u.droga) u.sprawdzone = false;
            Dane.ZapiszUstawienia(u);
            if (przed != u.droga + "|" + u.twitchNazwa + "|" + u.twitchKoszt + "|" + u.komendaSr) Twitch.Odswiez();
            if (drogaPrzed == "twitch" && u.droga != "twitch") Twitch.WylaczNagrode();
            return new Wynik(true, J.T("Zapisane", "Saved"));
        }

        static string Pole(Dictionary<string, string> f, string n) { string v; return f.TryGetValue(n, out v) ? v : ""; }

        static Dictionary<string, string> Formularz(HttpListenerRequest q)
        {
            var f = new Dictionary<string, string>();
            if (q.ContentLength64 > 100000) return f;
            string tresc;
            using (var r = new StreamReader(q.InputStream, Encoding.UTF8)) tresc = r.ReadToEnd();
            foreach (string para in tresc.Split('&'))
            {
                int i = para.IndexOf('=');
                if (i > 0) f[WebUtility.UrlDecode(para.Substring(0, i))] = WebUtility.UrlDecode(para.Substring(i + 1));
            }
            return f;
        }

        static string Zasob(string nazwa)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(nazwa))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd().Replace("{{NAZWA}}", Nazwa.Produkt);
        }

        // tylko zrzuty wbudowane w program (nazwa = zasob), nic z dysku
        static void Obraz(HttpListenerContext k, string nazwa)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("instrukcja/" + nazwa))
            {
                if (s == null) { Odpowiedz(k, 404, "text/plain", "brak"); return; }
                k.Response.ContentType = "image/jpeg";
                k.Response.ContentLength64 = s.Length;
                s.CopyTo(k.Response.OutputStream);
                k.Response.Close();
            }
        }

        static void Ikona(HttpListenerContext k)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ikona.ico"))
            {
                k.Response.ContentType = "image/x-icon";
                k.Response.ContentLength64 = s.Length;
                s.CopyTo(k.Response.OutputStream);
                k.Response.Close();
            }
        }

        static void Json(HttpListenerContext k, object o) { Odpowiedz(k, 200, "application/json", Js.Serialize(o)); }

        static void Odpowiedz(HttpListenerContext k, int kod, string typ, string tresc)
        {
            byte[] b = Encoding.UTF8.GetBytes(tresc);
            k.Response.StatusCode = kod;
            k.Response.ContentType = typ + "; charset=utf-8";
            k.Response.Headers["Cache-Control"] = "no-store";
            k.Response.Headers["X-Frame-Options"] = "DENY";
            k.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'";
            k.Response.ContentLength64 = b.Length;
            k.Response.OutputStream.Write(b, 0, b.Length);
            k.Response.Close();
        }
    }

    static class Program
    {
        const string KluczAutostartu = @"Software\Microsoft\Windows\CurrentVersion\Run";

        [STAThread]
        static void Main(string[] argumenty)
        {
            bool bezIkony = Array.IndexOf(argumenty, "--bez-ikony") >= 0;
            bool wTle = Array.IndexOf(argumenty, "--w-tle") >= 0; // autostart: bez okna
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue = false;
            Dane.Start();

            int port;
            if (int.TryParse(Environment.GetEnvironmentVariable("SR_PORT"), out port)) Serwer.Port = port;

            bool pierwszy;
            using (var mutex = new Mutex(true, "SongRequest-" + Serwer.Port, out pierwszy))
            {
                if (!pierwszy) { if (!bezIkony) OtworzOkno(); return; }
                Kolejka.U = Dane.WczytajUstawienia();
                Spotify.Start();
                Kolejka.Wczytaj();
                try { Serwer.Start(); }
                catch (HttpListenerException e)
                {
                    Dane.Log("Nie moge otworzyc portu " + Serwer.Port + ": " + e.Message);
                    if (!bezIkony) MessageBox.Show(J.T("Port " + Serwer.Port + " jest zajęty. Zamknij program, który go używa.", "Port " + Serwer.Port + " is busy. Close the program that uses it."), Nazwa.Produkt);
                    return;
                }
                Dane.Log("Start, panel: " + Serwer.Adres);
                Twitch.Start();
                Aktualizacje.Start();

                var petla = new Thread(delegate()
                {
                    while (true)
                    {
                        try { Kolejka.Odswiez(); } catch (Exception e) { Dane.Log("Odswiezanie: " + e.Message); }
                        Thread.Sleep(3000);
                    }
                });
                petla.IsBackground = true;
                petla.Start();

                if (bezIkony) { Thread.Sleep(Timeout.Infinite); return; }

                var menu = new ContextMenuStrip();
                var otworz = menu.Items.Add("", null, delegate { OtworzOkno(); });
                var autostart = new ToolStripMenuItem("") { Checked = Autostart() };
                autostart.Click += delegate { UstawAutostart(!autostart.Checked); autostart.Checked = Autostart(); };
                menu.Items.Add(autostart);
                var koniec = menu.Items.Add("", null, delegate { Twitch.Wstrzymaj(); Application.Exit(); });
                // napisy przy kazdym otwarciu, bo jezyk mozna zmienic w trakcie
                Action napisy = delegate { otworz.Text = J.T("Otwórz ", "Open ") + Nazwa.Produkt; autostart.Text = J.T("Uruchamiaj z Windowsem", "Start with Windows"); koniec.Text = J.T("Zakończ", "Quit"); };
                napisy();
                menu.Opening += delegate { napisy(); };
                var ikona = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), Text = Nazwa.Produkt, ContextMenuStrip = menu, Visible = true };
                ikona.DoubleClick += delegate { OtworzOkno(); };
                if (!wTle) OtworzOkno();
                Application.Run();
                ikona.Visible = false;
            }
        }

        // Wlasne okno bez paska adresu: Edge w trybie aplikacji (jest w kazdym Windows 10/11). Bez Edge zwykla przegladarka.
        static void OtworzOkno()
        {
            string edge = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe", "", null) as string;
            try
            {
                if (edge != null && File.Exists(edge)) Process.Start(edge, "--app=" + Serwer.Adres + "?okno --window-size=520,800");
                else Process.Start(Serwer.Adres);
            }
            catch (Exception e) { Dane.Log("Nie otworzylem okna: " + e.Message); }
        }

        static bool Autostart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(KluczAutostartu)) return k != null && k.GetValue("SongRequest") != null;
        }

        static void UstawAutostart(bool wlacz)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KluczAutostartu))
            {
                if (wlacz) k.SetValue("SongRequest", "\"" + Application.ExecutablePath + "\" --w-tle");
                else k.DeleteValue("SongRequest", false);
            }
        }
    }
}
