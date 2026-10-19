using SQLST.Application;

namespace SQLST.Application.Tests;

/// <summary>V15-S1 (BF-2): DML → salt-SELECT prova çifti çevirisi. Çevirici HİÇBİR ŞEY çalıştırmaz.</summary>
public class ProvaCeviriciTests
{
    [Fact]
    public void Basit_update_sayim_ve_ornek_uretir()
    {
        (ProvaPlani? plan, string? hata) = ProvaCevirici.Cevir(
            "UPDATE dbo.Musteri SET Durum = 'Pasif', GuncellemeTarihi = GETDATE()\n"
            + "WHERE Sehir = 'İzmir' AND SonSiparis < '2025-01-01'");

        Assert.Null(hata);
        Assert.Equal("UPDATE", plan!.Fiil);
        Assert.Equal("dbo.Musteri", plan.Hedef);
        Assert.Equal(["Durum", "GuncellemeTarihi"], plan.SetKolonlari);
        Assert.False(plan.WhereYok);
        Assert.Equal(
            "SELECT COUNT_BIG(*) AS [etkilenecek satır] FROM dbo.Musteri "
            + "WHERE Sehir = 'İzmir' AND SonSiparis < '2025-01-01';", plan.SayimSql);
        // m.28: örnek SELECT mevcut kolonların yanına SET ifadelerini "→ olacak" kolonu koyar
        Assert.Equal(
            "SELECT TOP (10) *, 'Pasif' AS [Durum → olacak], GETDATE() AS [GuncellemeTarihi → olacak] "
            + "FROM dbo.Musteri WHERE Sehir = 'İzmir' AND SonSiparis < '2025-01-01';", plan.OrnekSql);
    }

    [Fact]
    public void Delete_ve_wheresiz_uyarisi()
    {
        (ProvaPlani? plan, string? hata) = ProvaCevirici.Cevir("DELETE FROM Siparis");

        Assert.Null(hata);
        Assert.Equal("DELETE", plan!.Fiil);
        Assert.True(plan.WhereYok); // UI kırmızı "TÜM tablo" uyarısı buradan
        Assert.Empty(plan.SetKolonlari);
        Assert.Equal("SELECT COUNT_BIG(*) AS [etkilenecek satır] FROM Siparis;", plan.SayimSql);
    }

    [Fact]
    public void Update_from_joinli_alias_korunur_ornek_hedefe_niteli()
    {
        (ProvaPlani? plan, string? hata) = ProvaCevirici.Cevir(
            "UPDATE m SET m.Durum = 'Vip'\n"
            + "FROM dbo.Musteri m INNER JOIN dbo.Siparis s ON s.MusteriId = m.Id\n"
            + "WHERE s.Tutar > 10000");

        Assert.Null(hata);
        Assert.Equal("m", plan!.Hedef);
        // Kaynak FROM aynen (alias + JOIN bozulmadan), örnek: hedef kolonları + "→ olacak" (m.28)
        Assert.StartsWith(
            "SELECT TOP (10) m.*, 'Vip' AS [Durum → olacak] FROM dbo.Musteri m INNER JOIN", plan.OrnekSql);
        Assert.Contains("WHERE s.Tutar > 10000", plan.SayimSql);
    }

    [Fact]
    public void Toplu_dml_nota_dusulur()
    {
        (ProvaPlani? plan, _) = ProvaCevirici.Cevir("DELETE TOP (100) FROM Log WHERE Tarih < '2024-01-01'");
        Assert.NotNull(plan!.TopNotu);
        Assert.Contains("TOP (100)", plan.TopNotu);
        Assert.Contains("WHERE Tarih < '2024-01-01'", plan.SayimSql); // sayım TOP'suz — tüm eşleşenler
    }

