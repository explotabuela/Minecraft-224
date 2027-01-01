using System.Text;
using System.Text.Json;

namespace Bot224;

// El "cerebro" de la página: junta stats, liga, medallas, niveles, presencia e historial,
// arma data.json y lo sube a GitHub. Lo demás del bot (comandos) usa la última foto.
public class Pagina
{
    private readonly Config _config;
    private readonly Stats _stats;
    private readonly Rachas _rachas;
    private readonly Wrapped _wrapped;
    private readonly Historial _historial;
    private readonly Liga _liga;
    private readonly Medallas _medallas;
    private readonly Presencia _presencia;
    private readonly Anunciador _avisos;
    private readonly GitHub _github;
    private readonly Alias _alias;
    public Dias DiasJugados { get; } = new();
    private DateTime _ultimoVistazo = DateTime.MinValue;

    private DateTime _ultima = DateTime.MinValue;
    private DateTime _ultimoHistorial = DateTime.MinValue;
    private volatile bool _pedido;
    private readonly SemaphoreSlim _turno = new(1, 1);

    public Foto? Ultima { get; private set; }
    private bool _subidoApagado;
    public Skins? SkinsReales { get; set; }
    public Task? TareaSkins { get; private set; }
    public Mundo? MundoMc { get; set; }
    public Func<string, Task>? AvisarAdmin { get; set; }
    private const string RutaXray = "xray_avisos.json";
    private readonly Dictionary<string, string> _xray = Archivo.Leer<Dictionary<string, string>>(RutaXray);
    private int _revisandoSkins;
    public event Func<string, List<Liga.Fila>, Task>? CampeonNuevo;
    public Func<string, Task<string>>? Rcon { get; set; }
    private readonly Dictionary<string, int> _rangoEnviado = new();
    private const string RutaRangos = "rangos.json";
    private readonly Dictionary<string, int> _rangoVisto = Archivo.Leer<Dictionary<string, int>>(RutaRangos);

    public class Jugador
    {
        public string Nombre { get; set; } = "";
        public Stats.De S { get; set; } = new();
        public int Racha { get; set; }
        public int MejorRacha { get; set; }
        public int Mensajes { get; set; }
        public int Dias { get; set; }
        public int Xp { get; set; }
        public int Nivel { get; set; }
        public int XpNivel { get; set; }
        public int XpSiguiente { get; set; }
        public string Rango { get; set; } = "";
        public string Clase { get; set; } = "";
        public int Medallas { get; set; }
        public double Horas => Math.Round(S.Minutos / 60.0, 1);
    }

    public Medallas Meds => _medallas;

    // Títulos por jefes: "Vencedor" a todos los que ganaron, "Azote" al #1 en daño, "Cazajefes" por los 7
    private static readonly string[] NombreJefe = { "la Bruja", "el Muñeco", "el Año Viejo", "la Reina", "el Rey", "el Guardián", "El Último" };
    public static List<object> Titulos(Stats.De s)
    {
        var l = new List<object>();
        for (var k = 0; k < Stats.Jefes.Length; k++)
        {
            if ((s.Top & (1 << k)) != 0) l.Add(new { id = "azote_" + Stats.Jefes[k], nombre = "Azote de " + NombreJefe[k], tipo = "top" });
            else if ((s.Gano & (1 << k)) != 0) l.Add(new { id = "vencedor_" + Stats.Jefes[k], nombre = "Vencedor de " + NombreJefe[k], tipo = "gano" });
        }
        if (s.Gano == (1 << Stats.Jefes.Length) - 1) l.Insert(0, new { id = "cazajefes", nombre = "Cazajefes de la 224", tipo = "todos" });
        return l;
    }

    public class Foto
    {
        public DateTime Fecha { get; set; }
        public List<Jugador> Jugadores { get; set; } = new();
        public string Mes { get; set; } = "";
        public List<Liga.Fila> Liga { get; set; } = new();
        public Dictionary<string, Dictionary<string, int>> Semana { get; set; } = new(); // lo que hizo cada quien en 7 días
        public Dictionary<string, Dictionary<string, int>> DelMes { get; set; } = new();
    }

