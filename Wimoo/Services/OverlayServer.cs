using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;   // untuk mengatur batas waktu shutdown
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wimoo.Services;

// OverlayServer = server web kecil di dalam app.
// Tugasnya: menyajikan halaman overlay untuk OBS, video, dan halaman remote untuk HP.
public class OverlayServer
{
    public const int Port = 5000;

    // ===== UNTUK OVERLAY (OBS) =====

    // Mencari lokasi file video dari nomor slot (diisi oleh MainWindow)
    public Func<int, string?> ResolvePath { get; set; } = _ => null;

    // Dipanggil setiap kali jumlah halaman overlay yang tersambung berubah
    public event Action<int>? ClientsChanged;

    // Dipanggil setiap kali overlay mengirim pesan (isinya teks JSON)
    public event Action<string>? MessageReceived;

    // ===== UNTUK REMOTE HP (semua diisi oleh MainWindow) =====

    // Kunci rahasia: setiap permintaan ke /api/ harus membawa ?key=... yang sama dengan ini
    public string RemoteKey { get; set; } = "";

    private long _removeSeenTicks;
    public DateTime LastRemoteSeen => new DateTime(Interlocked.Read(ref _removeSeenTicks), DateTimeKind.Utc);

    // Mengambil daftar video untuk ditampilkan di HP
    public Func<object?>? RemoteSnapshot { get; set; }

    // Mengambil gambar thumbnail (JPEG) sebuah slot
    public Func<int, byte[]?>? RemoteThumbnail { get; set; }

    // Perintah dari HP
    public Action<int>? RemotePlay { get; set; }
    public Action<int>? RemoteStop { get; set; }
    public Action? RemoteStopAll { get; set; }

    private WebApplication? _app;
    private readonly ConcurrentDictionary<Guid, WebSocket> _clients = new();

