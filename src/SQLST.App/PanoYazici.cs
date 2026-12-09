using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace SQLST.App;

/// <summary>
/// 📋 Panoya DAYANIKLI yazma (v23-S37 — kullanıcı 8 Ara 2026: <i>"başlıklı ya da başlıksız kopyalama
/// genelde çalışmıyor"</i>).
///
/// Pano paylaşılan kaynaktır: başka bir süreç (uzak masaüstü, pano geçmişi, güvenlik ajanı) o an
/// tutuyorsa yazma <c>CLIPBRD_E_CANT_OPEN</c> ile düşer. Kopyalama düğmeleri bunu YAKALAMIYORDU; istisna
/// genel hata işleyicisine gidiyor, o da aynı mesajı oturumda yalnız BİR KEZ gösterip sonrakileri sessizce
/// yutuyordu — kullanıcı "bastım, olmadı" görüyordu. Burada: kısa aralıkla yeniden denenir, sonuç
/// çağırana DÖNER (çağıran durum çubuğuna yazar); hiçbir kopya sessizce kaybolmaz. Kilit sürerse mesaj
/// panoyu TUTAN UYGULAMANIN ADINI da söyler — "neden olmuyor" sorusu tahminle değil adla yanıtlanır.
///
/// Not (ölçüm, 8 Ara 2026): Windows oturumu KİLİTLİYKEN (Win+L) hiçbir süreç panoyu açamaz —
/// OpenClipboard "erişim reddedildi" verir, tutan pencere de görünmez. Pano testleri ekran kilitliyken
/// bu yüzden topluca düşer; ürün hatası değildir.
///
/// Aynı kopyada düz metin + (verilirse) HTML tablo birlikte konur — bkz. <see cref="SQLST.Application.PanoTablosu"/>.
/// </summary>
internal static class PanoYazici
{
    /// <summary>
    /// Panoya yazar; başarısızsa <paramref name="hata"/> kullanıcıya gösterilecek nedeni taşır
    /// ("pano şu an «EXCEL» tarafından kullanılıyor; yeniden deneyin. (…)").
    /// </summary>
    public static bool Yaz(string metin, string? cfHtml, out string? hata)
    {
        var veri = new DataObject();
        veri.SetData(DataFormats.UnicodeText, metin);
        if (cfHtml is not null)
            veri.SetData(DataFormats.Html, cfHtml); // WPF bu biçimi UTF-8 yazar (konumlar bayt cinsinden)

        hata = null;
        // İki deneme: WPF her denemede kendi içinde ~1–2 sn yeniden dener (anlık kilitleri o aşar). Daha
        // fazlası uzun kilitte işe yaramaz, yalnız arayüzü dondurur (ölçüm: üç deneme ≈ 7 sn).
        for (int deneme = 1; deneme <= 2; deneme++)
        {
            try
            {
                // copy:true → veri panoya KALICI yazılır (uygulama kapansa da durur).
                Clipboard.SetDataObject(veri, copy: true);
                return true;
            }
            catch (ExternalException ex)
            {
                // Yazma tutup yalnız "kalıcılaştırma" adımı düşmüş olabilir: veri o zaman PANODADIR
                // (uygulama açık kaldıkça geçerli) — başarısız saymak yanlış olur.
                if (PanodaMi(veri))
                    return true;
                string? tutan = PanoyuTutaniBekle();
                hata = (tutan is null ? "pano şu an başka bir uygulama tarafından" : $"pano şu an «{tutan}» tarafından")
                       + $" kullanılıyor; yeniden deneyin. ({ex.Message})";
            }
        }
        return false;
    }

    /// <summary>
    /// Denemeler arası kısa bekleme (~100 ms) — beklerken panoyu açık tutan süreci yakalamaya çalışır
    /// (tutan uygulama panoyu aç-kapa yapıyorsa tek bakış kaçırabilir).
    /// </summary>
    private static string? PanoyuTutaniBekle()
    {
        string? tutan = null;
        for (int i = 0; i < 10; i++)
        {
            tutan ??= PanoyuTutan();
            Thread.Sleep(10);
        }
        return tutan;
    }

    /// <summary>Panoyu o an açık tutan pencerenin süreç adı; kimse tutmuyorsa (ya da bilinemiyorsa) null.</summary>
    internal static string? PanoyuTutan()
    {
        IntPtr pencere = GetOpenClipboardWindow();
        if (pencere == IntPtr.Zero)
            return null; // açık değil ya da penceresiz açılmış (OpenClipboard(NULL)) — ad bilinemez
        _ = GetWindowThreadProcessId(pencere, out uint surecNo);
        if (surecNo == 0 || surecNo == (uint)Environment.ProcessId)
            return null;
        try
        {
            using Process surec = Process.GetProcessById((int)surecNo);
            return surec.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return $"süreç {surecNo}"; // süreç o arada kapandı ya da adı okunamıyor (yetki)
        }
    }

    // DllImport (LibraryImport değil): bkz. App.xaml.cs — üreteç unsafe blok istiyor, proje kapalı tutuyor.
    [DllImport("user32.dll")]
    private static extern IntPtr GetOpenClipboardWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr pencere, out uint surecNo);

    private static bool PanodaMi(DataObject veri)
    {
        try
        {
            return Clipboard.IsCurrent(veri);
        }
        catch (ExternalException)
        {
            return false;
        }
    }
}
