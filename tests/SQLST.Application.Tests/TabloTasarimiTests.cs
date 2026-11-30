using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.Application.Tests;

/// <summary>
/// 🛠 Tablo Tasarımı çekirdeği (v23-S36): ızgara satırlarından sıralı ALTER planı. SAF testler (sıra, kalıplar, riskler,
/// doğrulama, tip sınıflama, varsayılan sadeleştirme, script biçimi, PG kalıpları) + CANLI LocalDB: üst veri sorgusu →
/// plan → <see cref="DdlYurutucu"/> ile tek işlemde uygulama (veri korunur; hata → hiçbir şey kalmaz).
/// </summary>
public class TabloTasarimiTests
{
    private static readonly DpapiSecretProtector Koruyucu = new();
    private static readonly ILehce Mssql = new MssqlLehcesi(Koruyucu);
    private static readonly ILehce Postgres = new PostgresLehcesi(Koruyucu);

    private static TasarimAsilKolon Asil(string ad, string tip, bool nul = false, int pk = 0, bool identity = false,
        string? vars = null, string? dfAdi = null, bool saltOkunur = false)
        => new(new TasarimKolonu(ad, tip, nul, pk > 0, identity, vars), saltOkunur, dfAdi, pk);

    private static TasarimSatiri Ayni(TasarimAsilKolon a) => new(a, a.Deger);

    /// <summary>Musteri: Id (PK, identity), Ad, Telefon (null), Durum (null, varsayılan 1), EskiKod (null, varsayılan 'x').</summary>
    private static (TasarimMetasi Meta, TasarimAsilKolon Id, TasarimAsilKolon Ad, TasarimAsilKolon Telefon,
        TasarimAsilKolon Durum, TasarimAsilKolon EskiKod) Musteri(long satir = 100)
    {
        TasarimAsilKolon id = Asil("Id", "int", pk: 1, identity: true);
        TasarimAsilKolon ad = Asil("Ad", "nvarchar(100)");
        TasarimAsilKolon telefon = Asil("Telefon", "nvarchar(20)", nul: true);
        TasarimAsilKolon durum = Asil("Durum", "int", nul: true, vars: "1", dfAdi: "DF_Musteri_Durum");
        TasarimAsilKolon eskiKod = Asil("EskiKod", "varchar(10)", nul: true, vars: "'x'", dfAdi: "DF__Musteri__EskiK__1A2B");
        return (new TasarimMetasi([id, ad, telefon, durum, eskiKod], "PK_Musteri", false, satir), id, ad, telefon, durum, eskiKod);
    }

