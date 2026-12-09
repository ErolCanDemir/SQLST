using System.Data;
using System.IO;
using System.Text;
using SQLST.Application;
using SQLST.Contracts;

namespace SQLST.Application.Tests;

/// <summary>
/// v23-S37 (kullanıcı 8 Ara 2026) — iki çekirdek:
/// (1) "⬇ Tümünü dışa aktar" GRID'DEKİ satırları yazar (sorgu yeniden koşmaz): dosya içeriği "↓ CSV" ile
///     aynı biçimde, satırlar verilen (görünüm) sırada, tüm metni bellekte kurmadan.
/// (2) HTML raporda uzun değer sağa taşmaz: hücre sarılır, çok uzun olan katlanır — değerin tamamı dosyada.
/// </summary>
public class GridDisaAktarVeRaporTests
{
    private static DataTable Tablo()
        => SonucBicimleyici.TabloyaCevir(new ResultSetData
        {
            Kolonlar = [new("Id", "int", typeof(int)), new("Ad", "nvarchar"), new("Tarih", "datetime", typeof(DateTime))],
            Satirlar =
            [
                [1, "Çınar; \"tırnak\"", new DateTime(2026, 10, 5, 14, 23, 11, 123)],
                [2, DBNull.Value, DBNull.Value],
                [3, "satır1\r\nsatır2", new DateTime(2026, 1, 2)],
            ],
        }).Tablo;

    [Fact]
    public void Griddeki_satirlar_CSV_dugmesiyle_AYNI_bicimde_ve_verilen_sirada_yazilir()
    {
        DataTable t = Tablo();
        DataColumn[] kolonlar = [.. t.Columns.Cast<DataColumn>()];
        string dosya = Path.Combine(Path.GetTempPath(), $"sqlst-grid-aktar-{Guid.NewGuid():N}.csv");
        try
        {
            // Tablo sırası → "↓ CSV" çıktısıyla bayt bayt aynı (BOM dahil)
            var bildirimler = new List<long>();
            long yazilan = CsvYazici.SatirlariDosyayaYaz(kolonlar, [.. t.Rows.Cast<DataRow>()], dosya,
                ilerleme: new AnindaIlerleme(bildirimler.Add));
            Assert.Equal(3, yazilan);
            Assert.Equal(3, bildirimler[^1]);
            byte[] bayt = File.ReadAllBytes(dosya);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bayt[..3]); // Excel Türkçe'yi doğru açsın
            Assert.Equal(CsvYazici.Metin(t), new UTF8Encoding(false).GetString(bayt, 3, bayt.Length - 3));

            // Görünüm sırası (grid'de Id azalan sıralanmış) → dosya da o sırada
            t.DefaultView.Sort = "[Id] DESC";
            DataRow[] sirali = [.. t.DefaultView.Cast<DataRowView>().Select(v => v.Row)];
            CsvYazici.SatirlariDosyayaYaz(kolonlar, sirali, dosya);
            string[] satirlar = File.ReadAllLines(dosya);
            Assert.Equal("Id;Ad;Tarih", satirlar[0]);
            Assert.StartsWith("3;", satirlar[1]);
            Assert.StartsWith("1;", satirlar[^1]);

            // Sıfır satır: yalnız başlık (boş dosya değil)
            Assert.Equal(0, CsvYazici.SatirlariDosyayaYaz(kolonlar, [], dosya));
            Assert.Equal(["Id;Ad;Tarih"], File.ReadAllLines(dosya));

            // İptal: yazma başlamadan durur
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(
                () => CsvYazici.SatirlariDosyayaYaz(kolonlar, sirali, dosya, ct: cts.Token));
        }
        finally
        {
            File.Delete(dosya);
        }
    }

    [Fact]
    public void Raporda_uzun_deger_katlanir_tamami_dosyada_kisa_deger_duz_hucre()
    {
        string json = "{\"anahtar\":\"" + new string('x', 900) + "\"}"; // boşluksuz — tarayıcı kendiliğinden bölemez
        string cokSatir = string.Join("\r\n", Enumerable.Range(1, 8).Select(i => $"satır {i}"));
        DataTable t = SonucBicimleyici.TabloyaCevir(new ResultSetData
        {
            Kolonlar = [new("Id", "int", typeof(int)), new("Govde", "nvarchar"), new("Not", "nvarchar")],
            Satirlar = [[1, json, "kısa"], [2, cokSatir, "a<b"], [3, DBNull.Value, new string('k', HtmlRaporYazici.UzunHucreEsigi)]],
        }).Tablo;

        string html = HtmlRaporYazici.Yaz("srv", "Db", "SELECT 1", "1 ms", [("Sonuç", t)], new DateTime(2026, 12, 8, 10, 0, 0));

        // Sağa taşmayı kesen kurallar: hücre genişliği sınırlı + boşluksuz metin de bölünür + satır sonu korunur
        Assert.Contains("max-width: 520px", html);
        Assert.Contains("overflow-wrap: anywhere", html);
        Assert.Contains("white-space: pre-wrap", html);
        Assert.Contains("<div class=\"tablo-kap\"><table>", html); // çok kolonlu tablo sayfayı değil kendi kutusunu kaydırır
        Assert.Contains("</table></div>", html);

        // Uzun JSON: katlanır ama TAMAMI dosyada (kanıt niteliği) + karakter sayısı etikette
        string jsonKacisli = json.Replace("\"", "&quot;");
        Assert.Contains($"<td class=\"uzun\"><input type=\"checkbox\" id=\"u1\"><div class=\"ic\">{jsonKacisli}</div>", html);
        Assert.Contains($"<label for=\"u1\"><span class=\"a\">▾ tümünü göster ({json.Length:N0} karakter)</span><span class=\"k\">▴ daralt</span></label>", html);
        // Çok satırlı (kısa ama 8 satır): o da katlanır, kimlikler benzersiz
        Assert.Contains("<td class=\"uzun\"><input type=\"checkbox\" id=\"u2\"><div class=\"ic\">satır 1", html);
        Assert.Equal(2, html.Split("<td class=\"uzun\">").Length - 1);
        // Yazdırmada hepsi açık basılır
        Assert.Contains("@media print", html);
        Assert.Contains("td.uzun .ic { max-height: none !important; }", html);
        Assert.Contains("pre.sql { white-space: pre-wrap; overflow-wrap: anywhere; overflow: visible; }", html); // uzun SQL kâğıtta kırpılmaz

        // Eşik sınırındaki (tam 300) ve kısa değerler DÜZ hücre — eski biçim korunur
        Assert.Contains($"<td>{new string('k', HtmlRaporYazici.UzunHucreEsigi)}</td>", html);
        Assert.Contains("<td>kısa</td>", html);
        Assert.Contains("<td>a&lt;b</td>", html);
        Assert.Contains("<td class=\"null\">NULL</td>", html);
    }

    /// <summary>Progress&lt;T&gt; bildirimi havuza erteler; test anında görmek ister.</summary>
    private sealed class AnindaIlerleme(Action<long> al) : IProgress<long>
    {
        public void Report(long value) => al(value);
    }
}
