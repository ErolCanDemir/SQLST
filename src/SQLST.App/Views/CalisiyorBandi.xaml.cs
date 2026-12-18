using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SQLST.App.Views;

/// <summary>
/// Ortak "çalışıyor" bandı (v23-S39). Uzun süren her işte aynı göstergeyi verir: ne yapıldığı,
/// akan çizgi, sayan süre ve (iptal edilebiliyorsa) Durdur. İki kullanım yolu vardır:
/// <list type="bullet">
/// <item>Görünüm modeliyle: <c>Aktif="{Binding Islem.Aktif}" Metin="{Binding Islem.Metin}"</c>
/// (+ isteğe bağlı <c>DurdurKomutu</c>).</item>
/// <item>Arka kodla: <c>using (Bant.Baslat("Gönderiliyor…", durdur: () => _cts.Cancel())) { await … }</c>.</item>
/// </list>
/// Bant <see cref="Gecikme"/> dolmadan görünmez — yarım saniyeden kısa işte ekran yanıp sönmez.
/// </summary>
public partial class CalisiyorBandi : UserControl
{
    /// <summary>Yeni bantların varsayılan görünme gecikmesi (ms).</summary>
    public static int VarsayilanGecikmeMs { get; set; } = 400;

    public static readonly DependencyProperty AktifProperty = DependencyProperty.Register(
        nameof(Aktif), typeof(bool), typeof(CalisiyorBandi),
        new PropertyMetadata(false, (d, e) => ((CalisiyorBandi)d).AktifDegisti((bool)e.NewValue)));

    public static readonly DependencyProperty MetinProperty = DependencyProperty.Register(
        nameof(Metin), typeof(string), typeof(CalisiyorBandi),
        new PropertyMetadata("", (d, e) => ((CalisiyorBandi)d).MetinYazisi.Text = BantMetni(e.NewValue as string)));

    public static readonly DependencyProperty DurdurKomutuProperty = DependencyProperty.Register(
        nameof(DurdurKomutu), typeof(ICommand), typeof(CalisiyorBandi),
        new PropertyMetadata(null, (d, _) => ((CalisiyorBandi)d).DurdurGorunurlugunuAyarla()));

    private readonly Stopwatch _sure = new();
    private readonly DispatcherTimer _zamanlayici;
    private Action? _durdur;
    private int _acikIslem;

    public CalisiyorBandi()
    {
        InitializeComponent();
        MetinYazisi.Text = BantMetni(null);
        _zamanlayici = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(200) };
        _zamanlayici.Tick += (_, _) => Tazele();
        // Pencere kapanınca zamanlayıcı dursun (kapanan pencereyi canlı tutmasın).
        Unloaded += (_, _) => _zamanlayici.Stop();
        Loaded += (_, _) => { if (Aktif) _zamanlayici.Start(); };
    }

    /// <summary>İş sürüyor mu. true olunca süre sıfırdan sayar; false olunca bant kapanır.</summary>
    public bool Aktif
    {
        get => (bool)GetValue(AktifProperty);
        set => SetValue(AktifProperty, value);
    }

    /// <summary>Ne yapıldığı ("Gönderiliyor…"). Boşsa "Çalışıyor…" yazar.</summary>
    public string Metin
    {
        get => (string)GetValue(MetinProperty);
        set => SetValue(MetinProperty, value);
    }

    /// <summary>İptal komutu — verilirse Durdur düğmesi görünür.</summary>
    public ICommand? DurdurKomutu
    {
        get => (ICommand?)GetValue(DurdurKomutuProperty);
        set => SetValue(DurdurKomutuProperty, value);
    }

    /// <summary>Bandın görünmesi için işin en az bu kadar sürmesi gerekir.</summary>
    public TimeSpan Gecikme { get; set; } = TimeSpan.FromMilliseconds(VarsayilanGecikmeMs);

    /// <summary>Bant şu an ekranda mı (gecikme dolmuş ve iş sürüyor).</summary>
    public bool GorunurMu => Visibility == Visibility.Visible;

    /// <summary>Ekrandaki süre yazısı (test/erişilebilirlik).</summary>
    public string SureMetni => SureYazisi.Text;

    /// <summary>Durdur düğmesi kullanıcıya açık mı.</summary>
    public bool DurdurGorunur => DurdurDugmesi.Visibility == Visibility.Visible;

    /// <summary>
    /// Arka koddan kullanım: bandı açar, dönen nesne bırakılınca kapatır. İç içe çağrılabilir
    /// (son metin geçerlidir; bant en dıştaki iş bitince kapanır).
    /// </summary>
    /// <param name="durdur">İptal eylemi — verilirse Durdur düğmesi görünür.</param>
    public IDisposable Baslat(string metin, Action? durdur = null)
    {
        Metin = metin;
        if (durdur is not null || _acikIslem == 0)
            _durdur = durdur;
        _acikIslem++;
        Aktif = true;
        DurdurGorunurlugunuAyarla();
        return new Kapatici(this);
    }

    /// <summary>Durdur düğmesinin yaptığını yapar (test ve klavye kısayolları için).</summary>
    public void DurduruIste()
    {
        if (!DurdurDugmesi.IsEnabled)
            return;
        DurdurDugmesi.IsEnabled = false; // ikinci tıklama ikinci iptal göndermesin
        DurdurDugmesi.Content = "durduruluyor…";
        _durdur?.Invoke();
        if (DurdurKomutu is { } komut && komut.CanExecute(null))
            komut.Execute(null);
    }

    /// <summary>Süreyi okunur biçime çevirir: "7 sn", "1 dk 05 sn".</summary>
    public static string SureBicimi(TimeSpan sure)
    {
        int toplam = (int)sure.TotalSeconds;
        return toplam < 60 ? $"{toplam} sn" : $"{toplam / 60} dk {toplam % 60:00} sn";
    }

    private static string BantMetni(string? metin) => string.IsNullOrWhiteSpace(metin) ? "Çalışıyor…" : metin;

    private void Durdur_Click(object sender, RoutedEventArgs e) => DurduruIste();

    private void AktifDegisti(bool aktif)
    {
        if (aktif)
        {
            _sure.Restart();
            DurdurDugmesi.IsEnabled = true;
            DurdurDugmesi.Content = "■ Durdur";
            DurdurGorunurlugunuAyarla();
            _zamanlayici.Start();
            Tazele();
        }
        else
        {
            _zamanlayici.Stop();
            _sure.Reset();
            _acikIslem = 0;
            _durdur = null;
            Akis.IsIndeterminate = false; // gizliyken canlandırma boşa dönmesin
            Visibility = Visibility.Collapsed;
        }
    }

    private void Tazele()
    {
        if (!Aktif)
            return;
        TimeSpan gecen = _sure.Elapsed;
        if (Visibility != Visibility.Visible && gecen >= Gecikme)
        {
            Akis.IsIndeterminate = true;
            Visibility = Visibility.Visible;
        }
        SureYazisi.Text = SureBicimi(gecen);
    }

    private void DurdurGorunurlugunuAyarla()
        => DurdurDugmesi.Visibility = _durdur is not null || DurdurKomutu is not null
            ? Visibility.Visible : Visibility.Collapsed;

    private void IslemBitti()
    {
        if (_acikIslem > 0 && --_acikIslem == 0)
            Aktif = false;
    }

    private sealed class Kapatici(CalisiyorBandi bant) : IDisposable
    {
        private bool _kapandi;

        public void Dispose()
        {
            if (_kapandi)
                return;
            _kapandi = true;
            bant.IslemBitti();
        }
    }
}
