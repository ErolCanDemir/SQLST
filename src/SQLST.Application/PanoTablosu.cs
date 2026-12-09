using System.Data;
using System.Globalization;
using System.Text;

namespace SQLST.Application;

/// <summary>
/// 📋 Sonuç grid'inden panoya giden TABLO (v23-S37 — kullanıcı 8 Ara 2026: <i>"başlıklı ya da başlıksız
/// kopyalama… kolon çok uzunsa kolonlardan kayıyor ve ne olduğu belli olmuyor"</i>).
///
/// Pano tek biçim taşımaz: aynı kopyada İKİ biçim birden konur ve yapıştırılan yer kendine uyanı alır.
/// <list type="bullet">
/// <item><b>Düz metin</b> (<see cref="Metin"/>): sekmeyle ayrılmış HAM değerler — Not Defteri, SQL editörü,
/// sohbet kutusu. Sözleşme v23-S8'den beri aynı: değer olduğu gibi, NULL → "NULL".</item>
/// <item><b>HTML tablo</b> (<see cref="Html"/> + <see cref="CfHtml"/>): Excel, Word, Outlook, Teams bunu alır.
/// Hücre SINIRI biçimin kendisindedir; uzun ya da çok satırlı değer komşu kolona/satıra TAŞMAZ. Düz metinde
/// bu mümkün değil — değerin içindeki satır sonu, satır ayracıyla aynı karakterdir.</item>
/// </list>
///
/// Excel'e düşen değerler ÖLÇÜLDÜ (Excel 16, tr-TR, 8 Ara 2026): ipucu verilmeyen HTML hücresinde
/// <c>00123</c> → 123, <c>=1+1</c> → 2 (formül ÇALIŞIR), 19 haneli no → 1,23E+18, tarih yeniden biçimlenir.
/// Bu yüzden metin hücreleri <c>mso-number-format:"\@"</c> ile METİN, sayılar <c>x:num</c> ile (yerel
/// ayardan bağımsız) SAYI olarak işaretlenir; hücre içi satır sonu <c>mso-data-placement:same-cell</c>,
/// ardışık/kenar boşluklar <c>mso-spacerun</c> ile korunur (onsuz Excel boşlukları teke indirir).
/// </summary>
public static class PanoTablosu
{
    private const string ParcaBasi = "<!--StartFragment-->";
    private const string ParcaSonu = "<!--EndFragment-->";
    private const string HucreIciSatirSonu = "<br style=\"mso-data-placement:same-cell;\">";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Sekmeyle ayrılmış düz metin. <paramref name="dahil"/> verilirse (dikdörtgen olmayan seçim) dışarıda
    /// kalan hücre BOŞ yazılır — kolonlar hizada kalır. <paramref name="sondaSatirSonu"/>: düğme kopyasında
    /// her satır sonlanır; Ctrl+C'de son satırın ardına satır sonu eklenmez (WHERE'e yapıştırınca bozmasın).
    /// </summary>
    public static string Metin(
        IReadOnlyList<DataColumn> kolonlar, IReadOnlyList<DataRow> satirlar, bool basliklarla,
        Func<DataRow, DataColumn, bool>? dahil = null, bool sondaSatirSonu = true)
    {
        var sb = new StringBuilder();
        bool ilk = true;

        void SatirBasi()
        {
            if (!ilk)
                sb.Append("\r\n");
            ilk = false;
        }

        if (basliklarla)
        {
            SatirBasi();
            for (int k = 0; k < kolonlar.Count; k++)
            {
                if (k > 0)
                    sb.Append('\t');
                sb.Append(kolonlar[k].ColumnName);
            }
        }

        foreach (DataRow satir in satirlar)
        {
            SatirBasi();
            for (int k = 0; k < kolonlar.Count; k++)
            {
                if (k > 0)
                    sb.Append('\t');
                if (dahil is null || dahil(satir, kolonlar[k]))
                    sb.Append(HamDeger.Metin(satir, kolonlar[k]));
            }
        }

        if (sondaSatirSonu && !ilk)
            sb.Append("\r\n");
        return sb.ToString();
    }

