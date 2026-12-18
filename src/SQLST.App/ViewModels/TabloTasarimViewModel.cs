using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SQLST.Application;
using SQLST.Contracts;
using SQLST.Infrastructure;

namespace SQLST.App.ViewModels;

/// <summary>Tasarım ızgarasının satırı: bir kolon. <see cref="Asil"/> null = yeni kolon.</summary>
public sealed partial class TasarimSatirGorunumu : ObservableObject
{
    public TasarimSatirGorunumu(TasarimAsilKolon? asil)
    {
        Asil = asil;
        if (asil is null)
            return;
        _ad = asil.Deger.Ad;
        _tip = asil.Deger.Tip;
        _nullOlabilir = asil.Deger.NullOlabilir;
        _pkMi = asil.Deger.PkMi;
        _identityMi = asil.Deger.IdentityMi;
        _varsayilan = asil.Deger.Varsayilan ?? "";
    }

    public TasarimAsilKolon? Asil { get; }

    [ObservableProperty] private string _ad = "";
    [ObservableProperty] private string _tip = "int";
    [ObservableProperty] private bool _nullOlabilir;
    [ObservableProperty] private bool _pkMi;
    [ObservableProperty] private bool _identityMi;
    [ObservableProperty] private string _varsayilan = "";

    // Yeni tablo (CREATE) kipinin ekleri — var olan tabloda S1'de gösterilmez.
    [ObservableProperty] private bool _benzersizMi;
    [ObservableProperty] private string _kontrol = "";
    [ObservableProperty] private string _fkTablo = "";
    [ObservableProperty] private string _fkKolon = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SilGlifi))]
    [NotifyPropertyChangedFor(nameof(Duzenlenebilir))]
    [NotifyPropertyChangedFor(nameof(IdentityDuzenlenebilir))]
    private bool _silinecek;

    /// <summary>Satır başı rozeti: "＋ yeni" · "✎ ad · tip" · "🗑 silinecek" · boş.</summary>
    [ObservableProperty] private string _durum = "";

    /// <summary>Satır rengi anahtarı: "" · "yeni" · "degisti" · "sil".</summary>
    [ObservableProperty] private string _durumTuru = "";

    public bool YeniMi => Asil is null;

    /// <summary>Hesaplanmış / rowversion: yalnız silinebilir.</summary>
    public bool SaltOkunur => Asil?.SaltOkunur == true;

    public bool Duzenlenebilir => !Silinecek && !SaltOkunur;

    /// <summary>Var olan kolonda IDENTITY açılıp kapatılamaz (SQL Server izin vermez).</summary>
    public bool IdentityDuzenlenebilir => YeniMi && !Silinecek;

    public string SilGlifi => Silinecek ? "↺" : "✕";

    /// <summary>Tip hücresinin açılır önerileri (motora göre — görünüm modeli verir).</summary>
    public IReadOnlyList<string> TipOnerileri { get; init; } = [];

    /// <summary>PK işaretlenince NULL izni kendiliğinden kalkar (PK kolonu NULL olamaz).</summary>
    partial void OnPkMiChanged(bool value)
    {
        if (value)
            NullOlabilir = false;
    }

    public TasarimSatiri Satir() => new(
        Asil,
        new TasarimKolonu(Ad.Trim(), Tip.Trim(), NullOlabilir, PkMi, IdentityMi,
            string.IsNullOrWhiteSpace(Varsayilan) ? null : Varsayilan.Trim()),
        Silinecek);

    public YeniKolon YeniKolon() => new(
        Ad.Trim(), Tip.Trim(), NullOlabilir, PkMi, IdentityMi,
        string.IsNullOrWhiteSpace(Varsayilan) ? null : Varsayilan.Trim(),
        BenzersizMi,
        string.IsNullOrWhiteSpace(Kontrol) ? null : Kontrol.Trim(),
        string.IsNullOrWhiteSpace(FkTablo) ? null : FkTablo.Trim(),
        string.IsNullOrWhiteSpace(FkKolon) ? null : FkKolon.Trim());
}

