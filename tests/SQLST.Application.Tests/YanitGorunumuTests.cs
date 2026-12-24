using System.Security;
using System.Text;
using SQLST.Application;

namespace SQLST.Application.Tests;

/// <summary>
/// 🔌 SOAP/REST yanıtının ekran görüntüsü (v23-S40 — kullanıcı 21 Ara 2026: "5000 satır sonuç dönen SOAP
/// isteklerinde proje donuyor"). Kök neden ölçüldü: yanıt editörü tek dev satırı dizerken dakikalarca kilitleniyordu.
/// Kilitlenen sözleşme: metin olarak dönen iç XML açılır, yine de uzun kalan satır ekranda kısaltılır; ham gövde değişmez.
/// </summary>
public class YanitGorunumuTests
{
    private static string Satirlar(int n)
    {
        var sb = new StringBuilder("<NewDataSet>");
        for (int i = 0; i < n; i++)
            sb.Append($"<Tablo><Id>{i}</Id><Ad>Müşteri {i} ğüşıöç</Ad></Tablo>");
        return sb.Append("</NewDataSet>").ToString();
    }

    private static string Zarf(string sonucIcerigi)
        => "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><GetirResponse xmlns=\"http://tempuri.org/\">"
           + "<GetirResult>" + sonucIcerigi + "</GetirResult></GetirResponse></s:Body></s:Envelope>";

    [Fact]
    public void Metin_olarak_donen_ic_xml_satirlara_acilir_ve_isaretlenir()
    {
        // DataSet.GetXml() string döndüren servis: tüm sonuç TEK elemanın içinde, kaçışlı, TEK SATIR.
        string ham = Zarf(SecurityElement.Escape("<?xml version=\"1.0\"?>" + Satirlar(5000))!);
        Assert.DoesNotContain('\n', ham);

        YanitGorunumu.Sonuc g = YanitGorunumu.XmlHazirla(ham);

        Assert.True(g.XmlCozuldu);
        Assert.Equal(1, g.IcXmlAcilan);
        Assert.Equal(0, g.KisaltilanSatir);
        Assert.Contains("SQLST: servis bu alanı METİN", g.Metin, StringComparison.Ordinal);
        Assert.Contains("<Ad>Müşteri 4999 ğüşıöç</Ad>", g.Metin, StringComparison.Ordinal); // son satır da görünür
        string[] satirlar = g.Metin.Split('\n');
        Assert.True(satirlar.Length > 20_000);
        Assert.All(satirlar, s => Assert.True(s.Length <= YanitGorunumu.UzunSatirSiniri));
    }

    [Fact]
    public void Cozulemeyen_tek_satir_yanit_ekranda_kisaltilir_kalan_karakter_sayisi_yazar()
    {
        string ham = Zarf(Satirlar(3000)).Replace("</s:Envelope>", ""); // kapanmamış → XML değil
        YanitGorunumu.Sonuc g = YanitGorunumu.XmlHazirla(ham);

        Assert.False(g.XmlCozuldu);
        Assert.Equal(1, g.KisaltilanSatir);
        Assert.StartsWith(ham[..YanitGorunumu.UzunSatirSiniri], g.Metin, StringComparison.Ordinal);
        Assert.Contains($"kalan {ham.Length - YanitGorunumu.UzunSatirSiniri:N0} karakteri", g.Metin, StringComparison.Ordinal);
        Assert.Contains("⧉ Ham yanıtı kopyala", g.Metin, StringComparison.Ordinal);
    }

    [Fact]
    public void Duzgun_xml_yalniz_girintilenir_kisa_ve_xml_olmayan_metin_acilmaz()
    {
        string kisaXmlMetni = SecurityElement.Escape("<a>1</a>")!;        // eşiğin altında → dokunulmaz
        string uzunXmlOlmayan = new string('x', 500);                    // '<' ile başlamıyor → dokunulmaz
        string ham = Zarf($"<Kisa>{kisaXmlMetni}</Kisa><Uzun>{uzunXmlOlmayan}</Uzun>");

        YanitGorunumu.Sonuc g = YanitGorunumu.XmlHazirla(ham);

        Assert.True(g.XmlCozuldu);
        Assert.Equal(0, g.IcXmlAcilan);
        Assert.Contains("<Kisa>&lt;a&gt;1&lt;/a&gt;</Kisa>", g.Metin, StringComparison.Ordinal);
        Assert.Contains(uzunXmlOlmayan, g.Metin, StringComparison.Ordinal);
        Assert.Contains('\n', g.Metin); // girintilendi
    }

    [Fact]
    public void Kisaltma_satir_sonlarini_ve_kisa_satirlari_korur()
    {
        string uzun = new('y', 25);
        string metin = "ilk\r\n" + uzun + "\r\nson\n" + uzun;

        (string kisa, int adet) = YanitGorunumu.UzunSatirlariKisalt(metin, sinir: 10);

        Assert.Equal(2, adet);
        string[] satirlar = kisa.Split("\n");
        Assert.Equal("ilk\r", satirlar[0]);
        Assert.StartsWith(new string('y', 10) + " … [SQLST: bu satırın kalan 15 karakteri", satirlar[1], StringComparison.Ordinal);
        Assert.EndsWith("]\r", satirlar[1], StringComparison.Ordinal);   // \r yerinde kaldı
        Assert.Equal("son", satirlar[2]);
        Assert.StartsWith(new string('y', 10) + " … [SQLST:", satirlar[3], StringComparison.Ordinal);

        Assert.Same(metin, YanitGorunumu.UzunSatirlariKisalt(metin, sinir: 100).Metin); // kısaltılacak yoksa aynı dize
    }
}
