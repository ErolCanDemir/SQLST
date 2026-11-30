using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SQLST.Contracts;

namespace SQLST.Application;

/// <summary>Tasarım ızgarasındaki bir kolonun değerleri (var olan kolonun veritabanındaki hali ya da kullanıcının girdiği).</summary>
public sealed record TasarimKolonu(
    string Ad, string Tip, bool NullOlabilir, bool PkMi, bool IdentityMi, string? Varsayilan);

/// <summary>
/// Var olan kolonun veritabanındaki hali + plan için gereken üst bilgi. <paramref name="SaltOkunur"/>: hesaplanmış /
/// rowversion (yalnız silinebilir). <paramref name="VarsayilanKisitAdi"/>: SQL Server'da varsayılan AYRI bir kısıttır,
/// düşürmek için adı gerekir. <paramref name="PkSirasi"/>: PK anahtar sırası (0 = PK değil) — PK yeniden kurulurken korunur.
/// </summary>
public sealed record TasarimAsilKolon(TasarimKolonu Deger, bool SaltOkunur, string? VarsayilanKisitAdi, int PkSirasi);

/// <summary>Tasarlanan tablonun üst verisi: kolonlar (tablo sırasıyla) + PK kısıtı + yaklaşık satır sayısı (uyarılar için).</summary>
public sealed record TasarimMetasi(
    IReadOnlyList<TasarimAsilKolon> Kolonlar, string? PkKisitAdi, bool PkNonclustered, long? SatirSayisi);

/// <summary>Izgara satırı: <paramref name="Asil"/> null = yeni kolon; <paramref name="Silinecek"/> = var olan kolon kaldırılacak.</summary>
public sealed record TasarimSatiri(TasarimAsilKolon? Asil, TasarimKolonu Guncel, bool Silinecek = false);

public enum TasarimRiski
{
    Yok,

    /// <summary>Veriye bağlı düşebilir (NULL → NOT NULL, daraltma, tip dönüşümü, dolu tabloya varsayılansız NOT NULL, PK yeniden kurma).</summary>
    Riskli,

    /// <summary>Veri kaybı: kolon silme.</summary>
    Yikici,
}

/// <summary>Planın bir adımı: insan-okur açıklama + sırayla koşacak ifade(ler) + risk.</summary>
public sealed record TasarimAdimi(string Aciklama, IReadOnlyList<string> Ifadeler, TasarimRiski Risk);

public sealed record TasarimPlani(IReadOnlyList<TasarimAdimi> Adimlar)
{
    /// <summary>Tek işlemde sırayla koşacak ifadeler.</summary>
    public IReadOnlyList<string> Ifadeler => [.. Adimlar.SelectMany(a => a.Ifadeler)];

    public int YikiciSayisi => Adimlar.Count(a => a.Risk == TasarimRiski.Yikici);

    public int RiskliSayisi => Adimlar.Count(a => a.Risk == TasarimRiski.Riskli);
}