/// <summary>"Uygula" onayı: görünüm script'i ve uyarıları gösterip kullanıcıya sorar.</summary>
public sealed record TasarimOnayi(string Baslik, string Mesaj, string Script, string OnayMetni, bool Tehlikeli);

/// <summary>
/// Tasarım ekranının dış dünya köprüleri (MainWindow bağlar; testler sahteler ya da gerçek LocalDB'ye bağlar).
/// <paramref name="TekSet"/>: seçili veritabanında tek sonuç kümesi okur (üst veri). <paramref name="Uygula"/>:
/// ifadeleri TEK işlemde koşar. <paramref name="SemaYenile"/>: uygulama sonrası nesne ağacı + tamamlama önbelleği.
/// <paramref name="SaltOkunur"/>: profil salt-okunursa "Uygula" görünmez, yalnız script açılır.
/// </summary>
public sealed record TabloTasarimKopruleri(
    Func<string, Task<(ResultSetData? Set, string? Hata)>> TekSet,
    Func<IReadOnlyList<string>, Task<DdlSonucu>> Uygula,
    Action<string, string> SekmeyeAc,
    Func<TasarimOnayi, bool> OnayIste,
    Func<Task> SemaYenile,
    bool SaltOkunur);

/// <summary>
/// 🛠 Tablo Tasarımı sekmesi (v23-S36 — kullanıcı 30 Kas 2026: "tabloyu design ile açıp kolon ekleme, kaldırma, tipini
/// değiştirme… design ile tablo oluşturma/düzenleme"). İki kip, tek ekran:
///  • <b>Var olan tablo:</b> kolonlar üst veriden yüklenir; satırlar düzenlenir, eklenir, silinecek işaretlenir. Fark
///    <see cref="TabloTasarimi.Planla"/> ile canlı ALTER planına dönüşür (önizleme altta).
///  • <b>Yeni tablo:</b> boş açılır; <see cref="TabloOlusturucu"/> ile CREATE TABLE (UNIQUE/CHECK/FK dahil). Oluşturulunca
///    sekme aynı tablonun tasarımına döner.
/// Hiçbir şey kendiliğinden çalışmaz: "Script'i sekmede aç" (işlem sarmallı) ya da onaylı "Uygula" (tek işlem; biri
/// düşerse hiçbiri kalmaz). Çekirdek saf — bu sınıf yalnız durum ve akıştır.
/// </summary>
public sealed partial class TabloTasarimViewModel : ObservableObject
{
    private readonly ILehce _lehce;
    private readonly TabloTasarimKopruleri _k;
    private TasarimMetasi? _meta;     // null = yeni tablo kipi (ya da henüz yüklenmedi)
    private TasarimPlani? _plan;      // var olan tablo kipinde güncel plan
    private string? _createSql;       // yeni tablo kipinde güncel CREATE
    private bool _toplu;              // satırlar topluca kurulurken ara yenilemeleri kes

    public TabloTasarimViewModel(ILehce lehce, string veritabani, string sema, string? tablo, TabloTasarimKopruleri kopruler)
    {
        _lehce = lehce;
        _k = kopruler;
        Veritabani = veritabani;
        _sema = sema;
        _tabloAdi = tablo ?? "";
        _yeniTabloMu = tablo is null;
        _tipOnerileri = TipOnerileriGetir(lehce.MotorId);
        // Üst veri sorgusu olan motor = tasarımı CANLI doğrulanmış motor (S1: SQL Server). Diğer SQL motorlarında ekran
        // yalnız YENİ TABLO script'i üretir (eski sihirbazın yaptığı) — ürün içinden DDL çalıştırılmaz.
        _tasarimDestekli = lehce.TasarimMetaSorgusu(
            new SemaNesnesi(veritabani, sema, tablo ?? "x", SemaNesneTuru.Tablo, [], [])) is not null;
        Satirlar.CollectionChanged += (_, _) => Yenile();
    }

    private readonly IReadOnlyList<string> _tipOnerileri;
    private readonly bool _tasarimDestekli;

    public string Veritabani { get; }

