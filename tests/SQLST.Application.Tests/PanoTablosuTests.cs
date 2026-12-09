using System.Data;
using System.Text;
using SQLST.Application;
using SQLST.Contracts;

namespace SQLST.Application.Tests;

/// <summary>
/// 📋 Panoya giden tablo (v23-S37 — kullanıcı 8 Ara 2026: "kolon çok uzunsa kolonlardan kayıyor ve ne olduğu
/// belli olmuyor"). Düz metin sözleşmesi DEĞİŞMEZ (ham, sekmeli); yanına HTML tablo konur — uzun/çok satırlı
/// değer orada kendi hücresinde kalır. Excel ipuçları (metin / sayı / hücre içi satır sonu / boşluk) gerçek
/// Excel'de ölçülen davranışa göre kilitlenir.
/// </summary>
public class PanoTablosuTests
{
    private static DataTable Tablo(IReadOnlyList<KolonBilgisi> kolonlar, List<object?[]> satirlar)
        => SonucBicimleyici.TabloyaCevir(new ResultSetData { Kolonlar = [.. kolonlar], Satirlar = satirlar }).Tablo;

    private static DataColumn[] Kolonlar(DataTable t) => [.. t.Columns.Cast<DataColumn>()];
    private static DataRow[] Satirlar(DataTable t) => [.. t.Rows.Cast<DataRow>()];

    [Fact]
    public void Metin_basliklarla_ve_bassiz_sekmeli_ham_NULL_gorunur()
    {
        DataTable t = Tablo([new("Ad", "nvarchar"), new("Bakiye", "decimal", typeof(decimal))],
            [["Ali", 10.5m], [DBNull.Value, DBNull.Value]]);

        Assert.Equal("Ad\tBakiye\r\nAli\t10.5\r\nNULL\tNULL\r\n", PanoTablosu.Metin(Kolonlar(t), Satirlar(t), basliklarla: true));
        Assert.Equal("Ali\t10.5\r\nNULL\tNULL\r\n", PanoTablosu.Metin(Kolonlar(t), Satirlar(t), basliklarla: false));

        // Ctrl+C: son satırın ardına satır sonu EKLENMEZ; satır alt kümesi + kolon alt kümesi
        Assert.Equal("Ali", PanoTablosu.Metin([t.Columns[0]], [t.Rows[0]], basliklarla: false, sondaSatirSonu: false));
        // Sıfır satır + başlık: yalnız başlık satırı
        Assert.Equal("Ad\tBakiye\r\n", PanoTablosu.Metin(Kolonlar(t), [], basliklarla: true));
        Assert.Equal("", PanoTablosu.Metin(Kolonlar(t), [], basliklarla: false));
    }

    [Fact]
    public void Metin_uzun_ve_cok_satirli_deger_HAM_kalir_dikdortgen_olmayan_secimde_bos_hucre_hizayi_korur()
    {
        string uzun = new('A', 5000);
        DataTable t = Tablo([new("Kisa", "nvarchar"), new("Uzun", "nvarchar"), new("Son", "nvarchar")],
            [["k1", "satir1\r\nsatir2", "s1"], ["k2", uzun, "s2"]]);

        string metin = PanoTablosu.Metin(Kolonlar(t), Satirlar(t), basliklarla: false, sondaSatirSonu: false);
        Assert.Equal($"k1\tsatir1\r\nsatir2\ts1\r\nk2\t{uzun}\ts2", metin); // v23-S8 sözleşmesi: tırnak/kırpma yok

        // Seçim: (satır0, Kisa) + (satır1, Son) — dikdörtgen değil → dışarıdaki hücreler BOŞ, kolonlar hizada
        DataColumn kisa = t.Columns["Kisa"]!, son = t.Columns["Son"]!;
        var secili = new HashSet<(DataRow, DataColumn)> { (t.Rows[0], kisa), (t.Rows[1], son) };
        string seyrek = PanoTablosu.Metin([kisa, son], Satirlar(t), basliklarla: true,
            dahil: (s, k) => secili.Contains((s, k)), sondaSatirSonu: false);
        Assert.Equal("Kisa\tSon\r\nk1\t\r\n\ts2", seyrek);
    }

    [Fact]
    public void Html_metin_hucreleri_METIN_sayilar_SAYI_olarak_isaretlenir()
    {
        DataTable t = Tablo(
            [
                new("Id", "int", typeof(int)), new("Kod", "nvarchar"), new("Tutar", "decimal", typeof(decimal)),
                new("BuyukNo", "bigint", typeof(long)), new("Aktif", "bit", typeof(bool)),
                new("Oran", "float", typeof(double)), new("Tarih", "datetime", typeof(DateTime)),
            ],
            [[1, "00123", 1250.75m, 1234567890123456789L, true, 0.5d, new DateTime(2026, 10, 5, 14, 23, 11, 123)]]);

        string html = PanoTablosu.Html(Kolonlar(t), Satirlar(t), basliklarla: true);

        Assert.Contains("xmlns:x=\"urn:schemas-microsoft-com:office:excel\"", html);
        Assert.Contains(".m{mso-number-format:\"\\@\";}", html);
        Assert.Contains("<th class=\"m\">Id</th>", html);
        // Sayı: yerel ayardan bağımsız x:num (tr-TR Excel'de 1250.75 metin ya da tarih olmasın)
        Assert.Contains("<td x:num=\"1\">1</td>", html);
        Assert.Contains("<td x:num=\"1250.75\">1250.75</td>", html);
        Assert.Contains("<td x:num=\"0.5\">0.5</td>", html);
        Assert.Contains("<td x:num=\"1\">1</td><td class=\"m\">00123</td>", html);
        // Metin: baştaki sıfır korunur; 15 haneyi aşan sayı Excel'de yuvarlanacağı için METİN
        Assert.Contains("<td class=\"m\">00123</td>", html);
        Assert.Contains("<td class=\"m\">1234567890123456789</td>", html);
        // bit ham "1" → sayı; tarih ham metin (Excel yeniden biçimlemesin)
        Assert.Contains("<td class=\"m\">1234567890123456789</td><td x:num=\"1\">1</td>", html);
        Assert.Contains("<td class=\"m\">2026-10-05 14:23:11.123</td>", html);
    }

