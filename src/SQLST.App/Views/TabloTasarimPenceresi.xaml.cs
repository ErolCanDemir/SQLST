using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SQLST.App.ViewModels;

namespace SQLST.App.Views;

/// <summary>
/// 🛠 Tablo Tasarımı görünümü (v23-S36). Mantık <see cref="TabloTasarimViewModel"/>'de; burası yalnız ızgara olayları,
/// kipe göre kolon görünürlüğü ve script editörüdür. Pencere sekmede barındırılır (AracSekmesiViewModel içeriği söker) —
/// DataContext bu yüzden KÖK panele verilir, pencereye değil.
/// </summary>
public partial class TabloTasarimPenceresi : Window
{
    private readonly TabloTasarimViewModel _vm;

    public TabloTasarimPenceresi(TabloTasarimViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        Kok.DataContext = vm;
        ScriptEditoru.SyntaxHighlighting = EditorTema.Tanim(App.KoyuTemaAcik);
        ScriptEditoru.Text = vm.Script;
        vm.PropertyChanged += Vm_Degisti;
        KipiUygula();
        // async void Loaded sınırı: hata sekmeyi düşürmesin (proje deseni).
        Loaded += async (_, _) =>
        {
            try { await vm.YukleAsync(); }
            catch (Exception ex) { vm.Durum = $"Yükleme hatası: {ex.Message}"; vm.HataVar = true; }
        };
    }

    private void Vm_Degisti(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabloTasarimViewModel.Script))
            ScriptEditoru.Text = _vm.Script;
        else if (e.PropertyName == nameof(TabloTasarimViewModel.YeniTabloMu))
            KipiUygula();
    }

    /// <summary>
    /// Kipe göre ızgara: yeni tabloda UNIQUE/CHECK/FK kolonları açık, "Durum" rozeti yok ve şema/ad yazılabilir;
    /// var olan tabloda tersi (kısıt düzenleme S2 — ad/şema sabit).
    /// </summary>
    private void KipiUygula()
    {
        bool yeni = _vm.YeniTabloMu;
        Visibility yeniyse = yeni ? Visibility.Visible : Visibility.Collapsed;
        DurumKolonu.Visibility = yeni ? Visibility.Collapsed : Visibility.Visible;
        BenzersizKolonu.Visibility = yeniyse;
        KontrolKolonu.Visibility = yeniyse;
        FkTabloKolonu.Visibility = yeniyse;
        FkKolonKolonu.Visibility = yeniyse;
        SemaKutusu.IsReadOnly = !yeni;
        AdKutusu.IsReadOnly = !yeni;
    }

    /// <summary>Silinecek işaretli ve hesaplanmış/rowversion satırların metin hücreleri düzenlenemez.</summary>
    private void KolonGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is TasarimSatirGorunumu { Duzenlenebilir: false })
            e.Cancel = true;
    }

    private void SilGeriAl_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TasarimSatirGorunumu satir)
            return;
        // Hücrede yarım kalan düzenleme varsa önce işlensin — satır silinirken ızgara düzenleme kipinde kalmasın.
        KolonGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _vm.SilGeriAl(satir);
    }
}
