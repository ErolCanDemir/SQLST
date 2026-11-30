using CommunityToolkit.Mvvm.Input;
using SQLST.App.ViewModels;
using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.App.Tests;

/// <summary>
/// 🛠 Tablo Tasarımı görünüm modeli (v23-S36) — GERÇEK LocalDB'ye karşı: var olan tablo yüklenir, düzenlemeler rozet +
/// canlı script olur, "Uygula" onayla tek işlemde uygular ve tabloyu yeniden okur; hata durumunda hiçbir şey uygulanmaz
/// ve düzenlemeler yerinde kalır; yeni tablo kipi CREATE üretir, oluşturunca aynı tablonun tasarımına döner;
/// salt-okunur profilde "Uygula" yoktur.
/// </summary>
public class TabloTasarimVmLocalDbTests
{
    private static readonly DpapiSecretProtector Koruyucu = new();
    private static readonly LehceSaglayici Lehceler = new(Koruyucu);

    private static ConnectionProfile Profil() => new()
    {
        Ad = "localdb", Sunucu = @"(localdb)\MSSQLLocalDB",
        Kimlik = KimlikTuru.Windows, BaglantiTimeoutSn = 60,
    };

    private static Task<QueryResult> Kos(string sql)
        => new SqlExecutor(Koruyucu).ExecuteAsync(Profil(), sql,
            new ExecuteOptions { VeritabaniOverride = "tempdb" }, CancellationToken.None);

    /// <summary>Gerçek köprüler + kayıt: açılan script'ler, sorulan onaylar, şema yenileme sayısı.</summary>
    private sealed class Kayit
    {
        public List<(string Baslik, string Sql)> Acilan { get; } = [];
        public List<TasarimOnayi> Onaylar { get; } = [];
        public int SemaYenileme { get; set; }
        public bool OnayCevabi { get; set; } = true;
        public List<string> Basliklar { get; } = [];
    }

    private static (TabloTasarimViewModel Vm, Kayit Kayit) Kur(string? tablo, bool saltOkunur = false)
    {
        var kayit = new Kayit();
        var kopruler = new TabloTasarimKopruleri(
            TekSet: async sql =>
            {
                QueryResult s = await Kos(sql);
                return (s.ResultSetler.Count > 0 ? s.ResultSetler[0] : null, s.Hata?.Mesaj);
            },
            Uygula: ifadeler => new DdlYurutucu(Lehceler).TekIslemdeUygulaAsync(Profil(), "tempdb", ifadeler, CancellationToken.None),
            SekmeyeAc: (baslik, sql) => kayit.Acilan.Add((baslik, sql)),
            OnayIste: onay => { kayit.Onaylar.Add(onay); return kayit.OnayCevabi; },
            SemaYenile: () => { kayit.SemaYenileme++; return Task.CompletedTask; },
            SaltOkunur: saltOkunur);
        var vm = new TabloTasarimViewModel(Lehceler.Getir(MotorTuru.Mssql), "tempdb", "dbo", tablo, kopruler);
        vm.BaslikDegisti += kayit.Basliklar.Add;
        return (vm, kayit);
    }

    private static Task Uygula(TabloTasarimViewModel vm) => ((IAsyncRelayCommand)vm.UygulaCommand).ExecuteAsync(null);