    /// <summary>
    /// Tip hücresinin açılır önerileri — motorun KENDİ tipleri (PostgreSQL'de nvarchar/datetime2 önermek yanıltırdı).
    /// Kutu yazılabilir; liste yalnız kolaylıktır.
    /// </summary>
    public static IReadOnlyList<string> TipOnerileriGetir(string motorId) => motorId switch
    {
        "postgres" =>
        [
            "integer", "bigint", "smallint", "boolean", "numeric(18,2)", "double precision",
            "varchar(50)", "varchar(255)", "text", "date", "timestamp", "timestamptz", "time", "uuid", "bytea", "jsonb",
        ],
        "mysql" =>
        [
            "int", "bigint", "smallint", "tinyint(1)", "decimal(18,2)", "double",
            "varchar(50)", "varchar(255)", "text", "date", "datetime", "timestamp", "time", "char(36)", "blob", "json",
        ],
        "oracle" =>
        [
            "NUMBER(10)", "NUMBER(19)", "NUMBER(18,2)", "NUMBER(1)", "FLOAT",
            "VARCHAR2(50)", "NVARCHAR2(50)", "CLOB", "DATE", "TIMESTAMP", "RAW(16)", "BLOB",
        ],
        _ =>
        [
            "int", "bigint", "smallint", "tinyint", "bit", "decimal(18,2)", "money", "float",
            "nvarchar(50)", "nvarchar(100)", "nvarchar(255)", "nvarchar(max)", "varchar(50)", "varchar(max)", "char(10)",
            "date", "datetime2", "datetime", "time", "uniqueidentifier", "varbinary(max)", "xml",
        ],
    };

    public ObservableCollection<TasarimSatirGorunumu> Satirlar { get; } = [];