    /// <summary>HTML belge — tablo <c>StartFragment/EndFragment</c> işaretleri arasında (panoya
    /// <see cref="CfHtml"/> ile sarılarak konur).</summary>
    public static string Html(
        IReadOnlyList<DataColumn> kolonlar, IReadOnlyList<DataRow> satirlar, bool basliklarla,
        Func<DataRow, DataColumn, bool>? dahil = null)
    {
        var sb = new StringBuilder();
        sb.Append("<html xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><head><meta charset=\"utf-8\">")
          .Append("<style>.m{mso-number-format:\"\\@\";}td,th{vertical-align:top;}</style></head><body>")
          .Append(ParcaBasi)
          // Kenarlık özniteliği PARÇANIN içinde: tarayıcı tabanlı hedefler (Teams, web posta) <head>'deki
          // stili atar, tablo çizgisiz kalırdı. Yazı tipi BİLEREK verilmez — hedefin kendi yazı tipi kalsın.
          .Append("<table border=\"1\" cellspacing=\"0\" cellpadding=\"3\" style=\"border-collapse:collapse\">");

        if (basliklarla)
        {
            sb.Append("<tr>");
            foreach (DataColumn k in kolonlar)
            {
                sb.Append("<th class=\"m\">");
                MetinYaz(sb, k.ColumnName);
                sb.Append("</th>");
            }
            sb.Append("</tr>");
        }

        foreach (DataRow satir in satirlar)
        {
            sb.Append("<tr>");
            foreach (DataColumn k in kolonlar)
            {
                if (dahil is not null && !dahil(satir, k))
                {
                    sb.Append("<td></td>");
                    continue;
                }

                string ham = HamDeger.Metin(satir, k);
                if (SayiMi(satir[k], ham, out string sayi))
                {
                    sb.Append("<td x:num=\"").Append(sayi).Append("\">").Append(ham).Append("</td>");
                }
                else
                {
                    sb.Append("<td class=\"m\">");
                    MetinYaz(sb, ham);
                    sb.Append("</td>");
                }
            }
            sb.Append("</tr>");
        }

        sb.Append("</table>").Append(ParcaSonu).Append("</body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// Belgeyi Windows "HTML Format" pano biçimine sarar. Başlıktaki dört konum UTF-8 BAYT konumudur
    /// (karakter değil) — Türkçe karakterde ikisi ayrışır; yanlış hesap yapıştırılan tabloyu keser.
    /// </summary>
    public static string CfHtml(string belge)
    {
        const string sablon = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        int baslik = Encoding.UTF8.GetByteCount(string.Format(Inv, sablon, 0, 0, 0, 0));
        int parcaBasi = belge.IndexOf(ParcaBasi, StringComparison.Ordinal) + ParcaBasi.Length;
        int parcaSonu = belge.LastIndexOf(ParcaSonu, StringComparison.Ordinal);
        if (parcaBasi < ParcaBasi.Length || parcaSonu < parcaBasi)
            throw new ArgumentException("Belgede StartFragment/EndFragment işaretleri yok.", nameof(belge));

        return string.Format(Inv, sablon,
                   baslik,
                   baslik + Encoding.UTF8.GetByteCount(belge),
                   baslik + Encoding.UTF8.GetByteCount(belge.AsSpan(0, parcaBasi)),
                   baslik + Encoding.UTF8.GetByteCount(belge.AsSpan(0, parcaSonu)))
               + belge;
    }

    /// <summary>
    /// Değer Excel'e SAYI olarak gitsin mi? Sayısal tip + en çok 15 anlamlı hane (Excel sayıyı double tutar;
    /// fazlası sessizce yuvarlanır — 19 haneli kimlik/IBAN/kart no bozulurdu, o yüzden metin kalır).
    /// bit kolonu ham "1"/"0" ise sayıdır; PostgreSQL'in "true"/"false"u metindir.
    /// </summary>
    internal static bool SayiMi(object? deger, string ham, out string sayi)
    {
        sayi = deger switch
        {
            sbyte or byte or short or ushort or int or uint or long or ulong => Convert.ToString(deger, Inv)!,
            decimal m => m.ToString(Inv),
            double d when double.IsFinite(d) => d.ToString("R", Inv),
            float f when float.IsFinite(f) => f.ToString("R", Inv),
            bool when ham is "1" or "0" => ham,
            _ => "",
        };
        if (sayi.Length == 0)
            return false;

        int hane = 0;
        bool basladi = false;
        foreach (char c in sayi)
        {
            if (c is 'E' or 'e')
                break;
            if (c is < '0' or > '9' || (c == '0' && !basladi))
                continue;
            basladi = true;
            hane++;
        }
        return hane <= 15;
    }

    /// <summary>Hücre metnini HTML'e yazar: kaçış + hücre içi satır sonu + korunması gereken boşluklar.</summary>
    private static void MetinYaz(StringBuilder sb, string metin)
    {
        int n = metin.Length;
        for (int i = 0; i < n; i++)
        {
            char c = metin[i];
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\r':
                    if (i + 1 < n && metin[i + 1] == '\n')
                        i++;
                    sb.Append(HucreIciSatirSonu);
                    break;
                case '\n': sb.Append(HucreIciSatirSonu); break;
                case ' ':
                    int j = i;
                    while (j < n && metin[j] == ' ')
                        j++;
                    // HTML tek boşluğu korur; ardışık boşluk ve satır başı/sonu boşluğu ise teke iner ya da
                    // silinir. Excel'in kendi biçimiyle sarılır — yapıştırınca yine GERÇEK boşluk olur (ölçüldü).
                    bool kenar = i == 0 || j == n || metin[i - 1] is '\r' or '\n' || metin[j] is '\r' or '\n';
                    if (j - i == 1 && !kenar)
                    {
                        sb.Append(' ');
                    }
                    else
                    {
                        sb.Append("<span style=\"mso-spacerun:yes\">");
                        for (int b = i; b < j; b++)
                            sb.Append("&nbsp;");
                        sb.Append("</span>");
                    }
                    i = j - 1;
                    break;
                default:
                    if (c >= ' ' || c == '\t') // diğer denetim karakterleri HTML'de geçersiz — atlanır
                        sb.Append(c);
                    break;
            }
        }
    }
}
