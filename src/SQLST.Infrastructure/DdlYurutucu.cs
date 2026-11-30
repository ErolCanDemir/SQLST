using System.Data.Common;
using System.Diagnostics;
using SQLST.Contracts;

namespace SQLST.Infrastructure;

/// <summary>
/// Tek işlemde DDL uygulamasının sonucu. <paramref name="HataliAdim"/> 1'den başlar (0 = adım düzeyi hata yok —
/// bağlantı açılamadı vb.).
/// </summary>
public sealed record DdlSonucu(bool Basarili, int HataliAdim, string? Hata, TimeSpan Sure);

/// <summary>
/// 🛠 Tablo Tasarımı (v23-S36) yürütücüsü: ifadeleri TEK bağlantıda, TEK işlemde, sırayla koşar; biri düşerse hepsi
/// geri alınır ve hangi adımın düştüğü döner. İfade başına ayrı komut — toplu batch derlemesi yok (sp_rename'den
/// sonra yeni adı kullanan ALTER'lar güvenle çalışır). Ya-hep-ya-hiç sözü yalnız DDL'i işlemsel motorlarda geçerlidir
/// (SQL Server, PostgreSQL); MySQL/Oracle DDL'de örtük COMMIT yapar — arayüz bu ekranı o motorlarda açmaz.
/// Sanal: UI testi sahteler.
/// </summary>
public class DdlYurutucu(ILehceSaglayici lehceler)
{
    public virtual async Task<DdlSonucu> TekIslemdeUygulaAsync(
        ConnectionProfile profil, string? veritabani, IReadOnlyList<string> ifadeler, CancellationToken ct)
    {
        var sure = Stopwatch.StartNew();
        ILehce lehce = lehceler.Getir(profil.Motor);
        try
        {
            await using DbConnection baglanti = lehce.BaglantiOlustur(profil, veritabani, havuz: true);
            await baglanti.OpenAsync(ct);
            await using DbTransaction islem = await baglanti.BeginTransactionAsync(ct);
            int adim = 0;
            try
            {
                foreach (string sql in ifadeler)
                {
                    adim++;
                    await using DbCommand komut = baglanti.CreateCommand();
                    komut.Transaction = islem;
                    komut.CommandText = sql;
                    komut.CommandTimeout = profil.KomutTimeoutSn; // profil timeout'u (0 = sınırsız) — büyük tabloda ALTER uzun sürer
                    await komut.ExecuteNonQueryAsync(ct);
                }
                await islem.CommitAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is DbException or OperationCanceledException)
            {
                try { await islem.RollbackAsync(CancellationToken.None); } catch (Exception) { }
                return new DdlSonucu(false, adim,
                    ex is OperationCanceledException ? "İşlem iptal edildi." : ex.Message, sure.Elapsed);
            }
            return new DdlSonucu(true, 0, null, sure.Elapsed);
        }
        catch (DbException ex)
        {
            return new DdlSonucu(false, 0, ex.Message, sure.Elapsed);
        }
    }
}
