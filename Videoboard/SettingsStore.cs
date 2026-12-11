using System.IO; // Untuk File dan Path
using System.Text.Json; // Untuk mengubah data jadi text (json)
using System.Text.Json.Serialization; // Untuk JsonStringEnumConverter (menyimpan Key sebagai nama, bukan angka)
using System.Windows.Input; // Untuk tipe Key dan ModifiersKeys

namespace Videoboard;

// SlotData = data satu slot di simpan ke file
// Ini sengaja dipisah dengan VideoSlot agar tersimpan hanya data penting saja
public class SlotData
{
    public int Index { get; set; }          // Nomor slot (0-7)
    public string? FilePath { get; set; }   // Lokasi file video
    public double Volume { get; set; }      // Volume 0.0 - 1.0
    public bool Muted { get; set; }         // Status mute
    public Key Key { get; set; }            // Tombol shortcut (Ctrl/Alt/Shift/Win)
    public ModifierKeys Mods { get; set; }  // Tombol pendamping
    public string InType { get; set; } = "fade";    // Efek masuk (fade in)
    public int InMs { get; set; } = 300;            // Durasi masuk (ms)
    public string OutType { get; set; } = "fade";   // Efek keluar (fade out)
    public int OutMs { get; set; } = 300;           // Durasi keluar (ms)

    // SettingsStore = tempat semua urusan simpan dan muat file pengaturan.
    // "static" artinya bisa dipanggil langsung tanpa membuat object: SettingsStore.Save(...)
    public static class SettingsStore
    {
        // Folder tempat simpan
        private static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Videoboard");

        // Lokasi file pengaturan di dalam folder itu
        private static readonly string SettingsPath = Path.Combine(Folder, "settings.json");

        // Opsi JSON : WriteIndented = rapi dan mudah di baca manusia
        // JsonStringEnumConverter = tulis "Control, Alt" bukan angka 3
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        // Simpan semua slot ke file
        public static void Save(IEnumerable<VideoSlot> slots)
        {
            try
            {
                // Ubah setiap VideoSlot jadi SlotData (hanya ambil data yang perlu)
                var data = slots.Select(s => new SlotData
                {
                    Index = s.Index,
                    FilePath = s.FilePath,
                    Volume = s.Volume,
                    Muted = s.Muted,
                    Key = s.Key,
                    Mods = s.Mods,
                    InType = s. InType,
                    InMs = s.InMs,
                    OutType = s.OutType,
                    OutMs = s.OutMs,
                }).ToList();

                Directory.CreateDirectory(Folder);      // Buat Folder kalau belum ada
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(data, Options));
            }
            catch
            {
                // Kalau gagal menyimpan (misal disk penuh), app tidak boleh crash.
                // Pengaturan cuma bisa tersimpan sekali.
            }
        }

        // Muat pengaturan dari file. Kalau file belum ada atau rusak, kembalikan ke default
        public static List<SlotData> Load()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return new();
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<List<SlotData>>(json, Options) ?? new();
            }
            catch
            {
                return new();
            }
        }
    }
}