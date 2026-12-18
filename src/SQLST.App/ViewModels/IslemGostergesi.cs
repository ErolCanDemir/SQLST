using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SQLST.App.ViewModels;

/// <summary>
/// Görünüm modelinin "şu an bir iş sürüyor" bilgisini ortak çalışıyor bandına
/// (<c>Views.CalisiyorBandi</c>) taşır (v23-S39). Kullanım:
/// <c>using (Islem.Baslat("Loginler okunuyor…")) { await … }</c> — kapsam bitince bant kapanır.
/// İç içe çağrılabilir: bant en dıştaki iş bitince kapanır, metin son başlayanındır.
/// İptal edilebilen işte <c>durdur</c> verilirse bantta ■ Durdur görünür.
/// </summary>
public sealed partial class IslemGostergesi : ObservableObject
{
    private int _acik;
    private Action? _durdur;

    [ObservableProperty] private bool _aktif;
    [ObservableProperty] private string _metin = "";

    /// <summary>Bandın Durdur düğmesi — yalnız iptal edilebilen iş sürerken dolu (yoksa düğme gizli).</summary>
    [ObservableProperty] private ICommand? _durdurKomutu;

    public IDisposable Baslat(string metin, Action? durdur = null)
    {
        Metin = metin;
        if (durdur is not null || _acik == 0)
        {
            _durdur = durdur;
            DurdurKomutu = durdur is null ? null : new RelayCommand(() => _durdur?.Invoke());
        }
        _acik++;
        Aktif = true;
        return new Bitirici(this);
    }

    /// <summary>Tek bir sunucu çağrısını sarar. Bant zaten açıksa (üst iş sürüyorsa) metni korur —
    /// böylece sıralı çağrılar bandı kesmez, ne yapıldığı üst işin metninde kalır.</summary>
    public async Task<T> SarAsync<T>(string metin, Func<Task<T>> islem)
    {
        using IDisposable _ = Baslat(Aktif ? Metin : metin);
        return await islem();
    }

    private void Bitti()
    {
        if (_acik > 0 && --_acik == 0)
        {
            Aktif = false;
            _durdur = null;
            DurdurKomutu = null;
        }
    }

    private sealed class Bitirici(IslemGostergesi gosterge) : IDisposable
    {
        private bool _bitti;

        public void Dispose()
        {
            if (_bitti)
                return;
            _bitti = true;
            gosterge.Bitti();
        }
    }
}
