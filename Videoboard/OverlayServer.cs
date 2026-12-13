using System;
using System.Collections.Generic;
using System.Text;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;
using System.IO;

namespace Videoboard;

public class OverlayServer
{
    public const int Port = 5000;

    public Func<int, string?> ResolvePath { get; set; } = _ => null;

    private WebApplication? _app;
    private readonly ConcurrentDictionary<Guid, WebSocket> _clients = new();

    // Dipanggil setiap kali jumlah halaman overlay yang tersambung berubah
    public event Action<int>? ClientsChanged;

    public event Action<string>? MessageReceived;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = System.IO.Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });
        builder.WebHost.UseUrls($"http://localhost:{Port}");
        builder.Logging.ClearProviders();

        _app = builder.Build();
        _app.UseWebSockets();
        _app.UseStaticFiles();

        _app.MapGet("/media/{id:int}", (int id) =>
        {
            var p = ResolvePath(id);
            if (p is null || !File.Exists(p)) return Results.NotFound();
            new FileExtensionContentTypeProvider().TryGetContentType(p, out var ct);
            return Results.File(p, ct ?? "application/octed-stream", enableRangeProcessing: true);
        });

        _app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var id = Guid.NewGuid();
            _clients[id] = ws;
            ClientsChanged?.Invoke(_clients.Count);   // ada overlay baru tersambung
            var buf = new Byte[1024];

            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, CancellationToken.None);
                    if (r.MessageType == WebSocketMessageType.Close) break;

                    // Kalau pesan berupa teks, teruskan ke pendengar
                    if (r.MessageType == WebSocketMessageType.Close) break;
                        MessageReceived?.Invoke(Encoding.UTF8.GetString(buf, 0, r.Count));
                }
            }
            catch
            {

            }

            finally
            {
                _clients.TryRemove(id, out _);
                ClientsChanged?.Invoke(_clients.Count);   // overlay terputus
            }
        });

        await _app.StartAsync();
    }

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

    public Task StopAsync() => _app?.StopAsync() ?? Task.CompletedTask;
}
