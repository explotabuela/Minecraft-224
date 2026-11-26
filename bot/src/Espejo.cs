using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Bot224;

// Cuando el server está en un hosting (PebbleHost) el bot no ve su carpeta. El Espejo baja por FTP
// solo lo que el bot lee (el log, las stats, la whitelist...) a la carpeta "espejo" y el resto del bot
// trabaja con esa copia como si el server estuviera en la misma compu.
#pragma warning disable SYSLIB0014 // FtpWebRequest viene con .NET y no hay que instalar nada
public class Espejo
{
    public static Espejo? Instancia;
    public const string Carpeta = "espejo";
    private readonly Config _c;
    private long _tamLog = -1;

    public Espejo(Config config) { _c = config; Instancia = this; }
    public bool Activo => !string.IsNullOrWhiteSpace(_c.FtpHost);
    private static string Local(string rel) => Path.Combine(Carpeta, rel.Replace('/', Path.DirectorySeparatorChar));

    // Primera copia completa: el log entero (así el lector empieza al final y no repite lo viejo)
    public async Task PrimeraVezAsync()
    {
        Directory.CreateDirectory(Carpeta);
        await ChicosAsync();
        await LogAsync(completo: true);
        await MundoAsync();
        Console.WriteLine($"[Espejo] Listo: leyendo el server por FTP ({_c.FtpHost})");
    }

    public async Task CorrerAsync(CancellationToken cancelar)
    {
        var vuelta = 0;
        while (!cancelar.IsCancellationRequested)
        {
            try { await LogAsync(); } catch (Exception ex) { Console.WriteLine($"[Espejo] Log: {ex.Message}"); }
            if (vuelta % 20 == 0) try { await ChicosAsync(); } catch (Exception ex) { Console.WriteLine($"[Espejo] {ex.Message}"); }
            if (vuelta % 60 == 0) try { await MundoAsync(); } catch (Exception ex) { Console.WriteLine($"[Espejo] Stats: {ex.Message}"); }
            vuelta++;
            try { await Task.Delay(TimeSpan.FromSeconds(3), cancelar); } catch { }
        }
    }