    [ObservableProperty] private string _sema;
    [ObservableProperty] private string _tabloAdi;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UygulaMetni))]
    [NotifyPropertyChangedFor(nameof(Baslik))]
    private bool _yeniTabloMu;

    /// <summary>Canlı script önizlemesi (yorumlu; işlem sarmalı yok).</summary>
    [ObservableProperty] private string _script = "";

    /// <summary>"5 değişiklik · 1 yıkıcı · 1 riskli" — script başlığındaki rozetler.</summary>
    [ObservableProperty] private string _ozet = "";

    /// <summary>Alt durum satırı: yönlendirme, doğrulama hatası ya da uygulama sonucu.</summary>
    [ObservableProperty] private string _durum = "";

    [ObservableProperty] private bool _hataVar;

    /// <summary>"184.220 satır" rozeti (var olan tablo; yaklaşık).</summary>
    [ObservableProperty] private string? _satirBilgisi;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UygulaCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScriptiAcCommand))]
    private bool _mesgul;

    /// <summary>Çalışıyor bandının metni (v23-S39) — Mesgul sürerken ne yapıldığı.</summary>
    [ObservableProperty] private string _mesgulMetni = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UygulaCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScriptiAcCommand))]
    private bool _uygulanabilir;

    /// <summary>"Uygula/Oluştur" yalnız yazılabilir profilde ve tasarımı canlı doğrulanmış motorda (S1: SQL Server).</summary>
    public bool UygulaGorunur => !_k.SaltOkunur && _tasarimDestekli;

    public string UygulaMetni => YeniTabloMu ? "▶ Oluştur…" : "▶ Uygula…";

    /// <summary>Sekme başlığı — yeni tablo oluşturulunca değişir (<see cref="BaslikDegisti"/>).</summary>
    public string Baslik => YeniTabloMu ? "🛠 Yeni tablo" : $"🛠 {Sema}.{TabloAdi}";

    public event Action<string>? BaslikDegisti;

    private string TamAd => string.IsNullOrWhiteSpace(Sema) ? TabloAdi.Trim() : $"{Sema.Trim()}.{TabloAdi.Trim()}";

    /// <summary>Var olan tabloda üst veriyi okur; yeni tabloda başlangıç satırını (Id int PK IDENTITY) koyar.</summary>
    public async Task YukleAsync()
    {
        if (YeniTabloMu)
        {
            SatirlariKur(null);
            return;
        }

        MesgulMetni = "Tablo okunuyor…";
        Mesgul = true;
        try
        {
            var nesne = new SemaNesnesi(Veritabani, Sema, TabloAdi, SemaNesneTuru.Tablo, [], []);
            if (_lehce.TasarimMetaSorgusu(nesne) is not { } sql)
            {
                DurumYaz("Bu motorda tablo tasarımı henüz yok.", hata: true);
                return;
            }
            (ResultSetData? set, string? hata) = await _k.TekSet(sql);
            if (set is null || set.Satirlar.Count == 0)
            {
                DurumYaz("Tablo okunamadı: " + (hata ?? "tablo bulunamadı ya da kolonu yok."), hata: true);
                return;
            }
            SatirlariKur(TabloTasarimi.MetaCoz(set, _lehce));
        }
        finally
        {
            Mesgul = false;
        }
    }

    private void SatirlariKur(TasarimMetasi? meta)
    {
        _toplu = true;
        try
        {
            foreach (TasarimSatirGorunumu eski in Satirlar)
                eski.PropertyChanged -= Satir_Degisti;
            Satirlar.Clear();
            _meta = meta;
            if (meta is null)
            {
                Ekle(new TasarimSatirGorunumu(null) { Ad = "Id", Tip = "int", PkMi = true, IdentityMi = true, TipOnerileri = _tipOnerileri });
                SatirBilgisi = null;
            }
            else
            {
                foreach (TasarimAsilKolon k in meta.Kolonlar)
                    Ekle(new TasarimSatirGorunumu(k) { TipOnerileri = _tipOnerileri });
                SatirBilgisi = meta.SatirSayisi is { } n ? $"{n:N0} satır" : null;
            }
        }
        finally
        {
            _toplu = false;
        }
        Yenile();
    }

    private void Ekle(TasarimSatirGorunumu satir)
    {
        satir.PropertyChanged += Satir_Degisti;
        Satirlar.Add(satir);
    }

    private void Satir_Degisti(object? sender, PropertyChangedEventArgs e)
    {
        // Rozet alanlarını Yenile() yazar — onların bildirimi yeniden hesap tetiklemesin.
        if (e.PropertyName is nameof(TasarimSatirGorunumu.Durum) or nameof(TasarimSatirGorunumu.DurumTuru)
            or nameof(TasarimSatirGorunumu.SilGlifi) or nameof(TasarimSatirGorunumu.Duzenlenebilir)
            or nameof(TasarimSatirGorunumu.IdentityDuzenlenebilir))
            return;
        Yenile();
    }

    partial void OnSemaChanged(string value) => Yenile();

    partial void OnTabloAdiChanged(string value) => Yenile();

    [RelayCommand]
    private void KolonEkle() => Ekle(new TasarimSatirGorunumu(null) { NullOlabilir = true, TipOnerileri = _tipOnerileri });

    /// <summary>✕ / ↺: yeni satır listeden çıkar; var olan kolon "silinecek" işaretlenir ya da işaret geri alınır.</summary>
    public void SilGeriAl(TasarimSatirGorunumu satir)
    {
        if (satir.YeniMi)
        {
            satir.PropertyChanged -= Satir_Degisti;
            Satirlar.Remove(satir);
        }
        else
        {
            satir.Silinecek = !satir.Silinecek;
        }
    }

    /// <summary>Tüm düzenlemeleri atar: var olan tabloda veritabanındaki hale, yeni tabloda başlangıç satırına döner.</summary>
    [RelayCommand]
    private void Sifirla() => SatirlariKur(_meta);

    /// <summary>Planı/CREATE'i, rozetleri, özet ve durum satırını yeniden hesaplar (her düzenlemede).</summary>
    private void Yenile()
    {
        if (_toplu)
            return;

        if (YeniTabloMu)
        {
            foreach (TasarimSatirGorunumu s in Satirlar)
                (s.Durum, s.DurumTuru) = ("", "");
            _plan = null;
            (string? sql, string? hata) = TabloOlusturucu.Uret(
                new YeniTablo(string.IsNullOrWhiteSpace(Sema) ? null : Sema.Trim(), TabloAdi.Trim(),
                    [.. Satirlar.Select(s => s.YeniKolon())]), _lehce);
            _createSql = sql;
            Script = sql ?? "";
            Ozet = sql is null ? "" : "CREATE TABLE";
            Uygulanabilir = sql is not null;
            // Boş ad "hata" değil yönlendirmedir — ekran ilk açıldığında kırmızı yazı çıkmasın.
            if (sql is null && string.IsNullOrWhiteSpace(TabloAdi))
                DurumYaz("Tablo adını yazın, kolonları girin — script altta oluşur.", hata: false);
            else if (sql is null)
                DurumYaz("⚠ " + hata, hata: true);
            else
                DurumYaz($"{Satirlar.Count} kolon — henüz hiçbir şey oluşturulmadı.", hata: false);
            return;
        }

        if (_meta is null)
            return;

        foreach (TasarimSatirGorunumu s in Satirlar)
            (s.Durum, s.DurumTuru) = Rozet(s);

        (TasarimPlani? plan, string? planHata) = TabloTasarimi.Planla(
            _lehce, Sema, TabloAdi, _meta, [.. Satirlar.Select(s => s.Satir())]);
        _plan = plan;
        if (plan is null)
        {
            Script = "";
            Ozet = "";
            Uygulanabilir = false;
            DurumYaz("⚠ " + planHata, hata: true);
            return;
        }

        Uygulanabilir = plan.Adimlar.Count > 0;
        if (plan.Adimlar.Count == 0)
        {
            Script = "-- Değişiklik yok. Hücreleri düzenleyin, kolon ekleyin ya da ✕ ile kolon silin — script burada oluşur.";
            Ozet = "";
            DurumYaz($"{Satirlar.Count} kolon — değişiklik yok.", hata: false);
            return;
        }

        Script = TabloTasarimi.ScriptUret(plan, TamAd, _lehce, islemSarmali: false);
        Ozet = string.Join(" · ", new[]
        {
            $"{plan.Adimlar.Count} değişiklik",
            plan.YikiciSayisi > 0 ? $"{plan.YikiciSayisi} yıkıcı" : null,
            plan.RiskliSayisi > 0 ? $"{plan.RiskliSayisi} riskli" : null,
        }.Where(p => p is not null));
        DurumYaz($"{Satirlar.Count(s => !s.Silinecek)} kolon · {plan.Adimlar.Count} değişiklik bekliyor — henüz hiçbir şey uygulanmadı.",
            hata: false);
    }

    private static (string Durum, string Tur) Rozet(TasarimSatirGorunumu s)
    {
        if (s.Silinecek)
            return ("🗑 silinecek", "sil");
        if (s.Asil is not { } a)
            return ("＋ yeni", "yeni");

        TasarimKolonu g = s.Satir().Guncel;
        var farklar = new List<string>();
        if (!string.Equals(a.Deger.Ad, g.Ad, StringComparison.Ordinal))
            farklar.Add("ad");
        if (TabloTasarimi.TipKarsilastir(a.Deger.Tip, g.Tip) != TabloTasarimi.TipDegisimi.Ayni)
            farklar.Add("tip");
        if (a.Deger.NullOlabilir != g.NullOlabilir)
            farklar.Add("null");
        if (a.Deger.PkMi != g.PkMi)
            farklar.Add("pk");
        if (!string.Equals(TabloTasarimi.VarsayilanSade(a.Deger.Varsayilan), TabloTasarimi.VarsayilanSade(g.Varsayilan), StringComparison.Ordinal))
            farklar.Add("varsayılan");
        return farklar.Count == 0 ? ("", "") : ("✎ " + string.Join(" · ", farklar), "degisti");
    }

    private void DurumYaz(string metin, bool hata)
    {
        Durum = metin;
        HataVar = hata;
    }

    private bool CalisabilirMi() => Uygulanabilir && !Mesgul;

    /// <summary>Script'i yeni sorgu sekmesinde açar — ÇALIŞTIRMAZ. Var olan tabloda işlem sarmallıdır (elle koşunca da ya hep ya hiç).</summary>
    [RelayCommand(CanExecute = nameof(CalisabilirMi))]
    private void ScriptiAc()
    {
        if (YeniTabloMu && _createSql is { } create)
            _k.SekmeyeAc($"CREATE {TabloAdi.Trim()}.sql", create);
        else if (_plan is { Adimlar.Count: > 0 } plan)
            _k.SekmeyeAc($"ALTER {TabloAdi.Trim()}.sql", TabloTasarimi.ScriptUret(plan, TamAd, _lehce, islemSarmali: true));
    }

    /// <summary>Onay alır, tek işlemde uygular, başarılıysa tabloyu yeniden okur ve şema önbelleğini tazeler.</summary>
    [RelayCommand(CanExecute = nameof(CalisabilirMi))]
    private async Task UygulaAsync()
    {
        if (!UygulaGorunur)
            return;

        IReadOnlyList<string> ifadeler;
        TasarimOnayi onay;
        int degisiklik;
        TasarimPlani? plan = _plan;
        if (YeniTabloMu)
        {
            if (_createSql is not { } create)
                return;
            ifadeler = [create];
            degisiklik = 1;
            onay = new TasarimOnayi($"{TamAd} oluşturulsun mu?",
                $"{Veritabani} veritabanında {Satirlar.Count} kolonlu yeni tablo oluşturulacak.", create, "Oluştur", Tehlikeli: false);
        }
        else
        {
            if (plan is not { Adimlar.Count: > 0 })
                return;
            ifadeler = plan.Ifadeler;
            degisiklik = plan.Adimlar.Count;
            var uyarilar = plan.Adimlar.Where(a => a.Risk != TasarimRiski.Yok).Select(a => "• " + a.Aciklama).ToList();
            onay = new TasarimOnayi(
                $"{TamAd} — değişiklikler uygulansın mı?",
                $"{degisiklik} değişiklik TEK işlemde uygulanacak; bir adım düşerse hiçbiri kalmaz."
                    + (uyarilar.Count > 0 ? "\n\nDikkat:\n" + string.Join("\n", uyarilar) : ""),
                Script,
                plan.YikiciSayisi > 0 ? $"Uygula ({plan.YikiciSayisi} kolon silinecek)" : "Uygula",
                Tehlikeli: plan.YikiciSayisi > 0);
        }

        if (!_k.OnayIste(onay))
            return;

        MesgulMetni = "Değişiklikler uygulanıyor…";
        Mesgul = true;
        DurumYaz("Uygulanıyor…", hata: false);
        try
        {
            DdlSonucu sonuc = await _k.Uygula(ifadeler);
            if (!sonuc.Basarili)
            {
                string yer = sonuc.HataliAdim > 0 && plan is not null
                    ? $" ({AdimAciklamasi(plan, sonuc.HataliAdim)})" : "";
                DurumYaz($"⚠ Uygulanamadı{yer}: {sonuc.Hata} — hiçbir değişiklik uygulanmadı; düzenlemeleriniz yerinde.", hata: true);
                return;
            }

            bool yeniydi = YeniTabloMu;
            if (yeniydi)
            {
                // Sekme artık oluşturulan tablonun tasarımıdır: ad sabitlenir, kolonlar veritabanından okunur.
                Sema = Sema.Trim();
                TabloAdi = TabloAdi.Trim();
                YeniTabloMu = false;
                BaslikDegisti?.Invoke(Baslik);
            }
            await YukleAsync();
            await _k.SemaYenile();
            if (!HataVar)
                DurumYaz(yeniydi
                    ? $"✔ {TamAd} oluşturuldu ({sonuc.Sure.TotalSeconds:F1} sn)."
                    : $"✔ {degisiklik} değişiklik uygulandı ({sonuc.Sure.TotalSeconds:F1} sn).", hata: false);
        }
        finally
        {
            Mesgul = false;
        }
    }

    /// <summary>Düşen İFADE sırasını (1'den) planın adım açıklamasına çevirir — adım birden çok ifade içerebilir.</summary>
    private static string AdimAciklamasi(TasarimPlani plan, int ifadeSirasi)
    {
        int sayac = 0, n = 0;
        foreach (TasarimAdimi adim in plan.Adimlar)
        {
            n++;
            sayac += adim.Ifadeler.Count;
            if (ifadeSirasi <= sayac)
                return $"{n}. adım — {adim.Aciklama}";
        }
        return $"{ifadeSirasi}. ifade";
    }
}
