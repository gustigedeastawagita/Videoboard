using System;
using System.Collections.Generic;
using System.Text;

using System.ComponentModel; // untuk INotifyPropertyChanged (Memberi tahu ui kalau data berubah)
using System.Windows.Input; // untuk membaca inputan Keyboard alias GetKey dari keyboard

namespace Videoboard;

public class VideoSlot : INotifyPropertyChanged
{
    // UI mendengarkan ini supaya tampilan ikut update saat data berubah
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string n) => PropertyChanged?.Invoke(this, new(n));

    // Dipanggil setiap kali volume / mute berubah
    // MainWindow akan mendengar lalu mengirimkan perubahan ke overlay
    public event Action<VideoSlot>? SettingsChanged;

    public int Index { get; init; } // Nomor slot mulai dari 0 (Dipakai di kode)
    public int Number => Index + 1; // Nomor slot mulai dari 1 (ditampilkan diui)

    // Lokasi file video di komputer
    private string? _filePath;
    public string? FilePath
    {
        get => _filePath;
        set { 
            _filePath = value; 
            Raise(nameof(FilePath)); // beri tahu UI bahwa FilePath berubah
            Raise(nameof(Display)); // nama file yang tampil di UI juga ikut berubah
        }
    }

    // Teks yang ditampilkan di UI: nama file saja, atau "(kosong)" kalau belum dipilih
    public string Display => FilePath is null ? "(kosong)" : System.IO.Path.GetFileName(FilePath);

    // Volume 0.0 (sunyi) sampai 1.0 (penuh).
    // Setiap kali slider digeser, setter ini jalan dan memicu SettingsChanged.
    private double _volume = 1.0;
    public double Volume
    {
        get => _volume;
        set { _volume = value; SettingsChanged?.Invoke(this); }
    }

    // Mute : true = dibisukan. Cara kerjanya sama seperti volume.
    private bool _muted;
    public bool Muted
    {
        get => _muted;
        set { _muted = value; SettingsChanged?.Invoke(this); }
    }

    // Chroma Key = Menghapus background untuk green screen
    private bool _chromaEnabled;
    public bool ChromaEnabled
    {
        get => _chromaEnabled;
        set { 
            _chromaEnabled = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Select warnanya
    private string _chromaColor = "#00FF00";
    public string ChromaColor
    {
        get => _chromaColor;
        set
        {
            // Hanya terima format hex "# + 6 karakter"
            // Kalau belum lengkap, maka dia pake nilai atau warna lama
            if (!System.Text.RegularExpressions.Regex.IsMatch(value ?? "", "^#[0-9A-Fa-f]{6}$")) return;
            _chromaColor = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Toleransi, makin banyak warna yang mirip hijau yang ikut dibuang
    private double _chromaSimilarity = 0.30;
    public double ChromaSimilarity
    {
        get => _chromaSimilarity;
        set
        {
            _chromaSimilarity = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Kehalusan tepi, semakin besar, semakin lembut
    private double _chromaSmoothness = 0.10;
    public double ChromaSmoothness
    {
        get => _chromaSmoothness;
        set
        {
            _chromaSmoothness = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Ukuran video
    private double _size = 100;
    public double Size
    {
        get => _size;
        set
        {
            _size = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Posisi Titik Tengah Video Secara Horizontal
    private double _posX = 50;
    public double PosX
    {
        get => _posX;
        set
        {
            _posX = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Posisi Titik Tengah Video Secara Vertical
    private double _posY = 50;
    public double PosY
    {
        get => _posY;
        set
        {
            _posY = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Opacity / Tranparansi Video
    private double _opacity = 1.0;
    public double Opacity
    {
        get => _opacity;
        set
        {
            _opacity = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Looping Video
    private bool _loop;
    public bool Loop
    {
        get => _loop;
        set
        {
            _loop = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Ekslusif : true = saat video ini diputar, semua video lain otomatis disembunyikan
    private bool _exclusive;
    public bool Exclusive
    {
        get => _exclusive;
        set
        {
            _exclusive = value;
            SettingsChanged?.Invoke(this);
        }
    }

    // Daftar Transisi "static" artinya 1 daftar ini dipake bersamaan
    public static string[] TransitionTypes { get; } =
        { "none", "fade", "slide-left", "slide-right", "slide-up", "slide-down", "zoom" };

    // Efek saat video muncul
    private string _inType = "fade";
    public string InType
    {
        get => _inType;
        set {  
            _inType = value;
            Raise(nameof(InType)); // Raise memberi tahu UI + memicu simpan otomatis
        }
    }

    // Durasi efek masuk dalam milidetik (1000 ms = 1 detik)
    private int _inMs = 300;
    public int InMs
    {
        get => _inMs;
        set
        {
            _inMs = Math.Max(0, value); // Math.Max: cegah angka negatif
            Raise(nameof(InMs));
        }
    }

    // Efek saat video HILANG (kebalikan dari efek masuk)
    private string _outType = "fade";
    public string OutType
    {
        get => _outType;
        set { 
            _outType = value;
            Raise(nameof(OutType));
        }
    }

    // Durasi efek keluar dalam milidetik
    private int _outMs = 300;
    public int OutMs
    {
        get => _outMs;
        set
        {
            _outMs = Math.Max(0, value);
            Raise(nameof(OutMs));
        }
    }

    // Tombol shortcut (misalnya F1 atau D1)
    private Key _key;
    public Key Key { 
        get => _key; 
        set { 
            _key = value; 
            Raise(nameof(HotkeyText)); // teks shortcut di UI ikut berubah
        } 
    }

    // Tombol pendamping (Ctrl, Alt, Shift, Win)
    private ModifierKeys _mods;
    public ModifierKeys Mods {  get => _mods; set { _mods = value; Raise(nameof(HotkeyText));} }

    // Teks shortcut yang tampil di kotak shortcut, contoh: "Ctrl+Alt+D1"
    public string HotkeyText
    {
        get
        {
            if (Key == Key.None) return "(klik, lalu tekan tombol)";
            var s = "";
            if (Mods.HasFlag(ModifierKeys.Control)) s += "Ctrl+";
            if (Mods.HasFlag(ModifierKeys.Alt)) s += "Alt+";
            if (Mods.HasFlag(ModifierKeys.Shift)) s += "Shift";
            if (Mods.HasFlag(ModifierKeys.Windows)) s += "Win+";

            return s + Key;
        }
    }
}