    // Periksa apakah permintaan membawa kunci yang benar.
    // Dibandingkan dengan FixedTimeEquals supaya kunci tidak bisa ditebak lewat selisih waktu.
    private bool KeyOk(HttpContext ctx)
    {
        var given = ctx.Request.Query["key"].ToString();
        if (RemoteKey.Length == 0 || given.Length != RemoteKey.Length) return false;

        bool ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(RemoteKey));
        if (ok) Interlocked.Exchange(ref _removeSeenTicks, DateTime.UtcNow.Ticks);      // catat remote baru saja aktif
        return ok;
    }

    // Nyalakan server. allowLan = true berarti perangkat lain di jaringan (HP) boleh terhubung.
    public async Task StartAsync(bool allowLan = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });

        // "0.0.0.0" = terima sambungan dari seluruh jaringan; "localhost" = hanya dari PC ini
        builder.WebHost.UseUrls(allowLan ? $"http://*:{Port}" : $"http://localhost:{Port}");
        builder.Logging.ClearProviders();

        // Batasi waktu tunggu saat server dimatikan (bawaannya 30 detik), supaya restart server terasa instan
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));

        _app = builder.Build();

        // PENJAGA AKSES: permintaan dari perangkat lain (bukan PC ini) hanya boleh membuka
        // halaman remote dan /api/. Overlay, video, dan WebSocket tetap khusus PC ini.
        _app.Use(async (ctx, next) =>
        {
            var ip = ctx.Connection.RemoteIpAddress;
            bool local = ip != null && IPAddress.IsLoopback(ip);
            if (!local)
            {
                var path = ctx.Request.Path.Value ?? "";
                bool allowed = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
                            || path.Equals("/remote.html", StringComparison.OrdinalIgnoreCase);
                if (!allowed)
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
            await next();
        });

        _app.UseWebSockets();

        // Sajikan file di folder wwwroot, tapi larang browser menyimpannya di cache
        _app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
            }
        });

        // Video untuk overlay: /media/0, /media/1, dst.
        _app.MapGet("/media/{id:int}", (int id) =>
        {
            var p = ResolvePath(id);
            if (p is null || !File.Exists(p)) return Results.NotFound();
            new FileExtensionContentTypeProvider().TryGetContentType(p, out var ct);
            return Results.File(p, ct ?? "application/octet-stream", enableRangeProcessing: true);
        });

        // ===== API REMOTE HP (semuanya wajib membawa kunci) =====

        // Daftar video beserta status
        _app.MapGet("/api/slots", (HttpContext ctx) =>
        {
            if (!KeyOk(ctx)) return Results.Unauthorized();
            try { return Results.Json(RemoteSnapshot?.Invoke() ?? Array.Empty<object>()); }
            catch { return Results.StatusCode(503); }
        });

        // Gambar thumbnail sebuah slot
        _app.MapGet("/api/thumb/{id:int}", (int id, HttpContext ctx) =>
        {
            if (!KeyOk(ctx)) return Results.Unauthorized();
            byte[]? bytes;
            try { bytes = RemoteThumbnail?.Invoke(id); } catch { bytes = null; }
            if (bytes == null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=3600";   // aman di-cache; URL berubah kalau gambarnya berubah
            return Results.File(bytes, "image/jpeg");
        });

        // Perintah: putar, hentikan satu, hentikan semua
        _app.MapPost("/api/play/{id:int}", (int id, HttpContext ctx) =>
        {
            if (!KeyOk(ctx)) return Results.Unauthorized();
            RemotePlay?.Invoke(id);
            return Results.Ok();
        });
        _app.MapPost("/api/stop/{id:int}", (int id, HttpContext ctx) =>
        {
            if (!KeyOk(ctx)) return Results.Unauthorized();
            RemoteStop?.Invoke(id);
            return Results.Ok();
        });
        _app.MapPost("/api/stopall", (HttpContext ctx) =>
        {
            if (!KeyOk(ctx)) return Results.Unauthorized();
            RemoteStopAll?.Invoke();
            return Results.Ok();
        });

        // ===== KONEKSI REAL-TIME KE OVERLAY (WebSocket) =====
        _app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }

            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var id = Guid.NewGuid();
            _clients[id] = ws;
            ClientsChanged?.Invoke(_clients.Count);   // ada overlay baru tersambung

            var buf = new byte[1024];
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, ctx.RequestAborted);
                    if (r.MessageType == WebSocketMessageType.Close) break;

                    // Kalau pesan berupa teks, teruskan ke pendengar (MainWindow akan membacanya)
                    if (r.MessageType == WebSocketMessageType.Text)
                        MessageReceived?.Invoke(Encoding.UTF8.GetString(buf, 0, r.Count));
                }
            }
            catch { }
            finally
            {
                _clients.TryRemove(id, out _);
                ClientsChanged?.Invoke(_clients.Count);   // overlay terputus
            }
        });

        await _app.StartAsync();
    }

    // Kirim pesan (objek apa pun, otomatis jadi JSON) ke semua overlay yang tersambung
    public async Task BroadcastAsync(object message)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        foreach (var ws in _clients.Values)
        {
            if (ws.State != WebSocketState.Open) continue;
            try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None); }
            catch { }
        }
    }

    // Matikan server dengan cepat
    public async Task StopAsync()
    {
        var app = _app;
        if (app == null) return;
        _app = null;

        // 1. Putuskan semua koneksi WebSocket lebih dulu. Koneksi yang masih terbuka
        //    inilah yang membuat server "menunggu" sampai puluhan detik.
        foreach (var ws in _clients.Values)
        {
            try { ws.Abort(); } catch { }
        }
        _clients.Clear();

        // 2. Matikan server dengan batas waktu 3 detik
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await app.StopAsync(cts.Token);
            await app.DisposeAsync();
        }
        catch { }
    }

    // Matikan lalu nyalakan lagi dengan mode jaringan yang berbeda
    public async Task RestartAsync(bool allowLan)
    {
        await StopAsync();
        await StartAsync(allowLan);
    }
}