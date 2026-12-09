using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace SongRequest
{
    // Sprawdza, czy na GitHubie jest nowsze wydanie. Niczego nie pobiera ani nie instaluje: pokazuje tylko pasek z linkiem.
    // Wysyla jedno zapytanie GET o publiczne dane wydania, bez zadnych danych uzytkownika.
    static class Aktualizacje
    {
        const string Domyslny = "https://api.github.com/repos/opeeh/holicbox/releases/latest";
        static readonly object zamek = new object();
        static string wersja = "", adres = "";

        public static string Obecna
        {
            get { Version v = typeof(Aktualizacje).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        // Adres testowy tylko na 127.0.0.1, zeby test nie dotykal prawdziwego GitHuba.
        static string Adres
        {
            get
            {
                string t = Environment.GetEnvironmentVariable("SR_AKT_URL");
                return !string.IsNullOrEmpty(t) && t.StartsWith("http://127.0.0.1:") ? t : Domyslny;
            }
        }

        public static object Stan()
        {
            lock (zamek)
            {
                if (wersja.Length == 0 || !Kolejka.U.sprawdzajAktualizacje) return null;
                return new { wersja = wersja, adres = adres };
            }
        }

        public static void Start()
        {
            var w = new Thread(delegate()
            {
                Thread.Sleep(Adres == Domyslny ? 20000 : 1000); // najpierw niech program wystartuje
                while (true)
                {
                    if (Kolejka.U.sprawdzajAktualizacje) Sprawdz();
                    Thread.Sleep(TimeSpan.FromHours(12));
                }
            });
            w.IsBackground = true;
            w.Start();
        }

        public static void SprawdzWTle()
        {
            ThreadPool.QueueUserWorkItem(delegate { Sprawdz(); });
        }

        static void Sprawdz()
        {
            try
            {
                var q = (HttpWebRequest)WebRequest.Create(Adres);
                q.Timeout = 10000;
                q.UserAgent = "HolicBox/" + Obecna;
                q.Accept = "application/vnd.github+json";
                string tresc;
                using (var o = (HttpWebResponse)q.GetResponse())
                using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8))
                    tresc = r.ReadToEnd();
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(tresc);
                string tag = ((d["tag_name"] as string) ?? "").TrimStart('v', 'V');
                string link = (d["html_url"] as string) ?? "";
                Version nowa, obecna = new Version(Obecna);
                // link tylko do GitHuba, zeby panel nie pokazal obcego adresu
                bool dobry = Version.TryParse(tag, out nowa) && Regex.IsMatch(link, @"^https://github\.com/[^\s]+$");
                lock (zamek)
                {
                    if (dobry && nowa > obecna) { wersja = tag; adres = link; }
                    else { wersja = ""; adres = ""; }
                }
            }
            catch (Exception e) { Dane.Log("Aktualizacje: " + e.Message); } // brak sieci albo limit GitHuba: spróbujemy za 12 godzin
        }
    }
}
