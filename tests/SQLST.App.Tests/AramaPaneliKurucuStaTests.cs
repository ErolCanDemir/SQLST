using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Search;
using SQLST.App.Views;

namespace SQLST.App.Tests;

/// <summary>
/// Ctrl+F paneline "Değiştir…" (kullanıcı 19 Eki 2026: "toplu replace arama penceresinde görünsün"). GERÇEK
/// AvalonEdit paneli (Tema.xaml şablonu) çıplak bir pencerede: panelde "Değiştir…" düğmesi kapat (✕)'tan ÖNCE;
/// tıklama (AramaKomutlari.Degistir) köprüyü panelin arama metni/seçenekleriyle çağırır; Bul ve Değiştir
/// penceresi o değerlerle DOLU açılır ve "Tümünü değiştir" çalışır.
/// </summary>
public class AramaPaneliKurucuStaTests
{
    private static IEnumerable<T> Bul<T>(DependencyObject kok) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(kok); i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(kok, i);
            if (c is T t)
                yield return t;
            foreach (T alt in Bul<T>(c))
                yield return alt;
        }
    }

    [Fact]
    public void Panelde_degistir_dugmesi_kapattan_once_tiklama_kopruyu_panel_degerleriyle_cagirir()
    {
        StaOrtak.Sta().Invoke(() =>
        {
            StaOrtak.Birlestir("PaletAcik.xaml");
            StaOrtak.Birlestir("Tema.xaml");
            var editor = new TextEditor { Text = "SELECT a, b FROM t WHERE a = 1 AND b = 1" };
            var w = new Window
            {
                Content = editor, Width = 700, Height = 300,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, ShowInTaskbar = false,
            };
            var cagrilar = new List<(string Desen, bool BuyukKucuk, bool TamSozcuk, bool Regex)>();
            SearchPanel panel = AramaPaneliKurucu.Kur(editor, (_, p) => cagrilar.Add((p.SearchPattern, p.MatchCase, p.WholeWords, p.UseRegex)));
            w.Show();
            StaOrtak.Pump(TimeSpan.FromMilliseconds(300));

            panel.Open();
            panel.SearchPattern = "b";
            panel.WholeWords = true;
            StaOrtak.Pump(TimeSpan.FromMilliseconds(300));

            Button dugme = Assert.Single(Bul<Button>(w), b => ReferenceEquals(b.Command, AramaKomutlari.Degistir));
            var satir = (Panel)VisualTreeHelper.GetParent(dugme);
            Assert.Equal(satir.Children.Count - 2, satir.Children.IndexOf(dugme)); // kapat (✕) hemen sağında
            Assert.True(dugme.IsEnabled); // komut bağı panelde — düğme aktif

            ((System.Windows.Input.RoutedCommand)dugme.Command).Execute(null, dugme); // tıklama = komutu düğmeden yürüt (panelin CommandBinding'i yakalar)
            Assert.Equal([("b", false, true, false)], cagrilar);

            // Panelde Ctrl+H: Keyboard.Modifiers gerçek klavyeden okunur, STA'da simüle edilemez — canlı doğrulama kullanıcıda.
            w.Close();
        });
    }

    [Fact]
    public void Bul_degistir_penceresi_panel_degerleriyle_dolu_acilir_ve_tumunu_degistirir()
    {
        (string bul, bool tamSozcuk, bool regex, string metin, string durum) = StaOrtak.Sta().Invoke(() =>
        {
            StaOrtak.Birlestir("PaletAcik.xaml");
            StaOrtak.Birlestir("Tema.xaml");
            var editor = new TextEditor { Text = "SELECT ab, b FROM t WHERE b = 1" };
            var sahip = new Window { Content = editor, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, ShowInTaskbar = false };
            sahip.Show();
            var p = new BulDegistirPenceresi(editor, "b", false, true, false)
            {
                Owner = sahip, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000,
            };
            p.Show();
            StaOrtak.Pump(TimeSpan.FromMilliseconds(300));
            var bulKutusu = (TextBox)p.FindName("BulKutusu");
            ((TextBox)p.FindName("DegistirKutusu")).Text = "c";
            ((Button)p.FindName("BtnTumunuDegistir") ?? Bul<Button>(p).First(b => (string)b.Content == "Tümünü değiştir"))
                .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            StaOrtak.Pump(TimeSpan.FromMilliseconds(100));
            var sonuc = (bulKutusu.Text, ((CheckBox)p.FindName("TamSozcuk")).IsChecked == true,
                ((CheckBox)p.FindName("RegexKutusu")).IsChecked == true, editor.Text, ((TextBlock)p.FindName("Durum")).Text);
            p.Close(); sahip.Close();
            return sonuc;
        });

        Assert.Equal("b", bul);
        Assert.True(tamSozcuk);
        Assert.False(regex);
        Assert.Equal("SELECT ab, c FROM t WHERE c = 1", metin); // tam sözcük: "ab" dokunulmadı
        Assert.Equal("2 eşleşme değiştirildi.", durum);
    }
}