    public Pagina(Config config, Stats stats, Rachas rachas, Wrapped wrapped, Historial historial, Liga liga,
                  Medallas medallas, Presencia presencia, Anunciador avisos, GitHub github, Alias alias)
    {
        _config = config; _stats = stats; _rachas = rachas; _wrapped = wrapped; _historial = historial;
        _liga = liga; _medallas = medallas; _presencia = presencia; _avisos = avisos; _github = github; _alias = alias;
        // Cuando alguien entra o sale, la página se actualiza pronto (máximo cada 2 minutos)
        presencia.Cambio += () => _pedido = true;
    }

    public void Pedir() => _pedido = true;

    public async Task CorrerAsync(CancellationToken cancelar)
    {
        while (!cancelar.IsCancellationRequested)
        {
            _presencia.Tick();
            await AnioNuevoAsync();
            if (DateTime.Now - _ultimoVistazo >= TimeSpan.FromMinutes(2))
            {
                _ultimoVistazo = DateTime.Now;
                try { foreach (var n in await _stats.RegistrarConectadosAsync()) { var pj = _alias.Principal(n); DiasJugados.Marcar(pj); _wrapped.Visto(pj); } }
                catch (Exception ex) { Console.WriteLine($"[Días] {ex.Message}"); }
            }
            var desde = DateTime.Now - _ultima;
            if (desde >= TimeSpan.FromMinutes(Math.Max(1, _config.MinutosPagina)) || (_pedido && desde >= TimeSpan.FromMinutes(2)))
            {
                try { await ActualizarAsync(); }
                catch (Exception ex) { Console.WriteLine($"[Página] Error: {ex.Message}"); _ultima = DateTime.Now; }
            }
            await Task.Delay(TimeSpan.FromSeconds(30), cancelar).ContinueWith(_ => { });
        }
    }

    // ---------- Niveles y clases ----------
    public static int XpDe(Stats.De s, int dias, int medallas) =>
        s.Minutos * global::Bot224.Liga.PorHora / 60 + s.Minado / global::Bot224.Liga.BloquesPorPunto + s.Diamantes * global::Bot224.Liga.PorDiamante + s.Netherita * global::Bot224.Liga.PorNetherita
        + s.Mobs / global::Bot224.Liga.MobsPorPunto + s.Metros / global::Bot224.Liga.MetrosPorPunto + dias * global::Bot224.Liga.PorDia + medallas * 20;

