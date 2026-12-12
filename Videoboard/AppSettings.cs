using System.IO;        // Untuk File Dan Path
using System.Text.Json; // Untuk mengubah data jadi Json
using System.Text.Json.Serialization;   // Untuk Simpan Key
using System.Windows.Input; // Untuk tipe Key dan ModifiersKey

namespace Videoboard;

public class AppSettings
{
    // Shortcut untuk "Stop Semua"
    public Key StopAllKey { get; set; } = Key.D0;
    public ModifierKeys StopAllMods { get; set; } = ModifierKeys.Control | ModifierKeys.Alt;

    // Lokasi file tempat simpen settings / JSON
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Videoboard");
    private static readonly string SettingsFile = Path.Combine(Folder, "app.json");

    // Opsi JSON : Enak dibaca manusia
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    // Muat dari file. Kalau belum ada atau rusak, pakai ini
    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return new();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile), Options) ?? new();
        }
        catch
        {
            return new(); // File rusak : mulai dari bawaan daripada crash
        }
    }

    // Simpan ke file
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, Options));
        }
        catch { }
    }

    // Ubah kombinasi tombol jadi teks yang enak dibaca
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