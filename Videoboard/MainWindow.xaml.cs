using Microsoft.Win32;                 // OpenFileDialog
using System.Collections.ObjectModel;  // ObservableCollection
using System.ComponentModel;           // CancelEventArgs
using System.IO;
using System.Windows;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;            // Brush
using System.Windows.Threading;        // DispatcherTimer
using static Videoboard.SlotData;      // supaya SettingsStore bisa dipanggil langsung
using System.Threading.Tasks;
using System.Windows.Media.Animation;

namespace Videoboard;

public partial class MainWindow : Window
{
    private readonly OverlayServer _server = new();                       // server lokal untuk OBS
    private readonly ObservableCollection<VideoSlot> _slots = new();      // daftar 8 slot
    private readonly AppSettings _app = AppSettings.Load();               // pengaturan global (shortcut Stop semua)
    private const int StopAllHotkeyId = 100;                              // nomor shortcut Stop semua (slot memakai 1-8)
    private HotkeyManager? _hotkeys;                                      // pengelola shortcut global

    // Timer penunda simpan: simpan baru jalan kalau 0,5 detik tidak ada perubahan lagi
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _hasSavedSettings;   // true kalau ada file pengaturan dari sesi sebelumnya
    private bool _applying;   // true saat menerapkan hasil editor, supaya tidak mengirim banyak pesan sekaligus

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
            slot.SettingsChanged += OnSlotSettingsChanged;    // volume/mute/chroma/dll berubah -> kirim ke overlay
            // Perubahan data -> simpan. Status "sedang diputar" dan durasi dikecualikan karena tidak perlu disimpan.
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

        // 7. Tampilkan URL overlay dan status awal; perbarui status saat overlay tersambung/terputus
        OverlayUrlBox.Text = $"http://localhost:{OverlayServer.Port}/overlay.html";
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

        // 8. Baca durasi video yang sudah tersimpan (untuk lencana di kartu)
        foreach (var slot in _slots)
        {
            ProbeDuration(slot);     // baca durasi
            LoadThumbnail(slot);     // buat thumbnail
        }

        // 9. Setelah jendela tampil, jalankan server
        Loaded += async (_, _) =>
        {
            try {
                await _server.StartAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not start the overlay server. Is port {OverlayServer.Port} already in use?\n\n{ex.Message}");
            }

            await ShowMainContentAsync();
        };
    }

    // ===== STATUS KONEKSI =====

    // Ubah warna dan teks status (header dan halaman OBS settings) sesuai jumlah overlay yang tersambung
    private void UpdateStatus(int clients)
    {
        bool ok = clients > 0;

        StatusPill.Background = Brush(ok ? "#E8F7EE" : "#FFF4D6");
        StatusPill.BorderBrush = Brush(ok ? "#BFE5CC" : "#F0D58A");
        StatusDot.Fill = Brush(ok ? "#37B678" : "#E0A526");
        StatusLabel.Text = ok ? "OBS connected" : "Waiting for OBS";

        ObsChip.Background = Brush(ok ? "#E8F7EE" : "#FFF4D6");
        ObsChipText.Text = ok ? "CONNECTED" : "WAITING";
    }

    // Jalan pintas: ubah teks "#RRGGBB" jadi Brush
    private static Brush Brush(string hex) => (Brush)new BrushConverter().ConvertFrom(hex)!;

    // ===== PENYIMPANAN =====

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

    // Membaca laporan dari overlay, bentuknya: {"type":"state","slot":2,"state":"playing"}
    private void OnOverlayMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.GetProperty("type").GetString() != "state") return; // abaikan jenis pesan lain

            int slot = root.GetProperty("slot").GetInt32();
            bool playing = root.GetProperty("state").GetString() == "playing";

            // Pesan datang dari thread lain, jadi ubah ui lewat dispatcher
            Dispatcher.InvokeAsync(() =>
            {
                if (slot >= 0 && slot < _slots.Count) _slots[slot].IsPlaying = playing;
            });
        }
        catch
        {
            // Pesan rusak, abaikan saja
        }
    }

    // ===== SHORTCUT =====

    // Dipanggil Windows saat jendela sudah punya "handle" (syarat untuk mendaftarkan hotkey)
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hotkeys = new HotkeyManager(this);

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
    }

    // Daftarkan shortcut sebuah slot ke Windows
    private void ApplyHotkey(VideoSlot slot)
    {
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
        bool ok = _hotkeys!.Register(StopAllHotkeyId, _app.StopAllMods, _app.StopAllKey, () => _ = StopAllAsync());
        if (!ok)
        {
            MessageBox.Show($"The shortcut {AppSettings.Describe(_app.StopAllMods, _app.StopAllKey)} is already in use. Try a different combination.");
            _app.StopAllKey = Key.None;
            _app.StopAllMods = ModifierKeys.None;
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

    // ===== TAB, TOMBOL LAIN =====

    // Ganti halaman saat tab diklik
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (BoardView == null || ObsView == null) return;   // masih proses pembuatan jendela

        BoardView.Visibility = TabBoard.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ObsView.Visibility = TabObs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // Tombol Copy: salin URL overlay ke clipboard
    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(OverlayUrlBox.Text);
        CopyBtn.Content = "Copied!";
        await Task.Delay(1500);
        CopyBtn.Content = "Copy";
    }

    // Dipanggil saat jendela ditutup
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _saveTimer.Stop();
        SettingsStore.Save(_slots);   // simpan terakhir kali, supaya perubahan terakhir tidak hilang
        _hotkeys?.Dispose();          // lepas semua shortcut dari Windows
        _server.StopAsync().GetAwaiter().GetResult();
    }

    private async Task ShowMainContentAsync()
    {
        // Biarkan splash tampil sebentar
        await Task.Delay(1200);

        var duration = TimeSpan.FromMilliseconds(600);

        // UI utama muncul dari transparan menjadi terlihat
        MainContent.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration));

        // Splash menghilang
        SplashContent.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(1, 0, duration));

        // Tunggu animasi selesai
        await Task.Delay(duration);

        // Pastikan UI utama benar-benar terlihat
        MainContent.BeginAnimation(UIElement.OpacityProperty, null);
        MainContent.Opacity = 1;

        // Hilangkan splash sepenuhnya
        SplashContent.Visibility = Visibility.Collapsed;

        // Aktifkan interaksi UI utama
        MainContent.IsHitTestVisible = true;
    }
}