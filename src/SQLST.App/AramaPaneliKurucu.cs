using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Search;

namespace SQLST.App;

/// <summary>Ctrl+F panelinin ek komutları: <see cref="Degistir"/> paneldeki "Değiştir…" düğmesi + panelde Ctrl+H.</summary>
public static class AramaKomutlari
{
    public static readonly RoutedUICommand Degistir = new("Bul ve Değiştir", nameof(Degistir), typeof(AramaKomutlari));
}

/// <summary>
/// Editörün Ctrl+F arama panelini kurar (AvalonEdit <see cref="SearchPanel"/>; şablon Tema.xaml'da): Türkçe
/// metinler, tema-farkında vurgu fırçası ve <b>"Değiştir…"</b> (kullanıcı 19 Eki 2026: "toplu replace arama
/// penceresinde görünsün"). Toplu değiştirme Ctrl+H penceresinde (BulDegistirPenceresi) zaten vardı; eksik olan
/// Ctrl+F panelinden GÖRÜNMEMESİYDİ. Şablondaki düğme <see cref="AramaKomutlari.Degistir"/>'i yürütür; komut
/// bağı burada panele takılır ve <paramref name="degistirAc"/> köprüsü pencereyi panelin arama metni +
/// BÜYÜK/küçük · tam sözcük · regex seçenekleriyle DOLU açar. Panelde Ctrl+H aynı komut.
/// </summary>
public static class AramaPaneliKurucu
{
    public static SearchPanel Kur(TextEditor editor, Action<TextEditor, SearchPanel> degistirAc)
    {
        SearchPanel panel = SearchPanel.Install(editor);
        panel.Localization = new AramaYerellestirme();
        // Eşleşme vurgusu TEMA-FARKINDA (v20-S17, kullanıcı bulgusu 2026-08-08): varsayılan açık
        // yeşil, koyu temada açık metinle OKUNMUYORDU. Yarı saydam amber palet fırçası —
        // DynamicResource olduğundan tema değişince kendiliğinden döner.
        panel.SetResourceReference(SearchPanel.MarkerBrushProperty, "AramaVurguFircasi");

        panel.CommandBindings.Add(new CommandBinding(AramaKomutlari.Degistir, (_, _) => degistirAc(editor, panel)));
        panel.InputBindings.Add(new KeyBinding(AramaKomutlari.Degistir, Key.H, ModifierKeys.Control));
        return panel;
    }
}