    // Nivel n necesita 50·n·(n-1) de XP: 2→100, 5→1000, 10→4500, 25→30000
    public static int NivelDe(int xp) => (int)Math.Floor((1 + Math.Sqrt(1 + 4 * xp / 50.0)) / 2);
    public static int XpPara(int nivel) => 50 * nivel * (nivel - 1);
    // Rangos de temporada: cada vez cuestan un poco más
    public static readonly string[] Rangos = { "Novato", "Aprendiz", "Aventurero", "Valiente", "Veterano", "Élite", "Campeón", "Maestro", "Héroe", "Leyenda" };
    public static readonly int[] XpRango = { 0, 500, 1200, 2000, 3000, 4500, 6500, 9000, 12000, 16000 };
    public static int RangoNum(int xp) { var n = 0; for (var i = 0; i < XpRango.Length; i++) if (xp >= XpRango[i]) n = i; return n; }
    // Mensaje de Año Nuevo en Discord con lo que hizo la banda en 2026 (una sola vez)
    private const string RutaAnio = "anio_nuevo_2027.txt";
    private async Task AnioNuevoAsync()
    {
        var ahora = DateTime.Now;
        if (ahora < new DateTime(2027, 1, 1, 0, 0, 0) || ahora > new DateTime(2027, 1, 1, 12, 0, 0) || File.Exists(RutaAnio)) return;
        File.WriteAllText(RutaAnio, ahora.ToString("O"));
        var texto = "Gracias por jugar en la 224 este año. ¡Nos vemos el martes 5 contra El Año Viejo! 🔥";
        var campos = new List<object>();
        try
        {
            var todos = (await _stats.TodosAsync()).Where(x => x.Minutos > 0).ToList();
            int gano = 0; foreach (var x in todos) gano |= x.Gano;
            var jefes = System.Numerics.BitOperations.PopCount((uint)gano);
            string top(Func<Stats.De, int> f) { var t = todos.OrderByDescending(f).FirstOrDefault(); return t == null ? "-" : t.Nombre; }
            campos.Add(new { name = "⛏️ Bloques minados", value = $"**{todos.Sum(x => (long)x.Minado):N0}**", inline = true });
            campos.Add(new { name = "⚔️ Monstruos matados", value = $"**{todos.Sum(x => (long)x.Mobs):N0}**", inline = true });
            campos.Add(new { name = "💀 Muertes", value = $"**{todos.Sum(x => (long)x.Muertes):N0}**", inline = true });
            campos.Add(new { name = "⏱️ Horas jugadas", value = $"**{todos.Sum(x => (long)x.Minutos) / 60:N0}**", inline = true });
            campos.Add(new { name = "💎 Diamantes", value = $"**{todos.Sum(x => (long)x.Diamantes):N0}**", inline = true });
            campos.Add(new { name = "👑 Jefes vencidos", value = $"**{jefes}** de 8", inline = true });
            campos.Add(new { name = "🏆 Los más", value = $"Más horas: **{top(x => x.Minutos)}**\nMás monstruos: **{top(x => x.Mobs)}**\nMás bloques: **{top(x => x.Minado)}**\nMás muertes: **{top(x => x.Muertes)}** 💀", inline = false });
        }
        catch (Exception ex) { Console.WriteLine($"[Año nuevo] Sin stats: {ex.Message}"); }
        try
        {
            await _avisos.AnunciarAsync("🎆 **¡FELIZ 2027, BANDA!** 🎆", new
            {
                title = "🎆 Así se despidió la 224 del 2026",
                description = texto,
                color = 0xFFB01F,
                fields = campos,
            });
        }
        catch (Exception ex) { Console.WriteLine($"[Año nuevo] No pude avisar: {ex.Message}"); File.Delete(RutaAnio); }
    }

    public static string RangoDe(int xp) => Rangos[RangoNum(xp)];
    public static int ColorRango(string r) => r switch
    {
        "Leyenda" => 0xFFB01F, "Héroe" => 0xFF3B3B, "Maestro" => 0xFF8A3D, "Campeón" => 0xFF5CA8, "Élite" => 0xB388FF,
        "Veterano" => 0x2F7BFF, "Valiente" => 0x4FC3F7, "Aventurero" => 0x2ECC71, "Aprendiz" => 0x7CD992, _ => 0x9AA0A6,
    };

    private static string ClaseDe(Stats.De s, List<Stats.De> todos)
    {
        double Prom(Func<Stats.De, double> f) => Math.Max(1, todos.Average(f));
        var opciones = new (string Clase, double Valor)[]
        {
            ("Minero", (s.Minado / 100.0 + s.Diamantes * 5 + s.Netherita * 25) / Prom(x => x.Minado / 100.0 + x.Diamantes * 5 + x.Netherita * 25)),
            ("Guerrero", s.Mobs / Prom(x => x.Mobs)),
            ("Explorador", s.Metros / Prom(x => x.Metros)),
            ("Viciado", s.Minutos / Prom(x => x.Minutos)),
        };
        var mejor = opciones.OrderByDescending(o => o.Valor).First();
        return mejor.Valor <= 0 ? "Novato" : mejor.Clase;
    }

    // ---------- Armar todo ----------
    public async Task ActualizarAsync()
    {
        await _turno.WaitAsync();
        try { await ActualizarInternoAsync(); }
        finally { _turno.Release(); }
    }

