using System.IO;
using System.Windows;
using System.Windows.Threading;
using SQLST.App.ViewModels;
using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.App.Tests;

/// <summary>
/// 🕸 Kayıt Haritası v3 AĞAÇ (v23-S35) — GERÇEK MainWindow + LocalDB, uçtan uca: tempdb'de Kullanici ← Arac ← Plaka ←
/// PlakaCeza (+ Sigorta: Arac'a bağlı ama bu kayıt için BOŞ). Arac [Id = 42] satırından harita: ▲ Kullanici GELMEZ,
/// Plaka → PlakaCeza ağaç olarak gelir, boş Sigorta dalı açılmaz; script özeti girintili; [İlişki] yalnız tablo adı;
/// iç içe alt sorgu gerçekten doğru satırları getirir (başka aracın plakası/cezası karışmaz).
/// </summary>
public class KayitHaritasiAgacLocalDbTests
{
    [Fact]
    public void Arac_satirindan_agac_plaka_ceza_gelir_kullanici_gelmez_bos_dal_acilmaz()
    {
        var executor = new SqlExecutor(new LehceSaglayici(new DpapiSecretProtector()));
        var profil = new ConnectionProfile { Ad = "l", Sunucu = @"(localdb)\MSSQLLocalDB", Kimlik = KimlikTuru.Windows, BaglantiTimeoutSn = 60 };
        Task<QueryResult> Kos(string sql) => executor.ExecuteAsync(profil, sql, new ExecuteOptions { VeritabaniOverride = "tempdb" }, CancellationToken.None);
        const string temizle = """
            IF OBJECT_ID('tempdb.dbo.HtPlakaCeza') IS NOT NULL DROP TABLE tempdb.dbo.HtPlakaCeza;
            IF OBJECT_ID('tempdb.dbo.HtSigorta') IS NOT NULL DROP TABLE tempdb.dbo.HtSigorta;
            IF OBJECT_ID('tempdb.dbo.HtPlaka') IS NOT NULL DROP TABLE tempdb.dbo.HtPlaka;
            IF OBJECT_ID('tempdb.dbo.HtArac') IS NOT NULL DROP TABLE tempdb.dbo.HtArac;
            IF OBJECT_ID('tempdb.dbo.HtKullanici') IS NOT NULL DROP TABLE tempdb.dbo.HtKullanici;
            """;
        QueryResult hazir = Kos(temizle + """
            CREATE TABLE tempdb.dbo.HtKullanici (Id int PRIMARY KEY, Ad nvarchar(20));
            CREATE TABLE tempdb.dbo.HtArac (Id int PRIMARY KEY, KullaniciId int FOREIGN KEY REFERENCES dbo.HtKullanici(Id), Plaka nvarchar(20));
            CREATE TABLE tempdb.dbo.HtPlaka (Id int PRIMARY KEY, AracId int FOREIGN KEY REFERENCES dbo.HtArac(Id), No nvarchar(20));
            CREATE TABLE tempdb.dbo.HtPlakaCeza (Id int PRIMARY KEY, PlakaId int FOREIGN KEY REFERENCES dbo.HtPlaka(Id), Tutar int);
            CREATE TABLE tempdb.dbo.HtSigorta (Id int PRIMARY KEY, AracId int FOREIGN KEY REFERENCES dbo.HtArac(Id));
            INSERT INTO tempdb.dbo.HtKullanici VALUES (7, N'Ali');
            INSERT INTO tempdb.dbo.HtArac VALUES (42, 7, N'35 ABC 123'), (43, 7, N'06 XYZ 1');
            INSERT INTO tempdb.dbo.HtPlaka VALUES (301, 42, N'35 ABC 123'), (377, 42, N'35 KLM 908'), (500, 43, N'06 XYZ 1');
            INSERT INTO tempdb.dbo.HtPlakaCeza VALUES (9001, 301, 1250), (9002, 377, 300), (9100, 500, 999);
            INSERT INTO tempdb.dbo.HtSigorta VALUES (1, 43);
            """).GetAwaiter().GetResult();
        Assert.True(hazir.Basarili, hazir.Hata?.Mesaj);

        string tempData = Path.Combine(Path.GetTempPath(), "sqlst-ht-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempData);
        Dispatcher d = StaOrtak.Sta();
        (MainWindow win, MainViewModel vm, _) = GrafikPaneliStaTests.Kur(d, tempData);
        try
        {
            SorguSekmesiViewModel harita = d.InvokeAsync(async () =>
            {
                SemaOnbellegi onbellek = (await vm.OnbellekGetirAsync("tempdb"))!;
                SemaNesnesi arac = onbellek.Nesneler.Single(n => n.Tur == SemaNesneTuru.Tablo && n.Ad == "HtArac");
                var satir = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["Id"] = 42, ["KullaniciId"] = 7, ["Plaka"] = "35 ABC 123" };
                await win.KayitHaritasiKurAsync(arac, satir, onbellek, vm.AktifProfil!, "tempdb");
                // Sekme adı SQLST{N} kuralına uyar (baslik yok sayılır) → harita sekmesi içeriğinden bulunur.
                SorguSekmesiViewModel sekme = vm.Sekmeler.OfType<SorguSekmesiViewModel>()
                    .Single(s => s.Belge.Text.StartsWith("-- 🕸 Kayıt Haritası", StringComparison.Ordinal));
                StaOrtak.PumpUntil(() => sekme.SonucSetleri.Count >= 2 && !sekme.CalisiyorMu, TimeSpan.FromSeconds(30));
                return sekme;
            }).Task.Unwrap().GetAwaiter().GetResult();

            d.Invoke(() =>
            {
                string script = harita.Belge.Text;
                // Özet: girintili ağaç, ▲ Kullanici YOK, boş Sigorta dalı YOK, ok işareti YOK.
                Assert.Contains("-- dbo.HtArac [Id = 42]", script);
                Assert.Contains("--   dbo.HtPlaka (AracId → HtArac.Id)", script);
                Assert.Contains("--     dbo.HtPlakaCeza (PlakaId → HtPlaka.Id)", script);
                Assert.Contains("1 dal boş çıktı", script);
                Assert.DoesNotContain("HtKullanici", script);
                Assert.DoesNotContain("HtSigorta (", script.Split(Environment.NewLine).Where(l => !l.Contains("boş")).Aggregate((a, b) => a + b));
                Assert.DoesNotContain("▼", script);
                Assert.DoesNotContain("▲", script);
                Assert.Contains("2 düğüm (1 doğrudan · 1 dolaylı)", script);

                // Grid'ler: Plaka (2 satır — yalnız 42'nin plakaları), PlakaCeza (2 satır — 43'ün cezası 9100 karışmaz).
                Assert.Equal(2, harita.SonucSetleri.Count);
                System.Data.DataTable plaka = harita.SonucSetleri[0].Set.Tablo, ceza = harita.SonucSetleri[1].Set.Tablo;
                Assert.Equal(2, plaka.Rows.Count);
                Assert.Equal("dbo.HtPlaka", plaka.Rows[0]["İlişki"]);
                Assert.Equal(2, ceza.Rows.Count);
                Assert.Equal("dbo.HtPlakaCeza", ceza.Rows[0]["İlişki"]);
                Assert.Equal([9001, 9002], ceza.Rows.Cast<System.Data.DataRow>().Select(r => (int)r["Id"]).OrderBy(x => x));
            });
        }
        finally
        {
            d.Invoke(() => { foreach (Window w in win.OwnedWindows.Cast<Window>().ToList()) w.Close(); win.Close(); });
            Kos(temizle).GetAwaiter().GetResult();
        }
    }
}