    [Fact]
    public void Degisiklik_yoksa_plan_bos()
    {
        var (meta, id, ad, telefon, durum, eskiKod) = Musteri();
        (TasarimPlani? plan, string? hata) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta,
            [Ayni(id), Ayni(ad), Ayni(telefon), Ayni(durum), Ayni(eskiKod)]);
        Assert.Null(hata);
        Assert.Empty(plan!.Adimlar);
    }

    [Fact]
    public void Karisik_degisiklik_sirasi_adlandir_degistir_ekle_sil_ve_kaliplar()
    {
        var (meta, id, ad, telefon, durum, eskiKod) = Musteri();
        (TasarimPlani? plan, string? hata) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta,
        [
            Ayni(id),
            new(ad, ad.Deger with { Ad = "AdSoyad" }),                                // yeniden adlandırma
            new(telefon, telefon.Deger with { Tip = "nvarchar(30)" }),                // genişleme
            new(durum, durum.Deger with { NullOlabilir = false }),                    // NULL → NOT NULL
            new(eskiKod, eskiKod.Deger, Silinecek: true),                             // sil (varsayılan kısıtıyla)
            new(null, new TasarimKolonu("Sehir", "nvarchar(50)", true, false, false, null)), // yeni
        ]);

        Assert.Null(hata);
        Assert.Equal(5, plan!.Adimlar.Count);
        Assert.Equal(
        [
            "EXEC sp_rename N'[dbo].[Musteri].[Ad]', N'AdSoyad', 'COLUMN';",
            "ALTER TABLE [dbo].[Musteri] ALTER COLUMN [Telefon] nvarchar(30) NULL;",
            "ALTER TABLE [dbo].[Musteri] ALTER COLUMN [Durum] int NOT NULL;",
            "ALTER TABLE [dbo].[Musteri] ADD [Sehir] nvarchar(50) NULL;",
            "ALTER TABLE [dbo].[Musteri] DROP CONSTRAINT [DF__Musteri__EskiK__1A2B];",   // kısıt bağlıyken kolon silinemez
            "ALTER TABLE [dbo].[Musteri] DROP COLUMN [EskiKod];",
        ], plan.Ifadeler);

        Assert.Equal([TasarimRiski.Yok, TasarimRiski.Yok, TasarimRiski.Riskli, TasarimRiski.Yok, TasarimRiski.Yikici],
            plan.Adimlar.Select(a => a.Risk));
        Assert.Equal("Ad → AdSoyad (yeniden adlandırma — veri korunur)", plan.Adimlar[0].Aciklama);
        Assert.Equal("Telefon: nvarchar(20) → nvarchar(30)", plan.Adimlar[1].Aciklama);
        Assert.Contains("NULL → NOT NULL", plan.Adimlar[2].Aciklama);
        Assert.StartsWith("⚠ YIKICI — EskiKod", plan.Adimlar[4].Aciklama);
        Assert.Equal(1, plan.YikiciSayisi);
        Assert.Equal(1, plan.RiskliSayisi);
    }

    [Fact]
    public void Varsayilan_degisimi_ve_tip_degisiminde_kisit_dusurulup_yeniden_eklenir()
    {
        var (meta, id, ad, telefon, durum, eskiKod) = Musteri();

        // Yalnız varsayılan değişti: eski kısıt düşer, DF_tablo_kolon adıyla yenisi eklenir.
        (TasarimPlani? p1, _) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta,
            [Ayni(id), Ayni(ad), Ayni(telefon), new(durum, durum.Deger with { Varsayilan = "0" }), Ayni(eskiKod)]);
        Assert.Equal(
        [
            "ALTER TABLE [dbo].[Musteri] DROP CONSTRAINT [DF_Musteri_Durum];",
            "ALTER TABLE [dbo].[Musteri] ADD CONSTRAINT [DF_Musteri_Durum] DEFAULT (0) FOR [Durum];",
        ], p1!.Ifadeler);
        Assert.Equal("Durum: varsayılan 1 → 0", p1.Adimlar[0].Aciklama);

        // Tip değişti, varsayılan AYNI: SQL Server'da kısıt bağlıyken tip değişmez → düşür, değiştir, AYNI ifadeyle yeniden ekle.
        (TasarimPlani? p2, _) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta,
            [Ayni(id), Ayni(ad), Ayni(telefon), new(durum, durum.Deger with { Tip = "bigint" }), Ayni(eskiKod)]);
        Assert.Equal(
        [
            "ALTER TABLE [dbo].[Musteri] DROP CONSTRAINT [DF_Musteri_Durum];",
            "ALTER TABLE [dbo].[Musteri] ALTER COLUMN [Durum] bigint NULL;",
            "ALTER TABLE [dbo].[Musteri] ADD CONSTRAINT [DF_Musteri_Durum] DEFAULT (1) FOR [Durum];",
        ], p2!.Ifadeler);
        Assert.Equal(TasarimRiski.Riskli, p2.Adimlar[0].Risk); // int → bigint taban tipi farklı: dönüşüm veriye bağlı sayılır

        // Varsayılan kaldırıldı / yeni varsayılan eklendi (dış parantez farkı değişiklik SAYILMAZ).
        (TasarimPlani? p3, _) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta,
            [Ayni(id), new(ad, ad.Deger with { Varsayilan = "N'-'" }), Ayni(telefon),
             new(durum, durum.Deger with { Varsayilan = "((1))" }), new(eskiKod, eskiKod.Deger with { Varsayilan = "" })]);
        Assert.Equal(
        [
            "ALTER TABLE [dbo].[Musteri] ADD CONSTRAINT [DF_Musteri_Ad] DEFAULT (N'-') FOR [Ad];",
            "ALTER TABLE [dbo].[Musteri] DROP CONSTRAINT [DF__Musteri__EskiK__1A2B];",
        ], p3!.Ifadeler);
        Assert.Equal("EskiKod: varsayılan kaldırılır", p3.Adimlar[1].Aciklama);
    }

    [Fact]
    public void Pk_degisimi_eski_dusurulur_sira_korunarak_yeniden_kurulur()
    {
        var (meta, id, ad, telefon, durum, eskiKod) = Musteri();
        meta = meta with { PkNonclustered = true };

        // Ad da PK'ya eklendi: eski PK düşer, (Id, Ad) kurulur — var olan anahtar sırası önde, kümelenme korunur.
        (TasarimPlani? plan, string? hata) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta,
            [new(ad, ad.Deger with { PkMi = true }), Ayni(id), Ayni(telefon), Ayni(durum), Ayni(eskiKod)]);
        Assert.Null(hata);
        Assert.Equal(
        [
            "ALTER TABLE [dbo].[Musteri] DROP CONSTRAINT [PK_Musteri];",
            "ALTER TABLE [dbo].[Musteri] ADD CONSTRAINT [PK_Musteri] PRIMARY KEY NONCLUSTERED ([Id], [Ad]);",
        ], plan!.Ifadeler);
        Assert.All(plan.Adimlar, a => Assert.Equal(TasarimRiski.Riskli, a.Risk));

        // PK kolonunun TİPİ değişiyor: PK bağlıyken tip değişmez → düşür, değiştir, kur.
        (TasarimPlani? p2, _) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta with { PkNonclustered = false },
            [new(id, id.Deger with { Tip = "bigint" }), Ayni(ad), Ayni(telefon), Ayni(durum), Ayni(eskiKod)]);
        Assert.Equal(
        [
            "ALTER TABLE [dbo].[Musteri] DROP CONSTRAINT [PK_Musteri];",
            "ALTER TABLE [dbo].[Musteri] ALTER COLUMN [Id] bigint NOT NULL;",
            "ALTER TABLE [dbo].[Musteri] ADD CONSTRAINT [PK_Musteri] PRIMARY KEY ([Id]);",
        ], p2!.Ifadeler);

        // PK'sız tabloya yeni IDENTITY + PK kolonu: önce kolon eklenir, sonra PK_tablo kurulur.
        TasarimAsilKolon kod = Asil("Kod", "varchar(10)");
        (TasarimPlani? p3, string? h3) = TabloTasarimi.Planla(Mssql, "dbo", "Log", new TasarimMetasi([kod], null, false, 50),
            [Ayni(kod), new(null, new TasarimKolonu("Id", "int", false, true, true, null))]);
        Assert.Null(h3);
        Assert.Equal(
        [
            "ALTER TABLE [dbo].[Log] ADD [Id] int IDENTITY(1,1) NOT NULL;",
            "ALTER TABLE [dbo].[Log] ADD CONSTRAINT [PK_Log] PRIMARY KEY ([Id]);",
        ], p3!.Ifadeler);
        Assert.Equal(TasarimRiski.Yok, p3.Adimlar[0].Risk); // identity dolu tabloda da eklenir

        // PK kolonu SİLİNİYOR ve başka PK kalmıyor: PK kaldırılır, kolon en sonda silinir.
        (TasarimPlani? p4, _) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta with { PkNonclustered = false },
            [new(id, id.Deger, Silinecek: true), Ayni(ad), Ayni(telefon), Ayni(durum), Ayni(eskiKod)]);
        Assert.Equal(
        [
            "ALTER TABLE [dbo].[Musteri] DROP CONSTRAINT [PK_Musteri];",
            "ALTER TABLE [dbo].[Musteri] DROP COLUMN [Id];",
        ], p4!.Ifadeler);
        Assert.Equal("Birincil anahtar kaldırılır", p4.Adimlar[0].Aciklama);
    }

    [Fact]
    public void Yeni_not_null_kolon_dolu_tabloda_riskli_bos_tabloda_degil()
    {
        TasarimAsilKolon id = Asil("Id", "int", pk: 1);
        var yeni = new TasarimSatiri(null, new TasarimKolonu("Kod", "int", false, false, false, null));

        (TasarimPlani? dolu, _) = TabloTasarimi.Planla(Mssql, "dbo", "T", new TasarimMetasi([id], "PK_T", false, 10), [Ayni(id), yeni]);
        Assert.Equal(TasarimRiski.Riskli, dolu!.Adimlar[0].Risk);
        Assert.Contains("tablo doluysa hata verir", dolu.Adimlar[0].Aciklama);

        (TasarimPlani? bos, _) = TabloTasarimi.Planla(Mssql, "dbo", "T", new TasarimMetasi([id], "PK_T", false, 0), [Ayni(id), yeni]);
        Assert.Equal(TasarimRiski.Yok, bos!.Adimlar[0].Risk);

        // Varsayılanı olan NOT NULL kolon dolu tabloda da güvenli (sunucu varsayılanla doldurur).
        (TasarimPlani? vars, _) = TabloTasarimi.Planla(Mssql, "dbo", "T", new TasarimMetasi([id], "PK_T", false, 10),
            [Ayni(id), new(null, new TasarimKolonu("Kod", "int", false, false, false, "0"))]);
        Assert.Equal(TasarimRiski.Yok, vars!.Adimlar[0].Risk);
        Assert.Equal(["ALTER TABLE [dbo].[T] ADD [Kod] int NOT NULL DEFAULT (0);"], vars.Ifadeler);
    }

    [Theory]
    [InlineData("", "int", false, false, "Kolon adı boş")]
    [InlineData("Kod", "", false, false, "tipi boş")]
    [InlineData("Id", "int", false, false, "tekrar ediyor")]         // var olan Id ile çakışır (harf duyarsız)
    [InlineData("Kod", "int", true, true, "NULL olamaz")]            // PK + NULL
    public void Yeni_kolon_dogrulama_hatalari(string ad, string tip, bool nul, bool pk, string beklenen)
    {
        TasarimAsilKolon id = Asil("ID", "int", pk: 1);
        (TasarimPlani? plan, string? hata) = TabloTasarimi.Planla(Mssql, "dbo", "T", new TasarimMetasi([id], "PK_T", false, 0),
            [Ayni(id), new(null, new TasarimKolonu(ad, tip, nul, pk, false, null))]);
        Assert.Null(plan);
        Assert.Contains(beklenen, hata);
    }

    [Fact]
    public void Diger_dogrulama_hatalari()
    {
        var (meta, id, ad, telefon, durum, eskiKod) = Musteri();
        string? Hata(params TasarimSatiri[] satirlar) => TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta, satirlar).Hata;

        // Hepsi silinirse tablo kolonsuz kalır.
        Assert.Contains("en az bir kolon", Hata(new(id, id.Deger, true), new(ad, ad.Deger, true)));
        // Var olan kolonda IDENTITY değiştirilemez.
        Assert.Contains("IDENTITY açılıp kapatılamaz", Hata(new TasarimSatiri(id, id.Deger with { IdentityMi = false }), Ayni(ad)));
        // İkinci IDENTITY.
        Assert.Contains("yalnız bir", Hata(Ayni(id), new(null, new TasarimKolonu("Sira", "int", false, false, true, null))));
        // Silinen kolonun adı aynı planda başka kolona verilemez (silme en sonda koşar).
        Assert.Contains("silinen ya da yeniden adlandırılan", Hata(Ayni(id), new(ad, ad.Deger with { Ad = "EskiKod" }), new(eskiKod, eskiKod.Deger, true)));
        // Yeniden adlandırılanın eski adı yeni kolona verilemez.
        Assert.Contains("silinen ya da yeniden adlandırılan", Hata(Ayni(id), new(ad, ad.Deger with { Ad = "AdSoyad" }),
            new(null, new TasarimKolonu("Ad", "int", true, false, false, null))));
        // Yalnız harf büyüklüğü değişen yeniden adlandırma serbest (kendi eski adıyla çakışma sayılmaz).
        Assert.Null(Hata(Ayni(id), new(ad, ad.Deger with { Ad = "AD" })));
        // Hesaplanmış / rowversion kolon değiştirilemez, silinebilir.
        TasarimAsilKolon hesap = Asil("Toplam", "int", nul: true, saltOkunur: true);
        Assert.Contains("yalnız silinebilir", Hata(Ayni(id), new(hesap, hesap.Deger with { Tip = "bigint" })));
        Assert.Null(Hata(Ayni(id), new(hesap, hesap.Deger, true)));
    }

    [Theory]
    [InlineData("nvarchar(20)", "nvarchar(30)", "Genisleme")]
    [InlineData("nvarchar(20)", "nvarchar(max)", "Genisleme")]
    [InlineData("nvarchar(100)", "nvarchar(50)", "Daralma")]
    [InlineData("varchar(max)", "varchar(100)", "Daralma")]
    [InlineData("decimal(18,2)", "decimal(20,2)", "Genisleme")]
    [InlineData("decimal(18,2)", "decimal(18,4)", "Daralma")]     // tam basamak 16 → 14
    [InlineData("decimal(18,4)", "decimal(18,2)", "Daralma")]     // ölçek küçüldü
    [InlineData("int", "bigint", "FarkliTip")]
    [InlineData("nvarchar(20)", "int", "FarkliTip")]
    [InlineData("datetime2(7)", "datetime2", "FarkliTip")]        // ölçü karşılaştırılamaz → temkinli
    [InlineData("NVARCHAR( 20 )", "nvarchar(20)", "Ayni")]
    public void Tip_karsilastirma(string eski, string yeni, string beklenen)
        => Assert.Equal(beklenen, TabloTasarimi.TipKarsilastir(eski, yeni).ToString());

    [Theory]
    [InlineData("((1))", "1")]
    [InlineData("(getdate())", "getdate()")]
    [InlineData("(N'x')", "N'x'")]
    [InlineData("(a)+(b)", "(a)+(b)")]          // dış çift tek parça değil — dokunulmaz
    [InlineData("(')')", "')'")]                // tırnak içindeki parantez sayılmaz
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Varsayilan_sadelestirme(string? ifade, string? beklenen)
        => Assert.Equal(beklenen, TabloTasarimi.VarsayilanSade(ifade));

    [Fact]
    public void Script_bicimi_onizleme_ve_islem_sarmali()
    {
        var (meta, id, ad, telefon, durum, eskiKod) = Musteri();
        (TasarimPlani? plan, _) = TabloTasarimi.Planla(Mssql, "dbo", "Musteri", meta,
            [Ayni(id), new(ad, ad.Deger with { Ad = "AdSoyad" }), Ayni(telefon), Ayni(durum), new(eskiKod, eskiKod.Deger, true)]);

        string onizleme = TabloTasarimi.ScriptUret(plan!, "dbo.Musteri", Mssql, islemSarmali: false);
        string[] s = onizleme.Split(Environment.NewLine);
        Assert.Equal("-- 🛠 Tablo tasarımı · dbo.Musteri · 2 değişiklik (1 yıkıcı)", s[0]);
        Assert.Equal("-- 1) Ad → AdSoyad (yeniden adlandırma — veri korunur)", s[1]);
        Assert.Equal("EXEC sp_rename N'[dbo].[Musteri].[Ad]', N'AdSoyad', 'COLUMN';", s[2]);
        Assert.StartsWith("-- 2) ⚠ YIKICI", s[3]);
        Assert.DoesNotContain("BEGIN TRAN", onizleme);

        string sarmali = TabloTasarimi.ScriptUret(plan!, "dbo.Musteri", Mssql, islemSarmali: true);
        Assert.Contains("SET XACT_ABORT ON;", sarmali);
        Assert.Contains("BEGIN TRAN;", sarmali);
        Assert.EndsWith("COMMIT;", sarmali);
    }

    [Fact]
    public void Postgres_kaliplari()
    {
        TasarimAsilKolon id = Asil("id", "int4", pk: 1);
        TasarimAsilKolon ad = Asil("ad", "varchar(50)", nul: true, vars: "'x'");
        (TasarimPlani? plan, string? hata) = TabloTasarimi.Planla(Postgres, "public", "musteri", new TasarimMetasi([id, ad], "musteri_pkey", false, 5),
        [
            Ayni(id),
            new(ad, ad.Deger with { Ad = "ad_soyad", Tip = "varchar(80)", Varsayilan = "'y'" }),
            new(null, new TasarimKolonu("sehir", "varchar(50)", true, false, false, null)),
        ]);
        Assert.Null(hata);
        Assert.Equal(
        [
            "ALTER TABLE \"public\".\"musteri\" RENAME COLUMN \"ad\" TO \"ad_soyad\";",
            "ALTER TABLE \"public\".\"musteri\" ALTER COLUMN \"ad_soyad\" DROP DEFAULT;",
            "ALTER TABLE \"public\".\"musteri\" ALTER COLUMN \"ad_soyad\" TYPE varchar(80);\nALTER TABLE \"public\".\"musteri\" ALTER COLUMN \"ad_soyad\" DROP NOT NULL;",
            "ALTER TABLE \"public\".\"musteri\" ALTER COLUMN \"ad_soyad\" SET DEFAULT 'y';",
            "ALTER TABLE \"public\".\"musteri\" ADD COLUMN \"sehir\" varchar(50) NULL;",
        ], plan!.Ifadeler);
        Assert.StartsWith("-- 🛠", TabloTasarimi.ScriptUret(plan, "public.musteri", Postgres, islemSarmali: true));
        Assert.Contains("\nBEGIN;", TabloTasarimi.ScriptUret(plan, "public.musteri", Postgres, islemSarmali: true).Replace("\r\n", "\n"));
    }

    // ---- Canlı LocalDB ----

    private static ConnectionProfile Profil() => new()
    {
        Ad = "localdb", Sunucu = @"(localdb)\MSSQLLocalDB",
        Kimlik = KimlikTuru.Windows, BaglantiTimeoutSn = 60,
    };

    private static Task<QueryResult> Kos(string sql)
        => new SqlExecutor(Koruyucu).ExecuteAsync(Profil(), sql,
            new ExecuteOptions { VeritabaniOverride = "tempdb" }, CancellationToken.None);

    private static async Task<TasarimMetasi> MetaOkuAsync(string tablo)
    {
        string sql = Mssql.TasarimMetaSorgusu(new SemaNesnesi("tempdb", "dbo", tablo, SemaNesneTuru.Tablo, [], []))!;
        QueryResult sonuc = await Kos(sql);
        Assert.True(sonuc.Basarili, sonuc.Hata?.Mesaj);
        return TabloTasarimi.MetaCoz(sonuc.ResultSetler[0], Mssql);
    }

    [Fact]
    public async Task Canli_ust_veri_okunur_plan_tek_islemde_uygulanir_veri_korunur()
    {
        QueryResult hazir = await Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstTasarim') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTasarim;
            CREATE TABLE tempdb.dbo.SqlstTasarim (
                Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SqlstTasarim PRIMARY KEY,
                Ad nvarchar(100) NOT NULL,
                Telefon nvarchar(20) NULL,
                Durum int NULL CONSTRAINT DF_SqlstTasarim_Durum DEFAULT ((1)),
                EskiKod varchar(10) NULL DEFAULT ('x'),
                Kayit datetime2(3) NOT NULL DEFAULT (sysdatetime()),
                Toplam AS (Durum * 2));
            INSERT INTO tempdb.dbo.SqlstTasarim (Ad, Telefon, Durum) VALUES (N'Ali', N'555', 1), (N'Ayşe', NULL, 2);
            """);
        Assert.True(hazir.Basarili, hazir.Hata?.Mesaj);
        try
        {
            // 1) Üst veri: tipler, PK, identity, varsayılan (sade) + kısıt adı, hesaplanmış kolon, satır sayısı.
            TasarimMetasi meta = await MetaOkuAsync("SqlstTasarim");
            Assert.Equal(["Id", "Ad", "Telefon", "Durum", "EskiKod", "Kayit", "Toplam"], meta.Kolonlar.Select(k => k.Deger.Ad));
            Assert.Equal("PK_SqlstTasarim", meta.PkKisitAdi);
            Assert.False(meta.PkNonclustered);
            Assert.Equal(2, meta.SatirSayisi);
            TasarimAsilKolon K(string ad) => meta.Kolonlar.Single(k => k.Deger.Ad == ad);
            Assert.Equal(new TasarimKolonu("Id", "int", false, true, true, null), K("Id").Deger);
            Assert.Equal(1, K("Id").PkSirasi);
            Assert.Equal("nvarchar(100)", K("Ad").Deger.Tip);
            Assert.Equal("1", K("Durum").Deger.Varsayilan);
            Assert.Equal("DF_SqlstTasarim_Durum", K("Durum").VarsayilanKisitAdi);
            Assert.Equal("'x'", K("EskiKod").Deger.Varsayilan);
            Assert.NotNull(K("EskiKod").VarsayilanKisitAdi);          // sistem adlı kısıt
            Assert.Equal("datetime2(3)", K("Kayit").Deger.Tip);
            Assert.Equal("sysdatetime()", K("Kayit").Deger.Varsayilan);
            Assert.True(K("Toplam").SaltOkunur);

            // 2) Plan: yeniden adlandır + genişlet + NOT NULL (veri dolu) + varsayılan değiştir + yeni kolon + sil + PK'ya Ad ekle.
            // (Toplam hesaplanmış kolonu Durum'a bağlı → Durum'un tipi değişmiyor, yalnız NULL'u; önce Toplam silinmeli —
            //  SQL Server bağımlı hesaplanmış kolon varken ALTER COLUMN'a izin vermez. Plan silmeyi SONA koyduğundan
            //  bu senaryo iki adımda uygulanır: önce Toplam silinir.)
            (TasarimPlani? once, string? h0) = TabloTasarimi.Planla(Mssql, "dbo", "SqlstTasarim", meta,
                [.. meta.Kolonlar.Select(k => new TasarimSatiri(k, k.Deger, Silinecek: k.Deger.Ad == "Toplam"))]);
            Assert.Null(h0);
            var yurutucu = new DdlYurutucu(new LehceSaglayici(Koruyucu));
            DdlSonucu s0 = await yurutucu.TekIslemdeUygulaAsync(Profil(), "tempdb", once!.Ifadeler, CancellationToken.None);
            Assert.True(s0.Basarili, s0.Hata);

            meta = await MetaOkuAsync("SqlstTasarim");
            (TasarimPlani? plan, string? hata) = TabloTasarimi.Planla(Mssql, "dbo", "SqlstTasarim", meta,
            [
                .. meta.Kolonlar.Select(k => k.Deger.Ad switch
                {
                    "Ad" => new TasarimSatiri(k, k.Deger with { Ad = "AdSoyad", PkMi = true }),
                    "Telefon" => new TasarimSatiri(k, k.Deger with { Tip = "nvarchar(30)" }),
                    "Durum" => new TasarimSatiri(k, k.Deger with { NullOlabilir = false, Varsayilan = "0", Tip = "bigint" }),
                    "EskiKod" => new TasarimSatiri(k, k.Deger, Silinecek: true),
                    _ => new TasarimSatiri(k, k.Deger),
                }),
                new TasarimSatiri(null, new TasarimKolonu("Sehir", "nvarchar(50)", false, false, false, "N'-'")),
            ]);
            Assert.Null(hata);

            DdlSonucu sonuc = await yurutucu.TekIslemdeUygulaAsync(Profil(), "tempdb", plan!.Ifadeler, CancellationToken.None);
            Assert.True(sonuc.Basarili, $"adım {sonuc.HataliAdim}: {sonuc.Hata}\n{string.Join("\n", plan.Ifadeler)}");

            // 3) Sonuç veritabanından doğrulanır.
            TasarimMetasi yeni = await MetaOkuAsync("SqlstTasarim");
            Assert.Equal(["Id", "AdSoyad", "Telefon", "Durum", "Kayit", "Sehir"], yeni.Kolonlar.Select(k => k.Deger.Ad));
            TasarimAsilKolon Y(string ad) => yeni.Kolonlar.Single(k => k.Deger.Ad == ad);
            Assert.Equal("nvarchar(30)", Y("Telefon").Deger.Tip);
            Assert.Equal(new TasarimKolonu("Durum", "bigint", false, false, false, "0"), Y("Durum").Deger);
            Assert.Equal("DF_SqlstTasarim_Durum", Y("Durum").VarsayilanKisitAdi);
            Assert.Equal([1, 2], new[] { Y("Id").PkSirasi, Y("AdSoyad").PkSirasi });   // bileşik PK, sıra korundu
            Assert.Equal("PK_SqlstTasarim", yeni.PkKisitAdi);
            Assert.Equal("N'-'", Y("Sehir").Deger.Varsayilan);

            // Veri korundu: yeniden adlandırılan kolonda eski değerler, yeni kolonda varsayılan.
            QueryResult veri = await Kos("SELECT AdSoyad, Durum, Sehir FROM tempdb.dbo.SqlstTasarim ORDER BY Id;");
            Assert.Equal(["Ali", "Ayşe"], veri.ResultSetler[0].Satirlar.Select(r => (string)r[0]!));
            Assert.Equal([1L, 2L], veri.ResultSetler[0].Satirlar.Select(r => Convert.ToInt64(r[1])));
            Assert.All(veri.ResultSetler[0].Satirlar, r => Assert.Equal("-", r[2]));
        }
        finally
        {
            await Kos("IF OBJECT_ID('tempdb.dbo.SqlstTasarim') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTasarim;");
        }
    }

    [Fact]
    public async Task Canli_bir_adim_duserse_hicbir_degisiklik_kalmaz()
    {
        QueryResult hazir = await Kos("""
            IF OBJECT_ID('tempdb.dbo.SqlstTasarimGeri') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTasarimGeri;
            CREATE TABLE tempdb.dbo.SqlstTasarimGeri (Id int NOT NULL PRIMARY KEY, Ad nvarchar(50) NULL, Not1 nvarchar(50) NULL);
            INSERT INTO tempdb.dbo.SqlstTasarimGeri VALUES (1, N'Ali', NULL), (2, NULL, NULL);
            """);
        Assert.True(hazir.Basarili, hazir.Hata?.Mesaj);
        try
        {
            TasarimMetasi meta = await MetaOkuAsync("SqlstTasarimGeri");
            // Yeniden adlandırma (1. adım, başarılı) + Ad'ı NOT NULL yap (2. adım — NULL değer var, DÜŞER) + yeni kolon.
            (TasarimPlani? plan, _) = TabloTasarimi.Planla(Mssql, "dbo", "SqlstTasarimGeri", meta,
            [
                .. meta.Kolonlar.Select(k => k.Deger.Ad switch
                {
                    "Not1" => new TasarimSatiri(k, k.Deger with { Ad = "Aciklama" }),
                    "Ad" => new TasarimSatiri(k, k.Deger with { NullOlabilir = false }),
                    _ => new TasarimSatiri(k, k.Deger),
                }),
                new TasarimSatiri(null, new TasarimKolonu("Ek", "int", true, false, false, null)),
            ]);

            DdlSonucu sonuc = await new DdlYurutucu(new LehceSaglayici(Koruyucu))
                .TekIslemdeUygulaAsync(Profil(), "tempdb", plan!.Ifadeler, CancellationToken.None);

            Assert.False(sonuc.Basarili);
            Assert.Equal(2, sonuc.HataliAdim);
            Assert.False(string.IsNullOrWhiteSpace(sonuc.Hata));
            TasarimMetasi sonra = await MetaOkuAsync("SqlstTasarimGeri");
            Assert.Equal(["Id", "Ad", "Not1"], sonra.Kolonlar.Select(k => k.Deger.Ad)); // yeniden adlandırma da geri alındı
            Assert.True(sonra.Kolonlar.Single(k => k.Deger.Ad == "Ad").Deger.NullOlabilir);
        }
        finally
        {
            await Kos("IF OBJECT_ID('tempdb.dbo.SqlstTasarimGeri') IS NOT NULL DROP TABLE tempdb.dbo.SqlstTasarimGeri;");
        }
    }
}
