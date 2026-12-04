using System.Text.Json;

namespace Bot224;

// Salas de voz propias: entras a "➕ Crear sala" y el bot te hace tu canal.
// Eres dueño de tu sala (sacar gente, nombre, límite, cerrarla) y se borra sola cuando queda vacía.
public class Salas
{
    private const string Ruta = "salas.json";
    private readonly Discord _d;
    private readonly HashSet<string> _temp;
    private readonly Dictionary<string, string> _donde = new();          // usuario -> canal de voz
    private readonly Dictionary<string, (string Id, string? Padre)> _lobby = new(); // servidor -> canal "Crear sala"
    private readonly SemaphoreSlim _candado = new(1, 1);

    // Gestionar canal + Gestionar permisos + Conectar + Silenciar + Mover miembros
    private static readonly string PermisosDueno = ((1L << 4) | (1L << 28) | (1L << 20) | (1L << 22) | (1L << 24)).ToString();

    public Salas(Discord d)
    {
        _d = d;
        _temp = Archivo.Leer<HashSet<string>>(Ruta);
        d.AlVoz = VozAsync;
        d.AlServidor = ServidorAsync;
    }

    private void Guardar() => Archivo.Guardar(Ruta, _temp);

    private async Task ServidorAsync(JsonElement g)
    {
        await _candado.WaitAsync();
        try
        {
            var gid = g.GetProperty("id").GetString() ?? "";
            var canales = new HashSet<string>();
            if (g.TryGetProperty("channels", out var chs))
                foreach (var c in chs.EnumerateArray())
                {
                    var id = c.GetProperty("id").GetString() ?? "";
                    canales.Add(id);
                    var nombre = (c.TryGetProperty("name", out var n) ? n.GetString() : "") ?? "";
                    if (c.GetProperty("type").GetInt32() == 2 && nombre.ToLower().Contains("crear sala"))
                        _lobby[gid] = (id, c.TryGetProperty("parent_id", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null);
                }
            if (g.TryGetProperty("voice_states", out var vs))
                foreach (var v in vs.EnumerateArray())
                    if (v.TryGetProperty("channel_id", out var ch) && ch.ValueKind == JsonValueKind.String)
                        _donde[v.GetProperty("user_id").GetString() ?? ""] = ch.GetString()!;
            // Salas que quedaron vacías mientras el bot estaba apagado
            foreach (var t in _temp.Where(canales.Contains).ToList())
                if (!_donde.ContainsValue(t)) await BorrarAsync(t);
            _temp.RemoveWhere(t => !canales.Contains(t) && _lobby.ContainsKey(gid));
            Guardar();
            if (_lobby.ContainsKey(gid)) Console.WriteLine("[Salas] Listo: canal ➕ Crear sala encontrado");
        }
        finally { _candado.Release(); }
    }

    private async Task VozAsync(JsonElement v)
    {
        await _candado.WaitAsync();
        try
        {
            var gid = v.TryGetProperty("guild_id", out var g) ? g.GetString() ?? "" : "";
            var uid = v.GetProperty("user_id").GetString() ?? "";
            var nuevo = v.TryGetProperty("channel_id", out var ch) && ch.ValueKind == JsonValueKind.String ? ch.GetString() : null;
            _donde.TryGetValue(uid, out var viejo);
            if (nuevo == null) _donde.Remove(uid); else _donde[uid] = nuevo;

            if (nuevo != null && _lobby.TryGetValue(gid, out var lobby) && nuevo == lobby.Id)
                await CrearAsync(gid, uid, v, lobby.Padre);

            if (viejo != null && viejo != nuevo && _temp.Contains(viejo) && !_donde.ContainsValue(viejo))
                await BorrarAsync(viejo);
        }
        finally { _candado.Release(); }
    }

    private async Task CrearAsync(string gid, string uid, JsonElement v, string? padre)
    {
        var nombre = "alguien";
        if (v.TryGetProperty("member", out var m))
        {
            if (m.TryGetProperty("nick", out var nk) && nk.ValueKind == JsonValueKind.String) nombre = nk.GetString()!;
            else if (m.TryGetProperty("user", out var u))
                nombre = (u.TryGetProperty("global_name", out var gn) && gn.ValueKind == JsonValueKind.String ? gn.GetString() : u.GetProperty("username").GetString()) ?? nombre;
        }
        var canal = await _d.ApiAsync(HttpMethod.Post, $"/guilds/{gid}/channels", new
        {
            name = $"🔊 Sala de {nombre}",
            type = 2,
            parent_id = padre,
            permission_overwrites = new[] { new { id = uid, type = 1, allow = PermisosDueno, deny = "0" } },
        });
        if (canal is not { } c || !c.TryGetProperty("id", out var idEl)) { Console.WriteLine("[Salas] No pude crear la sala (¿le faltan permisos al bot?)"); return; }
        var id = idEl.GetString()!;
        _temp.Add(id); Guardar();
        await _d.ApiAsync(HttpMethod.Patch, $"/guilds/{gid}/members/{uid}", new { channel_id = id });
        Console.WriteLine($"[Salas] Sala de {nombre} creada");
    }

    private async Task BorrarAsync(string canal)
    {
        await _d.ApiAsync(HttpMethod.Delete, $"/channels/{canal}");
        _temp.Remove(canal); Guardar();
    }
}
