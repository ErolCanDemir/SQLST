using System.Data;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace SQLST.Application;

/// <summary>
/// Tek sayfalık HTML sonuç raporu (V2-S9, Ö6): sorgu + sunucu/DB + zaman + süre +
/// sonuç tabloları tek dosyada, tema renkleriyle (antrasit + turkuaz — Tema B).
/// "Bak şu sonuca" e-postasının eki olacak kanıt niteliğinde çıktı.
/// </summary>
public static class HtmlRaporYazici
{
    /// <summary>Rapor başına satır tavanı — tarayıcıyı boğmamak için (aşımda dürüst not düşülür).</summary>
    public const int SatirTavani = 1000;

    /// <summary>
    /// Bu uzunluğun (ya da <see cref="UzunHucreSatiri"/> satırın) üstündeki hücre KATLANIR: ilk birkaç satırı
    /// görünür, altındaki "tümünü göster" ile açılır (v23-S37 — kullanıcı 8 Ara 2026: <i>"bir kolondaki veri çok
    /// uzunsa sağa doğru kayıyor"</i>). Değerin TAMAMI dosyadadır; yazdırırken hepsi açık basılır.
    /// </summary>
    public const int UzunHucreEsigi = 300;

    /// <summary>Bu kadar satırdan fazla satır sonu içeren hücre de katlanır.</summary>
    public const int UzunHucreSatiri = 4;

    /// <param name="grafikler">📊 v23-S24 S2: set sırası → PNG (base64). Açık grafik paneli olan setlerin
    /// grafiği tablonun ÜSTÜNE gömülür ("rapora dönüştür"); yoksa rapor eskisi gibi.</param>
    public static string Yaz(
        string sunucu, string? veritabani, string sql, string sureMetni,
        IReadOnlyList<(string Baslik, DataTable Tablo)> setler, DateTime zaman,
        IReadOnlyDictionary<int, string>? grafikler = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"tr\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>SQLST raporu — {K(veritabani ?? sunucu)}</title>");
        sb.AppendLine("""
            <style>
            body { font-family: 'Segoe UI', sans-serif; margin: 24px; color: #263238; }
            .baslik { background: #263238; color: #fff; padding: 14px 18px; border-radius: 6px 6px 0 0; }
            .baslik h1 { margin: 0; font-size: 18px; }
            .meta { background: #EEF6F5; padding: 10px 18px; font-size: 13px; border-bottom: 2px solid #1B7A70; }
            .meta span { margin-right: 18px; }
            pre.sql { background: #FAFAFA; border: 1px solid #DDD; border-radius: 4px; padding: 12px;
                      font-family: 'Cascadia Mono', Consolas, monospace; font-size: 13px; overflow-x: auto; }
            /* Uzun değer SAĞA TAŞMAZ (v23-S37): hücre en çok 520px genişler, metin hücrenin içinde alt satıra
               iner (boşluksuz JSON/URL/hex dahil — overflow-wrap:anywhere). Satır sonları korunur (pre-wrap).
               Çok kolonlu tablo sayfayı değil yalnız KENDİ kutusunu yatay kaydırır. */
            .tablo-kap { overflow-x: auto; max-width: 100%; margin: 10px 0 24px; }
            table { border-collapse: collapse; font-size: 13px; }
            th { background: #1B7A70; color: #fff; padding: 6px 10px; text-align: left; white-space: nowrap; vertical-align: bottom; }
            td { border-bottom: 1px solid #E0E0E0; padding: 5px 10px; vertical-align: top; line-height: 1.45;
                 max-width: 520px; white-space: pre-wrap; overflow-wrap: anywhere; word-break: break-word; }
            tr:nth-child(even) td { background: #F7FAFA; }
            /* Çok uzun hücre katlanır: ilk 4 satır görünür, etiket tümünü açar (onay kutusu hilesi — betiksiz,
               her tarayıcıda çalışır). Yazdırmada hepsi açık basılır. */
            td.uzun { min-width: 300px; }
            td.uzun input { position: absolute; opacity: 0; pointer-events: none; }
            td.uzun .ic { max-height: 5.8em; overflow: hidden; }
            td.uzun input:checked + .ic { max-height: none; }
            td.uzun label { display: inline-block; margin-top: 3px; color: #1B7A70; font-size: 11.5px;
                            cursor: pointer; user-select: none; white-space: nowrap; }
            td.uzun label .k, td.uzun input:checked ~ label .a { display: none; }
            td.uzun input:checked ~ label .k { display: inline; }
            td.uzun input:focus-visible ~ label { outline: 2px solid #1B7A70; outline-offset: 2px; }
            @media print {
              /* Kâğıtta kaydırma yok: tek satırlık uzun SQL kırpılmasın, alt satıra insin. */
              pre.sql { white-space: pre-wrap; overflow-wrap: anywhere; overflow: visible; }
              .tablo-kap { overflow: visible; }
              td.uzun .ic { max-height: none !important; }
              td.uzun label { display: none; }
            }
            .null { color: #999; font-style: italic; }
            .not { color: #8D6E00; background: #FFF8E1; padding: 6px 10px; border-radius: 4px; font-size: 12px; }
            h2 { font-size: 15px; color: #1B7A70; margin-bottom: 2px; }
            .altbilgi { color: #999; font-size: 11px; margin-top: 30px; }
            img.grafik { display: block; max-width: 100%; border: 1px solid #DDD; border-radius: 4px; margin: 8px 0 14px; }
            </style></head><body>
            """);
        sb.AppendLine($"<div class=\"baslik\"><h1>SQLST sorgu raporu</h1></div>");
        sb.AppendLine($"<div class=\"meta\"><span>🖥 {K(sunucu)}</span><span>🗄 {K(veritabani ?? "-")}</span>"
            + $"<span>🕘 {zaman:dd.MM.yyyy HH:mm:ss}</span><span>⏱ {K(sureMetni)}</span></div>");
        sb.AppendLine($"<h2>Sorgu</h2><pre class=\"sql\">{K(sql)}</pre>");

