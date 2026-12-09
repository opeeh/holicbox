# Zrzuty panelu do instrukcji na przykladowych danych (bez programu i bez Spotify).
# Uzycie: python F:\VibeCoding\SYSTEM\_kod\holicbox\zrzuty.py   (Edge + Pillow)
import json, os, subprocess, tempfile
from pathlib import Path
from PIL import Image

K = Path(__file__).parent
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
NAZWA = (K / "nazwa.txt").read_text(encoding="utf-8-sig").strip()
USTAWIENIA = {"clientId": "", "przyjmuj": True, "maxMinut": 8, "maxNaOsobe": 2, "bezExplicit": False,
              "zablokowane": "", "odpisujNaCzacie": False, "droga": "", "twitchNazwa": "Song Request",
              "twitchKoszt": 50, "komendaSr": True, "gotowe": False, "sprawdzone": False}
TWITCH = {"dostepny": True, "polaczony": False, "kanal": "", "kod": "", "adres": "", "nasluchuje": False, "blad": "", "uwaga": ""}
BAZA = {"zalogowany": False, "dni": 0, "powrot": "http://127.0.0.1:3042/callback", "teraz": None,
        "kolejka": [], "historia": [], "problem": "", "ustawienia": USTAWIENIA, "jezyk": "pl",
        "twitch": TWITCH, "sbOstatnio": ""}
KOLEJKA = [{"nr": i, "tytul": t, "wykonawca": w, "kto": o, "dlugosc": d, "wSpotify": i == 1} for i, t, w, o, d in [
    (1, "Przykładowa piosenka", "Wykonawca A", "widz1", 187), (2, "Druga piosenka", "Wykonawca B", "widz2", 214),
    (3, "Trzecia piosenka", "Wykonawca C", "widz3", 162)]]
STANY = {
    "05-podlacz": (BAZA, 520, 900),
    "07-wybor": ({**BAZA, "zalogowany": True, "dni": 180}, 520, 720),
    "08-twitch": ({**BAZA, "zalogowany": True, "dni": 180, "ustawienia": {**USTAWIENIA, "droga": "twitch"},
                   "twitch": {**TWITCH, "kod": "ABCD-EFGH", "adres": "https://www.twitch.tv/activate"}}, 520, 1300),
    "06-kolejka": ({**BAZA, "zalogowany": True, "dni": 180, "kolejka": KOLEJKA,
                    "ustawienia": {**USTAWIENIA, "droga": "twitch", "gotowe": True, "sprawdzone": True},
                    "twitch": {**TWITCH, "polaczony": True, "nasluchuje": True, "kanal": "kanal"},
                    "teraz": {"tytul": "Teraz grająca piosenka", "wykonawca": "Wykonawca", "kto": "widz4", "gra": True}},
                   520, 800),
}

def przyklady(tekst, jezyk):  # przykladowe tytuly w jezyku zrzutu
    if jezyk == "en":
        for pl, en in (("Teraz grająca piosenka", "Song playing now"), ("Przykładowa piosenka", "Example song"),
                       ("Druga piosenka", "Second song"), ("Trzecia piosenka", "Third song"),
                       ("Wykonawca", "Artist"), ("widz", "viewer")):
            tekst = tekst.replace(pl, en)
    return tekst


panel = (K / "src" / "panel.html").read_text(encoding="utf-8").replace("{{NAZWA}}", NAZWA)
with tempfile.TemporaryDirectory() as tmp:
    for nazwa, (stan, szer, wys) in [(n + k, ({**s, "jezyk": j}, w, h)) for n, (s, w, h) in STANY.items() for j, k in (("pl", ""), ("en", "-en"))]:
        atrapa = "<script>window.fetch=async()=>({json:async()=>(%s)})</script>" % przyklady(json.dumps(stan, ensure_ascii=False), stan["jezyk"])
        strona = Path(tmp) / (nazwa + ".html")
        strona.write_text(panel.replace("<head>", "<head>" + atrapa, 1), encoding="utf-8")
        png = Path(tmp) / (nazwa + ".png")
        subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--lang=pl",
                        "--user-data-dir=" + os.path.join(tmp, "profil"), "--virtual-time-budget=3000",
                        f"--window-size={szer},{wys}", f"--screenshot={png}", strona.as_uri()],
                       check=True, capture_output=True, timeout=60)
        Image.open(png).convert("RGB").save(K / "instrukcja" / (nazwa + ".jpg"), quality=90)
        print(nazwa, Image.open(png).size)
