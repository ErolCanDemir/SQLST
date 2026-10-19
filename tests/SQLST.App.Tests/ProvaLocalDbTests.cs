using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using SQLST.App.ViewModels;
using SQLST.Application;
using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.App.Tests;

/// <summary>
/// 🔍 Sorgu provası (V15-S2, BF-2) — GERÇEK LocalDB'ye karşı VM testi: prova doğru SAYAR,
/// örnek satırları GÖSTERİR ve tabloya DOKUNMAZ; "Şimdi çalıştır" ise gerçekten çalıştırır.
/// Dispatcher thread'inde koşar (CanliDenetimTests dersi: VM'in timer/band üyeleri UI thread'ine ait).
/// </summary>
public class ProvaLocalDbTests
{
    private static ConnectionProfile Profil() => new()
    {
        Ad = "localdb", Sunucu = @"(localdb)\MSSQLLocalDB",
        Kimlik = KimlikTuru.Windows, BaglantiTimeoutSn = 60,
    };

    [Fact]
    public void Prova_sayar_gosterir_degistirmez_onay_gercekten_calistirir()
    {
        Dispatcher d = StaOrtak.Sta();
        var executor = new SqlExecutor(new LehceSaglayici(new DpapiSecretProtector()));
        Task<QueryResult> Kos(string sql) => executor.ExecuteAsync(Profil(), sql,
            new ExecuteOptions { VeritabaniOverride = "tempdb" }, CancellationToken.None);

        Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstProva') IS NOT NULL DROP TABLE tempdb.dbo.SqlstProva;
            CREATE TABLE tempdb.dbo.SqlstProva (Id int PRIMARY KEY, Sehir nvarchar(20), Durum nvarchar(10));
            INSERT INTO tempdb.dbo.SqlstProva VALUES (1, N'İzmir', N'Aktif'), (2, N'İzmir', N'Aktif'), (3, N'Ankara', N'Aktif');
            """).GetAwaiter().GetResult();
        try
        {
            SorguSekmesiViewModel vm = d.Invoke(() =>
            {
                var saglayici = new LehceSaglayici(new DpapiSecretProtector());
                ConnectionProfile profil = Profil();
                var sekme = new SorguSekmesiViewModel(
                    new QueryService(), new OturumFabrikasi(saglayici), saglayici,
                    () => profil, () => false, () => false, () => 5, new ObservableCollection<string>(), "SQLST1");
                sekme.SecilenVeritabani = "tempdb";
                return sekme;
            });

            // 1) Prova: 2 satır sayılır, örnek grid dolu, band SET kolonunu söyler — tablo DEĞİŞMEZ.
            string? band = d.InvokeAsync(async () =>
            {
                vm.Belge.Text = "UPDATE dbo.SqlstProva SET Durum = N'Pasif' WHERE Sehir = N'İzmir'";
                await vm.ProvaAsync();
                return vm.ProvaBandi;
            }).Task.Unwrap().GetAwaiter().GetResult();

            Assert.NotNull(band);
            Assert.Contains("2 satır etkilenecek", band);
            Assert.Contains("Durum", band); // SET edilecek kolon
            d.Invoke(() =>
            {
                Assert.Single(vm.SonucSetleri);
                Assert.Equal(2, vm.SonucSetleri[0].Set.SatirSayisi); // etkilenecek ilk satırlar
            });

            QueryResult once = Kos("SELECT COUNT(*) FROM tempdb.dbo.SqlstProva WHERE Durum = N'Pasif'")
                .GetAwaiter().GetResult();
            Assert.Equal(0, Convert.ToInt32(once.ResultSetler[0].Satirlar[0][0])); // prova HİÇBİR ŞEY değiştirmedi

            // 2) "Şimdi çalıştır": prova edilen metin olağan yoldan koşar, band söner.
            d.InvokeAsync(async () =>
            {
                await ((IAsyncRelayCommand)vm.ProvaOnaylaCommand).ExecuteAsync(null);
            }).Task.Unwrap().GetAwaiter().GetResult();

            QueryResult sonra = Kos("SELECT COUNT(*) FROM tempdb.dbo.SqlstProva WHERE Durum = N'Pasif'")
                .GetAwaiter().GetResult();
            Assert.Equal(2, Convert.ToInt32(sonra.ResultSetler[0].Satirlar[0][0])); // UPDATE gerçekten koştu
            d.Invoke(() => Assert.Null(vm.ProvaBandi));
        }
        finally
        {
            Kos("IF OBJECT_ID('tempdb.dbo.SqlstProva') IS NOT NULL DROP TABLE tempdb.dbo.SqlstProva;")
                .GetAwaiter().GetResult();
        }
    }

    /// <summary>v23-S34 toplu prova (kullanıcı 19 Eki: "tüm update'ler için + editörde aç"): 2 UPDATE + 1 DELETE + 1 SELECT
    /// → bant özet (3 ifade, toplam satır, WHERE'siz uyarısı, 1 atlandı); sonuçlar = özet tablo + öğe başına ilk 10; var
    /// olmayan tabloya giden öğe özet satırında "koşulamadı" notuyla kalır, diğerleri yine sayılır; tablo DEĞİŞMEZ;
    /// "📝 Editörde aç" köprüyü script + veritabanıyla çağırır.</summary>
    [Fact]
    public void Toplu_prova_ozet_tablo_ve_editorde_ac()
    {
        Dispatcher d = StaOrtak.Sta();
        var executor = new SqlExecutor(new LehceSaglayici(new DpapiSecretProtector()));
        Task<QueryResult> Kos(string sql) => executor.ExecuteAsync(Profil(), sql,
            new ExecuteOptions { VeritabaniOverride = "tempdb" }, CancellationToken.None);

        Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstProvaT') IS NOT NULL DROP TABLE tempdb.dbo.SqlstProvaT;
            CREATE TABLE tempdb.dbo.SqlstProvaT (Id int PRIMARY KEY, Sehir nvarchar(20), Durum nvarchar(10));
            INSERT INTO tempdb.dbo.SqlstProvaT VALUES (1, N'İzmir', N'Aktif'), (2, N'İzmir', N'Aktif'), (3, N'Ankara', N'Aktif'), (4, N'Bursa', N'Pasif');
            """).GetAwaiter().GetResult();
        try
        {
            var acilan = new List<(string Sql, string? Db)>();
            SorguSekmesiViewModel vm = d.Invoke(() =>
            {
                var saglayici = new LehceSaglayici(new DpapiSecretProtector());
                ConnectionProfile profil = Profil();
                var sekme = new SorguSekmesiViewModel(
                    new QueryService(), new OturumFabrikasi(saglayici), saglayici,
                    () => profil, () => false, () => false, () => 5, new ObservableCollection<string>(), "SQLST1");
                sekme.SecilenVeritabani = "tempdb";
                sekme.ProvaScriptiniAc = (sql, db) => acilan.Add((sql, db));
                return sekme;
            });

            string? band = d.InvokeAsync(async () =>
            {
                vm.Belge.Text = """
                    UPDATE dbo.SqlstProvaT SET Durum = N'Pasif' WHERE Sehir = N'İzmir';
                    SELECT 1;
                    DELETE FROM dbo.SqlstProvaT WHERE Sehir = N'Ankara';
                    UPDATE dbo.SqlstProvaT SET Durum = N'X';
                    UPDATE dbo.YokBoyleTablo SET a = 1 WHERE b = 2;
                    """;
                await vm.ProvaAsync();
                return vm.ProvaBandi;
            }).Task.Unwrap().GetAwaiter().GetResult();

            Assert.NotNull(band);
            Assert.Contains("4 ifade prova edildi", band);
            Assert.Contains("2 UPDATE · 1 DELETE", band);       // koşulamayan öğe sayılmaz
            Assert.Contains("toplam 7 satır", band);            // 2 + 1 + 4 (WHERE'siz)
            Assert.Contains("WHERE'siz: 3. UPDATE dbo.SqlstProvaT (4)", band);
            Assert.Contains("1 ifade atlandı", band);
            d.Invoke(() =>
            {
                Assert.Equal(4, vm.SonucSetleri.Count); // özet + 3 koşan öğenin ilk 10'u
                Assert.StartsWith("🔍 PROVA ÖZETİ — 4 ifade", vm.SonucSetleri[0].Baslik);
                System.Data.DataTable ozet = vm.SonucSetleri[0].Set.Tablo;
                Assert.Equal(4, ozet.Rows.Count);
                Assert.Equal("DELETE", ozet.Rows[1]["Fiil"]);
                Assert.Equal(1L, Convert.ToInt64(ozet.Rows[1]["Etkilenecek"]));
                Assert.Contains("WHERE YOK", (string)ozet.Rows[2]["Not"]);
                Assert.Contains("koşulamadı", (string)ozet.Rows[3]["Not"]);
                Assert.StartsWith("🔍 1/4 UPDATE dbo.SqlstProvaT", vm.SonucSetleri[1].Baslik);
                Assert.Equal(2, vm.SonucSetleri[1].Set.SatirSayisi);

                ((System.Windows.Input.ICommand)vm.ProvaEditordeAcCommand).Execute(null);
            });
            (string sql, string? db) = Assert.Single(acilan);
            Assert.Equal("tempdb", db);
            Assert.Contains("-- 1/4 · UPDATE dbo.SqlstProvaT — SET Durum", sql);
            Assert.Contains("-- 3/4 · UPDATE dbo.SqlstProvaT — SET Durum   ⚠ WHERE YOK: tüm tablo", sql);
            Assert.Contains("SELECT COUNT_BIG(*) AS [etkilenecek satır] FROM dbo.SqlstProvaT WHERE Sehir = N'Ankara';", sql);

            QueryResult kontrol = Kos("SELECT COUNT(*) FROM tempdb.dbo.SqlstProvaT WHERE Durum = N'Aktif'").GetAwaiter().GetResult();
            Assert.Equal(3, Convert.ToInt32(kontrol.ResultSetler[0].Satirlar[0][0])); // hiçbir şey değişmedi
        }
        finally
        {
            Kos("IF OBJECT_ID('tempdb.dbo.SqlstProvaT') IS NOT NULL DROP TABLE tempdb.dbo.SqlstProvaT;")
                .GetAwaiter().GetResult();
        }
    }
}