        int uzunSira = 0; // katlanan hücrelerin onay kutusu kimliği (belge genelinde benzersiz)
        for (int s = 0; s < setler.Count; s++)
        {
            (string baslik, DataTable tablo) = setler[s];
            sb.AppendLine($"<h2>{K(baslik)}</h2>");
            if (grafikler is not null && grafikler.TryGetValue(s, out string? png) && png.Length > 0)
                sb.AppendLine($"<img class=\"grafik\" alt=\"Grafik — {K(baslik)}\" src=\"data:image/png;base64,{png}\">");
            int satirSayisi = Math.Min(tablo.Rows.Count, SatirTavani);
            if (tablo.Rows.Count > SatirTavani)
                sb.AppendLine($"<div class=\"not\">İlk {SatirTavani:N0} satır gösteriliyor (toplam {tablo.Rows.Count:N0}).</div>");

            sb.AppendLine("<div class=\"tablo-kap\"><table><tr>");
            foreach (DataColumn kolon in tablo.Columns)
                sb.Append($"<th>{K(kolon.ColumnName)}</th>");
            sb.AppendLine("</tr>");
            for (int i = 0; i < satirSayisi; i++)
            {
                sb.Append("<tr>");
                foreach (DataColumn kolon in tablo.Columns)
                {
                    object? deger = tablo.Rows[i][kolon];
                    if (deger is null or DBNull)
                    {
                        sb.Append("<td class=\"null\">NULL</td>");
                        continue;
                    }

                    string metin = HamDeger.Metin(tablo.Rows[i], kolon); // v23-S13: ham
                    if (!UzunMu(metin))
                    {
                        sb.Append($"<td>{K(metin)}</td>");
                        continue;
                    }

                    string kimlik = $"u{++uzunSira}";
                    sb.Append($"<td class=\"uzun\"><input type=\"checkbox\" id=\"{kimlik}\"><div class=\"ic\">{K(metin)}</div>")
                      .Append($"<label for=\"{kimlik}\"><span class=\"a\">▾ tümünü göster ({metin.Length:N0} karakter)</span>")
                      .Append("<span class=\"k\">▴ daralt</span></label></td>");
                }
                sb.AppendLine("</tr>");
            }
            sb.AppendLine("</table></div>");
        }

        sb.AppendLine($"<div class=\"altbilgi\">SQLST ile üretildi — {DateTime.Now:dd.MM.yyyy HH:mm}</div>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    /// <summary>Hücre katlanacak kadar uzun mu: karakter eşiği ya da satır sonu sayısı.</summary>
    private static bool UzunMu(string metin)
    {
        if (metin.Length > UzunHucreEsigi)
            return true;
        int satir = 0;
        foreach (char c in metin)
            if (c == '\n' && ++satir >= UzunHucreSatiri)
                return true;
        return false;
    }

    public static Task DosyayaYazAsync(string html, string yol, CancellationToken ct = default)
        => System.IO.File.WriteAllTextAsync(yol, html, new UTF8Encoding(true), ct);

    // WebUtility.HtmlEncode 0xA0-0xFF aralığını &#N; yapar (ü → &#252;) — Türkçe ham kalsın,
    // dosya zaten UTF-8; yalnız <>&"' kaçırılır.
    private static readonly HtmlEncoder Kacirici = HtmlEncoder.Create(UnicodeRanges.All);

    private static string K(string metin) => Kacirici.Encode(metin);
}
