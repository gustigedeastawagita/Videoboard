using System.Windows.Media;   // MediaPlayer

namespace Videoboard;

// MediaProbe = alat kecil untuk membaca durasi sebuah file video
public static class MediaProbe
{
    // Simpan pemutar yang sedang bekerja supaya tidak "dibersihkan" sistem sebelum selesai
    private static readonly HashSet<MediaPlayer> Alive = new();

    // Baca durasi file lalu panggil "done". Kalau gagal (format tidak didukung Windows), tidak ada yang dipanggil.
    public static void GetDuration(string path, Action<TimeSpan> done)
    {
        var p = new MediaPlayer();
        Alive.Add(p);

        p.MediaOpened += (_, _) =>
        {
            var d = p.NaturalDuration.HasTimeSpan ? p.NaturalDuration.TimeSpan : TimeSpan.Zero;
            p.Close();
            Alive.Remove(p);
            if (d > TimeSpan.Zero) done(d);
        };
        p.MediaFailed += (_, _) => { p.Close(); Alive.Remove(p); };

        try { p.Open(new Uri(path)); }
        catch { Alive.Remove(p); }
    }
}