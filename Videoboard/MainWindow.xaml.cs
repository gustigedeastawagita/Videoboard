using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;   // untuk DispatcherTimer (timer yang aman dipakai di UI)
using static Videoboard.SlotData;

namespace Videoboard;

public partial class MainWindow : Window
{
    private readonly OverlayServer _server = new();                          // server lokal untuk OBS
    private readonly ObservableCollection<VideoSlot> _slots = new();         // daftar 8 slot
    private HotkeyManager? _hotkeys;                                         // pengelola shortcut global

    private readonly AppSettings _app = AppSettings.Load();                 // pengaturan global (Shortcut stop semua)
    private const int StopAllHotkeyId = 100;                                // Nomor shortcut Stop Semua (Slot memakai 1 - 8)

    // Timer penunda simpan: setiap ada perubahan, timer di-reset.
    // Penyimpanan baru jalan kalau 0,5 detik tidak ada perubahan lagi.
    // Gunanya supaya geser slider tidak menulis file ratusan kali.
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private bool _hasSavedSettings;   // true kalau ada file pengaturan dari sesi sebelumnya

    public MainWindow()
    {
        InitializeComponent();   // memuat tampilan dari XAML (wajib paling atas)

        // 1. Buat 8 slot kosong
        for (int i = 0; i < 8; i++)
            _slots.Add(new VideoSlot { Index = i });

        // 2. Muat pengaturan tersimpan lalu terapkan ke slot yang sesuai
        var saved = SettingsStore.Load();
        _hasSavedSettings = saved.Count > 0;
        foreach (var d in saved)
        {
            if (d.Index < 0 || d.Index >= _slots.Count) continue;   // abaikan nomor slot yang aneh
            var slot = _slots[d.Index];

            // Hanya pakai file video kalau masih ada di komputer (bisa saja sudah dipindah/dihapus)
            if (d.FilePath != null && File.Exists(d.FilePath)) slot.FilePath = d.FilePath;

            slot.Volume = d.Volume;
            slot.Muted = d.Muted;
            slot.Key = d.Key;
            slot.Mods = d.Mods;
            slot.InType = d.InType;
            slot.InMs = d.InMs;
            slot.OutType = d.OutType;
            slot.OutMs = d.OutMs;
            slot.ChromaEnabled = d.ChromaEnabled;
            slot.ChromaColor = d.ChromaColor;
            slot.ChromaSimilarity = d.ChromaSimilarity;
            slot.ChromaSmoothness = d.ChromaSmoothness;
            slot.Size = d.Size;
            slot.PosX = d.PosX;
            slot.PosY = d.PosY;
            slot.Opacity = d.Opacity;
            slot.Loop = d.Loop;
            slot.Exclusive = d.Exclusive;
        }

        // 3. Pasang "pendengar" perubahan SETELAH memuat, supaya proses memuat tidak memicu simpan
        foreach (var slot in _slots)
        {
            slot.SettingsChanged += OnSlotSettingsChanged;   // volume/mute berubah
            slot.PropertyChanged += (_, _) => ScheduleSave();// file video atau shortcut berubah
        }

        // 4. Saat timer habis, simpan ke file
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SettingsStore.Save(_slots);
        };

        // 5. Tampilkan daftar slot di UI (setelah data dimuat, supaya slider langsung menunjukkan nilai tersimpan)
        SlotList.ItemsSource = _slots;

        // 6. Beri tahu server cara mencari file video dari nomor slot
        _server.ResolvePath = id => id >= 0 && id < _slots.Count ? _slots[id].FilePath : null;

