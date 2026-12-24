using System.Diagnostics;
using System.Security;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SQLST.App.Views;
using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.App.Tests;

/// <summary>
/// 🔌 Büyük SOAP yanıtı pencereyi dondurmaz (v23-S40 — kullanıcı 21 Ara 2026: "5000 satır sonuç dönen SOAP
/// isteklerinde proje donuyor"). Düzeltmeden önce aynı yanıt (5000 satır, metin olarak dönen DataSet XML'i,
/// tek satır ~0,9 MB) arayüzü DAKİKALARCA kilitliyordu; ölçüm 177 bin karakterlik satırda bile 2,6 sn'ydi.
/// </summary>
public class SoapBuyukYanitStaTests
{
    private sealed class BuyukSoap(string govde) : SoapIstemcisi
    {
        public override Task<SoapCevap> CagirAsync(
            string adres, string soapAction, string zarf, SoapKimlik? kimlik, CancellationToken ct)
            => Task.FromResult(new SoapCevap(200, govde, TimeSpan.FromMilliseconds(40), false, null));
    }

    private static string KacisliDataSetYaniti(int satir)
    {
        var ic = new StringBuilder("<NewDataSet>");
        for (int i = 0; i < satir; i++)
            ic.Append($"<Tablo><Id>{i}</Id><Ad>Müşteri {i}</Ad><Adres>Örnek Mah. {i}. Sok. No:{i % 90} İstanbul</Adres><Tutar>{i * 3.5m}</Tutar></Tablo>");
        ic.Append("</NewDataSet>");
        return "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><GetirResponse xmlns=\"http://tempuri.org/\">"
               + "<GetirResult>" + SecurityElement.Escape(ic.ToString()) + "</GetirResult></GetirResponse></s:Body></s:Envelope>";
    }

    [Fact]
    public void Bes_bin_satirlik_kacisli_yanit_arayuzu_kilitlemez_ic_xml_acilir_ham_yanit_alinabilir()
    {
        string govde = KacisliDataSetYaniti(5000);
        Assert.True(govde.Length > 500_000, $"yanıt {govde.Length:N0} karakter"); // tek satır; 177 bin karakter bile 2,6 sn kilitliyordu

        (long enUzunKilit, int satirSayisi, string durum, bool kopyalaAcik, bool kaydetAcik, bool bitti) = StaOrtak.Sta().Invoke(() =>
        {
            StaOrtak.Birlestir("PaletAcik.xaml");
            StaOrtak.Birlestir("Tema.xaml");
            var w = new SoapIstemciPenceresi(new BuyukSoap(govde))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, WindowState = WindowState.Normal,
                Left = -32000, Top = -32000, Width = 1060, Height = 720, ShowInTaskbar = false,
            };
            w.Show();
            StaOrtak.Pump(TimeSpan.FromMilliseconds(300));
            ((TextBox)w.FindName("Adres")).Text = "http://sunucu/Servis.svc";
            ((ICSharpCode.AvalonEdit.TextEditor)w.FindName("Zarf")).Text = "<a/>";

            // Başka iş parçacığından UI'a sürekli "ping": en uzun yanıtsız kalış = en uzun kilit.
            long enUzun = 0;
            bool dur = false;
            var olcer = new Thread(() =>
            {
                while (!Volatile.Read(ref dur))
                {
                    var p = Stopwatch.StartNew();
                    w.Dispatcher.Invoke(() => { }, DispatcherPriority.Input);
                    if (p.ElapsedMilliseconds > Interlocked.Read(ref enUzun))
                        Interlocked.Exchange(ref enUzun, p.ElapsedMilliseconds);
                    Thread.Sleep(15);
                }
            }) { IsBackground = true };
            olcer.Start();

            ((Button)w.FindName("GonderDugmesi")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var durumKutusu = (TextBlock)w.FindName("Durum");
            StaOrtak.PumpUntil(() => durumKutusu.Text.Contains("HTTP 200"), TimeSpan.FromSeconds(60));
            bool tamam = durumKutusu.Text.Contains("HTTP 200");
            w.UpdateLayout();
            StaOrtak.Pump(TimeSpan.FromMilliseconds(800)); // ilk görünür satırlar çizilsin
            Volatile.Write(ref dur, true);
            olcer.Join();

            var yanit = (ICSharpCode.AvalonEdit.TextEditor)w.FindName("Yanit");
            var sonuc = (Interlocked.Read(ref enUzun), yanit.LineCount, durumKutusu.Text,
                ((Button)w.FindName("HamKopyalaDugmesi")).IsEnabled, ((Button)w.FindName("YanitKaydetDugmesi")).IsEnabled, tamam);
            w.Close();
            return sonuc;
        });

        Assert.True(bitti, durum);
        Assert.True(enUzunKilit < 2000, $"en uzun UI kilidi {enUzunKilit} ms"); // önce: dakikalar; ölçüm ~80 ms
        Assert.True(satirSayisi > 20_000, $"yanıt {satirSayisi} satır");      // iç XML satırlara açıldı
        Assert.Contains("iç XML", durum, StringComparison.Ordinal);
        Assert.True(kopyalaAcik);
        Assert.True(kaydetAcik);
    }
}
