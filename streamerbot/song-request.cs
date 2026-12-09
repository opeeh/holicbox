using System;
using System.Collections.Specialized;
using System.Net;
using System.Text;

// Akcja "Song Request" (wyzwalacz: Twitch -> Channel Reward -> Reward Redemption, nagroda z wpisywanym tekstem).
// Przekazuje prosbe do programu Song Request na tym samym komputerze (song-request/ w repo). Gdy utwor wszedl do
// kolejki, zalicza nagrode; gdy nie (albo program nie dziala), anuluje ja i widz dostaje punkty z powrotem.
// Zwrot dziala tylko dla nagrody utworzonej w Streamer.bocie (ograniczenie Twitcha).
// Na czat pisze tylko wtedy, gdy w panelu programu wlaczone jest "Odpisuj widzom na czacie".
public class CPHInline
{
    public bool Execute()
    {
        string kto = Arg("user");
        string tekst = Arg("rawInput");
        string nagroda = Arg("rewardId");
        string wymiana = Arg("redemptionId");
        bool ok = false;
        string czat = "";
        try
        {
            using (var w = new WebClient())
            {
                w.Encoding = Encoding.UTF8;
                w.Headers.Add("X-SR", "1");
                var f = new NameValueCollection();
                f.Add("kto", kto);
                f.Add("tekst", tekst);
                f.Add("format", "sb");
                string[] odp = Encoding.UTF8.GetString(w.UploadValues("http://127.0.0.1:3042/api/prosba", f)).Split('\n');
                ok = odp[0] == "OK";
                if (odp.Length > 1) czat = odp[1];
            }
        }
        catch (Exception e)
        {
            CPH.LogWarn("[Song Request] program nie odpowiada: " + e.Message);
        }
        if (nagroda.Length > 0 && wymiana.Length > 0)
        {
            bool wynik = ok ? CPH.TwitchRedemptionFulfill(nagroda, wymiana) : CPH.TwitchRedemptionCancel(nagroda, wymiana);
            if (!wynik) CPH.LogWarn("[Song Request] Twitch nie przyjal " + (ok ? "zaliczenia" : "zwrotu") + " (nagroda spoza Streamer.bota?)");
        }
        if (czat.Length > 0) CPH.SendMessage("@" + kto + " " + czat);
        return true;
    }

    string Arg(string n)
    {
        object v;
        return args.TryGetValue(n, out v) && v != null ? v.ToString() : "";
    }
}
