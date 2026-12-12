using Microsoft.Win32;      // OpenFileDialog
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace Videoboard;

// SlotEditorWindow = jendela modal untuk menambah/mengedit satu video.
// Jendela ini bekerja pada "draft" (salinan data), sehingga tombol Cancel benar-benar membatalkan.
public partial class SlotEditorWindow : Window
{
    // Hasil edit. Dibaca oleh MainWindow setelah pengguna menekan Save.
    public SlotData Draft { get; }

    public SlotEditorWindow(SlotData draft, bool isNew)
    {
        InitializeComponent();

        Draft = draft;
        DataContext = draft;   // semua {Binding ...} di XAML membaca dan menulis ke draft ini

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
        // Diisi lewat kotaknya, supaya tampilan dan data draft sama-sama ikut berubah.
        if (string.IsNullOrWhiteSpace(NameBox.Text))
            NameBox.Text = Path.GetFileNameWithoutExtension(dlg.FileName);

        RefreshFileInfo();
    }

    // Perbarui tulisan di kotak file: nama, ukuran, dan format
    private void RefreshFileInfo()
    {
        if (Draft.FilePath is { } p && File.Exists(p))
        {
            double mb = new FileInfo(p).Length / 1024.0 / 1024.0;
            FileTitle.Text = Path.GetFileName(p);
            FileSub.Text = $"{mb:0.0} MB · {Path.GetExtension(p).TrimStart('.').ToUpper()}";
            BrowseBtn.Content = "Change";
        }
        else
        {
            FileTitle.Text = "Choose a video file";
            FileSub.Text = "MP4 or WebM";
            BrowseBtn.Content = "Browse";
        }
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
}