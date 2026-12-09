using System.Data;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using SQLST.App.ViewModels;
using SQLST.Application;

namespace SQLST.App.Tests;

/// <summary>
/// v23-S37 (kullanıcı 8 Ara 2026 — üç bulgu + "sağ tıklayınca kopyalama özelliği koy") — GERÇEK MainWindow + LocalDB:
/// <list type="bullet">
/// <item>⧉ Başlıklı / Başlıksız: tek tıklanmış hücre "seçim" sayılmaz (TÜM sonuç gider); çoklu seçim TAM o
/// seçimdir. Tüm sonuç VERİDİR (sorgu sırası, tüm kolonlar — sıralama/gizleme yalnız görünüm); seçim kopyası
/// ekrandaki sırada; ne kopyalandığı durum çubuğunda.</item>
/// <item>Panoda düz metin + HTML tablo birlikte: çok satırlı/uzun değer HTML'de tek hücrede.</item>
/// <item>Sağ tık: ⧉ Kopyala (tek hücre çıplak değer) ve ⧉ Başlıklı kopyala (tek hücrede de başlık).</item>
/// <item>⬇ Tümünü dışa aktar grid'deki veriyi yazar — sorgu YENİDEN KOŞMAZ; ikinci sonuç kümesi de aktarılır;
/// grid kesikse yeniden çalıştırma yalnız güvenle yinelenebilen sorguda teklif edilir.</item>
/// </list>
/// </summary>
public class PanoVeDisaAktarStaTests
{
    private static T Dene<T>(Func<T> islem)
    {
        for (int i = 0; ; i++)
        {
            try { return islem(); }
            catch (System.Runtime.InteropServices.ExternalException) when (i < 10) { Thread.Sleep(150); }
        }
    }

    private static string PanoMetni() => Dene(Clipboard.GetText);
    private static string? PanoHtml() => Dene(() => Clipboard.ContainsData(DataFormats.Html) ? Clipboard.GetData(DataFormats.Html) as string : null);

    /// <summary>Sonuç grid'i görsel ağaca girip kolonları üretilene KADAR bekler (soğuk koşuda sabit süre yetmez).</summary>
    private static DataGrid Grid(MainWindow win, SonucSetiGorunumu set)
    {
        DataGrid? Ara() => GrafikPaneliStaTests.Bul<DataGrid>(win).FirstOrDefault(g =>
            AutomationProperties.GetAutomationId(g) == "GridSonuc" && ReferenceEquals(g.DataContext, set) && g.Columns.Count > 0);
        StaOrtak.PumpUntil(() => Ara() is not null, TimeSpan.FromSeconds(30));
        return Ara() ?? throw new InvalidOperationException("Sonuç grid'i görsel ağaçta bulunamadı.");
    }

    private static Button Dugme(MainWindow win, SonucSetiGorunumu set, string kimlik)
        => GrafikPaneliStaTests.Bul<Button>(win).First(b => AutomationProperties.GetAutomationId(b) == kimlik && ReferenceEquals(b.DataContext, set));

    private static SorguSekmesiViewModel Calistir(MainViewModel vm, string ad, string sql, int setSayisi)
    {
        SorguSekmesiViewModel sekme = vm.SekmeAcVeCalistir(ad, sql, "master");
        StaOrtak.PumpUntil(() => sekme.SonucSetleri.Count == setSayisi && !sekme.CalisiyorMu, TimeSpan.FromSeconds(60));
        StaOrtak.Pump(TimeSpan.FromMilliseconds(500));
        return sekme;
    }

