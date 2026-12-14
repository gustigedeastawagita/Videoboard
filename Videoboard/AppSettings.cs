using System.IO;                       // File dan Path
using System.Text.Json;                // mengubah data jadi teks JSON dan sebaliknya
using System.Text.Json.Serialization;  // JsonStringEnumConverter (simpan Key sebagai nama)
using System.Windows.Input;            // tipe Key dan ModifierKeys
using System.Security.Cryptography;    // RandomNumberGenerator : membuat kunci acak
namespace Videoboard;

// AppSettings = pengaturan yang berlaku untuk seluruh app (bukan per slot)
public class AppSettings
{
    // Shortcut untuk "Stop semua". Bawaan: Ctrl+Alt+0
    public Key StopAllKey { get; set; } = Key.D0;
    public ModifierKeys StopAllMods { get; set; } = ModifierKeys.Control | ModifierKeys.Alt;

    // Saklar : untuk toggle fitur shortcut
    public bool ShortcutsEnabled { get; set; } = true;

    // Remote lewat hp
    public bool RemoteEnabled { get; set; } // Aktifkan untuk server ke hp
    public string RemoteKey { get; set; } = ""; // Key rahasia untuk link ke hp
    // Membuat kunci acak
    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    // Lokasi file: C:\Users\NamaKamu\AppData\Roaming\Videoboard\app.json
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Videoboard");
    private static readonly string SettingsFile = Path.Combine(Folder, "app.json");

    // Opsi JSON: rapi dibaca manusia, dan enum ditulis sebagai nama (bukan angka)
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    // Muat dari file. Kalau belum ada atau rusak, pakai nilai bawaan.
    public static AppSettings Load()
    {
        AppSettings settings;
        try
        {
            settings = File.Exists(SettingsFile)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile), Options) ?? new AppSettings()
                : new AppSettings();
        }
        catch
        {
            settings = new AppSettings();   // file rusak: mulai dari bawaan daripada crash
        }

        // buat kunci acak lalu simpan
        if (string.IsNullOrEmpty(settings.RemoteKey))
        {
            settings.RemoteKey = NewKey();
            settings.Save();
        }

        return settings;
    }

    // Simpan ke file. Kalau gagal, app tidak boleh crash.
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, Options));
        }
        catch { }
    }

    // Ubah kombinasi tombol jadi teks yang enak dibaca, contoh: "Ctrl+Alt+D0"
    public static string Describe(ModifierKeys mods, Key key)
    {
        if (key == Key.None) return "(klik, lalu tekan tombol)";
        var s = "";
        if (mods.HasFlag(ModifierKeys.Control)) s += "Ctrl+";
        if (mods.HasFlag(ModifierKeys.Alt)) s += "Alt+";
        if (mods.HasFlag(ModifierKeys.Shift)) s += "Shift+";
        if (mods.HasFlag(ModifierKeys.Windows)) s += "Win+";
        return s + key;
    }
}