        // 7. Setelah jendela tampil, jalankan server
        Loaded += async (_, _) =>
        {
            await _server.StartAsync();
            StatusText.Text = $"Server: jalan di port {OverlayServer.Port}";
        };
    }

    // Dipanggil saat volume atau mute sebuah slot berubah
    private void OnSlotSettingsChanged(VideoSlot s)
    {
        // Kirim perubahan ke overlay supaya video yang sedang jalan langsung terpengaruh
        _ = _server.BroadcastAsync(new
        {
            type = "settings",
            slot = s.Index,
            volume = s.Volume,
            muted = s.Muted,
            chromaColor = s.ChromaColor,
            chromaSim = s.ChromaSimilarity,
            chromaSmooth = s.ChromaSmoothness,
            size = s.Size,
            posX = s.PosX,
            posY = s.PosY,
            opacity = s.Opacity,
            loop = s.Loop,
            exclusive = s.Exclusive,
        });

        ScheduleSave();   // jadwalkan simpan ke file
    }

    // Reset timer: simpan baru terjadi 0,5 detik setelah perubahan terakhir
    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    // Dipanggil Windows saat jendela sudah punya "handle" (syarat untuk mendaftarkan hotkey)
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hotkeys = new HotkeyManager(this);

        foreach (var slot in _slots)
        {
            // Shortcut awal Ctrl+Alt+1..8 hanya dipasang kalau BELUM ada pengaturan tersimpan,
            // supaya shortcut buatan kamu tidak tertimpa
            if (!_hasSavedSettings)
            {
                slot.Key = (Key)((int)Key.D1 + slot.Index);
                slot.Mods = ModifierKeys.Control | ModifierKeys.Alt;
            }
            ApplyHotkey(slot);   // daftarkan shortcut slot ini ke Windows
        }

        ApplyStopAllHotkey();   // daftarkan shortcut "Stop semua" ke Windows
    }

    // Daftarkan shortcut sebuah slot ke Windows
    private void ApplyHotkey(VideoSlot slot)
    {
        bool ok = _hotkeys!.Register(slot.Index + 1, slot.Mods, slot.Key, () => _ = PlaySlot(slot));
        if (!ok)
        {
            // Gagal biasanya karena kombinasi itu sudah dipakai program lain
            MessageBox.Show($"Shortcut {slot.HotkeyText} sedang dipakai program lain. Coba kombinasi lain.");
            slot.Key = Key.None;
            slot.Mods = ModifierKeys.None;
        }
    }

    // Kirim perintah "play" ke overlay untuk sebuah slot
    private Task PlaySlot(VideoSlot slot)
    {
        if (slot.FilePath is null) return Task.CompletedTask;   // slot kosong: tidak ada yang diputar
        return _server.BroadcastAsync(new
        {
            type = "play",
            slot = slot.Index,
            url = $"/media/{slot.Index}",   // alamat video yang disajikan server
            volume = slot.Volume,
            muted = slot.Muted,
            inType = slot.InType,
            inMs = slot.InMs,
            outType = slot.OutType,
            outMs = slot.OutMs,
            chromaEnabled = slot.ChromaEnabled,
            chromaColor = slot.ChromaColor,
            chromaSim = slot.ChromaSimilarity,
            chromaSmooth = slot.ChromaSmoothness,
            size = slot.Size,
            posX = slot.PosX,
            posY = slot.PosY,
            opacity = slot.Opacity,
            loop = slot.Loop,
            exclusive = slot.Exclusive,
        });
    }

    // Ambil slot dari tombol/kotak yang diklik (setiap baris UI terhubung ke satu VideoSlot)
    private static VideoSlot SlotOf(object sender) => (VideoSlot)((FrameworkElement)sender).DataContext;

    // Tombol "Pilih": buka dialog pilih file video
    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Video|*.mp4;*.webm" };
        if (dlg.ShowDialog() == true) SlotOf(sender).FilePath = dlg.FileName;
    }

    // Tombol "Play"
    private async void Play_Click(object sender, RoutedEventArgs e) => await PlaySlot(SlotOf(sender));

    // Tombol "Stop": hentikan video di satu slot
    private async void Stop_Click(object sender, RoutedEventArgs e)
        => await _server.BroadcastAsync(new { type = "stop", slot = SlotOf(sender).Index });

    // Tombol "Stop semua"
    private Task StopAllAsync() => _server.BroadcastAsync(new { type = "stopall" });

    // Tombol "Stop Semua"
    private async void StopAll_Click(object sender, RoutedEventArgs e) =>
        await StopAllAsync();

    // Daftarkan shortcut "Stop Semua" ke windows
    private void ApplyStopAllHotkey()
    {
        bool ok = _hotkeys!.Register(StopAllHotkeyId, _app.StopAllMods, _app.StopAllkey, () => _ = StopAllAsync());
        if (!ok)
        {
            // Gagal biasanya karena kombinasi itu sudah di pakai di program lain
            MessageBox.Show($"Shortcut {AppSettings.Describe(_app.StopAllMods, _app.StopAllkey)} sedang dipakai. Coba kombinasi lain.");
            _app.StopAllkey = Key.None;
            _app.StopAllMods = ModifierKeys.None;
        }

        StopAllHotkeyBox.Text = AppSettings.Describe(_app.StopAllMods, _app.StopAllkey);
    }

    // Kotak shortcut: menangkap tombol yang ditekan
    private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;   // cegah tombol diketik ke dalam kotak
        var slot = SlotOf(sender);

        // Kalau Alt ditekan, WPF melaporkannya sebagai Key.System; tombol aslinya ada di SystemKey
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Abaikan kalau yang ditekan baru tombol pendamping saja (Ctrl/Shift/Alt/Win)
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        if (key is Key.Escape or Key.Back or Key.Delete)
        {
            // Esc/Backspace/Delete = hapus shortcut slot ini
            slot.Key = Key.None;
            slot.Mods = ModifierKeys.None;
        }
        else
        {
            slot.Key = key;                  // tombol utama
            slot.Mods = Keyboard.Modifiers;  // tombol pendamping yang sedang ditahan
        }
        ApplyHotkey(slot);
    }

    // Kotak shortcut "Stop Semua": menangkap tombol yang di tekan
    private void StopAllHotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled= true; // Cegah tombol diketik dalam kotak

        // Kalau Alt ditekan, WPF melaporkan sebagai Key.System;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Abaikan kalau yang ditekan baru timbol pendamping aja
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        if (key is Key.Escape or Key.Back or Key.Delete)
        {
            _app.StopAllkey = Key.None;                 // Hapus semua shortcut
            _app.StopAllMods = ModifierKeys.None;
        }
        else
        {
            _app.StopAllkey = key;                      // Tombol utama
            _app.StopAllMods = Keyboard.Modifiers;      // Tombol pendamping yang sedang di tahan
        }

        ApplyStopAllHotkey();
        _app.Save();
        
    }

    // Dipanggil saat jendela ditutup
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _saveTimer.Stop();
        SettingsStore.Save(_slots);   // simpan terakhir kali, supaya perubahan terakhir tidak hilang
        _hotkeys?.Dispose();          // lepas semua shortcut dari Windows
        _server.StopAsync().GetAwaiter().GetResult();
    }
}