    [Fact]
    public void Html_uzun_cok_satirli_ve_ozel_karakterli_deger_TEK_hucrede_kalir()
    {
        string uzun = new('Z', 4000);
        DataTable t = Tablo([new("Aciklama", "nvarchar"), new("Diger", "nvarchar")],
            [
                ["satir1\r\nsatir2\nsatir3", "a<b & \"c\""],
                [uzun, "=1+1"],
                ["  bas  orta   son  ", "tek bosluk"],
                [DBNull.Value, "x"],
            ]);

        string html = PanoTablosu.Html(Kolonlar(t), Satirlar(t), basliklarla: false);
        const string br = "<br style=\"mso-data-placement:same-cell;\">";

        // Satır sonu hücreyi BÖLMEZ: aynı hücrede kalır (\r\n ve \n tek satır sonu)
        Assert.Contains($"<td class=\"m\">satir1{br}satir2{br}satir3</td>", html);
        // Kaçış + formül metin kalır (=1+1 Excel'de ÇALIŞMAZ: hücre metin biçimli)
        Assert.Contains("<td class=\"m\">a&lt;b &amp; &quot;c&quot;</td>", html);
        Assert.Contains("<td class=\"m\">=1+1</td>", html);
        // 4.000 karakterin tamamı tek hücrede
        Assert.Contains($"<td class=\"m\">{uzun}</td>", html);
        // Ardışık ve kenar boşluklar korunur; tek boşluk dokunulmaz
        const string ac = "<span style=\"mso-spacerun:yes\">", kapa = "</span>";
        Assert.Contains(
            $"<td class=\"m\">{ac}&nbsp;&nbsp;{kapa}bas{ac}&nbsp;&nbsp;{kapa}orta{ac}&nbsp;&nbsp;&nbsp;{kapa}son{ac}&nbsp;&nbsp;{kapa}</td>", html);
        Assert.Contains("<td class=\"m\">tek bosluk</td>", html);
        Assert.Contains("<td class=\"m\">NULL</td>", html);
        // 4 satır × 2 kolon, başlık yok
        Assert.Equal(4, html.Split("<tr>").Length - 1);
        Assert.DoesNotContain("<th", html);
    }

    [Fact]
    public void Html_dikdortgen_olmayan_secimde_dahil_olmayan_hucre_bos()
    {
        DataTable t = Tablo([new("A", "int", typeof(int)), new("B", "nvarchar")], [[1, "x"], [2, "y"]]);
        DataColumn a = t.Columns["A"]!, b = t.Columns["B"]!;
        var secili = new HashSet<(DataRow, DataColumn)> { (t.Rows[0], a), (t.Rows[1], b) };

        string html = PanoTablosu.Html([a, b], Satirlar(t), basliklarla: false, dahil: (s, k) => secili.Contains((s, k)));

        Assert.Contains("<tr><td x:num=\"1\">1</td><td></td></tr><tr><td></td><td class=\"m\">y</td></tr>", html);
    }

    [Fact]
    public void CfHtml_konumlari_UTF8_BAYT_cinsinden_Turkce_karakterde_de_parcayi_tam_gosterir()
    {
        DataTable t = Tablo([new("Şehir", "nvarchar"), new("Öğe", "nvarchar")], [["İstanbul — Çağlayan", "güneş ☀ ığdır"]]);
        string belge = PanoTablosu.Html(Kolonlar(t), Satirlar(t), basliklarla: true);

        string cf = PanoTablosu.CfHtml(belge);

        Assert.StartsWith("Version:0.9\r\nStartHTML:", cf);
        byte[] bayt = Encoding.UTF8.GetBytes(cf);
        int Konum(string ad)
        {
            int i = cf.IndexOf(ad + ":", StringComparison.Ordinal) + ad.Length + 1;
            return int.Parse(cf.AsSpan(i, 10));
        }

        int basHtml = Konum("StartHTML"), sonHtml = Konum("EndHTML"), basParca = Konum("StartFragment"), sonParca = Konum("EndFragment");
        Assert.Equal(bayt.Length, sonHtml);
        Assert.Equal(belge, Encoding.UTF8.GetString(bayt, basHtml, sonHtml - basHtml));

        string parca = Encoding.UTF8.GetString(bayt, basParca, sonParca - basParca);
        Assert.StartsWith("<table", parca);
        Assert.EndsWith("</table>", parca);
        Assert.Contains("İstanbul — Çağlayan", parca);
        Assert.Contains("güneş ☀ ığdır", parca);

        Assert.Throws<ArgumentException>(() => PanoTablosu.CfHtml("<html><body>işaret yok</body></html>"));
    }
}
