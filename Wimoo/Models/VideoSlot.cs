using System.ComponentModel;   // INotifyPropertyChanged (memberi tahu UI kalau data berubah)
using System.Windows.Input;    // tipe Key dan ModifierKeys (tombol keyboard)
using System.Windows.Media;
using Wimoo.Services;    // Brush (warna kartu)

namespace Wimoo.Models;

// VideoSlot = data satu "slot" video (ada 8 slot di app)
public class VideoSlot : INotifyPropertyChanged
{
    // UI mendengarkan ini supaya tampilan ikut update saat data berubah
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string n) => PropertyChanged?.Invoke(this, new(n));

    // Dipanggil setiap kali pengaturan yang perlu dikirim ke overlay berubah (volume, mute, chroma, dst.)
    public event Action<VideoSlot>? SettingsChanged;

    public int Index { get; init; }   // nomor slot mulai dari 0 (dipakai di kode)
    public int Number => Index + 1;   // nomor slot mulai dari 1 (ditampilkan di UI)

    // ===== FILE VIDEO & TAMPILAN KARTU =====

    // Menampilkan Status Playing
    private bool _isPlaying;
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            _isPlaying = value;
            Raise(nameof(IsPlaying));
        }
    }

    // Lokasi file video di komputer. Null = slot kosong.
    private string? _filePath;
    public string? FilePath
    {
        get => _filePath;
        set
        {
            _filePath = value;
            Raise(nameof(FilePath));
            Raise(nameof(HasVideo));   // kartu berganti antara "kosong" dan "ada video"
            Raise(nameof(Title));      // judul bisa ikut berubah (kalau nama belum diisi)
        }
    }

    // True kalau slot sudah berisi video (dipakai UI untuk memilih tampilan kartu)
    public bool HasVideo => FilePath != null;

    // Nama yang dipilih pengguna (boleh kosong)
    private string? _displayName;
    public string? DisplayName
    {
        get => _displayName;
        set { _displayName = value; Raise(nameof(DisplayName)); Raise(nameof(Title)); }
    }

    // Judul di kartu: nama pilihan pengguna, atau nama file tanpa ekstensi kalau namanya kosong
    public string Title =>
        !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName
        : FilePath is null ? ""
        : System.IO.Path.GetFileNameWithoutExtension(FilePath);

    // Durasi video untuk lencana di kartu, contoh "0:04" (kosong kalau belum terbaca)
    private string _durationText = "";
    public string DurationText
    {
        get => _durationText;
        set { _durationText = value; Raise(nameof(DurationText)); }
    }

    // Warna latar kartu (gradasi), dipilih berdasarkan nomor slot.
    private static readonly (string A, string B)[] Palette =
    {
        ("#F9A03F", "#F7D154"), ("#6C4FE0", "#8E7CF0"), ("#E8575F", "#F07A7F"), ("#F2B44B", "#F7D68A"),
        ("#3DBFA6", "#7ED9C4"), ("#5B8DEF", "#8FB4F7"), ("#E0709B", "#F2A1BD"), ("#7C8A9E", "#A9B4C4")
    };
    private Brush? _accent;
    public Brush Accent
    {
        get
        {
            if (_accent != null) return _accent;
            var (a, b) = Palette[Index % Palette.Length];
            var brush = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(a),
                (Color)ColorConverter.ConvertFromString(b), 45);
            brush.Freeze();   // "beku" supaya lebih ringan dipakai UI
            return _accent = brush;
        }
    }

    // ===== SUARA =====

    // Volume 0.0 (sunyi) sampai 1.0 (penuh)
    private double _volume = 1.0;
    public double Volume
    {
        get => _volume;
        set { _volume = value; SettingsChanged?.Invoke(this); }
    }

    // Mute: true = dibisukan
    private bool _muted;
    public bool Muted
    {
        get => _muted;
        set { _muted = value; SettingsChanged?.Invoke(this); }
    }

    // ===== CHROMA KEY (hapus latar greenscreen) =====

    private bool _chromaEnabled;
    public bool ChromaEnabled
    {
        get => _chromaEnabled;
        set { _chromaEnabled = value; SettingsChanged?.Invoke(this); }
    }

    // Warna yang dibuang, format "#RRGGBB"
    private string _chromaColor = "#00FF00";
    public string ChromaColor
    {
        get => _chromaColor;
        set
        {
            // Hanya terima format yang valid; kalau belum lengkap, nilai lama dipertahankan
            if (!System.Text.RegularExpressions.Regex.IsMatch(value ?? "", "^#[0-9A-Fa-f]{6}$")) return;
            _chromaColor = value!;
            SettingsChanged?.Invoke(this);
        }
    }

    // Toleransi: makin besar, makin banyak warna "mirip" yang ikut dibuang
    private double _chromaSimilarity = 0.30;
    public double ChromaSimilarity
    {
        get => _chromaSimilarity;
        set { _chromaSimilarity = value; SettingsChanged?.Invoke(this); }
    }

    // Kehalusan tepi: makin besar, makin lembut
    private double _chromaSmoothness = 0.10;
    public double ChromaSmoothness
    {
        get => _chromaSmoothness;
        set { _chromaSmoothness = value; SettingsChanged?.Invoke(this); }
    }

    // ===== TATA LETAK, LOOP, EKSKLUSIF =====

    // Ukuran dalam persen layar (10 - 100)
    private double _size = 100;
    public double Size
    {
        get => _size;
        set { _size = Math.Round(value); SettingsChanged?.Invoke(this); }
    }

    // Posisi titik TENGAH video, persen layar (0 - 100)
    private double _posX = 50;
    public double PosX
    {
        get => _posX;
        set { _posX = Math.Round(value); SettingsChanged?.Invoke(this); }
    }

    private double _posY = 50;
    public double PosY
    {
        get => _posY;
        set { _posY = Math.Round(value); SettingsChanged?.Invoke(this); }
    }

    // Transparansi (0 = tak terlihat, 1 = penuh)
    private double _opacity = 1.0;
    public double Opacity
    {
        get => _opacity;
        set { _opacity = value; SettingsChanged?.Invoke(this); }
    }

    // Loop: video berulang terus sampai di-Stop
    private bool _loop;
    public bool Loop
    {
        get => _loop;
        set { _loop = value; SettingsChanged?.Invoke(this); }
    }

    // Eksklusif: saat video ini diputar, semua video lain disembunyikan
    private bool _exclusive;
    public bool Exclusive
    {
        get => _exclusive;
        set { _exclusive = value; SettingsChanged?.Invoke(this); }
    }

    // ===== FILTER VISUAL =====

    // Pilihan: "none", "punchy", "mono", atau "retro". Diterapkan di overlay sebagai filter warna.
    private string _filter = "none";
    public string Filter
    {
        get => _filter;
        set { _filter = value ?? "none"; SettingsChanged?.Invoke(this); }   // langsung dikirim ke overlay
    }

    // Gambar thumbnail untuk kartu. Dibuat saat app berjalan, tidak disimpan ke file.
    private ImageSource? _thumbnail;
    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            _thumbnail = value;

            // Brush untuk latar kartu dibuat di sini (bukan di XAML), karena binding
            // yang ada di dalam brush XAML tidak menemukan DataContext-nya.
            if (value == null)
            {
                _thumbBrush = null;
            }
            else
            {
                var brush = new ImageBrush(value) { Stretch = Stretch.UniformToFill };
                brush.Freeze();   // "bekukan" supaya lebih ringan dipakai UI
                _thumbBrush = brush;
            }

            Raise(nameof(Thumbnail));
            Raise(nameof(ThumbBrush));   // beri tahu UI bahwa gambar latar berubah
        }
    }

    // Brush siap pakai untuk latar area gambar di kartu (null kalau belum ada thumbnail)
    private Brush? _thumbBrush;
    public Brush? ThumbBrush => _thumbBrush;

    // ===== TRANSISI =====

    // Daftar efek yang tersedia ("static" = satu daftar dipakai bersama oleh semua slot)
    public static string[] TransitionTypes { get; } =
        { "none", "fade", "slide-left", "slide-right", "slide-up", "slide-down", "zoom" };

    private string _inType = "fade";
    public string InType
    {
        get => _inType;
        set { _inType = value; Raise(nameof(InType)); }
    }

    private int _inMs = 300;
    public int InMs
    {
        get => _inMs;
        set { _inMs = Math.Max(0, value); Raise(nameof(InMs)); }
    }

    private string _outType = "fade";
    public string OutType
    {
        get => _outType;
        set { _outType = value; Raise(nameof(OutType)); }
    }

    private int _outMs = 300;
    public int OutMs
    {
        get => _outMs;
        set { _outMs = Math.Max(0, value); Raise(nameof(OutMs)); }
    }

    // ===== SHORTCUT =====

    private Key _key;
    public Key Key
    {
        get => _key;
        set { _key = value; Raise(nameof(HotkeyText)); }
    }

    private ModifierKeys _mods;
    public ModifierKeys Mods
    {
        get => _mods;
        set { _mods = value; Raise(nameof(HotkeyText)); }
    }

    // Teks shortcut, contoh "Ctrl+Alt+D1"
    public string HotkeyText => AppSettings.Describe(Mods, Key);

    // ===== SALIN DATA (dipakai editor di tahap 2) =====

    // Salin semua pengaturan slot ini ke objek SlotData baru (sebagai "draft" yang bisa dibatalkan)
    public SlotData ToData() => new SlotData
    {
        Index = Index,
        FilePath = FilePath,
        DisplayName = DisplayName,
        Volume = Volume,
        Muted = Muted,
        Key = Key,
        Mods = Mods,
        InType = InType,
        InMs = InMs,
        OutType = OutType,
        OutMs = OutMs,
        ChromaEnabled = ChromaEnabled,
        ChromaColor = ChromaColor,
        ChromaSimilarity = ChromaSimilarity,
        ChromaSmoothness = ChromaSmoothness,
        Size = Size,
        PosX = PosX,
        PosY = PosY,
        Opacity = Opacity,
        Loop = Loop,
        Exclusive = Exclusive,
        Filter = Filter
    };

    // Kebalikannya: terapkan isi SlotData ke slot ini (dipakai saat memuat file pengaturan dan saat menyimpan editor)
    public void ApplyFrom(SlotData d)
    {
        FilePath = d.FilePath; DisplayName = d.DisplayName;
        Volume = d.Volume; Muted = d.Muted; Key = d.Key; Mods = d.Mods;
        InType = d.InType; InMs = d.InMs; OutType = d.OutType; OutMs = d.OutMs;
        ChromaEnabled = d.ChromaEnabled; ChromaColor = d.ChromaColor;
        ChromaSimilarity = d.ChromaSimilarity; ChromaSmoothness = d.ChromaSmoothness;
        Size = d.Size; PosX = d.PosX; PosY = d.PosY; Opacity = d.Opacity;
        Loop = d.Loop; Exclusive = d.Exclusive;
        Filter = d.Filter;
    }
}