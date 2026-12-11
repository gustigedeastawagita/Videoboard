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