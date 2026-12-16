using System.Collections.ObjectModel;   // ObservableCollection
using System.ComponentModel;            // CancelEventArgs
using System.IO;
using System.Media;
using System.Runtime.InteropServices;   // DllImport, Marshal (untuk kunci proporsi jendela)
using System.Text.Json;                 // JsonDocument: membaca pesan JSON dari overlay
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;           // HwndSource, WindowInteropHelper
using System.Windows.Media;             // Brush
using System.Windows.Media.Animation;   // DoubleAnimation (animasi splash)
using System.Windows.Threading;         // DispatcherTimer
using static Wimoo.Services.SlotData;       // supaya SettingsStore bisa dipanggil langsung

// Remote
using System.Net;                       // IP Address
using System.Net.NetworkInformation;    // Mencari alamat ip pc
using System.Net.Sockets;               // Address family
using System.Windows.Media.Imaging;
using Wimoo.Services;
using Wimoo.Models;     // Membuat thumbnail untuk hp

namespace Wimoo;

public partial class MainWindow : Window
{
    private readonly OverlayServer _server = new();                       // server lokal untuk OBS
    private readonly ObservableCollection<VideoSlot> _slots = new();      // daftar 8 slot
    private readonly AppSettings _app = AppSettings.Load();               // pengaturan global (shortcut Stop semua)
    private const int StopAllHotkeyId = 100;                              // nomor shortcut Stop semua (slot memakai 1-8)
    //private const int ToggleHotkeyId = 101;   // nomor shortcut "Toggle shortcuts"
    private HotkeyManager? _hotkeys;                                      // pengelola shortcut global

    // Url untuk menghubungkan hp (url remote)
    private string _remoteUrl = "";

    // Timer penunda simpan: simpan baru jalan kalau 0,5 detik tidak ada perubahan lagi
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private bool _hasSavedSettings;   // true kalau ada file pengaturan dari sesi sebelumnya
    private bool _applying;           // true saat menerapkan hasil editor, supaya tidak mengirim banyak pesan sekaligus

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

            // Kalau file video sudah dipindah/dihapus, slot kembali kosong
            if (d.FilePath != null && !File.Exists(d.FilePath)) d.FilePath = null;

