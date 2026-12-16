using Microsoft.Win32;      // OpenFileDialog
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;   // RadioButton
using System.Windows.Media;
using Wimoo.Services;
using Wimoo.Models;      // ImageBrush, Stretch

namespace Wimoo;

// SlotEditorWindow = modal untuk menambah/mengedit masing masing video (slot).
public partial class SlotEditorWindow : Window
{
    public SlotData Draft { get; }

    public SlotEditorWindow(SlotData draft, bool isNew)
    {
        InitializeComponent();

        Draft = draft;
        DataContext = draft;   // semua {Binding ...} di XAML membaca dan menulis ke draft ini

        // Tandai chip filter yang sesuai dengan pilihan tersimpan
        foreach (var rb in FilterPanel.Children.OfType<RadioButton>())
            rb.IsChecked = (string)rb.Tag == (draft.Filter ?? "none");

        SlotLabel.Text = $"SLOT {draft.Index + 1}";
        TitleText.Text = isNew ? "Add a video" : "Edit video";

        RefreshFileInfo();
        RefreshHotkeyBox();
    }

    // ===== FILE =====

    // Tombol Browse / Change: pilih file video
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Video|*.mp4;*.webm" };
        if (dlg.ShowDialog(this) != true) return;

        Draft.FilePath = dlg.FileName;

        // Kalau nama tampilan masih kosong, isi otomatis dengan nama file (tanpa ekstensi).
        if (string.IsNullOrWhiteSpace(NameBox.Text))
            NameBox.Text = Path.GetFileNameWithoutExtension(dlg.FileName);

        RefreshFileInfo();
    }

    // Perbarui tulisan dan gambar di kotak file: nama, ukuran, format, dan thumbnail
    private void RefreshFileInfo()
    {
        // Kembalikan ke tampilan awal (ikon panah) dulu
        FileThumbBox.Background = (Brush)FindResource("PurpleSoftBrush");
        UploadIcon.Visibility = Visibility.Visible;

        if (Draft.FilePath is { } p && File.Exists(p))
        {
            double mb = new FileInfo(p).Length / 1024.0 / 1024.0;
            FileTitle.Text = Path.GetFileName(p);
            FileSub.Text = $"{mb:0.0} MB · {Path.GetExtension(p).TrimStart('.').ToUpper()}";
            BrowseBtn.Content = "Change";
            LoadFileThumb(p);   // ambil thumbnail
        }
        else
        {
            FileTitle.Text = "Choose a video file";
            FileSub.Text = "MP4 or WebM";
            BrowseBtn.Content = "Browse";
        }
    }

    // Dipanggil saat salah satu chip filter dipilih
    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (Draft == null) return;   // jendela masih dalam proses dibuat
        if (sender is RadioButton rb && rb.Tag is string f) Draft.Filter = f;
    }

    // Pasang thumbnail video di kotak file (menggantikan ikon panah)
    private async void LoadFileThumb(string path)
    {
        var image = await ShellThumbnail.GetAsync(path, 148, 112);

        // Pastikan file yang dipilih belum berganti selagi menunggu
        if (image == null || Draft.FilePath != path) return;

        FileThumbBox.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        UploadIcon.Visibility = Visibility.Collapsed;
    }

    // ===== SHORTCUT =====

    // Perbarui teks di kotak shortcut
    private void RefreshHotkeyBox() => HotkeyBox.Text = AppSettings.Describe(Draft.Mods, Draft.Key);

    // Kotak shortcut: menangkap kombinasi tombol yang ditekan
    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;   // cegah tombol diketik ke dalam kotak

        // Kalau Alt ditekan, WPF melaporkannya sebagai Key.System; tombol aslinya ada di SystemKey
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Abaikan kalau yang ditekan baru tombol pendamping saja (Ctrl/Shift/Alt/Win)
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        if (key is Key.Escape or Key.Back or Key.Delete)
        {
            Draft.Key = Key.None;                 // hapus shortcut
            Draft.Mods = ModifierKeys.None;
        }
        else
        {
            Draft.Key = key;                      // tombol utama
            Draft.Mods = Keyboard.Modifiers;      // tombol pendamping yang sedang ditahan
        }
        RefreshHotkeyBox();
    }

    // ===== LAIN-LAIN =====

    // Kotak durasi: hanya terima angka
    private void NumberOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(char.IsDigit);
    }

    // Seret header untuk memindahkan jendela (karena jendela tanpa bingkai)
    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    // Tombol Esc = batal
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
    }

    // Tombol Cancel / X: tutup tanpa menyimpan
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    // Tombol Save video: periksa dulu, lalu tutup dengan hasil "disimpan"
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Draft.FilePath is null || !File.Exists(Draft.FilePath))
        {
            MessageBox.Show(this, "Please choose a video file first.");
            return;
        }

        // Nama kosong: pakai nama file
        if (string.IsNullOrWhiteSpace(Draft.DisplayName))
            Draft.DisplayName = Path.GetFileNameWithoutExtension(Draft.FilePath);

        DialogResult = true;
    }

    // Tombol "Reset position": ukuran penuh layar dan tepat di tengah
    private void ResetLayout_Click(object sender, RoutedEventArgs e)
    {
        // Slider terikat ke data draft, jadi mengisi nilainya dari kode otomatis ikut menulis ke draft
        SizeSlider.Value = 100;
        PosXSlider.Value = 50;
        PosYSlider.Value = 50;
    }
}