    // El log va creciendo: solo baja lo nuevo. Si se hizo más chico, el server se reinició y empieza otro.
    private async Task LogAsync(bool completo = false)
    {
        const string rel = "logs/latest.log";
        var remoto = await TamanoAsync(rel);
        if (remoto < 0) return;
        var ruta = Local(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        var local = File.Exists(ruta) ? new FileInfo(ruta).Length : 0;
        if (completo || remoto < local || (_tamLog >= 0 && remoto < _tamLog))
        {
            await File.WriteAllBytesAsync(ruta, await BajarAsync(rel));
        }
        else if (remoto > local)
        {
            var nuevo = await BajarAsync(rel, local);
            await using var fs = new FileStream(ruta, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            await fs.WriteAsync(nuevo);
        }
        _tamLog = remoto;
    }

    private async Task ChicosAsync()
    {
        foreach (var rel in new[] { "server.properties", "usercache.json", "whitelist.json", "ops.json" })
            try { await File.WriteAllBytesAsync(Local(rel), await BajarAsync(rel)); } catch { }
    }

    // Stats y logros de cada jugador (son archivos chiquitos, se bajan todos)
    private async Task MundoAsync()
    {
        var mundo = "world";
        var props = Local("server.properties");
        if (File.Exists(props))
            foreach (var l in File.ReadLines(props))
                if (l.StartsWith("level-name=")) mundo = l["level-name=".Length..].Trim();
        foreach (var sub in new[] { "stats", "advancements" })
        {
            var dir = $"{mundo}/{sub}";
            Directory.CreateDirectory(Local(dir));
            foreach (var nombre in await ListarAsync(dir))
            {
                if (!nombre.EndsWith(".json")) continue;
                try { await File.WriteAllBytesAsync(Local($"{dir}/{nombre}"), await BajarAsync($"{dir}/{nombre}")); } catch { }
            }
        }
    }

    // La whitelist la cambia el bot: después de escribirla en el espejo, la sube al server
    public async Task SubirAsync(string rel) => await SubirAsync(rel, await File.ReadAllBytesAsync(Local(rel)));

    // ---------- FTP ----------
    private FtpWebRequest Pedido(string rel, string metodo)
    {
        var partes = (_c.FtpCarpeta.Trim('/') + "/" + rel.TrimStart('/')).Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var uri = new UriBuilder("ftp", _c.FtpHost, _c.FtpPuerto, string.Join("/", partes.Select(Uri.EscapeDataString))).Uri;
        var r = (FtpWebRequest)WebRequest.Create(uri);
        r.Method = metodo;
        r.Credentials = new NetworkCredential(_c.FtpUsuario, _c.FtpPassword);
        r.EnableSsl = _c.FtpTls;
        r.UsePassive = true;
        r.UseBinary = true;
        r.KeepAlive = false;
        r.Timeout = 30000;
        return r;
    }

    public async Task<long> TamanoAsync(string rel)
    {
        try
        {
            using var resp = (FtpWebResponse)await Pedido(rel, WebRequestMethods.Ftp.GetFileSize).GetResponseAsync();
            if (resp.ContentLength >= 0) return resp.ContentLength;
        }
        catch { }
        // Algunos servidores no contestan SIZE: se saca del listado de la carpeta
        try
        {
            var carpeta = rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : "";
            var nombre = rel[(rel.LastIndexOf('/') + 1)..];
            using var resp = await Pedido(carpeta + "/", WebRequestMethods.Ftp.ListDirectoryDetails).GetResponseAsync();
            using var sr = new StreamReader(resp.GetResponseStream());
            foreach (var linea in (await sr.ReadToEndAsync()).Split('\n'))
            {
                var partes = linea.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (partes.Length >= 9 && partes[^1] == nombre && long.TryParse(partes[4], out var tam)) return tam;
                if (partes.Length == 4 && partes[^1] == nombre && long.TryParse(partes[2], out var tamWin)) return tamWin;
            }
        }
        catch { }
        return -1;
    }

    public async Task<byte[]> BajarAsync(string rel, long desde = 0)
    {
        var r = Pedido(rel, WebRequestMethods.Ftp.DownloadFile);
        if (desde > 0) r.ContentOffset = desde;
        using var resp = await r.GetResponseAsync();
        using var ms = new MemoryStream();
        await resp.GetResponseStream().CopyToAsync(ms);
        return ms.ToArray();
    }

    public async Task<List<string>> ListarAsync(string rel)
    {
        try
        {
            using var resp = await Pedido(rel, WebRequestMethods.Ftp.ListDirectory).GetResponseAsync();
            using var sr = new StreamReader(resp.GetResponseStream());
            var texto = await sr.ReadToEndAsync();
            return texto.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(n => n.Replace('\\', '/').Split('/')[^1]).Where(n => n is not "." and not "..").ToList();
        }
        catch { return new(); }
    }

    public async Task SubirAsync(string rel, byte[] datos)
    {
        var r = Pedido(rel, WebRequestMethods.Ftp.UploadFile);
        r.ContentLength = datos.Length;
        await using (var s = await r.GetRequestStreamAsync()) await s.WriteAsync(datos);
        using var _ = await r.GetResponseAsync();
    }

    public async Task BorrarAsync(string rel)
    {
        using var _ = await Pedido(rel, WebRequestMethods.Ftp.DeleteFile).GetResponseAsync();
    }

    // ---------- Geyser y Floodgate al día ----------
    // Revisa Modrinth (solo versiones para la versión de Java del server). Si hay nuevo, lo baja, revisa que
    // venga completo, lo sube a mods/ y quita el viejo. Se usa en el siguiente reinicio del server.
    // Devuelve lo que cambió (vacío si nada).
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    public async Task<List<string>> ActualizarGeyserAsync(string version)
    {
        var cambios = new List<string>();
        var enMods = await ListarAsync("mods");
        if (enMods.Count == 0) return cambios;
        foreach (var (slug, prefijo) in new[] { ("geyser", "Geyser-Fabric"), ("floodgate", "Floodgate-Fabric") })
        {
            try
            {
                var url = $"https://api.modrinth.com/v2/project/{slug}/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%22{version}%22%5D";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd("explotabuela/minecraft-224");
                using var resp = await Http.SendAsync(req);
                resp.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                if (doc.RootElement.GetArrayLength() == 0) continue;
                var v = doc.RootElement[0];
                var archivos = v.GetProperty("files").EnumerateArray().ToList();
                var f = archivos.FirstOrDefault(a => a.TryGetProperty("primary", out var p) && p.GetBoolean());
                if (f.ValueKind == JsonValueKind.Undefined) f = archivos[0];
                var nombre = f.GetProperty("filename").GetString()!;
                var esperado = f.GetProperty("hashes").GetProperty("sha512").GetString()!.ToLowerInvariant();
                var actual = enMods.FirstOrDefault(n => n.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase) && n.EndsWith(".jar"));
                if (actual == nombre) continue;
                var jar = await Http.GetByteArrayAsync(f.GetProperty("url").GetString());
                if (Convert.ToHexString(SHA512.HashData(jar)).ToLowerInvariant() != esperado)
                    throw new Exception("el archivo bajado no coincide con el oficial");
                Directory.CreateDirectory(Path.Combine(Carpeta, "mods_respaldo"));
                if (actual != null)
                    try { await File.WriteAllBytesAsync(Path.Combine(Carpeta, "mods_respaldo", actual), await BajarAsync($"mods/{actual}")); } catch { }
                await SubirAsync($"mods/{nombre}", jar);
                if (actual != null) await BorrarAsync($"mods/{actual}");
                cambios.Add($"{prefijo}: {actual ?? "nada"} → {nombre}");
            }
            catch (Exception ex) { Console.WriteLine($"[Geyser] No pude revisar {slug}: {ex.Message}"); }
        }
        return cambios;
    }
}
#pragma warning restore SYSLIB0014