    [Fact]
    public async Task Var_olan_tablo_duzenle_rozetler_script_uygula_yeniden_oku()
    {
        QueryResult hazir = await Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstTsVm') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVm;
            CREATE TABLE tempdb.dbo.SqlstTsVm (
                Id int IDENTITY(1,1) NOT NULL PRIMARY KEY, Ad nvarchar(100) NOT NULL,
                Telefon nvarchar(20) NULL, EskiKod varchar(10) NULL DEFAULT ('x'));
            INSERT INTO tempdb.dbo.SqlstTsVm (Ad, Telefon) VALUES (N'Ali', N'555'), (N'Ayşe', NULL);
            """);
        Assert.True(hazir.Basarili, hazir.Hata?.Mesaj);
        try
        {
            (TabloTasarimViewModel vm, Kayit kayit) = Kur("SqlstTsVm");
            await vm.YukleAsync();

            Assert.False(vm.YeniTabloMu);
            Assert.Equal("🛠 dbo.SqlstTsVm", vm.Baslik);
            Assert.Equal(["Id", "Ad", "Telefon", "EskiKod"], vm.Satirlar.Select(s => s.Ad));
            Assert.Equal("2 satır", vm.SatirBilgisi);
            Assert.False(vm.Uygulanabilir);                       // değişiklik yok
            Assert.Contains("Değişiklik yok", vm.Script);
            Assert.False(vm.Satirlar[0].IdentityDuzenlenebilir);  // var olan kolonda IDENTITY kilitli
            Assert.False(vm.UygulaCommand.CanExecute(null));

            // Düzenlemeler: yeniden adlandır · tip genişlet · sil · yeni kolon.
            vm.Satirlar[1].Ad = "AdSoyad";
            vm.Satirlar[2].Tip = "nvarchar(30)";
            vm.SilGeriAl(vm.Satirlar[3]);
            vm.KolonEkleCommand.Execute(null);
            TasarimSatirGorunumu yeni = vm.Satirlar[4];
            yeni.Ad = "Sehir";
            yeni.Tip = "nvarchar(50)";

            Assert.Equal(["", "✎ ad", "✎ tip", "🗑 silinecek", "＋ yeni"], vm.Satirlar.Select(s => s.Durum));
            Assert.Equal(["", "degisti", "degisti", "sil", "yeni"], vm.Satirlar.Select(s => s.DurumTuru));
            Assert.False(vm.Satirlar[3].Duzenlenebilir);          // silinecek satır kilitli
            Assert.Equal("↺", vm.Satirlar[3].SilGlifi);
            Assert.Equal("4 değişiklik · 1 yıkıcı", vm.Ozet);
            Assert.True(vm.Uygulanabilir);
            Assert.False(vm.HataVar);
            Assert.Contains("EXEC sp_rename N'[dbo].[SqlstTsVm].[Ad]', N'AdSoyad', 'COLUMN';", vm.Script);
            Assert.DoesNotContain("BEGIN TRAN", vm.Script);       // önizlemede sarmal yok

            // ↺ geri al / yeniden işaretle.
            vm.SilGeriAl(vm.Satirlar[3]);
            Assert.Equal("3 değişiklik", vm.Ozet);
            vm.SilGeriAl(vm.Satirlar[3]);

            // Script'i sekmede aç: işlem sarmallı, hiçbir şey çalışmaz.
            vm.ScriptiAcCommand.Execute(null);
            (string baslik, string sql) = Assert.Single(kayit.Acilan);
            Assert.Equal("ALTER SqlstTsVm.sql", baslik);
            Assert.Contains("BEGIN TRAN;", sql);
            Assert.EndsWith("COMMIT;", sql);

            // Vazgeçilirse uygulanmaz.
            kayit.OnayCevabi = false;
            await Uygula(vm);
            Assert.Equal("AdSoyad", vm.Satirlar[1].Ad);
            Assert.Equal(0, kayit.SemaYenileme);

            // Uygula: yıkıcı adım → kırmızı onay; sonra tablo yeniden okunur, rozetler temizlenir.
            kayit.OnayCevabi = true;
            await Uygula(vm);
            TasarimOnayi onay = kayit.Onaylar[^1];
            Assert.True(onay.Tehlikeli);
            Assert.Equal("Uygula (1 kolon silinecek)", onay.OnayMetni);
            Assert.Contains("EskiKod kolonu SİLİNİR", onay.Mesaj);

            Assert.Equal(["Id", "AdSoyad", "Telefon", "Sehir"], vm.Satirlar.Select(s => s.Ad));
            Assert.All(vm.Satirlar, s => Assert.Equal("", s.Durum));
            Assert.StartsWith("✔ 4 değişiklik uygulandı", vm.Durum);
            Assert.False(vm.HataVar);
            Assert.False(vm.Uygulanabilir);
            Assert.Equal(1, kayit.SemaYenileme);

            QueryResult veri = await Kos("SELECT AdSoyad, Telefon FROM tempdb.dbo.SqlstTsVm ORDER BY Id;");
            Assert.Equal(["Ali", "Ayşe"], veri.ResultSetler[0].Satirlar.Select(r => (string)r[0]!)); // veri korundu

            // ↺ Sıfırla: düzenlemeler atılır.
            vm.Satirlar[1].Ad = "Baska";
            vm.SifirlaCommand.Execute(null);
            Assert.Equal("AdSoyad", vm.Satirlar[1].Ad);
            Assert.False(vm.Uygulanabilir);
        }
        finally
        {
            await Kos("IF OBJECT_ID('tempdb.dbo.SqlstTsVm') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVm;");
        }
    }

    [Fact]
    public async Task Hata_olursa_hicbir_sey_uygulanmaz_duzenlemeler_yerinde_kalir_ve_dogrulama()
    {
        QueryResult hazir = await Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstTsVmHata') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVmHata;
            CREATE TABLE tempdb.dbo.SqlstTsVmHata (Id int NOT NULL PRIMARY KEY, Ad nvarchar(50) NULL, Not1 nvarchar(50) NULL);
            INSERT INTO tempdb.dbo.SqlstTsVmHata VALUES (1, N'Ali', NULL), (2, NULL, NULL);
            """);
        Assert.True(hazir.Basarili, hazir.Hata?.Mesaj);
        try
        {
            (TabloTasarimViewModel vm, Kayit kayit) = Kur("SqlstTsVmHata");
            await vm.YukleAsync();

            // Doğrulama: yinelenen ad → script yok, Uygula kapalı, durum kırmızı.
            vm.Satirlar[2].Ad = "ad";
            Assert.True(vm.HataVar);
            Assert.Contains("tekrar ediyor", vm.Durum);
            Assert.False(vm.Uygulanabilir);
            Assert.Equal("", vm.Script);
            vm.Satirlar[2].Ad = "Aciklama";
            Assert.False(vm.HataVar);

            // PK işaretlenince NULL izni kendiliğinden kalkar.
            vm.Satirlar[1].PkMi = true;
            Assert.False(vm.Satirlar[1].NullOlabilir);
            vm.Satirlar[1].PkMi = false;

            // Ad NOT NULL (kolonda NULL var → sunucu reddeder): 1. adım (yeniden adlandırma) da geri alınır.
            vm.Satirlar[1].NullOlabilir = false;
            Assert.Equal("✎ null", vm.Satirlar[1].Durum);
            Assert.Equal("2 değişiklik · 1 riskli", vm.Ozet);
            await Uygula(vm);

            Assert.False(kayit.Onaylar[^1].Tehlikeli);            // riskli ama yıkıcı değil
            Assert.Contains("NULL → NOT NULL", kayit.Onaylar[^1].Mesaj);
            Assert.True(vm.HataVar);
            Assert.Contains("Uygulanamadı (2. adım — Ad:", vm.Durum);
            Assert.Contains("hiçbir değişiklik uygulanmadı", vm.Durum);
            Assert.Equal("Aciklama", vm.Satirlar[2].Ad);          // düzenlemeler yerinde
            Assert.Equal("✎ ad", vm.Satirlar[2].Durum);
            Assert.Equal(0, kayit.SemaYenileme);

            QueryResult kolonlar = await Kos("SELECT name FROM tempdb.sys.columns WHERE object_id = OBJECT_ID('tempdb.dbo.SqlstTsVmHata') ORDER BY column_id;");
            Assert.Equal(["Id", "Ad", "Not1"], kolonlar.ResultSetler[0].Satirlar.Select(r => (string)r[0]!)); // hiçbiri uygulanmadı
        }
        finally
        {
            await Kos("IF OBJECT_ID('tempdb.dbo.SqlstTsVmHata') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVmHata;");
        }
    }

    [Fact]
    public async Task Yeni_tablo_create_uretir_olusturunca_ayni_tablonun_tasarimina_doner()
    {
        await Kos("IF OBJECT_ID('tempdb.dbo.SqlstTsVmYeni') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVmYeni;");
        try
        {
            (TabloTasarimViewModel vm, Kayit kayit) = Kur(tablo: null);
            await vm.YukleAsync();

            Assert.True(vm.YeniTabloMu);
            Assert.Equal("🛠 Yeni tablo", vm.Baslik);
            Assert.Equal("▶ Oluştur…", vm.UygulaMetni);
            TasarimSatirGorunumu id = Assert.Single(vm.Satirlar);
            Assert.Equal(("Id", "int", true, true), (id.Ad, id.Tip, id.PkMi, id.IdentityMi));
            Assert.True(id.IdentityDuzenlenebilir);
            // Ad boşken: yönlendirme var, KIRMIZI hata yok, Uygula kapalı.
            Assert.False(vm.Uygulanabilir);
            Assert.False(vm.HataVar);
            Assert.Contains("Tablo adını yazın", vm.Durum);

            vm.TabloAdi = "SqlstTsVmYeni";
            vm.KolonEkleCommand.Execute(null);
            vm.Satirlar[1].Ad = "Ad";
            vm.Satirlar[1].Tip = "nvarchar(50)";
            vm.Satirlar[1].NullOlabilir = false;
            vm.Satirlar[1].Varsayilan = "N'-'";
            vm.Satirlar[1].BenzersizMi = true;

            Assert.True(vm.Uygulanabilir);
            Assert.Equal("CREATE TABLE", vm.Ozet);
            Assert.StartsWith("CREATE TABLE [dbo].[SqlstTsVmYeni] (", vm.Script);
            Assert.Contains("[Id] int IDENTITY(1,1) NOT NULL", vm.Script);
            Assert.Contains("UNIQUE", vm.Script);
            Assert.All(vm.Satirlar, s => Assert.Equal("", s.Durum)); // yeni tabloda rozet yok

            vm.ScriptiAcCommand.Execute(null);
            Assert.Equal("CREATE SqlstTsVmYeni.sql", Assert.Single(kayit.Acilan).Baslik);

            await Uygula(vm);

            Assert.False(kayit.Onaylar[^1].Tehlikeli);
            Assert.Equal("Oluştur", kayit.Onaylar[^1].OnayMetni);
            Assert.False(vm.YeniTabloMu);                          // artık var olan tablonun tasarımı
            Assert.Equal("▶ Uygula…", vm.UygulaMetni);
            Assert.Equal(["🛠 dbo.SqlstTsVmYeni"], kayit.Basliklar);
            Assert.Equal(["Id", "Ad"], vm.Satirlar.Select(s => s.Ad));
            Assert.NotNull(vm.Satirlar[1].Asil);                   // veritabanından okundu
            Assert.Equal("N'-'", vm.Satirlar[1].Varsayilan);
            Assert.StartsWith("✔ dbo.SqlstTsVmYeni oluşturuldu", vm.Durum);
            Assert.Equal(1, kayit.SemaYenileme);
            Assert.False(vm.Uygulanabilir);

            QueryResult var = await Kos("SELECT OBJECT_ID('tempdb.dbo.SqlstTsVmYeni');");
            Assert.NotNull(var.ResultSetler[0].Satirlar[0][0]);
        }
        finally
        {
            await Kos("IF OBJECT_ID('tempdb.dbo.SqlstTsVmYeni') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVmYeni;");
        }
    }

    /// <summary>
    /// SQL Server DIŞINDAKİ SQL motorlarında ekran eski sihirbazın işini görür: yeni tablo script'i ÜRETİR (motorun kendi
    /// söz dizimi + tip önerileri), ama ürün içinden çalıştırmaz — "Oluştur" görünmez (tasarım o motorda canlı doğrulanmadı).
    /// Veritabanı gerekmez: köprüler çağrılırsa test düşer.
    /// </summary>
    [Fact]
    public async Task Postgres_yeni_tablo_yalniz_script_uretir_olustur_gorunmez()
    {
        var acilan = new List<(string Baslik, string Sql)>();
        var kopruler = new TabloTasarimKopruleri(
            TekSet: _ => throw new InvalidOperationException("üst veri okunmamalı"),
            Uygula: _ => throw new InvalidOperationException("DDL çalıştırılmamalı"),
            SekmeyeAc: (baslik, sql) => acilan.Add((baslik, sql)),
            OnayIste: _ => throw new InvalidOperationException("onay sorulmamalı"),
            SemaYenile: () => Task.CompletedTask,
            SaltOkunur: false);
        var vm = new TabloTasarimViewModel(Lehceler.Getir(MotorTuru.Postgres), "satis", "public", null, kopruler);
        await vm.YukleAsync();

        Assert.False(vm.UygulaGorunur);
        Assert.Contains("timestamptz", vm.Satirlar[0].TipOnerileri);       // motorun kendi tipleri
        Assert.DoesNotContain("nvarchar(max)", vm.Satirlar[0].TipOnerileri);

        vm.TabloAdi = "kampanya";
        vm.KolonEkleCommand.Execute(null);
        vm.Satirlar[1].Ad = "ad";
        vm.Satirlar[1].Tip = "varchar(50)";
        Assert.StartsWith("CREATE TABLE \"public\".\"kampanya\" (", vm.Script);
        Assert.Contains("GENERATED BY DEFAULT AS IDENTITY", vm.Script);

        await Uygula(vm);                                                    // komut çağrılsa da hiçbir şey çalışmaz
        vm.ScriptiAcCommand.Execute(null);
        Assert.StartsWith("CREATE TABLE \"public\".\"kampanya\"", Assert.Single(acilan).Sql);

        // SQL Server'da öneriler T-SQL tipleridir ve "Oluştur" açıktır.
        var mssql = new TabloTasarimViewModel(Lehceler.Getir(MotorTuru.Mssql), "db", "dbo", null, kopruler);
        await mssql.YukleAsync();
        Assert.True(mssql.UygulaGorunur);
        Assert.Contains("nvarchar(max)", mssql.Satirlar[0].TipOnerileri);
    }

    [Fact]
    public async Task Salt_okunur_profilde_uygula_yok_script_acilir()
    {
        QueryResult hazir = await Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstTsVmSalt') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVmSalt;
            CREATE TABLE tempdb.dbo.SqlstTsVmSalt (Id int NOT NULL PRIMARY KEY, Ad nvarchar(50) NULL);
            """);
        Assert.True(hazir.Basarili, hazir.Hata?.Mesaj);
        try
        {
            (TabloTasarimViewModel vm, Kayit kayit) = Kur("SqlstTsVmSalt", saltOkunur: true);
            await vm.YukleAsync();
            Assert.False(vm.UygulaGorunur);

            vm.Satirlar[1].Tip = "nvarchar(80)";
            await Uygula(vm);                                       // komut çağrılsa bile hiçbir şey yapmaz
            Assert.Empty(kayit.Onaylar);
            Assert.Equal("nvarchar(80)", vm.Satirlar[1].Tip);

            vm.ScriptiAcCommand.Execute(null);                      // script yolu açık
            Assert.Contains("ALTER COLUMN [Ad] nvarchar(80) NULL", Assert.Single(kayit.Acilan).Sql);
        }
        finally
        {
            await Kos("IF OBJECT_ID('tempdb.dbo.SqlstTsVmSalt') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTsVmSalt;");
        }
    }
}
