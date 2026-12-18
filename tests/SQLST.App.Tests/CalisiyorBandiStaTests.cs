using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SQLST.App.Views;
using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.App.Tests;

/// <summary>
/// ⏳ Ortak çalışıyor bandı (v23-S39, kullanıcı bulgusu 2026-12-17: "SOAP'ta yanıt beklerken loading
/// yok, uygulama donuyor mu belli değil"). Bant: gecikmeyle görünür (kısa işte yanıp sönmez), süre
/// sayar, Durdur iptal eder; SOAP penceresinde yanıt beklenirken F5 ikinci isteği göndermez.
/// </summary>
public class CalisiyorBandiStaTests
{
    [Fact]
    public void Sure_bicimi_saniye_ve_dakika()
    {
        Assert.Equal("0 sn", CalisiyorBandi.SureBicimi(TimeSpan.FromMilliseconds(900)));
        Assert.Equal("59 sn", CalisiyorBandi.SureBicimi(TimeSpan.FromSeconds(59.9)));
        Assert.Equal("1 dk 05 sn", CalisiyorBandi.SureBicimi(TimeSpan.FromSeconds(65)));
    }

    [Fact]
    public void Bant_gecikmeyle_gorunur_sure_sayar_ve_isi_bitince_kapanir()
    {
        (bool hemenGorunur, bool sonraGorunur, string sure, bool durdurVar, bool kisaIsGorundu,
            bool kapandi, int durdurSayisi) = StaOrtak.Sta().Invoke(() =>
        {
            StaOrtak.Birlestir("PaletAcik.xaml");
            StaOrtak.Birlestir("Tema.xaml");
            var bant = new CalisiyorBandi();
            var w = new Window
            {
                Content = bant, Width = 500, Height = 120, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000,
            };
            w.Show();

            // Kısa iş: gecikme dolmadan biter → bant HİÇ görünmez.
            using (bant.Baslat("kısa"))
                StaOrtak.Pump(TimeSpan.FromMilliseconds(100));
            StaOrtak.Pump(TimeSpan.FromMilliseconds(500));
            bool kisa = bant.GorunurMu;

            int durdurulan = 0;
            IDisposable uzun = bant.Baslat("Uzun iş sürüyor…", () => durdurulan++);
            bool hemen = bant.GorunurMu;
            StaOrtak.Pump(TimeSpan.FromMilliseconds(1300));
            bool sonra = bant.GorunurMu;
            string sureMetni = bant.SureMetni;
            bool durdur = bant.DurdurGorunur;
            bant.DurduruIste();
            bant.DurduruIste(); // ikinci tık ikinci iptal göndermez
            uzun.Dispose();
            StaOrtak.Pump(TimeSpan.FromMilliseconds(100));
            bool kapali = !bant.GorunurMu;
            w.Close();
            return (hemen, sonra, sureMetni, durdur, kisa, kapali, durdurulan);
        });

        Assert.False(kisaIsGorundu);   // yarım saniyeden kısa iş ekranı yanıp söndürmez
        Assert.False(hemenGorunur);    // gecikme dolmadan görünmez
        Assert.True(sonraGorunur);     // uzun işte görünür
        Assert.Equal("1 sn", sure);    // süre sayar
        Assert.True(durdurVar);        // iptal verilince Durdur görünür
        Assert.Equal(1, durdurSayisi); // Durdur tek iptal gönderir
        Assert.True(kapandi);          // iş bitince kapanır
    }

    /// <summary>Yanıtı ancak iptalle dönen sahte SOAP — gerçek istemci gibi iptali Hata'lı cevapla bildirir.</summary>
    private sealed class YavasSoap : SoapIstemcisi
    {
        public int CagriSayisi;

