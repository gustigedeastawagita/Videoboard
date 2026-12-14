using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using QRCoder; // paket NuGet pembuat kode qr

namespace Videoboard;

public static class QrHelper
{
    public static BitmapImage Create(string text)
    {
        var generator = new QRCodeGenerator();
        var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);

        // Hasilnya gambar PNG dalam bentuk byte
        byte[] png = new PngByteQRCode(data).GetGraphic(12);

        // Ubah byte PNG menjadi gambar yang dikenali
        var image = new BitmapImage();
        using var stream = new MemoryStream(png);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad; // baca seluruhnya sekarang, supaya stream boleh ditutup
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}