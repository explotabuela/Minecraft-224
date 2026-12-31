using System.Text.Json;

namespace Bot224;

// Días que cada jugador estuvo conectado (lo ve por RCON, no depende del log)
public class Dias
{
    private const string Ruta = "dias.json";
    private readonly object _candado = new();
    private readonly Dictionary<string, SortedSet<string>> _d = new();

    // Lo que se sacó del historial de la página antes de que existiera esto
    private const string Inicio = @"{""explotabuela"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-24"", ""2026-12-25"", ""2026-12-26"", ""2026-12-27"", ""2026-12-28"", ""2026-12-29"", ""2026-12-30"", ""2026-12-31""], "".Frida3797"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-24"", ""2026-12-25"", ""2026-12-26"", ""2026-12-27"", ""2026-12-28"", ""2026-12-30"", ""2026-12-31""], ""Nor1ega3"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-27"", ""2026-12-28"", ""2026-12-29""], "".harrystyles8305"": [""2026-12-18""], "".HyperRook409310"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-27"", ""2026-12-28"", ""2026-12-29""], ""ryutzz"": [""2026-12-18"", ""2026-12-24""], ""Carlos_31072"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-26"", ""2026-12-27""], "".EMILIOan110"": [""2026-12-18"", ""2026-12-23"", ""2026-12-27""], "".IvanaGlez28"": [""2026-12-18"", ""2026-12-19"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-29"", ""2026-12-31""], "".XX_DiegoCGXX365"": [""2026-12-18"", ""2026-12-19""], "".valegam15"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23""], ""sr_BENHACHE"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-27"", ""2026-12-28"", ""2026-12-29""], ""WIX1008"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-26""], ""muii_ky"": [""2026-12-18"", ""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-29""], ""Chronox26"": [""2026-12-19"", ""2026-12-20"", ""2026-12-21"", ""2026-12-22""], ""thorbross"": [""2026-12-20"", ""2026-12-21"", ""2026-12-22"", ""2026-12-23"", ""2026-12-24"", ""2026-12-27"", ""2026-12-28""]}";

    public Dias()
    {
        var guardado = File.Exists(Ruta) ? Archivo.Leer<Dictionary<string, List<string>>>(Ruta) : new();
        Dictionary<string, List<string>> inicio;
        try { inicio = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(Inicio) ?? new(); } catch { inicio = new(); }
        foreach (var fuente in new[] { inicio, guardado })
            foreach (var (n, l) in fuente)
            {
                if (!_d.TryGetValue(n, out var s)) _d[n] = s = new SortedSet<string>();
                foreach (var x in l) s.Add(x);
            }
    }

    public bool Marcar(string jugador)
    {
        lock (_candado)
        {
            var hoy = DateTime.Now.ToString("yyyy-MM-dd");
            if (!_d.TryGetValue(jugador, out var s)) _d[jugador] = s = new SortedSet<string>();
            if (!s.Add(hoy)) return false;
            Archivo.Guardar(Ruta, _d.ToDictionary(x => x.Key, x => x.Value.ToList()));
            return true;
        }
    }

    public int Cuantos(string jugador) { lock (_candado) return _d.TryGetValue(jugador, out var s) ? s.Count : 0; }

    // Racha actual (cuenta si entró hoy o ayer) y la mejor
    public (int Actual, int Mejor) Racha(string jugador)
    {
        lock (_candado)
        {
            if (!_d.TryGetValue(jugador, out var s) || s.Count == 0) return (0, 0);
            var fechas = s.Select(x => DateTime.Parse(x)).ToList();
            int mejor = 1, cur = 1;
            for (int i = 1; i < fechas.Count; i++)
            {
                cur = (fechas[i] - fechas[i - 1]).TotalDays == 1 ? cur + 1 : 1;
                mejor = Math.Max(mejor, cur);
            }
            var ult = fechas[^1];
            var actual = ult >= DateTime.Today.AddDays(-1) ? cur : 0;
            return (actual, mejor);
        }
    }

    public void Renombrar(string viejo, string nuevo)
    {
        lock (_candado)
        {
            if (!_d.Remove(viejo, out var v)) return;
            if (!_d.TryGetValue(nuevo, out var n)) _d[nuevo] = v; else n.UnionWith(v);
            Archivo.Guardar(Ruta, _d.ToDictionary(x => x.Key, x => x.Value.ToList()));
        }
    }
}
