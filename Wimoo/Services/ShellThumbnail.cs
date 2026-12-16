using System.Runtime.InteropServices;   // untuk memanggil fungsi bawaan Windows
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wimoo.Services;

// ShellThumbnail = meminta Windows membuatkan gambar thumbnail sebuah file
// (sama seperti yang tampil di File Explorer).
public static class ShellThumbnail
{
    // Antarmuka Windows untuk meminta gambar thumbnail
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap);
    }

    // Ukuran gambar yang diminta (lebar dan tinggi, dalam piksel)
    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    // Membuat "item" Windows dari lokasi file
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    // Melepas gambar mentah dari memori setelah selesai dipakai
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    // Versi "async": pekerjaannya dilakukan di thread terpisah supaya aplikasi tidak macet
    // saat Windows sedang membuat thumbnail. Hasilnya null kalau gagal.
    public static Task<ImageSource?> GetAsync(string path, int width, int height)
    {
        var tcs = new TaskCompletionSource<ImageSource?>();

        // Fitur Windows ini butuh thread bertipe STA, jadi kita buat thread khusus
        var thread = new Thread(() =>
        {
            try { tcs.SetResult(Get(path, width, height)); }
            catch { tcs.SetResult(null); }   // gagal apa pun: pakai gradasi saja
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        return tcs.Task;
    }

    // Meminta gambar ke Windows lalu mengubahnya jadi gambar yang bisa dipakai WPF
    private static ImageSource? Get(string path, int width, int height)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory);
        try
        {
            const int ThumbnailOnly = 0x8;   // minta thumbnail asli saja, bukan ikon file
            int hr = factory.GetImage(new SIZE { cx = width, cy = height }, ThumbnailOnly, out var hbitmap);
            if (hr != 0 || hbitmap == IntPtr.Zero) return null;   // Windows tidak punya thumbnail untuk file ini

            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(
                    hbitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();   // "bekukan" supaya aman dipakai antar thread
                return source;
            }
            finally { DeleteObject(hbitmap); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }
}