using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using SQLST.App.ViewModels;
using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.App.Tests;

/// <summary>
/// 🛠 Tablo Tasarımı SEKMESİ (v23-S36) — GERÇEK MainWindow + LocalDB: sekme açılır ve seçilir, içerik pencereden sökülüp
/// sekmeye taşındıktan SONRA da bağlamalar çalışır (DataContext kök panelde), kipe göre kolonlar doğru görünür, aynı
/// tablo ikinci kez istenince yeni sekme açılmaz; yeni tablo kipi boş açılır ve ad/şema yazılabilir.
/// </summary>
public class TabloTasarimSekmesiStaTests
{
    private static T Bul<T>(DependencyObject kok, string otomasyonKimligi) where T : DependencyObject
        => GrafikPaneliStaTests.Bul<T>(kok).First(e => AutomationProperties.GetAutomationId(e) == otomasyonKimligi);

    private static TabloTasarimViewModel Tasarim(AracSekmesiViewModel sekme)
        => (TabloTasarimViewModel)((FrameworkElement)sekme.Icerik).DataContext;

    [Fact]
    public void Sekme_acilir_baglamalar_calisir_kipe_gore_kolonlar_ayni_tablo_ikilenmez()
    {
        var executor = new SqlExecutor(new DpapiSecretProtector());
        var profil = new ConnectionProfile { Ad = "l", Sunucu = @"(localdb)\MSSQLLocalDB", Kimlik = KimlikTuru.Windows, BaglantiTimeoutSn = 60 };
        Task<QueryResult> Kos(string sql) => executor.ExecuteAsync(profil, sql, new ExecuteOptions { VeritabaniOverride = "tempdb" }, CancellationToken.None);
        Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstTsSta') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsSta;
            CREATE TABLE tempdb.dbo.SqlstTsSta (Id int IDENTITY(1,1) NOT NULL PRIMARY KEY, Ad nvarchar(100) NOT NULL, Durum int NULL DEFAULT ((1)));
            INSERT INTO tempdb.dbo.SqlstTsSta (Ad) VALUES (N'Ali');
            """).GetAwaiter().GetResult();

        string tempData = Path.Combine(Path.GetTempPath(), "sqlst-ts-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempData);
        Dispatcher d = StaOrtak.Sta();
        (MainWindow win, MainViewModel vm, _) = GrafikPaneliStaTests.Kur(d, tempData);
        try
        {
            d.Invoke(() =>
            {
                // Var olan tablo.
                win.TasarimSekmesiAc("tempdb", "dbo", "SqlstTsSta");
                AracSekmesiViewModel sekme = Assert.IsType<AracSekmesiViewModel>(vm.SeciliSekme);
                TabloTasarimViewModel t = Tasarim(sekme);
                StaOrtak.PumpUntil(() => t.Satirlar.Count == 3, TimeSpan.FromSeconds(20));
                StaOrtak.Pump(TimeSpan.FromMilliseconds(400));

                Assert.Equal("🛠 dbo.SqlstTsSta", sekme.Baslik);
                Assert.Equal(["Id", "Ad", "Durum"], t.Satirlar.Select(s => s.Ad));
                Assert.Equal("1", t.Satirlar[2].Varsayilan);

                // İçerik artık ANA PENCERENİN görsel ağacında ve bağlamalar canlı (pencereden sökülmesine rağmen).
                TextBox ad = Bul<TextBox>(win, "TxtTasarimTablo");
                Assert.Equal("SqlstTsSta", ad.Text);
                Assert.True(ad.IsReadOnly);                                   // var olan tabloda ad sabit
                Assert.Equal("1 satır", Bul<TextBlock>(win, "LblTasarimSatir").Text);
                DataGrid grid = Bul<DataGrid>(win, "TasarimKolonGrid");
                Assert.Equal(3, grid.Items.Count);
                Visibility Kolon(string baslik) => grid.Columns.Single(c => (c.Header as string) == baslik).Visibility;
                Assert.Equal(Visibility.Visible, Kolon("Durum"));
                Assert.Equal(Visibility.Collapsed, Kolon("UNIQUE"));          // kısıt kolonları yalnız yeni tabloda
                Assert.Equal(Visibility.Collapsed, Kolon("FK → tablo"));

                // Düzenleme görünüm modelinden ekrana yansır: durum satırı + özet rozeti.
                t.Satirlar[1].Ad = "AdSoyad";
                StaOrtak.Pump(TimeSpan.FromMilliseconds(200));
                Assert.Equal("1 değişiklik", Bul<TextBlock>(win, "LblTasarimOzet").Text);
                Assert.Contains("1 değişiklik bekliyor", Bul<TextBlock>(win, "LblTasarimDurum").Text);
                Assert.True(Bul<Button>(win, "BtnTasarimUygula").IsEnabled);

                // Aynı tablo yeniden istenirse yeni sekme AÇILMAZ, mevcut seçilir.
                int once = vm.Sekmeler.Count;
                vm.SeciliSekme = vm.Sekmeler[0];
                win.TasarimSekmesiAc("tempdb", "dbo", "sqlsttssta");          // harf duyarsız
                Assert.Equal(once, vm.Sekmeler.Count);
                Assert.Same(sekme, vm.SeciliSekme);

                // Yeni tablo kipi.
                win.TasarimSekmesiAc("tempdb", "dbo", null);
                AracSekmesiViewModel yeniSekme = Assert.IsType<AracSekmesiViewModel>(vm.SeciliSekme);
                Assert.NotSame(sekme, yeniSekme);
                TabloTasarimViewModel y = Tasarim(yeniSekme);
                StaOrtak.PumpUntil(() => y.Satirlar.Count == 1, TimeSpan.FromSeconds(10));
                StaOrtak.Pump(TimeSpan.FromMilliseconds(400));
                Assert.Equal("🛠 Yeni tablo", yeniSekme.Baslik);
                DataGrid yeniGrid = GrafikPaneliStaTests.Bul<DataGrid>(win)
                    .Last(g => AutomationProperties.GetAutomationId(g) == "TasarimKolonGrid" && g.IsVisible);
                Visibility YeniKolon(string baslik) => yeniGrid.Columns.Single(c => (c.Header as string) == baslik).Visibility;
                Assert.Equal(Visibility.Collapsed, YeniKolon("Durum"));
                Assert.Equal(Visibility.Visible, YeniKolon("UNIQUE"));
                Assert.Equal(Visibility.Visible, YeniKolon("CHECK ifadesi"));
            });
        }
        finally
        {
            d.Invoke(() => { foreach (Window w in win.OwnedWindows.Cast<Window>().ToList()) w.Close(); win.Close(); });
            Kos("IF OBJECT_ID('tempdb.dbo.SqlstTsSta') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsSta;").GetAwaiter().GetResult();
        }
    }
}