    [Theory]
    [InlineData("SELECT 1", "yalnız UPDATE ve DELETE")]
    [InlineData("INSERT INTO T VALUES (1)", "INSERT'in provası yok")]
    [InlineData("UPDATE A SET x=1; DELETE FROM B", "TEK ifadeyle")]
    [InlineData("WITH c AS (SELECT 1 AS a) UPDATE T SET x=1 FROM T JOIN c ON c.a=T.x", "CTE")]
    [InlineData("", "sorgu yok")]
    [InlineData("UPDATE SET nerede", "Söz dizimi hatası")]
    public void Desteklenmeyenler_anlasilir_mesaj_verir(string sql, string beklenen)
    {
        (ProvaPlani? plan, string? hata) = ProvaCevirici.Cevir(sql);
        Assert.Null(plan);
        Assert.Contains(beklenen, hata, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>v23-S34 toplu prova: karışık script'te her UPDATE/DELETE bir öğe (sıra metin sırası, satır numarası,
    /// alias/JOIN korunur), CTE'li öğe "desteklenmiyor" notuyla LİSTEDE kalır, SELECT/INSERT atlanır ve sayılır.</summary>
    [Fact]
    public void Cevir_hepsi_karisik_scriptte_ogeleri_sirayla_verir_desteklenmeyen_notla_kalir()
    {
        const string sql = """
            -- ay sonu
            UPDATE dbo.Siparis SET Durum = N'Kapandi' WHERE Yil = 2025;
            SELECT COUNT(*) FROM dbo.Siparis;
            UPDATE m SET m.Puan = m.Puan + 10 FROM dbo.Musteri m JOIN dbo.Siparis s ON s.MusteriId = m.Id WHERE s.Yil = 2025;
            UPDATE dbo.Kampanya SET Aktif = 0;
            WITH c AS (SELECT 1 AS a) UPDATE T SET x = 1 FROM T JOIN c ON c.a = T.x;
            INSERT INTO dbo.Log VALUES (1);
            DELETE FROM dbo.GeciciRapor WHERE OlusturmaZamani < '2026-01-01';
            """;

        (IReadOnlyList<ProvaOgesi> ogeler, int atlanan, string? hata) = ProvaCevirici.CevirHepsi(sql);

        Assert.Null(hata);
        Assert.Equal(2, atlanan); // SELECT + INSERT
        Assert.Equal([1, 2, 3, 4, 5], ogeler.Select(o => o.Sira));
        Assert.Equal(["UPDATE", "UPDATE", "UPDATE", null, "DELETE"], ogeler.Select(o => o.Plan?.Fiil));
        Assert.Equal([2, 4, 5, 6, 8], ogeler.Select(o => o.Satir));
        Assert.Equal("m", ogeler[1].Plan!.Hedef);
        Assert.Contains("m.*", ogeler[1].Plan!.OrnekSql); // JOIN'li UPDATE: örnek hedefe niteli
        Assert.True(ogeler[2].Plan!.WhereYok);
        Assert.Contains("CTE", ogeler[3].Hata);
        Assert.StartsWith("DELETE FROM dbo.GeciciRapor", ogeler[4].IfadeMetni);

        string script = ProvaCevirici.ScriptUret(ogeler, "Ay sonu", new DateTime(2026, 10, 19, 14, 2, 0));
        Assert.StartsWith("-- 🔍 PROVA script'i — \"Ay sonu\" sekmesinden (2026-10-19 14:02).", script);
        Assert.Contains("-- 1/5 · UPDATE dbo.Siparis — SET Durum", script);
        Assert.Contains("-- 3/5 · UPDATE dbo.Kampanya — SET Aktif   ⚠ WHERE YOK: tüm tablo", script);
        Assert.Contains("-- 4/5 · (satır 6) desteklenmiyor: CTE", script);
        Assert.Contains("-- 5/5 · DELETE dbo.GeciciRapor", script);
        Assert.Equal(8, script.Split('\n').Count(l => l.StartsWith("SELECT"))); // 4 plan × (sayım + örnek)
        Assert.DoesNotContain("UPDATE dbo.", script.Replace("-- ", "")[..0] + string.Join("\n", script.Split('\n').Where(l => !l.StartsWith("--")))); // yalnız SELECT
    }

    [Fact]
    public void Cevir_hepsi_bos_ve_hatali_metinde_hata_doner()
    {
        Assert.Contains("sorgu yok", ProvaCevirici.CevirHepsi("  ").Hata);
        Assert.Contains("Söz dizimi", ProvaCevirici.CevirHepsi("UPDATE SET nerede").Hata);
        (IReadOnlyList<ProvaOgesi> yalnizSelect, int atlanan, string? hata) = ProvaCevirici.CevirHepsi("SELECT 1; SELECT 2");
        Assert.Null(hata);
        Assert.Empty(yalnizSelect);
        Assert.Equal(2, atlanan);
    }
}