/// <summary>
/// 🛠 Tablo Tasarımı çekirdeği (v23-S36 — kullanıcı 30 Kas 2026: "bir tabloyu design ile açıp kolon ekleme, kaldırma ya da
/// tipini değiştirme… design ile tablo oluşturma/düzenleme gibi bir ekran"). SAF: ızgaradaki satırlardan (asıl ↔ güncel)
/// sıralı ALTER planı üretir; HİÇBİR ŞEY çalıştırmaz.
///
/// <b>Sıra</b> (yıkıcılar en sonda ve göz önünde): yeniden adlandır → (gerekirse) PK düşür → kolon başına değişiklik
/// (varsayılan kısıtı düşür → tip/NULL → varsayılan ekle) → yeni kolonlar → PK kur → kolon sil.
/// <b>Yeniden adlandırma satır kimliğini korur</b> (sp_rename / RENAME COLUMN) — "sil + ekle" DEĞİL, veri kaybolmaz.
/// <b>Kolon sırası değişmez</b>: yeni kolon sona eklenir (araya sokmak tabloyu baştan kurmayı gerektirir — yapılmaz).
///
/// Motor: S1'de arayüz yalnız SQL Server'da açılır (üst veri sorgusu yalnız orada — <see cref="ILehce.TasarimMetaSorgusu"/>);
/// ifade kalıpları dört motoru bilir ki diğerleri canlı doğrulanınca açılabilsin (MySQL/Oracle/PostgreSQL metin testli,
/// CANLI DOĞRULANMADI).
/// </summary>
public static partial class TabloTasarimi
{
    /// <summary>
    /// Izgaradan plan üretir. Hata = girdiler tutarsız (boş ad, yinelenen ad, NULL izinli PK, serbest kalmamış ad…);
    /// boş plan = değişiklik yok.
    /// </summary>
    public static (TasarimPlani? Plan, string? Hata) Planla(
        ILehce lehce, string? sema, string tablo, TasarimMetasi meta, IReadOnlyList<TasarimSatiri> satirlar)
    {
        if (Dogrula(satirlar) is { } hata)
            return (null, hata);

        string tam = string.IsNullOrWhiteSpace(sema) ? lehce.TirnaklaTanimlayici(tablo) : lehce.TamAdYaz(sema, tablo);
        string son = lehce.IfadeSonu;
        string Q(string ad) => lehce.TirnaklaTanimlayici(ad);
        var adimlar = new List<TasarimAdimi>();

        List<TasarimSatiri> kalan = [.. satirlar.Where(s => !s.Silinecek)];
        List<TasarimSatiri> mevcutKalan = [.. kalan.Where(s => s.Asil is not null)];

        // 1) Yeniden adlandırma — önce: sonraki tüm ifadeler YENİ adı kullanır.
        foreach (TasarimSatiri s in mevcutKalan)
        {
            string eski = s.Asil!.Deger.Ad, yeni = s.Guncel.Ad.Trim();
            if (!string.Equals(eski, yeni, StringComparison.Ordinal))
                adimlar.Add(new($"{eski} → {yeni} (yeniden adlandırma — veri korunur)",
                    [YenidenAdlandirSql(lehce, tam, eski, yeni)], TasarimRiski.Yok));
        }

        // PK: küme değiştiyse ya da bir PK kolonunun tipi/NULL'u değişiyorsa (PK bağlıyken tip değiştirilemez) yeniden kurulur.
        List<TasarimSatiri> eskiPk = [.. satirlar.Where(s => s.Asil is { PkSirasi: > 0 }).OrderBy(s => s.Asil!.PkSirasi)];
        List<TasarimSatiri> yeniPk =
        [
            .. eskiPk.Where(s => !s.Silinecek && s.Guncel.PkMi), // var olan anahtar sırası korunur
            .. kalan.Where(s => s.Guncel.PkMi && s.Asil is not { PkSirasi: > 0 }),
        ];
        bool pkKumesiDegisti = eskiPk.Count != yeniPk.Count
            || eskiPk.Zip(yeniPk).Any(c => !ReferenceEquals(c.First, c.Second));
        bool pkKolonuDegisiyor = yeniPk.Any(s => s.Asil is { } a
            && (!TipEsit(a.Deger.Tip, s.Guncel.Tip) || a.Deger.NullOlabilir != s.Guncel.NullOlabilir));
        bool pkYenidenKur = pkKumesiDegisti || pkKolonuDegisiyor;

        if (pkYenidenKur && eskiPk.Count > 0)
        {
            adimlar.Add(new(
                yeniPk.Count > 0 ? "Birincil anahtar düşürülür (aşağıda yeniden kurulacak)" : "Birincil anahtar kaldırılır",
                [PkDusurSql(lehce, tam, meta.PkKisitAdi)],
                TasarimRiski.Riskli));
        }

        // 2) Var olan kolonlarda tip / NULL / varsayılan.
        foreach (TasarimSatiri s in mevcutKalan)
        {
            TasarimKolonu a = s.Asil!.Deger, g = s.Guncel;
            string ad = g.Ad.Trim();
            bool tipDegisti = !TipEsit(a.Tip, g.Tip);
            bool nullDegisti = a.NullOlabilir != g.NullOlabilir;
            string? eskiVars = VarsayilanSade(a.Varsayilan), yeniVars = VarsayilanSade(g.Varsayilan);
            bool varsDegisti = !string.Equals(eskiVars, yeniVars, StringComparison.Ordinal);
            if (!tipDegisti && !nullDegisti && !varsDegisti)
                continue;

            // SQL Server'da varsayılan AYRI kısıttır ve bağlıyken kolon tipi değiştirilemez → tip değişiyorsa da düşürülüp yeniden eklenir.
            bool kisitYenile = varsDegisti || (tipDegisti && lehce.MotorId == "mssql");
            var ifadeler = new List<string>();
            var parcalar = new List<string>();
            TasarimRiski risk = TasarimRiski.Yok;

            if (eskiVars is not null && kisitYenile)
                ifadeler.Add(VarsayilanDusurSql(lehce, tam, ad, s.Asil.VarsayilanKisitAdi));
            if (tipDegisti || nullDegisti)
            {
                ifadeler.Add(KolonDegistirSql(lehce, tam, ad, g.Tip.Trim(), g.NullOlabilir));
                if (tipDegisti)
                {
                    parcalar.Add($"{a.Tip} → {g.Tip.Trim()}");
                    switch (TipKarsilastir(a.Tip, g.Tip))
                    {
                        case TipDegisimi.Daralma:
                            parcalar.Add("⚠ daraltma: sığmayan değer varsa hata verir");
                            risk = TasarimRiski.Riskli;
                            break;
                        case TipDegisimi.FarkliTip:
                            parcalar.Add("⚠ tip dönüşümü: dönüştürülemeyen değer varsa hata verir");
                            risk = TasarimRiski.Riskli;
                            break;
                    }
                }
                if (nullDegisti)
                {
                    if (g.NullOlabilir)
                    {
                        parcalar.Add("NOT NULL → NULL");
                    }
                    else
                    {
                        parcalar.Add("NULL → NOT NULL (⚠ kolonda NULL değer varsa hata verir — önce doldurun)");
                        risk = TasarimRiski.Riskli;
                    }
                }
            }
            if (yeniVars is not null && kisitYenile)
                ifadeler.Add(VarsayilanEkleSql(lehce, tam, tablo, ad, yeniVars));
            if (varsDegisti)
                parcalar.Add(yeniVars is null ? "varsayılan kaldırılır" : eskiVars is null ? $"varsayılan: {yeniVars}" : $"varsayılan {eskiVars} → {yeniVars}");

            adimlar.Add(new($"{ad}: {string.Join(" · ", parcalar)}", ifadeler, risk));
        }

        // 3) Yeni kolonlar (sona eklenir).
        foreach (TasarimSatiri s in kalan.Where(s => s.Asil is null))
        {
            TasarimKolonu g = s.Guncel;
            string? vars = VarsayilanSade(g.Varsayilan);
            bool doluTabloRiski = !g.NullOlabilir && vars is null && !g.IdentityMi && meta.SatirSayisi != 0;
            adimlar.Add(new(
                $"{g.Ad.Trim()}: yeni kolon ({g.Tip.Trim()})"
                    + (doluTabloRiski ? " — ⚠ NOT NULL ve varsayılan yok: tablo doluysa hata verir (varsayılan verin ya da NULL'a izin verin)" : ""),
                [TabloOlusturucu.KolonEkleSql(
                    new YeniKolon(g.Ad.Trim(), g.Tip.Trim(), g.NullOlabilir, PkMi: false, g.IdentityMi, vars), lehce, tam)],
                doluTabloRiski ? TasarimRiski.Riskli : TasarimRiski.Yok));
        }

        // 4) PK kur.
        if (pkYenidenKur && yeniPk.Count > 0)
        {
            string kisit = meta.PkKisitAdi ?? $"PK_{tablo}";
            adimlar.Add(new(
                $"Birincil anahtar kurulur: ({string.Join(", ", yeniPk.Select(s => s.Guncel.Ad.Trim()))})"
                    + " — ⚠ başka tablolar bu anahtara FK ile bağlıysa sunucu reddeder; büyük tabloda uzun sürebilir",
                [$"ALTER TABLE {tam} ADD CONSTRAINT {Q(kisit)} PRIMARY KEY "
                    + (meta.PkNonclustered && lehce.MotorId == "mssql" ? "NONCLUSTERED " : "")
                    + $"({string.Join(", ", yeniPk.Select(s => Q(s.Guncel.Ad.Trim())))}){son}"],
                TasarimRiski.Riskli));
        }

        // 5) Kolon silme — en sonda. Silinen satır ASIL adıyla hedeflenir (silmeden önce hücreye yazılmış olabilir).
        foreach (TasarimSatiri s in satirlar.Where(s => s.Silinecek && s.Asil is not null))
        {
            string ad = s.Asil!.Deger.Ad;
            var ifadeler = new List<string>();
            if (lehce.MotorId == "mssql" && s.Asil.VarsayilanKisitAdi is { } df)
                ifadeler.Add($"ALTER TABLE {tam} DROP CONSTRAINT {Q(df)}{son}"); // kısıt bağlıyken kolon silinemez
            ifadeler.Add($"ALTER TABLE {tam} DROP COLUMN {Q(ad)}{son}");
            adimlar.Add(new($"⚠ YIKICI — {ad} kolonu SİLİNİR; içindeki veri geri gelmez", ifadeler, TasarimRiski.Yikici));
        }

        return (new TasarimPlani(adimlar), null);
    }