    [Fact]
    public void Kopyalama_dugmeleri_sag_tik_ve_Ctrl_C_dogru_kapsami_iki_bicimde_panoya_koyar()
    {
        string tempData = Path.Combine(Path.GetTempPath(), "sqlst-pano37-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempData);
        Dispatcher d = StaOrtak.Sta();
        (MainWindow win, MainViewModel vm, _) = GrafikPaneliStaTests.Kur(d, tempData);
        int eskiHtml = MainWindow.PanoHtmlTavani, eskiMetin = MainWindow.PanoMetinTavani;
        try
        {
            d.Invoke(() =>
            {
                string uzun = new('U', 3000);
                SorguSekmesiViewModel sekme = Calistir(vm, "pano",
                    "SELECT v.Id, v.Kod, v.Aciklama, v.Tutar FROM (VALUES "
                    + "(3, N'00123', N'satir1' + CHAR(13) + CHAR(10) + N'satir2', CAST(1250.75 AS decimal(10,2))), "
                    + $"(1, N'A', N'{uzun}', CAST(2 AS decimal(10,2))), "
                    + "(2, N'B', NULL, CAST(-3.10 AS decimal(10,2)))) v(Id, Kod, Aciklama, Tutar);", 1);
                SonucSetiGorunumu set = sekme.SonucSetleri[0];
                DataGrid grid = Grid(win, set);
                grid.UpdateLayout();
                Button baslikli = Dugme(win, set, "BtnKopyalaBaslikli"), bassiz = Dugme(win, set, "BtnKopyalaBassiz");

                // Pano paylaşılan kaynak: eylem "pano meşgul" derse yinelenir (süitte ölçülen dalgalanma).
                void Kopyala(Action eylem)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        vm.Durum = "";
                        eylem();
                        StaOrtak.PumpUntil(() => vm.Durum.Length > 0 && !vm.Durum.StartsWith("Panoya hazırlanıyor"), TimeSpan.FromSeconds(10));
                        if (!vm.Durum.StartsWith("Kopyalanamadı"))
                            return;
                        Thread.Sleep(200);
                    }
                }
                void Tikla(Button b) => Kopyala(() => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                void Sec(params (int Satir, int Kolon)[] hucreler)
                {
                    grid.UnselectAllCells();
                    foreach ((int s, int k) in hucreler)
                        grid.SelectedCells.Add(new DataGridCellInfo(grid.Items[s], grid.Columns[k]));
                }

                const string br = "<br style=\"mso-data-placement:same-cell;\">";
                string tumMetin = $"3\t00123\tsatir1\r\nsatir2\t1250.75\r\n1\tA\t{uzun}\t2.00\r\n2\tB\tNULL\t-3.10\r\n";

                // 1) Seçim yok → TÜM sonuç, başlıklı; düz metin HAM (sözleşme değişmedi), yanında HTML tablo
                grid.UnselectAllCells();
                Tikla(baslikli);
                Assert.Equal("Id\tKod\tAciklama\tTutar\r\n" + tumMetin, PanoMetni());
                Assert.Equal("Panoya kopyalandı — tüm sonuç: 3 satır × 4 kolon, başlıklı.", vm.Durum);
                string html = PanoHtml()!;
                Assert.StartsWith("Version:0.9", html);
                Assert.Contains("<th class=\"m\">Aciklama</th>", html);
                Assert.Contains($"<td class=\"m\">satir1{br}satir2</td>", html);       // çok satırlı değer TEK hücrede
                Assert.Contains($"<td class=\"m\">{uzun}</td>", html);                  // 3.000 karakter TEK hücrede
                Assert.Contains("<td x:num=\"3\">3</td><td class=\"m\">00123</td>", html); // sayı sayı, baştaki sıfır metin
                Assert.Contains("<td x:num=\"1250.75\">1250.75</td>", html);
                Assert.Equal(4, html.Split("<tr>").Length - 1);

                // 2) TEK hücre tıklanmış → "seçim" sayılmaz, yine TÜM sonuç (eskiden yalnız o satır gidiyordu)
                Sec((1, 1));
                Tikla(bassiz);
                Assert.Equal(tumMetin, PanoMetni());
                Assert.Equal("Panoya kopyalandı — tüm sonuç: 3 satır × 4 kolon.", vm.Durum);
                Assert.DoesNotContain("<th", PanoHtml()!);

                // 3) Çoklu seçim → TAM o seçim: yalnız seçili kolonlar + satırlar
                Sec((0, 0), (0, 1), (1, 0), (1, 1));
                Tikla(baslikli);
                Assert.Equal("Id\tKod\r\n3\t00123\r\n1\tA\r\n", PanoMetni());
                Assert.Equal("Panoya kopyalandı — seçim: 2 satır × 2 kolon, başlıklı.", vm.Durum);

                // 4) Dikdörtgen olmayan seçim → birleşim kolonları, dışarıdaki hücre boş (hizada)
                Sec((0, 0), (2, 3));
                Tikla(baslikli);
                Assert.Equal("Id\tTutar\r\n3\t\r\n\t-3.10\r\n", PanoMetni());
                Assert.Contains("<tr><td x:num=\"3\">3</td><td></td></tr><tr><td></td><td x:num=\"-3.10\">-3.10</td></tr>", PanoHtml()!);

                // 5) Ctrl+C çoklu seçim: başlıksız, sonda satır sonu YOK + HTML tablo; tıklama sırası değil ekran sırası
                Sec((1, 1), (0, 1));
                grid.Focus();
                Kopyala(() => ApplicationCommands.Copy.Execute(null, grid));
                Assert.Equal("00123\r\nA", PanoMetni());
                Assert.Contains("<table", PanoHtml()!);

                // 6) Sağ tık menüsü: ⧉ Kopyala + ⧉ Başlıklı kopyala en üstte
                ContextMenu menu = grid.ContextMenu!;
                menu.PlacementTarget = grid;
                List<MenuItem> ogeler = [.. menu.Items.OfType<MenuItem>()];
                Assert.Equal("MenuKopyala", AutomationProperties.GetAutomationId(ogeler[0]));
                Assert.Contains("(Ctrl+C)", (string)ogeler[0].Header); // kısayol BAŞLIKTA: menü şablonu InputGestureText çizmiyor
                Assert.Equal("MenuBaslikliKopyala", AutomationProperties.GetAutomationId(ogeler[1]));

                Sec((0, 1)); // tek hücre
                Kopyala(() => ogeler[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
                Assert.Equal("00123", PanoMetni());                 // çıplak değer, satır sonu yok
                Assert.Null(PanoHtml());                              // tek hücrede tablo biçimi konmaz
                Assert.Equal("Panoya kopyalandı: Kod hücresi.", vm.Durum);

                Kopyala(() => ogeler[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
                Assert.Equal("Kod\r\n00123\r\n", PanoMetni());      // sağ tıkta tek hücre de başlığıyla (SSMS gibi)
                Assert.Equal("Panoya kopyalandı — seçim: 1 satır × 1 kolon, başlıklı.", vm.Durum);

                // 7) Grid sıralaması + gizli kolon YALNIZ GÖRÜNÜMDÜR (kılavuz "Kolon araçları"; ↓ CSV/Excel/JSON ile
                //    aynı kural): "tüm sonuç" sorgunun döndürdüğü sırada ve tüm kolonlarıyla gider.
                ((DataView)grid.ItemsSource).Sort = "[Id] DESC";
                grid.Columns.First(k => (string?)k.Header == "Aciklama").Visibility = Visibility.Collapsed;
                StaOrtak.Pump(TimeSpan.FromMilliseconds(200));
                grid.UnselectAllCells();
                Tikla(baslikli);
                Assert.Equal("Id\tKod\tAciklama\tTutar\r\n" + tumMetin, PanoMetni());
                Assert.Equal("Panoya kopyalandı — tüm sonuç: 3 satır × 4 kolon, başlıklı.", vm.Durum);

                //    SEÇİM kopyası ise ekrandaki sıradadır: sıralı grid'in ilk iki satırı Id 3 ve 2
                Sec((1, 0), (0, 0));
                Tikla(bassiz);
                Assert.Equal("3\r\n2\r\n", PanoMetni());
                grid.UnselectAllCells();

                // 8) Tavanlar: çok büyük kopyada yalnız düz metin; daha da büyüğü panoya alınmaz (dosya önerilir)
                MainWindow.PanoHtmlTavani = 5;
                Tikla(bassiz);
                Assert.Null(PanoHtml());
                Assert.Equal(tumMetin, PanoMetni());
                Assert.EndsWith("yalnız düz metin kondu (tablo biçimi yok).", vm.Durum);

                MainWindow.PanoMetinTavani = 5;
                Assert.True(PanoYazici.Yaz("(nöbetçi)", null, out _));
                Tikla(bassiz);
                Assert.StartsWith("Kopyalanmadı: 12 hücre", vm.Durum);
                Assert.Equal("(nöbetçi)", PanoMetni());             // pano dokunulmadı
            });
        }
        finally
        {
            MainWindow.PanoHtmlTavani = eskiHtml;
            MainWindow.PanoMetinTavani = eskiMetin;
            d.Invoke(() => win.Close());
            try { Directory.Delete(tempData, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Kullanıcının "genelde çalışmıyor" dediği yol: pano o an BAŞKA bir süreçte açıkken kopyalama istisna
    /// FIRLATMAZ (eskiden genel hata işleyicisine düşüyor, o da aynı mesajı oturumda bir kez gösterip sonrakileri
    /// yutuyordu); <c>false</c> döner ve mesaj panoyu tutan uygulamanın ADINI söyler. Kilit kalkınca aynı çağrı yazar.
    /// </summary>
    [Fact]
    public void Pano_baska_surecte_acikken_kopya_sessizce_kaybolmaz_tutanin_adi_soylenir()
    {
        // Yardımcı süreç: panoyu KENDİ penceresiyle açar, stdin'den satır gelene dek bırakmaz.
        const string betik = """
            Add-Type @'
            using System; using System.Runtime.InteropServices;
            public static class PanoTut {
              [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
              public static extern IntPtr CreateWindowExW(int ex, string sinif, string ad, int stil, int x, int y, int en, int boy, IntPtr ust, IntPtr menu, IntPtr ornek, IntPtr veri);
              [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr h);
              [DllImport("user32.dll")] public static extern bool CloseClipboard();
            }
            '@
            $h = [PanoTut]::CreateWindowExW(0, 'STATIC', 'sqlst-pano-test', 0, 0, 0, 0, 0, [IntPtr]::Zero, [IntPtr]::Zero, [IntPtr]::Zero, [IntPtr]::Zero)
            $ok = $false
            for ($i = 0; $i -lt 40 -and -not $ok; $i++) { $ok = [PanoTut]::OpenClipboard($h); if (-not $ok) { Start-Sleep -Milliseconds 100 } }
            if (-not $ok) { 'ACILAMADI'; exit 2 }
            'TUTUYOR'
            [void][Console]::In.ReadLine()
            [void][PanoTut]::CloseClipboard()
            """;
        var baslat = new ProcessStartInfo("powershell.exe",
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(betik)))
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
        };
        using Process tutan = Process.Start(baslat)!;
        try
        {
            string? ilk = tutan.StandardOutput.ReadLine();
            Assert.True(ilk == "TUTUYOR",
                $"Yardımcı süreç panoyu açamadı ({ilk ?? "çıktı yok"}) — Windows oturumu kilitli olabilir (ekran kilitliyken pano açılamaz).");

            StaOrtak.Sta().Invoke(() =>
            {
                Assert.Equal("powershell", PanoYazici.PanoyuTutan());

                var kron = Stopwatch.StartNew();
                Assert.False(PanoYazici.Yaz("kaybolmamalı", null, out string? hata)); // istisna YOK — sonuç çağırana döner
                Assert.StartsWith("pano şu an «powershell» tarafından kullanılıyor; yeniden deneyin. (", hata);
                Assert.True(kron.Elapsed < TimeSpan.FromSeconds(15), $"Arayüz {kron.Elapsed.TotalSeconds:N1} sn dondu.");

                tutan.StandardInput.WriteLine(); // panoyu bırak
                Assert.True(tutan.WaitForExit(10_000));
                Assert.Null(PanoYazici.PanoyuTutan());
                Assert.True(PanoYazici.Yaz("şimdi yazılır", null, out hata), hata);
                Assert.Equal("şimdi yazılır", PanoMetni());
            });
        }
        finally
        {
            if (!tutan.HasExited)
                tutan.Kill();
        }
    }

    [Fact]
    public void Tumunu_disa_aktar_griddeki_veriyi_yazar_sorgu_yeniden_kosmaz()
    {
        string tempData = Path.Combine(Path.GetTempPath(), "sqlst-aktar37-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempData);
        string dosya = Path.Combine(tempData, "cikti.csv");
        Dispatcher d = StaOrtak.Sta();
        (MainWindow win, MainViewModel vm, _) = GrafikPaneliStaTests.Kur(d, tempData);
        try
        {
            d.Invoke(() =>
            {
                long Aktar(SorguSekmesiViewModel sekme, SonucSetiGorunumu set)
                {
                    Task<long> is_ = sekme.SetiCsvyeAktarAsync(set, dosya, null, CancellationToken.None);
                    StaOrtak.PumpUntil(() => is_.IsCompleted, TimeSpan.FromSeconds(60));
                    return is_.GetAwaiter().GetResult();
                }

                // 1) Her koşuda BAŞKA veri dönen sorgu: dosyadaki değerler grid'dekilerle AYNI → yeniden koşmadı
                SorguSekmesiViewModel sekme = Calistir(vm, "yinelenmez", "SELECT NEWID() AS G, 1 AS N UNION ALL SELECT NEWID(), 2;", 1);
                SonucSetiGorunumu set = sekme.SonucSetleri[0];
                Assert.True(sekme.DisaAktarilabilir);
                Assert.False(sekme.SonucEksik);
                Assert.False(sekme.TumuYenidenCekilebilir(set)); // grid tam → yeniden çalıştırma hiç gündeme gelmez
                Assert.Equal(2, Aktar(sekme, set));
                string[] satirlar = File.ReadAllLines(dosya);
                Assert.Equal("G;N", satirlar[0]);
                Assert.Equal(
                    set.Tablo.Rows.Cast<DataRow>().Select(r => $"{((Guid)r["G"]).ToString().ToUpperInvariant()};{r["N"]}"),
                    satirlar.Skip(1));
                Assert.False(sekme.DisaAktariliyor);
                Assert.True(sekme.DisaAktarilabilir);

                // 2) İlk kümesi BOŞ, ikincisi dolu: eski yol ilk kümeyi yazıp "boş" dosya üretiyordu
                sekme = Calistir(vm, "iki-kume", "SELECT 1 AS A WHERE 1 = 0; SELECT N'ikinci küme' AS B, 7 AS C;", 2);
                Assert.Equal(1, Aktar(sekme, sekme.SonucSetleri[1]));
                Assert.Equal(["B;C", "ikinci küme;7"], File.ReadAllLines(dosya));

                // 3) Grid sıralaması yalnız görünümdür: dosya sorgunun döndürdüğü sırada ("↓ CSV" ile aynı dosya)
                sekme = Calistir(vm, "sirali", "SELECT v.No FROM (VALUES (2), (3), (1)) v(No);", 1);
                sekme.SonucSetleri[0].Gorunum.Sort = "[No] DESC";
                Aktar(sekme, sekme.SonucSetleri[0]);
                Assert.Equal(["No", "2", "3", "1"], File.ReadAllLines(dosya));
                Assert.Equal(CsvYazici.Metin(sekme.SonucSetleri[0].Tablo), File.ReadAllText(dosya));

                // 4) Grid satır sınırında KESİK: grid'deki kadar yazılır; yeniden çalıştırma yalnız güvenli sorguda
                const string buyuk = "SELECT TOP (100001) 1 AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b";
                sekme = Calistir(vm, "kesik", buyuk, 1);
                set = sekme.SonucSetleri[0];
                Assert.True(sekme.SonucEksik);
                // Grid'de kaç satır kaldığı ortama bağlıdır: olağan tavan 100.000; süreç bellek baskısındaysa
                // (tam süit koşusunda ölçüldü) BellekNobetcisi tavanı 10.000'e çeker. İddia sayı değil: KESİK + grid'deki kadar.
                int griddeki = set.Tablo.Rows.Count;
                Assert.InRange(griddeki, 1, 100_000);
                Assert.True(sekme.TumuYenidenCekilebilir(set));    // tek batch, salt okuma → teklif edilir
                Assert.Equal(griddeki, Aktar(sekme, set));
                Assert.Equal(griddeki + 1, File.ReadLines(dosya).Count()); // başlık + grid'deki satırlar

                // Aynı kesik sonuç ama İKİ batch → yeniden çalıştırma teklif EDİLMEZ
                sekme = Calistir(vm, "kesik-go", buyuk + "\r\nGO\r\nSELECT 2 AS m", 2);
                Assert.True(sekme.SonucEksik);
                Assert.False(sekme.TumuYenidenCekilebilir(sekme.SonucSetleri[0]));

                // Kesik olmayan yeni koşu bayrağı düşürür
                sekme = Calistir(vm, "tam", "SELECT 1 AS n", 1);
                Assert.False(sekme.SonucEksik);
            });
        }
        finally
        {
            d.Invoke(() => win.Close());
            try { Directory.Delete(tempData, true); } catch (IOException) { }
        }
    }
}
