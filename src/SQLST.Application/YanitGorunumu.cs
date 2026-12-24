using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SQLST.Application;

/// <summary>
/// SOAP/REST yanıtının EKRANDA gösterilecek hâli (v23-S40, kullanıcı bulgusu 2026-12-21: "5000 satır sonuç
/// dönen SOAP isteğinde proje donuyor").
///
/// Kök neden (ölçüldü): yanıt editörü (AvalonEdit) tek bir ÇOK UZUN satırı dizerken süre boyuttan çok daha
/// hızlı büyür — 45 bin karakter 0,13 sn, 89 bin 0,43 sn, 177 bin 2,6 sn UI kilidi; ~5 MB'lık tek satır
/// dakikalarca. Eski servislerin yaygın biçimi (<c>DataSet.GetXml()</c>'i METİN olarak döndürmek) tüm sonucu
/// tek elemanın içinde, kaçışlı, TEK SATIRDA getirir. Düzgün XML ise satırlara açılır ve sorun çıkarmaz
/// (3,5 MB → 85 bin satır, en uzun kilit 0,2 sn).
///
/// Bu sınıf saf: arka plan iş parçacığında çağrılır, arayüze dokunmaz. Ham gövde ASLA değişmez —
/// kopyalama/kaydetme/AI ham gövdeyle çalışır; burada üretilen yalnız görüntüdür.
/// </summary>
public static class YanitGorunumu
{
    /// <summary>Ekranda bir satırın en fazla bu kadar karakteri gösterilir (ölçümle seçildi: 10 bin
    /// karakterlik satır editörü fark edilir biçimde kilitlemez).</summary>
    public const int UzunSatirSiniri = 10_000;

    /// <summary>Metin olarak dönen iç XML ancak bu uzunluktan sonra açılır (kısa değerler dokunulmaz).</summary>
    public const int IcXmlEsigi = 200;

    private const int IcXmlEnFazlaDerinlik = 3;

    public sealed record Sonuc(string Metin, int IcXmlAcilan, int KisaltilanSatir, bool XmlCozuldu);

    /// <summary>
    /// SOAP yanıtı: XML ise girintilenir; metin olarak dönen iç XML (kaçışlı <c>&lt;NewDataSet&gt;…</c>)
    /// açılıp satırlara bölünür; yine de çok uzun kalan satırlar kısaltılır. XML değilse (HTML hata sayfası
    /// vb.) olduğu gibi alınır, yalnız uzun satırlar kısaltılır.
    /// </summary>
    public static Sonuc XmlHazirla(string govde)
    {
        string metin;
        int acilan = 0;
        bool cozuldu;
        try
        {
            XDocument belge = XDocument.Parse(govde);
            if (belge.Root is { } kok)
                acilan = IcXmlleriAc(kok, 0);
            metin = belge.ToString();
            cozuldu = true;
        }
        catch (XmlException)
        {
            metin = govde;
            cozuldu = false;
        }

        (string kisa, int kisaltilan) = UzunSatirlariKisalt(metin);
        return new Sonuc(kisa, acilan, kisaltilan, cozuldu);
    }

    /// <summary>
    /// <paramref name="sinir"/>'dan uzun her satırı keser ve sonuna kaç karakterin gösterilmediğini yazar.
    /// Satır sonları korunur; kısa satırlar dokunulmadan geçer (kısaltılacak satır yoksa aynı dize döner).
    /// </summary>
    public static (string Metin, int KisaltilanSatir) UzunSatirlariKisalt(string metin, int sinir = UzunSatirSiniri)
    {
        if (metin.Length <= sinir)
            return (metin, 0);

        StringBuilder? sb = null;
        int kisaltilan = 0, bas = 0, yazilan = 0;
        while (bas <= metin.Length)
        {
            int son = metin.IndexOf('\n', bas);
            int bitis = son < 0 ? metin.Length : son; // satırın sonu ('\n' hariç)
            int icerikSonu = bitis > bas && metin[bitis - 1] == '\r' ? bitis - 1 : bitis;
            int uzunluk = icerikSonu - bas;
            if (uzunluk > sinir)
            {
                sb ??= new StringBuilder(metin.Length / 2);
                sb.Append(metin, yazilan, bas + sinir - yazilan);
                sb.Append($" … [SQLST: bu satırın kalan {uzunluk - sinir:N0} karakteri ekranda gösterilmiyor — "
                          + "tamamı için ⧉ Ham yanıtı kopyala / 💾 Yanıtı kaydet]");
                yazilan = icerikSonu;
                kisaltilan++;
            }
            if (son < 0)
                break;
            bas = son + 1;
        }

        if (sb is null)
            return (metin, 0);
        sb.Append(metin, yazilan, metin.Length - yazilan);
        return (sb.ToString(), kisaltilan);
    }

    /// <summary>Yalnız metin içeren ve metni XML olan elemanları, metni çözülmüş XML düğümleriyle değiştirir.
    /// Önüne bir yorum düşer ki ekranda gördüğünün servisin METİN olarak döndüğü bilinsin.</summary>
    private static int IcXmlleriAc(XElement kok, int derinlik)
    {
        if (derinlik >= IcXmlEnFazlaDerinlik)
            return 0;
        int acilan = 0;
        foreach (XElement e in kok.DescendantsAndSelf().Where(e => !e.HasElements).ToList())
        {
            if (e.FirstNode is not XText metinDugumu || e.Nodes().Skip(1).Any())
                continue;
            string deger = metinDugumu.Value;
            if (deger.Length < IcXmlEsigi || IcXmlCoz(deger) is not { } ic)
                continue;
            e.ReplaceNodes(new XComment(" SQLST: servis bu alanı METİN (kaçışlı XML) olarak döndürdü — okunabilsin diye açılarak gösteriliyor "),
                ic.Nodes());
            acilan++;
            foreach (XElement alt in e.Elements().ToList())
                acilan += IcXmlleriAc(alt, derinlik + 1);
        }
        return acilan;
    }

    private static XElement? IcXmlCoz(string deger)
    {
        string d = deger.TrimStart();
        if (!d.StartsWith('<'))
            return null;
        if (d.StartsWith("<?xml", StringComparison.Ordinal))
        {
            int kapanis = d.IndexOf("?>", StringComparison.Ordinal);
            if (kapanis < 0)
                return null;
            d = d[(kapanis + 2)..];
        }
        try
        {
            return XElement.Parse("<sqlstIcXml>" + d + "</sqlstIcXml>");
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