    private static string? Dogrula(IReadOnlyList<TasarimSatiri> satirlar)
    {
        List<TasarimSatiri> kalan = [.. satirlar.Where(s => !s.Silinecek)];
        if (kalan.Count == 0)
            return "Tabloda en az bir kolon kalmalı.";

        var gorulen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TasarimSatiri s in kalan)
        {
            TasarimKolonu g = s.Guncel;
            if (string.IsNullOrWhiteSpace(g.Ad))
                return "Kolon adı boş olamaz.";
            if (string.IsNullOrWhiteSpace(g.Tip))
                return $"'{g.Ad.Trim()}' kolonunun tipi boş olamaz.";
            if (!gorulen.Add(g.Ad.Trim()))
                return $"Kolon adı tekrar ediyor: {g.Ad.Trim()}.";
            if (g.PkMi && g.NullOlabilir)
                return $"'{g.Ad.Trim()}' birincil anahtar (PK) olduğundan NULL olamaz.";

            if (s.Asil is { } a)
            {
                if (a.Deger.IdentityMi != g.IdentityMi)
                    return $"'{a.Deger.Ad}': var olan kolonda IDENTITY açılıp kapatılamaz.";
                if (a.SaltOkunur && (!string.Equals(a.Deger.Ad, g.Ad.Trim(), StringComparison.Ordinal)
                        || !TipEsit(a.Deger.Tip, g.Tip) || a.Deger.NullOlabilir != g.NullOlabilir || a.Deger.PkMi != g.PkMi))
                    return $"'{a.Deger.Ad}' hesaplanmış / rowversion kolon — değiştirilemez, yalnız silinebilir.";
            }
        }