            _slots[d.Index].ApplyFrom(d);
        }

        // 3. Pasang "pendengar" perubahan SETELAH memuat, supaya proses memuat tidak memicu simpan
        foreach (var slot in _slots)
        {
            slot.SettingsChanged += OnSlotSettingsChanged;   // volume/chroma/filter/dll berubah -> kirim ke overlay

            // Perubahan data -> simpan. Status "sedang diputar", durasi, dan thumbnail
            // dikecualikan karena sifatnya sementara dan tidak perlu disimpan.
            slot.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(VideoSlot.IsPlaying) or nameof(VideoSlot.DurationText)
                                   or nameof(VideoSlot.Thumbnail) or nameof(VideoSlot.ThumbBrush)) return;
                ScheduleSave();
            };
        }

        // 4. Saat timer habis, simpan ke file
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SettingsStore.Save(_slots);
        };

        // 5. Tampilkan daftar slot di UI
        SlotList.ItemsSource = _slots;

        // 6. Beri tahu server cara mencari file video dari nomor slot
        _server.ResolvePath = id => id >= 0 && id < _slots.Count ? _slots[id].FilePath : null;

        // Hubungkan server dengan fitur remote hp
        _server.RemoteKey = _app.RemoteKey;
        _server.RemoteSnapshot = BuildRemoteSnapshot;
        _server.RemoteThumbnail = BuildRemoteThumb;
        _server.RemotePlay = id => Dispatcher.InvokeAsync(() =>
        {
            if (id >= 0 && id < _slots.Count) _ = PlaySlot(_slots[id]);
        });

        _server.RemoteStop = id => Dispatcher.InvokeAsync(() =>
        {
            if (id >= 0 && id < _slots.Count) _ = StopSlot(_slots[id]);
        });

        _server.RemoteStopAll = () => Dispatcher.InvokeAsync(() => { _ = StopAllAsync(); });

        // 7. Tampilkan URL overlay dan status awal
        OverlayUrlBox.Text = $"http://127.0.0.1:{OverlayServer.Port}/overlay.html";
        UpdateStatus(0);

        // Saat jumlah overlay tersambung berubah: perbarui status, dan kalau tidak ada yang tersambung,
        // anggap tidak ada video yang sedang diputar
        _server.ClientsChanged += n => Dispatcher.InvokeAsync(() =>
        {
            UpdateStatus(n);
            if (n == 0) foreach (var s in _slots) s.IsPlaying = false;
        });

        // Terima laporan dari overlay ("slot X mulai diputar / berhenti")
        _server.MessageReceived += OnOverlayMessage;

        // 8. Baca durasi dan buat thumbnail untuk video yang sudah tersimpan
        foreach (var slot in _slots)
        {
            ProbeDuration(slot);
            LoadThumbnail(slot);
        }

        // 9. Setelah jendela tampil: rapikan proporsi, jalankan splash, dan nyalakan server
        Loaded += async (_, _) =>
        {
            FitToAspect();             // sesuaikan tinggi jendela dengan proporsi 16:9
            _ = RunSplashAsync();      // splash berjalan sambil server dinyalakan

            try { await _server.StartAsync(_app.RemoteEnabled); }   // nyalakan server (mode jaringan sesuai pengaturan)
            catch (Exception ex)
            {
                MessageBox.Show($"Could not start the overlay server. Is port {OverlayServer.Port} already in use?\n\n{ex.Message}");
            }
            RefreshRemoteUI();   // tampilkan QR dan link kalau remote menyala
        };
    }

    // ===== SPLASH SCREEN =====

    // Tampilkan splash sebentar, lalu pudar dan munculkan tampilan utama.
    // (Kalau kamu punya kode splash sendiri, hapus method ini dan baris "_ = RunSplashAsync();" di atas.)
    private async Task RunSplashAsync()
    {
        await Task.Delay(1600);   // splash tampil minimal 1,6 detik

        // Splash memudar, lalu disembunyikan total supaya tidak menghalangi klik
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fadeOut.Completed += (_, _) => SplashContent.Visibility = Visibility.Collapsed;
        SplashContent.BeginAnimation(OpacityProperty, fadeOut);

        // Tampilan utama muncul pelan-pelan dan baru bisa diklik
        MainContent.IsHitTestVisible = true;
        MainContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)));
    }

    // ===== STATUS KONEKSI =====

    // Ubah warna dan teks status (header dan halaman OBS settings) sesuai jumlah overlay yang tersambung
    private void UpdateStatus(int clients)
    {
        bool ok = clients > 0;

        StatusPill.Background = Hex(ok ? "#E8F7EE" : "#FFF4D6");
        StatusPill.BorderBrush = Hex(ok ? "#BFE5CC" : "#F0D58A");
        StatusDot.Fill = Hex(ok ? "#37B678" : "#E0A526");
        StatusLabel.Text = ok ? "OBS connected" : "Waiting for OBS";

        ObsChip.Background = Hex(ok ? "#E8F7EE" : "#FFF4D6");
        ObsChipText.Text = ok ? "CONNECTED" : "WAITING";
    }

    // Jalan pintas: ubah teks "#RRGGBB" jadi Brush
    private static Brush Hex(string hex) => (Brush)new BrushConverter().ConvertFrom(hex)!;

    // ===== PENYIMPANAN, DURASI, THUMBNAIL =====

    // Dipanggil saat pengaturan slot berubah: kirim ke overlay supaya video yang sedang jalan ikut berubah
    private void OnSlotSettingsChanged(VideoSlot s)
    {
        if (_applying) return;   // sedang menerapkan hasil editor: kirimnya nanti sekali saja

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
            filter = s.Filter
        });

        ScheduleSave();
    }

    // Reset timer: simpan baru terjadi 0,5 detik setelah perubahan terakhir
    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    // Baca durasi video sebuah slot lalu tulis ke lencana kartu (contoh "0:04")
    private void ProbeDuration(VideoSlot slot)
    {
        if (slot.FilePath is null) { slot.DurationText = ""; return; }
        MediaProbe.GetDuration(slot.FilePath, d => slot.DurationText = $"{(int)d.TotalMinutes}:{d.Seconds:00}");
    }

    // Minta thumbnail dari Windows untuk video sebuah slot, lalu pasang di kartu
    private async void LoadThumbnail(VideoSlot slot)
    {
        var path = slot.FilePath;
        if (path is null) { slot.Thumbnail = null; return; }   // slot kosong: tidak ada thumbnail

        var image = await ShellThumbnail.GetAsync(path, 560, 372);

        // Pastikan video di slot ini belum diganti selagi kita menunggu
        if (slot.FilePath == path) slot.Thumbnail = image;
    }

    // ===== LAPORAN DARI OVERLAY =====

    // Membaca laporan dari overlay, bentuknya: {"type":"state","slot":2,"state":"playing"}
    private void OnOverlayMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.GetProperty("type").GetString() != "state") return;   // abaikan jenis pesan lain

            int slot = root.GetProperty("slot").GetInt32();
            bool playing = root.GetProperty("state").GetString() == "playing";

            // Pesan datang dari thread lain, jadi ubah UI lewat Dispatcher
            Dispatcher.InvokeAsync(() =>
            {
                if (slot >= 0 && slot < _slots.Count) _slots[slot].IsPlaying = playing;
            });
        }
        catch
        {
            // Pesan rusak: abaikan saja
        }
    }

    // ===== SHORTCUT =====

    // Dipanggil Windows saat jendela sudah punya "handle" (syarat untuk mendaftarkan hotkey)
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hotkeys = new HotkeyManager(this);

        // Pasang "penjaga" proporsi jendela
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(AspectHook);

        foreach (var slot in _slots)
        {
            // Shortcut awal Ctrl+Alt+1..8 hanya dipasang kalau BELUM ada pengaturan tersimpan
            if (!_hasSavedSettings)
            {
                slot.Key = (Key)((int)Key.D1 + slot.Index);
                slot.Mods = ModifierKeys.Control | ModifierKeys.Alt;
            }
            ApplyHotkey(slot);
        }

        ApplyStopAllHotkey();   // daftarkan shortcut "Stop semua"

        // Daftarkan shortcut "Toggle shortcuts" (selalu aktif), dan sesuaikan tampilan dengan pengaturan tersimpan
        //ApplyToggleHotkey();
        ShortcutsSwitch.IsChecked = _app.ShortcutsEnabled;
        Title = _app.ShortcutsEnabled ? "Wimoo!" : "Wimoo! (shortcuts off)";
    }

    // Daftarkan shortcut sebuah slot ke Windows
    private void ApplyHotkey(VideoSlot slot)
    {
        // Saklar utama mati: lepas shortcut slot ini supaya tombolnya bebas dipakai mengetik
        if (!_app.ShortcutsEnabled) { _hotkeys!.Unregister(slot.Index + 1); return; }

        bool ok = _hotkeys!.Register(slot.Index + 1, slot.Mods, slot.Key, () => _ = PlaySlot(slot));
        if (!ok)
        {
            MessageBox.Show($"The shortcut {slot.HotkeyText} is already used by another program. Try a different combination.");
            slot.Key = Key.None;
            slot.Mods = ModifierKeys.None;
        }
    }

    // Daftarkan shortcut "Stop semua" lalu perbarui teks di kotaknya
    private void ApplyStopAllHotkey()
    {
        if (!_app.ShortcutsEnabled)
        {
            _hotkeys!.Unregister(StopAllHotkeyId);   // saklar mati: lepas dari Windows
        }
        else
        {
            bool ok = _hotkeys!.Register(StopAllHotkeyId, _app.StopAllMods, _app.StopAllKey, () => _ = StopAllAsync());
            if (!ok)
            {
                MessageBox.Show($"The shortcut {AppSettings.Describe(_app.StopAllMods, _app.StopAllKey)} is already in use. Try a different combination.");
                _app.StopAllKey = Key.None;
                _app.StopAllMods = ModifierKeys.None;
            }
        }
        StopAllHotkeyBox.Text = AppSettings.Describe(_app.StopAllMods, _app.StopAllKey);
    }

    // Kotak shortcut "Stop semua": menangkap tombol yang ditekan
    private void StopAllHotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;   // cegah tombol diketik ke dalam kotak

        // Kalau Alt ditekan, WPF melaporkannya sebagai Key.System; tombol aslinya ada di SystemKey
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Abaikan kalau yang ditekan baru tombol pendamping saja
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        if (key is Key.Escape or Key.Back or Key.Delete)
        {
            _app.StopAllKey = Key.None;                 // hapus shortcut
            _app.StopAllMods = ModifierKeys.None;
        }
        else
        {
            _app.StopAllKey = key;                      // tombol utama
            _app.StopAllMods = Keyboard.Modifiers;      // tombol pendamping yang sedang ditahan
        }

        ApplyStopAllHotkey();
        _app.Save();
    }

    // Nyalakan atau matikan SEMUA shortcut
    private void SetShortcutsEnabled(bool on)
    {
        _app.ShortcutsEnabled = on;
        _app.Save();

        // Daftarkan ulang (kalau nyala) atau lepas (kalau mati) semua shortcut
        foreach (var slot in _slots) ApplyHotkey(slot);
        ApplyStopAllHotkey();

        // Sound efek sebagai indikasi on/off status shortcut
        ShortcutsSwitch.IsChecked = on;
        Title = on ? "Wimoo!" : "Wimoo! (shortcuts off)";
        (on ? SystemSounds.Asterisk : SystemSounds.Hand).Play();
    }

    // Saklar "Enable shortcuts" diklik
    private void ShortcutsSwitch_Click(object sender, RoutedEventArgs e)
        => SetShortcutsEnabled(ShortcutsSwitch.IsChecked == true);

    // ===== PERINTAH KE OVERLAY =====

    // Kirim perintah "play" ke overlay untuk sebuah slot
    private Task PlaySlot(VideoSlot slot)
    {
        if (slot.FilePath is null) return Task.CompletedTask;   // slot kosong: tidak ada yang diputar
        return _server.BroadcastAsync(new
        {
            type = "play",
            slot = slot.Index,
            url = $"/media/{slot.Index}",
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
            filter = slot.Filter
        });
    }

    // Hentikan video di satu slot
    private Task StopSlot(VideoSlot slot) => _server.BroadcastAsync(new { type = "stop", slot = slot.Index });

    // Hentikan semua video
    private Task StopAllAsync() => _server.BroadcastAsync(new { type = "stopall" });

    // ===== EVENT KARTU =====

    // Ambil slot dari tombol yang diklik (setiap kartu terhubung ke satu VideoSlot)
    private static VideoSlot SlotOf(object sender) => (VideoSlot)((FrameworkElement)sender).DataContext;

    // Khusus item menu: slot bisa diambil dari item itu sendiri, atau dari tombol "•••" yang membukanya
    private static VideoSlot? SlotFromMenu(object sender)
    {
        if (sender is FrameworkElement fe && fe.DataContext is VideoSlot s) return s;
        if (sender is MenuItem mi
            && ItemsControl.ItemsControlFromItemContainer(mi) is ContextMenu cm
            && cm.PlacementTarget is FrameworkElement target)
            return target.DataContext as VideoSlot;
        return null;
    }

    // Klik area gambar kartu: putar video
    private async void Play_Click(object sender, RoutedEventArgs e) => await PlaySlot(SlotOf(sender));

    // Klik kartu kosong: tambah video
    private void AddCard_Click(object sender, RoutedEventArgs e) => OpenEditor(SlotOf(sender));

    // Klik tombol "•••": buka menu kartu
    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.ContextMenu != null)
        {
            b.ContextMenu.PlacementTarget = b;
            b.ContextMenu.IsOpen = true;
        }
    }

    // Menu: Edit
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (SlotFromMenu(sender) is { } slot) OpenEditor(slot);
    }

    // Menu: Stop
    private async void StopItem_Click(object sender, RoutedEventArgs e)
    {
        if (SlotFromMenu(sender) is { } slot) await StopSlot(slot);
    }

    // Menu: Remove video (kosongkan slot, pengaturan lain tetap)
    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (SlotFromMenu(sender) is not { } slot) return;
        await StopSlot(slot);
        slot.FilePath = null;
        slot.DisplayName = null;
        slot.DurationText = "";
        slot.Thumbnail = null;
    }

    // ===== EDITOR MODAL =====

    // Buka editor modal untuk menambah/mengedit video di sebuah slot
    private void OpenEditor(VideoSlot slot)
    {
        // Editor bekerja pada salinan (draft) supaya tombol Cancel benar-benar membatalkan
        var win = new SlotEditorWindow(slot.ToData(), isNew: !slot.HasVideo) { Owner = this };

        DimLayer.Visibility = Visibility.Visible;     // gelapkan jendela utama
        bool? saved = win.ShowDialog();               // tampilkan modal, tunggu sampai ditutup
        DimLayer.Visibility = Visibility.Collapsed;   // terangkan lagi
        if (saved != true) return;                    // dibatalkan: tidak ada yang berubah

        // Terapkan hasil edit ke slot. Pesan ke overlay dikirim SEKALI di bawah, bukan per properti.
        _applying = true;
        slot.ApplyFrom(win.Draft);
        _applying = false;

        OnSlotSettingsChanged(slot);   // kirim pengaturan baru ke overlay + jadwalkan simpan
        ApplyHotkey(slot);             // daftarkan shortcut baru ke Windows
        ProbeDuration(slot);           // perbarui durasi di kartu
        LoadThumbnail(slot);           // perbarui thumbnail di kartu
    }

    // ===== TAB DAN TOMBOL LAIN =====

    // Ganti halaman saat tab diklik
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (BoardView == null || ObsView == null || RemoteView == null) return;   // masih proses pembuatan jendela

        BoardView.Visibility = TabBoard.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ObsView.Visibility = TabObs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        RemoteView.Visibility = TabRemote.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // Tombol Copy: salin URL overlay ke clipboard
    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(OverlayUrlBox.Text); }
        catch { return; }   // clipboard kadang sedang dipakai program lain; abaikan saja

        CopyBtn.Content = "Copied!";
        await Task.Delay(1500);
        CopyBtn.Content = "Copy";
    }

    // ===== KUNCI PROPORSI JENDELA =====

    // Ukuran "desain" area isi. Rasio inilah (16:9) yang dikunci saat jendela ditarik.
    private const double DesignW = 1280, DesignH = 720;

    // Pesan Windows yang dikirim terus-menerus selama jendela sedang ditarik ukurannya
    private const int WM_SIZING = 0x0214;

    // Kode sisi/sudut mana yang sedang ditarik (dikirim bersama pesan WM_SIZING)
    private const int WMSZ_TOP = 3, WMSZ_TOPLEFT = 4, WMSZ_TOPRIGHT = 5, WMSZ_BOTTOM = 6;

    // Persegi panjang (kiri, atas, kanan, bawah) dalam piksel, format bawaan Windows
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    // Dipanggil Windows setiap kali jendela sedang ditarik. Kita koreksi ukurannya
    // supaya lebar dan tinggi area isi selalu mengikuti rasio 16:9.
    private IntPtr AspectHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_SIZING) return IntPtr.Zero;   // abaikan pesan lain

        var rect = Marshal.PtrToStructure<RECT>(lParam);   // ukuran yang "diminta" pengguna saat ini
        int edge = wParam.ToInt32();                       // sisi atau sudut yang sedang ditarik

        // Hitung tebal judul + bingkai jendela (selisih ukuran luar dengan area isi),
        // karena rasio hanya berlaku untuk area isi.
        GetWindowRect(hwnd, out var win);
        GetClientRect(hwnd, out var client);
        int extraW = (win.Right - win.Left) - (client.Right - client.Left);
        int extraH = (win.Bottom - win.Top) - (client.Bottom - client.Top);

        double ratio = DesignW / DesignH;
        int clientW = (rect.Right - rect.Left) - extraW;
        int clientH = (rect.Bottom - rect.Top) - extraH;

        if (edge is WMSZ_TOP or WMSZ_BOTTOM)
        {
            // Pengguna menarik sisi atas/bawah: lebar menyesuaikan tinggi
            rect.Right = rect.Left + (int)Math.Round(clientH * ratio) + extraW;
        }
        else
        {
            // Pengguna menarik sisi kiri/kanan atau sudut: tinggi menyesuaikan lebar
            int newH = (int)Math.Round(clientW / ratio) + extraH;
            if (edge is WMSZ_TOPLEFT or WMSZ_TOPRIGHT) rect.Top = rect.Bottom - newH;   // sudut atas: geser sisi atas
            else rect.Bottom = rect.Top + newH;                                         // lainnya: geser sisi bawah
        }

        Marshal.StructureToPtr(rect, lParam, false);   // tulis ukuran yang sudah dikoreksi
        handled = true;
        return new IntPtr(1);                          // 1 = "pesan sudah saya tangani"
    }

    // Saat pertama dibuka, sesuaikan tinggi jendela supaya area isinya persis berproporsi 16:9
    private void FitToAspect()
    {
        if (Content is not FrameworkElement root) return;
        double extraW = ActualWidth - root.ActualWidth;    // tebal bingkai kiri-kanan
        double extraH = ActualHeight - root.ActualHeight;  // tebal judul + bingkai atas-bawah
        Height = (ActualWidth - extraW) * DesignH / DesignW + extraH;
    }

    // ===== PENUTUPAN =====

    // Dipanggil saat jendela ditutup
    // Dipanggil saat jendela ditutup
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _saveTimer.Stop();
        SettingsStore.Save(_slots);   // simpan terakhir kali, supaya perubahan terakhir tidak hilang
        _hotkeys?.Dispose();          // lepas semua shortcut dari Windows

        // Matikan server di thread lain dan tunggu paling lama 3 detik, supaya penutupan tidak tersendat
        try { Task.Run(() => _server.StopAsync()).Wait(TimeSpan.FromSeconds(3)); }
        catch { }
    }

    // ===== REMOTE HP =====

    // Daftar video yang dikirim ke halaman remote di HP.
    // Dipanggil dari thread server, jadi pembacaannya dijalankan di thread UI lewat Dispatcher.
    private object? BuildRemoteSnapshot()
    {
        return Dispatcher.Invoke<object?>(
            () => _slots.Select(s => new
            {
                index = s.Index,
                title = s.Title,
                hasVideo = s.HasVideo,
                playing = s.IsPlaying,
                duration = s.DurationText,
                // Nomor "versi" thumbnail: berubah kalau gambarnya berganti, supaya HP memuat ulang gambarnya
                thumbVersion = s.Thumbnail == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s.Thumbnail)
            }).ToList(),
            DispatcherPriority.Normal, CancellationToken.None, TimeSpan.FromSeconds(1));
    }

    // Gambar thumbnail (JPEG) sebuah slot untuk ditampilkan di HP
    private byte[]? BuildRemoteThumb(int id)
    {
        return Dispatcher.Invoke<byte[]?>(
            () =>
            {
                if (id < 0 || id >= _slots.Count) return null;
                if (_slots[id].Thumbnail is not BitmapSource source) return null;

                try
                {
                    // JPEG tidak mendukung transparansi, jadi ubah dulu ke format tanpa alpha
                    var rgb = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
                    var encoder = new JpegBitmapEncoder { QualityLevel = 80 };
                    encoder.Frames.Add(BitmapFrame.Create(rgb));

                    using var ms = new MemoryStream();
                    encoder.Save(ms);
                    return ms.ToArray();
                }
                catch
                {
                    return null;
                }
            },
            DispatcherPriority.Normal, CancellationToken.None, TimeSpan.FromSeconds(1));
    }

    // Cari alamat IP PC di jaringan rumah (contoh 192.168.1.5)
    private static string? GetLanIp()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;   // adapter harus aktif
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            var props = ni.GetIPProperties();

            // Hanya adapter yang punya gateway (benar-benar terhubung ke router), supaya adapter virtual terlewat
            bool hasGateway = props.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            if (!hasGateway) continue;

            var ip = props.UnicastAddresses
                .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
            if (ip != null) return ip.ToString();
        }
        return null;
    }

    // Perbarui halaman "Phone remote": saklar, link, dan kode QR
    public void RefreshRemoteUI()
    {
        bool on = _app.RemoteEnabled;

        // Remote mati / nyala = untuk ui berganti
        RemoteIntroCard.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        RemoteConnectedCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

        if (!on)
        {
            _remoteUrl = "";
            RemoteUrlBox.Text = "";
            QrImage.Source = null;
            return;
        }

        var ip = GetLanIp();
        if (ip == null )
        {
            // PC tidak punya jaringan / pc offline
            _remoteUrl = "";
            RemoteUrlBox.Text = "";
            QrImage.Source = null;
            RemoteNoNetwork.Visibility = Visibility.Visible;
            return;
        }

        RemoteNoNetwork.Visibility = Visibility.Collapsed;
        _remoteUrl = $"http://{ip}:{OverlayServer.Port}/remote.html?key={_app.RemoteKey}";
        RemoteUrlBox.Text = _remoteUrl;
        QrImage.Source = QrHelper.Create(_remoteUrl);
        UpdateRemoteChip();
    }

    private void UpdateRemoteChip()
    {
        bool connected = (DateTime.UtcNow - _server.LastRemoteSeen).TotalSeconds < 4;

        RemoteChip.Background = Hex(connected ? "#E8F7EE" : "#FFF4D6");
        RemoteChip.BorderBrush = Hex(connected ? "#BFE5CC" : "#F0D58A");
        RemoteChipDot.Fill = Hex(connected ? "#37B678" : "#E0A526");
        RemoteChipText.Foreground = Hex(connected ? "#1E7A4A" : "#8A6A00");
        RemoteChipText.Text = connected ? "CONNECTED" : "WAITING";

        RemoteHeadline.Text = connected ? "Phone connected" : "Scan with your phone camera";
        RemoteDesc.Text = connected
            ? "Tap any video on your phone to play it here."
            : "Open the link that appears, and Videocard will connect automatically.";
    }

    // Nyalakan atau matika remote
    // Nyalakan atau matikan remote (server dimulai ulang dengan mode jaringan yang sesuai)
    private async Task SetRemoteEnabledAsync(bool on)
    {
        // Tanda "sedang bekerja": kursor berputar dan halaman tidak bisa diklik sampai selesai
        RemoteView.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.Wait;

        try
        {
            _app.RemoteEnabled = on;
            _app.Save();

            try
            {
                // Overlay di OBS tersambung kembali otomatis dalam sekitar 1 detik.
                await _server.RestartAsync(on);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not change remote access.\n\n{ex.Message}");
                _app.RemoteEnabled = false;
                _app.Save();
                try { await _server.RestartAsync(false); } catch { }
            }

            RefreshRemoteUI();
        }
        finally
        {
            // Selalu kembalikan kursor dan halaman, apa pun yang terjadi
            Mouse.OverrideCursor = null;
            RemoteView.IsEnabled = true;
        }
    }

    // tombol remote
    private async void RemoteConnect_Click(object sender, RoutedEventArgs e) => await SetRemoteEnabledAsync(true);

    private async void RemoteEnd_Click(object sender, RoutedEventArgs e) => await SetRemoteEnabledAsync(false);

    private async void ResetRemoteKey_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show("Create a new link? Phones using the old link will stop working.",
            "Wimoo", MessageBoxButton.YesNo);

        if (answer != MessageBoxResult.Yes) return;

        _app.RemoteKey = AppSettings.NewKey();
        _app.Save();
        _server.RemoteKey = _app.RemoteKey;
        RefreshRemoteUI();
    }

    private async void RemoteCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_remoteUrl.Length == 0) return;

        try { Clipboard.SetText(_remoteUrl); }
        catch { return; } // clipboard kadang sedang dipakai, kalau dipakai abaikan saja

        RemoteCopyBtn.Content = "Copied!";
        await Task.Delay(1500);
        RemoteCopyBtn.Content = "Copy";
    }

    // Tombol kecil di kiri bawah gambar kartu: kalau video sedang diputar, hentikan; kalau tidak, putar
    private async void PlayStop_Click(object sender, RoutedEventArgs e)
    {
        var slot = SlotOf(sender);   // slot milik kartu ini

        if (slot.IsPlaying) await StopSlot(slot);   // sedang diputar -> hentikan (dengan transisi keluarnya)
        else await PlaySlot(slot);                  // belum diputar -> putar
    }
}