    private async Task ActualizarInternoAsync()
    {
        _pedido = false;
        _ultima = DateTime.Now;
        var mes = DateTime.Now.ToString("yyyy-MM");

        // 0. Apuntar el UUID de los que están conectados (para bajar sus skins)
        try { foreach (var n in await _stats.RegistrarConectadosAsync()) { var pj = _alias.Principal(n); DiasJugados.Marcar(pj); _wrapped.Visto(pj); } } catch (Exception ex) { Console.WriteLine($"[Skins] No pude ver quién está conectado: {ex.Message}"); }

        // 1. Stats de todos (ya juntando Java + Bedrock)
        var todos = await _stats.TodosAsync();
        var totales = todos.ToDictionary(s => s.Nombre, s =>
        {
            var d = s.ComoDiccionario();
            d.Remove("record");
            return d;
        });
        _wrapped.ActualizarMes(totales);
        _historial.Anotar(todos.ToDictionary(s => s.Nombre, s => s.ComoDiccionario()));

        // 2. Medallas
        var conteoCapturas = Capturas.Conteo();
        var primeros = _wrapped.CopiaPrimeros();
        var logros = _wrapped.CopiaLogros();
        var campeones = _liga.Campeones();
        var valores = new Dictionary<string, Dictionary<string, int>>();
        var especiales = new Dictionary<string, Dictionary<string, string>>();
        foreach (var s in todos)
        {
            var rd = DiasJugados.Racha(s.Nombre);
            valores[s.Nombre] = new()
            {
                ["horas"] = s.Minutos / 60, ["minado"] = s.Minado, ["diamantes"] = s.Diamantes, ["netherita"] = s.Netherita, ["mobs"] = s.Mobs,
                ["metros"] = s.Metros, ["record"] = s.Record, ["mejorRacha"] = rd.Mejor, ["muertes"] = s.Muertes,
                ["mensajes"] = _wrapped.MensajesTotales(s.Nombre), ["capturas"] = conteoCapturas.GetValueOrDefault(s.Nombre),
            };
            var e = new Dictionary<string, string>();
            foreach (var (clave, id) in new[] { ("diamante", "pionero_diamante"), ("nether", "pionero_nether"), ("end", "pionero_end"), ("dragon", "matadragones") })
                if (primeros.TryGetValue(clave, out var p) && p.Jugador == s.Nombre) e[id] = p.Fecha;
            if (logros.TryGetValue(s.Nombre, out var lg) && lg.TryGetValue("end", out var fEnd)) e["viajero_end"] = fEnd;
            var campeonDe = campeones.FirstOrDefault(c => c.Value == s.Nombre).Key;
            if (campeonDe != null) e["campeon"] = campeonDe + "-01";

            // Lo que guarda Minecraft en la carpeta del mundo (peces, elytra, biomas...)
            var hoyF = DateTime.Now.ToString("yyyy-MM-dd");
            if (MundoMc != null)
            {
                var x = MundoMc.Leer(s.Nombre);
                foreach (var (k, v) in x.Valores) valores[s.Nombre][k] = (int)Math.Min(int.MaxValue, v);
                valores[s.Nombre]["biomas"] = x.Biomas;
                foreach (var (logro, id) in Medallas.PorLogro)
                    if (x.Logros.TryGetValue(logro, out var f)) e[id] = f == "" ? hoyF : f;
                if (x.Valores.GetValueOrDefault("wither") > 0) e["wither"] = hoyF;
                if (x.Valores.GetValueOrDefault("warden") > 0) e["warden"] = hoyF;
                if (x.Valores.GetValueOrDefault("sinDormir") >= 5 * 24000) e["noctambulo"] = hoyF; // 5 días del juego en ticks
                await RevisarXrayAsync(s.Nombre, x);
            }
            if (_presencia.HorasAcompanado(s.Nombre) >= 20) e["companero"] = hoyF;
            especiales[s.Nombre] = e;
        }
        foreach (var cu in _medallas.RevisarUnicas(valores))
        {
            var texto = cu.Anterior != null
                ? $"👑 **{cu.Nuevo}** le quitó la medalla única **{cu.Nombre}** a **{cu.Anterior}**"
                : $"👑 **{cu.Nuevo}** ganó la medalla única **{cu.Nombre}**. Nadie más la puede tener… hasta que alguien lo supere.";
            await _avisos.AnunciarAsync(texto, botones: new[] { ("Ver sus medallas", "#j-" + Uri.EscapeDataString(cu.Nuevo)) }, nombre: cu.Nuevo, avatar: Webhook.Cara(cu.Nuevo));
        }
        foreach (var n in _medallas.Revisar(valores, especiales))
        {
            var titulo = n.Nivel == 5 ? $"🏅 **{n.Jugador}** ganó la medalla especial **{n.Nombre}**" : $"🏅 **{n.Jugador}** ganó la medalla **{n.Nombre}**";
            Diario.Instancia?.Jugador(n.Jugador, "medalla", $"Ganó la medalla {n.Nombre}");
            await _avisos.AnunciarAsync(titulo, botones: new[] { ("Ver sus medallas", "#j-" + Uri.EscapeDataString(n.Jugador)) },
                nombre: n.Jugador, avatar: Webhook.Cara(n.Jugador));
        }

        // 3. Liga del mes (y cierre del mes pasado si ya cambió)
        List<Liga.Fila> Tabla(string m) => _liga.Calcular(m, _wrapped.CopiaMes(m), primeros, _medallas.PuntosDelMes(m));
        var cierre = _liga.CerrarSiToca(mes, Tabla);
        var tabla = Tabla(mes);
        _liga.Anotar(mes, tabla);
        if (cierre is { } c)
        {
            if (CampeonNuevo != null) await CampeonNuevo(c.Mes, c.Tabla);
            // El más tonto del mes se queda en su perfil para siempre
            var stMes = _wrapped.CopiaMes(c.Mes).Stats;
            var tonto = stMes.Where(x => x.Value.GetValueOrDefault("muertes") > 0).OrderByDescending(x => x.Value.GetValueOrDefault("muertes")).FirstOrDefault();
            if (tonto.Key != null) _medallas.MasTontoDelMes(c.Mes, tonto.Key);
            // Aviso de que ya salió el Wrapped del mes
            await _avisos.AnunciarAsync($"🎁 **Ya salió el Wrapped de {Liga.NombreMes(c.Mes)}.** Ve tu mes en historias con música, y el de toda la 224 con créditos.",
                botones: new[] { ("Ver mi Wrapped", "#wrapped"), ("Wrapped de la 224", "#wrapped-224~" + c.Mes) });
        }

        // 4. Nivel, rango y clase de cada quien
        var jugadores = todos.Select(s =>
        {
            var rd = DiasJugados.Racha(s.Nombre);
            var dias = DiasJugados.Cuantos(s.Nombre);
            var meds = _medallas.Total(s.Nombre);
            var xp = XpDe(s, dias, meds);
            var nivel = NivelDe(xp);
            return new Jugador
            {
                Nombre = s.Nombre, S = s, Racha = rd.Actual, MejorRacha = rd.Mejor,
                Mensajes = _wrapped.MensajesTotales(s.Nombre), Dias = dias, Xp = xp, Nivel = nivel,
                XpNivel = XpPara(nivel), XpSiguiente = XpPara(nivel + 1), Rango = RangoDe(xp),
                Clase = ClaseDe(s, todos), Medallas = meds,
            };
        }).OrderByDescending(j => j.Xp).ToList();

        // Aviso en Discord cuando alguien sube de rango (la primera vez solo se apunta)
        var cambioRango = false;
        foreach (var j in jugadores)
        {
            var n = RangoNum(j.Xp);
            if (_rangoVisto.TryGetValue(j.Nombre, out var antes) && n > antes)
            {
                try
                {
                    await _avisos.AnunciarAsync($"⬆️ **{j.Nombre}** subió a rango **{Rangos[n]}**", new
                    {
                        title = $"¡{j.Nombre} ahora es {Rangos[n]}!",
                        description = $"Nivel **{j.Nivel}** · **{j.Xp:N0}** XP" + (n + 1 < Rangos.Length ? $"\nSiguiente: **{Rangos[n + 1]}** a los {XpRango[n + 1]:N0} XP" : "\nYa llegó al rango más alto 👑"),
                        color = ColorRango(Rangos[n]),
                        thumbnail = new { url = Skins.CuerpoUrl(j.Nombre) },
                    }, nombre: j.Nombre, avatar: Webhook.Cara(j.Nombre));
                }
                catch (Exception ex) { Console.WriteLine($"[Rango] No pude avisar: {ex.Message}"); }
            }
            if (!_rangoVisto.TryGetValue(j.Nombre, out var v) || v != n) { _rangoVisto[j.Nombre] = n; cambioRango = true; }
        }
        if (cambioRango) Archivo.Guardar(RutaRangos, _rangoVisto);

        // Rango de cada quien al server (para el título en el chat y en el Tab)
        if (Rcon != null)
        {
            foreach (var j in jugadores)
            {
                var n = RangoNum(j.Xp);
                foreach (var nombre in _alias.NombresDe(j.Nombre).Append(j.Nombre).Distinct())
                {
                    if (_rangoEnviado.TryGetValue(nombre, out var ya) && ya == n) continue;
                    try { await Rcon($"scoreboard players set {nombre} j_rango {n}"); _rangoEnviado[nombre] = n; }
                    catch (Exception ex) { Console.WriteLine($"[Rango] No pude mandar el rango de {nombre}: {ex.Message}"); }
                }
            }
        }

        // Lo de la semana (para /top semana)
        var hace7 = _historial.Hace(7) ?? new();
        var semana = todos.ToDictionary(s => s.Nombre, s =>
        {
            var antes = hace7.GetValueOrDefault(s.Nombre) ?? new();
            return s.ComoDiccionario().ToDictionary(k => k.Key, k => Math.Max(0, k.Value - antes.GetValueOrDefault(k.Key)));
        });
        var delMes = _wrapped.CopiaMes(mes).Stats;
        Ultima = new Foto { Fecha = DateTime.Now, Jugadores = jugadores, Mes = mes, Liga = tabla, Semana = semana, DelMes = delMes };

        // 5. data.json
        var uuids = _stats.Uuids();
        // Las skins se revisan aparte para no atrasar la página
        if (SkinsReales != null && Interlocked.Exchange(ref _revisandoSkins, 1) == 0)
        {
            var nombresSkins = jugadores.Select(j => j.Nombre).ToList();
            TareaSkins = Task.Run(async () =>
            {
                try { if (await SkinsReales.ActualizarAsync(nombresSkins, _alias)) Pedir(); }
                catch (Exception ex) { Console.WriteLine($"[Skins] Error: {ex.Message}"); }
                finally { Interlocked.Exchange(ref _revisandoSkins, 0); }
            });
        }
        var datos = new
        {
            actualizado = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
            luna = Admin.Luna,
            semanaDificultad = Admin.Semana,
            pagina = _config.PaginaUrl,
            jugadores = jugadores.Select(j => new
            {
                nombre = j.Nombre,
                uuid = _alias.NombresDe(j.Nombre).Select(n => uuids.GetValueOrDefault(n.ToLower())).FirstOrDefault(u => u != null),
                skin = SkinsReales?.De(j.Nombre) is { } sk ? $"{sk.Archivo}?v={sk.Hash}" : null,
                slim = SkinsReales?.De(j.Nombre)?.Slim ?? false,
                capa = SkinsReales?.De(j.Nombre) is { Capa.Length: > 0 } sc ? $"{sc.Capa}?v={sc.HashCapa}" : null,
                cuentas = _alias.NombresDe(j.Nombre).Select(n => new { nombre = n, plataforma = n.StartsWith('.') ? "bedrock" : "java" }).ToList(),
                masTonto = _medallas.MesesDeTonto(j.Nombre),
                horasAcompanado = _presencia.HorasAcompanado(j.Nombre),
                muertes = j.S.Muertes, horas = j.Horas, minutos = j.S.Minutos, minado = j.S.Minado, metros = j.S.Metros,
                mobs = j.S.Mobs, record = j.S.Record, diamantes = j.S.Diamantes, netherita = j.S.Netherita, racha = j.Racha, mejorRacha = j.MejorRacha,
                mensajes = j.Mensajes, dias = j.Dias, primerDia = _wrapped.PrimerDia(j.Nombre),
                xp = j.Xp, nivel = j.Nivel, xpNivel = j.XpNivel, xpSiguiente = j.XpSiguiente, rango = j.Rango, clase = j.Clase,
                capturas = conteoCapturas.GetValueOrDefault(j.Nombre),
                otrosNombres = _alias.NombresDe(j.Nombre).Skip(1).ToList(),
                medallas = _medallas.ParaPagina(j.Nombre, valores.GetValueOrDefault(j.Nombre) ?? new()),
                titulos = Titulos(j.S),
                mascota = j.S.Mascota,
                bestiario = j.S.Bestiario,
                cazador = j.S.Cazador,
                misiones = new
                {
                    diarias = j.S.MisDiarias,
                    semanales = j.S.MisSemanales,
                    dias = Enumerable.Range(0, 60).Where(d => (j.S.DiasMask & (1L << d)) != 0).ToList(),
                    semanas = Enumerable.Range(0, 30).Where(w => (j.S.SemanasMask & (1 << w)) != 0).ToList(),
                },
            }).ToList(),
            semana,
            liga = new
            {
                mes,
                tabla,
                pronostico = tabla.Count > 0 ? tabla.OrderByDescending(f => f.Proyeccion).First().Nombre : null,
                campeones = _liga.Campeones(),
                finales = _liga.Finales(),
                carrera = _liga.Carrera(),
                puntos = new { porHora = global::Bot224.Liga.PorHora, bloquesPorPunto = global::Bot224.Liga.BloquesPorPunto, porDiamante = global::Bot224.Liga.PorDiamante, porNetherita = global::Bot224.Liga.PorNetherita,
                               mobsPorPunto = global::Bot224.Liga.MobsPorPunto, metrosPorPunto = global::Bot224.Liga.MetrosPorPunto, porDia = global::Bot224.Liga.PorDia, porMuerte = global::Bot224.Liga.PorMuerte },
            },
            presencia = _presencia.Copia(),
            wrapped = _wrapped.Copia(),
        };
        var json = JsonSerializer.Serialize(datos, Archivo.ParaPagina);
        File.WriteAllText("data.json", json);

        if (!_github.Listo)
        {
            Console.WriteLine($"[Página] data.json listo ({jugadores.Count} jugadores). Falta github_token para subirlo.");
            return;
        }
        // Con el server apagado los números no cambian: se sube una vez y ya
        if (_stats.Apagado && _subidoApagado) return;
        await _github.SubirAsync("data.json", Encoding.UTF8.GetBytes(json), "Stats de la 224");
        _subidoApagado = _stats.Apagado;

        // El historial (para gráficas) pesa más: se sube cada hora
        if (_ultimoHistorial == DateTime.MinValue && File.Exists("ultimo_historial.txt") && DateTime.TryParse(File.ReadAllText("ultimo_historial.txt"), out var uh)) _ultimoHistorial = uh;
        if (DateTime.Now - _ultimoHistorial >= TimeSpan.FromHours(1))
        {
            var hist = JsonSerializer.Serialize(_historial.Copia());
            await _github.SubirAsync("historial.json", Encoding.UTF8.GetBytes(hist), "Historial de la 224");
            // Solo el bot que lee el log llena el diario; el de GitHub no lo pisa con uno vacío
            if (Diario.Instancia?.Copia() is { } diario && (diario.Temporada.Count > 0 || diario.Jugadores.Count > 0))
                await _github.SubirAsync("diario.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(diario, Archivo.ParaPagina)), "Diario de la 224");
            _ultimoHistorial = DateTime.Now;
            File.WriteAllText("ultimo_historial.txt", _ultimoHistorial.ToString("s"));
        }

        await SubirPerfilesAsync(jugadores);
        Console.WriteLine($"[Página] Stats subidas ({jugadores.Count} jugadores){(_stats.Apagado ? " (server apagado, con las últimas guardadas)" : "")} ✔");
    }

    // Si alguien saca demasiados diamantes para la piedra que mina, le avisa a Dylan por DM (no se publica)
    private async Task RevisarXrayAsync(string jugador, Mundo.Extra x)
    {
        if (x.Piedra < 3000 || AvisarAdmin == null) return;
        var porMil = x.Diamantes * 1000.0 / x.Piedra;
        if (porMil < 15) return;
        var clave = jugador.ToLower();
        if (_xray.TryGetValue(clave, out var f) && DateTime.TryParse(f, out var d) && DateTime.Now - d < TimeSpan.FromDays(7)) return;
        _xray[clave] = DateTime.Now.ToString("s");
        Archivo.Guardar(RutaXray, _xray);
        Console.WriteLine($"[X-ray] {jugador}: {x.Diamantes} diamantes por {x.Piedra} de piedra ({porMil:0.0} por cada 1,000)");
        try
        {
            await AvisarAdmin($"🔎 **Revisa a {jugador}**: lleva {x.Diamantes} menas de diamante por {x.Piedra:N0} bloques de piedra ({porMil:0.0} por cada 1,000). " +
                              "Lo normal es de 1 a 5. Puede ser suerte o puede ser X-ray. Esto solo te llega a ti.");
        }
        catch { }
    }

    // Una mini página por jugador para que al mandar su link por WhatsApp salga con su skin
    private async Task SubirPerfilesAsync(List<Jugador> jugadores)
    {
        const string ruta = "perfiles.json";
        var hechos = Archivo.Leer<Dictionary<string, string>>(ruta);
        var hoy = DateTime.Now.ToString("yyyy-MM-dd");
        foreach (var j in jugadores)
        {
            if (hechos.GetValueOrDefault(j.Nombre) == hoy) continue;
            var nombreHtml = System.Net.WebUtility.HtmlEncode(j.Nombre);
            var url = _config.PaginaUrl + "#j-" + Uri.EscapeDataString(j.Nombre);
            var desc = $"Nivel {j.Nivel} · {j.Rango} · {j.Horas:0.#} h jugadas · {j.S.Diamantes} diamantes · {j.S.Muertes} muertes";
            var html = $"""
                <!doctype html>
                <html lang="es"><head><meta charset="utf-8">
                <title>{nombreHtml} en la 224</title>
                <meta property="og:title" content="{nombreHtml} · Minecraft 224">
                <meta property="og:description" content="{desc}">
                <meta property="og:image" content="{Skins.CuerpoUrl(j.Nombre)}">
                <meta property="og:type" content="profile">
                <meta name="twitter:card" content="summary">
                <meta name="theme-color" content="#5fd068">
                <meta http-equiv="refresh" content="0; url={url}">
                </head><body><script>location.replace({JsonSerializer.Serialize(url)})</script>
                <a href="{url}">Ver el perfil de {nombreHtml}</a></body></html>
                """;
            try
            {
                await _github.SubirAsync($"jugador/{j.Nombre}.html", Encoding.UTF8.GetBytes(html), $"Perfil de {j.Nombre}");
                hechos[j.Nombre] = hoy;
            }
            catch (Exception ex) { Console.WriteLine($"[Página] No se pudo subir el perfil de {j.Nombre}: {ex.Message}"); }
        }
        Archivo.Guardar(ruta, hechos);
    }
}