        public override Task<(string, IReadOnlyList<string>)> WsdlIndirAsync(
            string url, SoapKimlik? kimlik, CancellationToken ct)
        {
            const string wsdl = """
                <wsdl:definitions xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/"
                                  xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
                                  xmlns:xs="http://www.w3.org/2001/XMLSchema"
                                  xmlns:tns="http://tempuri.org/"
                                  targetNamespace="http://tempuri.org/" name="MiniServis">
                  <wsdl:types>
                    <xs:schema targetNamespace="http://tempuri.org/" elementFormDefault="qualified">
                      <xs:element name="Bekle"><xs:complexType><xs:sequence /></xs:complexType></xs:element>
                    </xs:schema>
                  </wsdl:types>
                  <wsdl:message name="BekleIn"><wsdl:part name="parameters" element="tns:Bekle" /></wsdl:message>
                  <wsdl:portType name="IMini">
                    <wsdl:operation name="Bekle"><wsdl:input message="tns:BekleIn" /></wsdl:operation>
                  </wsdl:portType>
                  <wsdl:binding name="B" type="tns:IMini">
                    <soap:binding transport="http://schemas.xmlsoap.org/soap/http" />
                    <wsdl:operation name="Bekle">
                      <soap:operation soapAction="http://tempuri.org/IMini/Bekle" style="document" />
                    </wsdl:operation>
                  </wsdl:binding>
                  <wsdl:service name="MiniServis">
                    <wsdl:port name="B" binding="tns:B"><soap:address location="http://localhost:1/Mini.svc" /></wsdl:port>
                  </wsdl:service>
                </wsdl:definitions>
                """;
            return Task.FromResult<(string, IReadOnlyList<string>)>((wsdl, []));
        }

        public override async Task<SoapCevap> CagirAsync(
            string adres, string soapAction, string zarf, SoapKimlik? kimlik, CancellationToken ct)
        {
            CagriSayisi++;
            var sure = System.Diagnostics.Stopwatch.StartNew();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (TaskCanceledException) { }
            return new SoapCevap(0, "", sure.Elapsed, false, "A task was canceled.");
        }
    }

    [Fact]
    public void Soap_yanit_beklerken_bant_gorunur_F5_ikinci_istegi_gondermez_Durdur_keser()
    {
        (bool bantGorundu, bool durdurVar, int ikinciBasistaCagri, string ikinciBasisDurumu,
            bool sonraBantKapali, string durdurulduDurumu, bool gonderAcik, string yanit) = StaOrtak.Sta().Invoke(() =>
        {
            StaOrtak.Birlestir("PaletAcik.xaml");
            StaOrtak.Birlestir("Tema.xaml");
            var s = new YavasSoap();
            var w = new SoapIstemciPenceresi(s)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                WindowState = WindowState.Normal,
                Left = -32000, Top = -32000, ShowInTaskbar = false,
            };
            w.Show();
            StaOrtak.Pump(TimeSpan.FromMilliseconds(300));

            ((TextBox)w.FindName("WsdlUrl")).Text = "http://localhost:1/Mini.svc?wsdl";
            ((Button)w.FindName("YukleDugmesi")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            StaOrtak.Pump(TimeSpan.FromMilliseconds(300));

            var gonder = (Button)w.FindName("GonderDugmesi");
            gonder.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            StaOrtak.Pump(TimeSpan.FromMilliseconds(900));
            var bant = (CalisiyorBandi)w.FindName("Bant");
            bool gorundu = bant.GorunurMu;
            bool durdur = bant.DurdurGorunur;

            // F5 / Ctrl+Enter düğme kilidini dolaşır (işleyiciyi doğrudan çağırır) — aynı yol.
            gonder.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            StaOrtak.Pump(TimeSpan.FromMilliseconds(100));
            int cagri = s.CagriSayisi;
            string ikinci = ((TextBlock)w.FindName("Durum")).Text;

            bant.DurduruIste();
            StaOrtak.PumpUntil(() => !bant.GorunurMu, TimeSpan.FromSeconds(5));
            StaOrtak.Pump(TimeSpan.FromMilliseconds(100));
            bool kapali = !bant.GorunurMu;
            string durduruldu = ((TextBlock)w.FindName("Durum")).Text;
            bool acik = gonder.IsEnabled;
            string yanitMetni = ((ICSharpCode.AvalonEdit.TextEditor)w.FindName("Yanit")).Text;
            w.Close();
            return (gorundu, durdur, cagri, ikinci, kapali, durduruldu, acik, yanitMetni);
        });

        Assert.True(bantGorundu);
        Assert.True(durdurVar);
        Assert.Equal(1, ikinciBasistaCagri);                              // ikinci istek GİTMEDİ
        Assert.Contains("Önceki istek sürüyor", ikinciBasisDurumu, StringComparison.Ordinal);
        Assert.True(sonraBantKapali);
        Assert.StartsWith("■ İstek durduruldu", durdurulduDurumu, StringComparison.Ordinal); // "Ulaşılamadı" DEĞİL
        Assert.True(gonderAcik);                                          // yeniden gönderilebilir
        Assert.Equal("", yanit);
    }
}
