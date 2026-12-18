using SQLST.App.ViewModels;
using SQLST.Contracts;

namespace SQLST.App.Tests;

/// <summary>
/// ⏳ v23-S39: görünüm modelinden ortak çalışıyor bandını süren <see cref="IslemGostergesi"/> ve
/// bağlantı denemesinin ■ Durdur ile kesilmesi (zaman aşımını beklemeden).
/// </summary>
public class IslemGostergesiTests
{
    [Fact]
    public void Ic_ice_isler_bandi_en_distaki_bitince_kapatir_ve_Durdur_yalniz_iptal_edilebilir_iste_gorunur()
    {
        var g = new IslemGostergesi();
        int durdurulan = 0;

        IDisposable dis = g.Baslat("Dışa aktarılıyor…", () => durdurulan++);
        Assert.True(g.Aktif);
        Assert.NotNull(g.DurdurKomutu);

        IDisposable ic = g.Baslat("Satırlar yazılıyor…"); // iç iş Durdur'u düşürmez
        Assert.Equal("Satırlar yazılıyor…", g.Metin);
        Assert.NotNull(g.DurdurKomutu);
        ic.Dispose();
        ic.Dispose(); // iki kez bırakmak sayacı bozmaz
        Assert.True(g.Aktif);

        g.DurdurKomutu!.Execute(null);
        Assert.Equal(1, durdurulan);

        dis.Dispose();
        Assert.False(g.Aktif);
        Assert.Null(g.DurdurKomutu); // iş bitince Durdur kaybolur

        using (g.Baslat("Şema okunuyor…"))
            Assert.Null(g.DurdurKomutu); // iptal verilmeyen işte Durdur yok
    }

    [Fact]
    public async Task SarAsync_sirali_cagrilarda_ust_isin_metnini_korur()
    {
        var g = new IslemGostergesi();
        var metinler = new List<string>();
        Task<int> Cagri() { metinler.Add(g.Metin); return Task.FromResult(1); }

        await g.SarAsync("tek çağrı", Cagri);                 // açık iş yok → kendi metni
        using (g.Baslat("Loginler okunuyor…"))
        {
            await g.SarAsync("Sunucu okunuyor…", Cagri);    // üst iş sürüyor → üstün metni kalır
            await g.SarAsync("Sunucu okunuyor…", Cagri);
            Assert.True(g.Aktif);                            // çağrılar arasında bant kesilmedi
        }

        Assert.Equal(["tek çağrı", "Loginler okunuyor…", "Loginler okunuyor…"], metinler);
        Assert.False(g.Aktif);
    }

    private sealed class AsiliYurutucu : ISqlExecutor
    {
        public Task<QueryResult> ExecuteAsync(ConnectionProfile profil, string sql, ExecuteOptions opts, CancellationToken ct)
            => throw new NotSupportedException();

        public async Task<(bool Basarili, string? HataMesaji)> TestConnectionAsync(ConnectionProfile profil, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct); // ulaşılamayan sunucu: yalnız iptalle döner
            return (true, null);
        }
    }

    [Fact]
    public async Task Baglanti_denemesi_Durdur_ile_kesilir_mesgul_kalkar_ve_durdu_yazar()
    {
        var vm = new BaglantiEkraniViewModel(null!, null!, new AsiliYurutucu(), null!)
        {
            Ad = "Uzak", Sunucu = "10.0.0.250", Kimlik = KimlikTuru.Windows,
        };
        using var iptal = new CancellationTokenSource();

        Task<bool> deneme = vm.TestEtAsync("", iptal.Token);
        Assert.True(vm.Mesgul);
        await iptal.CancelAsync();
        bool sonuc = await deneme.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(sonuc);
        Assert.False(vm.Mesgul);
        Assert.Equal("Bağlantı denemesi durduruldu.", vm.Durum);
        Assert.True(vm.DurumHata);
    }
}