        if (kalan.Count(s => s.Guncel.IdentityMi) > 1)
            return "Bir tabloda yalnız bir otomatik artan (IDENTITY) kolon olabilir.";

        // Bu işlemde SERBEST KALAN adlar (silinen ya da yeniden adlandırılan kolonların eski adları) aynı planda başka
        // kolona verilemez: silme en sonda koşar, yeniden adlandırmalar sırayla — ad o anda hâlâ doludur.
        foreach (TasarimSatiri s in kalan)
        {
            string ad = s.Guncel.Ad.Trim();
            bool yeniAd = s.Asil is null || !string.Equals(s.Asil.Deger.Ad, ad, StringComparison.OrdinalIgnoreCase);
            if (!yeniAd)
                continue;
            bool cakisma = satirlar.Any(o => !ReferenceEquals(o, s) && o.Asil is { } oa
                && string.Equals(oa.Deger.Ad, ad, StringComparison.OrdinalIgnoreCase)
                && (o.Silinecek || !string.Equals(oa.Deger.Ad, o.Guncel.Ad.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (cakisma)
                return $"'{ad}' adı bu işlemde silinen ya da yeniden adlandırılan bir kolona ait — önce o değişikliği uygulayın, sonra bu adı kullanın.";
        }

        return null;
    }

    // ── İfade kalıpları (motor farkında) ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Kolon tipi/NULL değişikliği. Şema Eşitleme de bunu kullanır (tek kalıp, iki özellik). Oracle: aynı NULL kısıtını
    /// yeniden atamak ORA-01442/01451 verir — satır sonu yorumu kullanıcıyı uyarır.
    /// </summary>
    public static string KolonDegistirSql(ILehce lehce, string tam, string kolon, string tip, bool nullOlabilir)
    {
        string kq = lehce.TirnaklaTanimlayici(kolon), son = lehce.IfadeSonu;
        string nul = nullOlabilir ? "NULL" : "NOT NULL";
        return lehce.MotorId switch
        {
            "mssql" => $"ALTER TABLE {tam} ALTER COLUMN {kq} {tip} {nul}{son}",
            "postgres" => $"ALTER TABLE {tam} ALTER COLUMN {kq} TYPE {tip}{son}\n"
                + $"ALTER TABLE {tam} ALTER COLUMN {kq} "
                + $"{(nullOlabilir ? "DROP NOT NULL" : "SET NOT NULL")}{son}",
            "mysql" => $"ALTER TABLE {tam} MODIFY {kq} {tip} {nul}{son}",
            _ => $"ALTER TABLE {tam} MODIFY ({kq} {tip} {nul}){son} "
                + "-- NULL kısıtı zaten aynıysa bu bölümü satırdan silin (ORA-01442/01451)",
        };
    }

    private static string YenidenAdlandirSql(ILehce lehce, string tam, string eski, string yeni)
        => lehce.MotorId == "mssql"
            // sp_rename: 1. argüman tırnaklı tam yol, 2. argüman HAM yeni ad (köşeli yazılırsa ad köşeliyle oluşur).
            ? $"EXEC sp_rename N'{$"{tam}.{lehce.TirnaklaTanimlayici(eski)}".Replace("'", "''")}', N'{yeni.Replace("'", "''")}', 'COLUMN';"
            : $"ALTER TABLE {tam} RENAME COLUMN {lehce.TirnaklaTanimlayici(eski)} TO {lehce.TirnaklaTanimlayici(yeni)}{lehce.IfadeSonu}";

    private static string VarsayilanDusurSql(ILehce lehce, string tam, string kolon, string? kisitAdi)
    {
        string kq = lehce.TirnaklaTanimlayici(kolon), son = lehce.IfadeSonu;
        return lehce.MotorId switch
        {
            "mssql" => $"ALTER TABLE {tam} DROP CONSTRAINT {lehce.TirnaklaTanimlayici(kisitAdi ?? $"DF_{kolon}")}{son}",
            "oracle" => $"ALTER TABLE {tam} MODIFY ({kq} DEFAULT NULL){son}",
            _ => $"ALTER TABLE {tam} ALTER COLUMN {kq} DROP DEFAULT{son}",
        };
    }

    private static string VarsayilanEkleSql(ILehce lehce, string tam, string tablo, string kolon, string ifade)
    {
        string kq = lehce.TirnaklaTanimlayici(kolon), son = lehce.IfadeSonu;
        return lehce.MotorId switch
        {
            "mssql" => $"ALTER TABLE {tam} ADD CONSTRAINT {lehce.TirnaklaTanimlayici($"DF_{tablo}_{kolon}")} DEFAULT ({ifade}) FOR {kq}{son}",
            "oracle" => $"ALTER TABLE {tam} MODIFY ({kq} DEFAULT {ifade}){son}",
            _ => $"ALTER TABLE {tam} ALTER COLUMN {kq} SET DEFAULT {ifade}{son}",
        };
    }

    private static string PkDusurSql(ILehce lehce, string tam, string? kisitAdi)
        => lehce.MotorId is "mysql" or "oracle" || kisitAdi is null
            ? $"ALTER TABLE {tam} DROP PRIMARY KEY{lehce.IfadeSonu}"
            : $"ALTER TABLE {tam} DROP CONSTRAINT {lehce.TirnaklaTanimlayici(kisitAdi)}{lehce.IfadeSonu}";

    // ── Script ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Planı yorumlu script'e döker: başlık + adım başına "-- n) açıklama" + ifadeler. <paramref name="islemSarmali"/>
    /// ("Script'i sekmede aç"): DDL'i işlemsel motorlarda BEGIN…COMMIT ile sarar ki elle koşunca da ya hep ya hiç olsun;
    /// önizlemede sarmal yok (ekran zaten tek işlemde uygular).
    /// </summary>
    public static string ScriptUret(TasarimPlani plan, string tabloGosterim, ILehce lehce, bool islemSarmali)
    {
        var sb = new StringBuilder();
        sb.Append($"-- 🛠 Tablo tasarımı · {tabloGosterim} · {plan.Adimlar.Count} değişiklik");
        if (plan.YikiciSayisi + plan.RiskliSayisi > 0)
        {
            sb.Append(" (").Append(string.Join(" · ", new[]
            {
                plan.YikiciSayisi > 0 ? $"{plan.YikiciSayisi} yıkıcı" : null,
                plan.RiskliSayisi > 0 ? $"{plan.RiskliSayisi} riskli" : null,
            }.Where(p => p is not null))).Append(')');
        }
        sb.AppendLine();

        (string? ac, string? kapat) = !islemSarmali ? (null, null) : lehce.MotorId switch
        {
            "mssql" => ("SET XACT_ABORT ON;\nBEGIN TRAN;", "COMMIT;"),
            "postgres" => ("BEGIN;", "COMMIT;"),
            _ => ((string?)null, (string?)null), // MySQL/Oracle: DDL örtük COMMIT yapar — sarmal yalan olurdu
        };
        if (ac is not null)
        {
            sb.AppendLine("-- Tek işlemde koşar: bir adım düşerse hiçbiri kalmaz.");
            sb.AppendLine(ac);
        }

        int n = 0;
        foreach (TasarimAdimi adim in plan.Adimlar)
        {
            sb.AppendLine($"-- {++n}) {adim.Aciklama}");
            foreach (string ifade in adim.Ifadeler)
                sb.AppendLine(ifade);
        }
        if (kapat is not null)
            sb.AppendLine(kapat);
        return sb.ToString().TrimEnd();
    }

    // ── Üst veri ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <see cref="ILehce.TasarimMetaSorgusu"/> sonucunu çözer. Kanonik kolon sırası: ad, tip, uzunluk, kesinlik, ölçek,
    /// null-olabilir, identity, computed, rowversion (truthy), PK sırası (0 = değil), varsayılan kısıt adı, varsayılan
    /// tanımı, PK kısıt adı, PK nonclustered (truthy), satır sayısı.
    /// </summary>
    public static TasarimMetasi MetaCoz(ResultSetData set, ILehce lehce)
    {
        var kolonlar = new List<TasarimAsilKolon>(set.Satirlar.Count);
        string? pkAdi = null;
        bool pkNonclustered = false;
        long? satirSayisi = null;
        foreach (object?[] s in set.Satirlar)
        {
            int pkSirasi = Sayi(s[9]);
            string? dfAdi = Metin(s[10]);
            kolonlar.Add(new TasarimAsilKolon(
                new TasarimKolonu(
                    Metin(s[0]) ?? "",
                    lehce.TipYaz(Metin(s[1]) ?? "", Sayi(s[2]), Sayi(s[3]), Sayi(s[4])),
                    Dogru(s[5]), pkSirasi > 0, Dogru(s[6]), VarsayilanSade(Metin(s[11]))),
                SaltOkunur: Dogru(s[7]) || Dogru(s[8]),
                dfAdi, pkSirasi));
            pkAdi ??= Metin(s[12]);
            pkNonclustered |= Dogru(s[13]);
            if (s[14] is not null and not DBNull)
                satirSayisi = Convert.ToInt64(s[14], CultureInfo.InvariantCulture);
        }
        return new TasarimMetasi(kolonlar, pkAdi, pkNonclustered, satirSayisi);

        static string? Metin(object? d) => d is null or DBNull ? null : Convert.ToString(d, CultureInfo.InvariantCulture);
        static int Sayi(object? d) => d is null or DBNull ? 0 : Convert.ToInt32(d, CultureInfo.InvariantCulture);
        static bool Dogru(object? d) => d is bool b ? b : d is not null and not DBNull && Convert.ToInt32(d, CultureInfo.InvariantCulture) != 0;
    }

    /// <summary>
    /// Varsayılan ifadesini karşılaştırma/gösterim için sadeleştirir: sunucu <c>((1))</c>, <c>(getdate())</c> gibi dış
    /// parantezlerle saklar — DENGELİ dış parantezler soyulur (<c>(a)+(b)</c> dokunulmaz). Boş → null.
    /// </summary>
    public static string? VarsayilanSade(string? ifade)
    {
        string s = ifade?.Trim() ?? "";
        while (s.Length >= 2 && s[0] == '(' && s[^1] == ')' && DisParantezTek(s))
            s = s[1..^1].Trim();
        return s.Length == 0 ? null : s;

        static bool DisParantezTek(string m)
        {
            int derinlik = 0;
            bool tirnakta = false;
            for (int i = 0; i < m.Length; i++)
            {
                char c = m[i];
                if (c == '\'')
                    tirnakta = !tirnakta;
                else if (!tirnakta && c == '(')
                    derinlik++;
                else if (!tirnakta && c == ')' && --derinlik == 0 && i < m.Length - 1)
                    return false; // ilk parantez sondan önce kapandı → dış çift tek parça değil
            }
            return derinlik == 0;
        }
    }

    // ── Tip karşılaştırma ────────────────────────────────────────────────────────────────────────────────

    public enum TipDegisimi { Ayni, Genisleme, Daralma, FarkliTip }

    private static bool TipEsit(string a, string b)
        => string.Equals(BoslukDeseni().Replace(a.Trim(), ""), BoslukDeseni().Replace(b.Trim(), ""), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Uyarı için kaba sınıflama: aynı taban tipte uzunluk/kesinlik büyüyorsa genişleme (sorunsuz), küçülüyorsa daralma;
    /// taban tip değişiyorsa ya da ölçü karşılaştırılamıyorsa "farklı tip" (dönüşüm veriye bağlı). decimal/numeric'te
    /// TAM basamak (kesinlik − ölçek) ya da ölçek küçülürse daralmadır.
    /// </summary>
    public static TipDegisimi TipKarsilastir(string eski, string yeni)
    {
        if (TipEsit(eski, yeni))
            return TipDegisimi.Ayni;
        Match e = TipDeseni().Match(eski), y = TipDeseni().Match(yeni);
        if (!e.Success || !y.Success
            || !string.Equals(e.Groups["taban"].Value.Trim(), y.Groups["taban"].Value.Trim(), StringComparison.OrdinalIgnoreCase))
            return TipDegisimi.FarkliTip;

        int[]? eo = Olculer(e.Groups["olcu"].Value), yo = Olculer(y.Groups["olcu"].Value);
        if (eo is null || yo is null || eo.Length != yo.Length || eo.Length == 0)
            return TipDegisimi.FarkliTip;

        if (e.Groups["taban"].Value.Trim().ToLowerInvariant() is "decimal" or "numeric" && eo.Length == 2)
            return yo[0] - yo[1] < eo[0] - eo[1] || yo[1] < eo[1] ? TipDegisimi.Daralma : TipDegisimi.Genisleme;
        return eo.Zip(yo).Any(c => c.Second < c.First) ? TipDegisimi.Daralma : TipDegisimi.Genisleme;

        static int[]? Olculer(string olcu)
        {
            if (string.IsNullOrWhiteSpace(olcu))
                return [];
            var sonuc = new List<int>();
            foreach (string p in olcu.Split(','))
            {
                string t = p.Trim();
                if (t.Equals("max", StringComparison.OrdinalIgnoreCase))
                    sonuc.Add(int.MaxValue);
                else if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                    sonuc.Add(n);
                else
                    return null;
            }
            return [.. sonuc];
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex BoslukDeseni();

    [GeneratedRegex(@"^\s*(?<taban>[^()]+?)\s*(?:\((?<olcu>[^)]*)\))?\s*$")]
    private static partial Regex TipDeseni();
}
