using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Models;

namespace SmartAdvisor.Core.Experto;

public sealed record MateriaPlan(string Id, string Clave, string Nombre, int Creditos, string Area, string Razon);
public sealed record PeriodoPlan(int Numero, string Periodo, IReadOnlyList<MateriaPlan> Materias, int Creditos);

/// <summary>Resultado de una estrategia de búsqueda sobre el espacio de estados.</summary>
public sealed record ResultadoBusqueda(
    string Estrategia, bool Encontrada, int Periodos, int NodosGenerados, int NodosExpandidos, string Descripcion);

/// <summary>Nodo del árbol de búsqueda (A*): Tipo = raiz · expandido · frontera · meta.</summary>
public sealed record NodoBusqueda(int Id, int? Padre, int Nivel, string Accion, int Pendientes, string Tipo, bool EnRuta);

/// <summary>Una especialidad candidata como meta alternativa del espacio de rutas de formación.</summary>
public sealed record RutaAlternativa(
    string EspecialidadId, string Especialidad, string Estado, int Pendientes, int Periodos, int Creditos);

public sealed record Trayectoria(
    string AlumnoId, string Alumno, string EspecialidadId, string Especialidad, int MaxPorPeriodo,
    IReadOnlyList<PeriodoPlan> Periodos, int TotalMaterias, int TotalCreditos,
    int RutasOptimas, IReadOnlyList<ResultadoBusqueda> Estrategias,
    IReadOnlyList<NodoBusqueda> Arbol, bool ArbolTruncado,
    IReadOnlyList<RutaAlternativa> Alternativas, string Resumen);

/// <summary>
/// TRAYECTORIAS ACADÉMICAS como problema de BÚSQUEDA en un espacio de estados:
///   · estado    = conjunto de materias ya aprobadas (de las que hacen falta);
///   · operador  = cursar en un periodo hasta K materias cuyos prerrequisitos ya están aprobados;
///   · meta      = tener aprobadas todas las materias necesarias (las decide el motor lógico: necesaria/3);
///   · costo     = número de periodos.
/// Se comparan tres estrategias: anchura (BFS), profundidad recursiva (DFS con límite) y A* con heurística admisible.
/// </summary>
public static class Trayectorias
{
    private const int MaxNodosArbol = 70;
    private const int MaxMateriasExactas = 18;

    public static Trayectoria Calcular(
        BaseConocimiento kb, DatosAcademicos datos, string alumno, string esp,
        int maxPorPeriodo = 3, string periodoInicial = "2027-1", Motor? motorExterno = null)
    {
        var motor = motorExterno ?? new Motor(kb.Clausulas);
        var k = Math.Clamp(maxPorPeriodo, 1, 6);

        // 1) Las materias que hacen falta las decide la LÓGICA (regla recursiva requiere/2 + necesaria/3).
        var v = new Variable("M");
        var necesarias = motor.Resolver($"necesaria({alumno}, {esp}, M)")
            .Select(s => s.Valor(v).ToString()).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var alternativas = Alternativas(kb, datos, alumno, k, motor);
        var nombreAlumno = kb.NombreDe(alumno);
        var nombreEsp = kb.NombreDe(esp);

        if (necesarias.Count == 0)
            return Vacia(alumno, nombreAlumno, esp, nombreEsp, k, alternativas,
                $"{nombreAlumno} ya aprobó o cursa todo lo necesario para {nombreEsp}.");
        if (necesarias.Count > 60)
            throw new InvalidOperationException("Demasiadas materias pendientes para el espacio de búsqueda.");

        var espacio = new Espacio(kb, datos, necesarias, k);
        var meta = espacio.Meta;
        var inicio = 0UL;

        // 2) Tres estrategias sobre el mismo espacio.
        var bfs = espacio.Anchura(inicio);
        var dfs = espacio.Profundidad(inicio);
        var ast = espacio.AEstrella(inicio, MaxNodosArbol);

        var ruta = ast.Ruta ?? bfs.Ruta ?? new List<ulong>();
        var periodos = ruta.Select((combo, i) => new PeriodoPlan(
            i + 1, Etiqueta(periodoInicial, i),
            espacio.Indices(combo).Select(ix => espacio.Plan(ix, esp, kb, motor, alumno)).ToList(),
            espacio.Indices(combo).Sum(ix => espacio.Creditos(ix)))).ToList();

        var optimas = necesarias.Count <= MaxMateriasExactas ? espacio.ContarOptimas(inicio) : -1;
        var estrategias = new List<ResultadoBusqueda>
        {
            new("Anchura (BFS)", bfs.Ruta is not null, bfs.Ruta?.Count ?? 0, bfs.Generados, bfs.Expandidos,
                "Explora por niveles; garantiza el mínimo de periodos pero visita muchos estados."),
            new("Profundidad (DFS recursiva)", dfs.Ruta is not null, dfs.Ruta?.Count ?? 0, dfs.Generados, dfs.Expandidos,
                "Recursión con límite de profundidad; rápida, pero no garantiza el mínimo de periodos."),
            new("A* (heurística)", ast.Ruta is not null, ast.Ruta?.Count ?? 0, ast.Generados, ast.Expandidos,
                "f = g + h con h = máx(cadena de prerrequisitos más larga, ⌈pendientes/K⌉); óptimo y explora menos.")
        };

        var total = periodos.Sum(p => p.Materias.Count);
        var creditos = periodos.Sum(p => p.Creditos);
        var resumen = ast.Ruta is null
            ? $"No existe trayectoria hacia {nombreEsp}: los prerrequisitos forman un ciclo."
            : $"{nombreAlumno}: {total} materias ({creditos} créditos) en {periodos.Count} periodos hacia {nombreEsp}, "
              + $"con máximo {k} por periodo." + (optimas > 1 ? $" Existen {optimas} rutas óptimas distintas." : "");

        return new Trayectoria(alumno, nombreAlumno, esp, nombreEsp, k, periodos, total, creditos,
            optimas, estrategias, ast.Arbol, ast.Truncado, alternativas, resumen);
    }

    private static Trayectoria Vacia(string alumno, string nombre, string esp, string nombreEsp, int k,
        IReadOnlyList<RutaAlternativa> alt, string resumen) =>
        new(alumno, nombre, esp, nombreEsp, k, Array.Empty<PeriodoPlan>(), 0, 0, 1,
            Array.Empty<ResultadoBusqueda>(), Array.Empty<NodoBusqueda>(), false, alt, resumen);

    /// <summary>"2027-1", índice 0 → "2027-1"; índice 1 → "2027-2"; índice 2 → "2028-1"…</summary>
    public static string Etiqueta(string inicial, int i)
    {
        var p = inicial.Split('-');
        var anio = int.Parse(p[0]);
        var sem = p.Length > 1 && p[1] == "2" ? 1 : 0;
        var n = sem + i;
        return $"{anio + n / 2}-{n % 2 + 1}";
    }

    /// <summary>El espacio de rutas de formación: la misma búsqueda hacia cada especialidad del catálogo.</summary>
    private static IReadOnlyList<RutaAlternativa> Alternativas(
        BaseConocimiento kb, DatosAcademicos datos, string alumno, int k, Motor motor)
    {
        var lista = new List<RutaAlternativa>();
        var estados = new Dictionary<string, string>();
        foreach (var r in motor.Resolver($"recomienda({alumno}, E)")) estados[r.Valor(new Variable("E")).ToString()] = "recomendada";
        foreach (var r in motor.Resolver($"condicionada({alumno}, E)")) estados.TryAdd(r.Valor(new Variable("E")).ToString(), "condicionada");

        foreach (var e in datos.Especialidades)
        {
            var ae = Atomos.DeId(e.Id);
            var v = new Variable("M");
            var nec = motor.Resolver($"necesaria({alumno}, {ae}, M)")
                .Select(s => s.Valor(v).ToString()).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var periodos = 0; var creditos = 0;
            if (nec.Count > 0 && nec.Count <= 60)
            {
                var esp = new Espacio(kb, datos, nec, k);
                var r = esp.AEstrella(0UL, 0);
                periodos = r.Ruta?.Count ?? 0;
                creditos = Enumerable.Range(0, nec.Count).Sum(esp.Creditos);
            }
            lista.Add(new RutaAlternativa(ae, e.Nombre, estados.GetValueOrDefault(ae, "sin-recomendacion"), nec.Count, periodos, creditos));
        }
        return lista;
    }

    // ───────────────────────────── espacio de estados ─────────────────────────────

    private sealed record Resultado(List<ulong>? Ruta, int Generados, int Expandidos,
        IReadOnlyList<NodoBusqueda> Arbol, bool Truncado);

    private sealed class Espacio
    {
        private readonly string[] _t;
        private readonly Materia?[] _info;
        private readonly ulong[] _pre;       // prerrequisitos (dentro del conjunto) de cada materia, como máscara
        private readonly int[] _altura;      // longitud de la cadena más larga que depende de la materia (ella incluida)
        private readonly int[] _orden;       // índices ordenados por urgencia
        private readonly int _k;
        private readonly Dictionary<ulong, int> _minimo = new();

        public Espacio(BaseConocimiento kb, DatosAcademicos datos, List<string> necesarias, int k)
        {
            _t = necesarias.ToArray();
            _k = k;
            var pos = _t.Select((a, i) => (a, i)).ToDictionary(x => x.a, x => x.i);
            _info = _t.Select(a => datos.Materias.FirstOrDefault(m => Atomos.DeId(m.Id) == a)).ToArray();
            _pre = new ulong[_t.Length];
            foreach (var h in kb.Hechos.Where(c => c.Cabeza.Functor == "prerrequisito" && c.Cabeza.Aridad == 2))
            {
                var m = h.Cabeza.Args[0].ToString(); var p = h.Cabeza.Args[1].ToString();
                if (pos.TryGetValue(m, out var im) && pos.TryGetValue(p, out var ip)) _pre[im] |= 1UL << ip;
            }
            _altura = new int[_t.Length];
            var visitando = new bool[_t.Length];
            for (var i = 0; i < _t.Length; i++) Altura(i, visitando);
            _orden = Enumerable.Range(0, _t.Length)
                .OrderByDescending(i => _altura[i]).ThenBy(i => _info[i]?.Semestre ?? 99).ThenBy(i => i).ToArray();
        }

        public int N => _t.Length;
        public ulong Meta => N == 64 ? ulong.MaxValue : (1UL << N) - 1;
        public int Creditos(int i) => _info[i]?.Creditos ?? 5;

        private int Altura(int i, bool[] visitando)
        {
            if (_altura[i] > 0) return _altura[i];
            if (visitando[i]) return 1; // ciclo: se corta
            visitando[i] = true;
            var mejor = 1;
            for (var j = 0; j < _t.Length; j++)
                if ((_pre[j] & (1UL << i)) != 0) mejor = Math.Max(mejor, 1 + Altura(j, visitando));
            visitando[i] = false;
            return _altura[i] = mejor;
        }

        public IEnumerable<int> Indices(ulong mascara)
        {
            for (var i = 0; i < _t.Length; i++) if ((mascara & (1UL << i)) != 0) yield return i;
        }

        public MateriaPlan Plan(int i, string esp, BaseConocimiento kb, Motor motor, string alumno)
        {
            var m = _info[i];
            string razon;
            if (kb.Hechos.Any(h => h.Cabeza.Functor == "materia_de" && h.Cabeza.Args[0].ToString() == esp && h.Cabeza.Args[1].ToString() == _t[i]))
                razon = "materia de la especialidad";
            else
            {
                var dep = motor.Resolver(new Termino[] { Parser.Meta($"materia_de({esp}, X)"), Parser.Meta($"requiere(X, {_t[i]})") }).FirstOrDefault();
                razon = dep is null ? "prerrequisito" : "prerrequisito de " + kb.NombreDe(dep.Valor(new Variable("X")).ToString());
            }
            return new MateriaPlan(m?.Id ?? _t[i], m?.Clave ?? _t[i], m?.Nombre ?? kb.NombreDe(_t[i]),
                m?.Creditos ?? 5, m?.Area ?? "", razon);
        }

        /// <summary>Materias que se pueden cursar ahora: faltan y todos sus prerrequisitos ya están aprobados. Ordenadas por urgencia.</summary>
        private List<int> Disponibles(ulong estado) =>
            _orden.Where(i => (estado & (1UL << i)) == 0 && (_pre[i] & ~estado) == 0).ToList();

        /// <summary>Operadores: todas las combinaciones de min(K, disponibles) materias (cursar menos nunca conviene).</summary>
        private IEnumerable<ulong> Hijos(ulong estado)
        {
            var disp = Disponibles(estado);
            if (disp.Count == 0) yield break;
            var k = Math.Min(_k, disp.Count);
            foreach (var c in Combinaciones(disp, 0, k, 0UL)) yield return c;
        }

        private static IEnumerable<ulong> Combinaciones(List<int> lista, int desde, int faltan, ulong acumulado)
        {
            if (faltan == 0) { yield return acumulado; yield break; }
            for (var i = desde; i <= lista.Count - faltan; i++)
                foreach (var c in Combinaciones(lista, i + 1, faltan - 1, acumulado | (1UL << lista[i])))
                    yield return c;
        }

        private int Pendientes(ulong estado) => N - System.Numerics.BitOperations.PopCount(estado);

        /// <summary>h(estado): admisible. Nunca sobrestima los periodos que faltan.</summary>
        private int H(ulong estado)
        {
            var maxAltura = 0;
            for (var i = 0; i < _t.Length; i++)
                if ((estado & (1UL << i)) == 0) maxAltura = Math.Max(maxAltura, _altura[i]);
            var p = Pendientes(estado);
            return Math.Max(maxAltura, (p + _k - 1) / _k);
        }

        private string Accion(ulong combo) =>
            "cursar " + string.Join(" + ", Indices(combo).Select(i => _info[i]?.Clave ?? _t[i]));

        // ── Anchura ──
        public Resultado Anchura(ulong inicio)
        {
            var padre = new Dictionary<ulong, (ulong, ulong)>();
            var visto = new HashSet<ulong> { inicio };
            var cola = new Queue<ulong>(); cola.Enqueue(inicio);
            int gen = 1, exp = 0;
            while (cola.Count > 0)
            {
                var e = cola.Dequeue(); exp++;
                if (e == Meta) return new Resultado(Reconstruir(padre, e, inicio), gen, exp, Array.Empty<NodoBusqueda>(), false);
                foreach (var c in Hijos(e))
                {
                    gen++;
                    var h = e | c;
                    if (visto.Add(h)) { padre[h] = (e, c); cola.Enqueue(h); }
                }
            }
            return new Resultado(null, gen, exp, Array.Empty<NodoBusqueda>(), false);
        }

        // ── Profundidad (recursiva, con límite) ──
        public Resultado Profundidad(ulong inicio)
        {
            int gen = 1, exp = 0;
            var mejorProf = new Dictionary<ulong, int> { [inicio] = 0 };
            var ruta = new List<ulong>();
            bool Rec(ulong e, int prof)
            {
                exp++;
                if (e == Meta) return true;
                if (prof >= N) return false; // límite: nunca hacen falta más de N periodos
                foreach (var c in Hijos(e))
                {
                    gen++;
                    var h = e | c;
                    if (mejorProf.TryGetValue(h, out var d) && d <= prof + 1) continue;
                    mejorProf[h] = prof + 1;
                    ruta.Add(c);
                    if (Rec(h, prof + 1)) return true;
                    ruta.RemoveAt(ruta.Count - 1);
                }
                return false;
            }
            var ok = Rec(inicio, 0);
            return new Resultado(ok ? ruta : null, gen, exp, Array.Empty<NodoBusqueda>(), false);
        }

        // ── A* ──
        public Resultado AEstrella(ulong inicio, int maxNodosArbol)
        {
            var abiertos = new PriorityQueue<(ulong Estado, int G, int Nodo), (int F, int H, long Orden)>();
            var mejorG = new Dictionary<ulong, int> { [inicio] = 0 };
            var padre = new Dictionary<ulong, (ulong, ulong)>();
            var nodos = new List<(int Id, int? Padre, int Nivel, string Accion, int Pend, string Tipo)>();
            var idDe = new Dictionary<ulong, int>();
            var truncado = false;
            long orden = 0; int gen = 1, exp = 0;

            int Registrar(ulong estado, int? pad, int nivel, string accion)
            {
                if (maxNodosArbol <= 0) return -1;
                if (nodos.Count >= maxNodosArbol) { truncado = true; return -1; }
                var id = nodos.Count;
                nodos.Add((id, pad, nivel, accion, Pendientes(estado), pad is null ? "raiz" : "frontera"));
                idDe[estado] = id;
                return id;
            }

            var raiz = Registrar(inicio, null, 0, "estado inicial");
            abiertos.Enqueue((inicio, 0, raiz), (H(inicio), H(inicio), orden++));
            int nodoMeta = -1;

            while (abiertos.TryDequeue(out var actual, out _))
            {
                var (e, g, nodo) = actual;
                if (mejorG.TryGetValue(e, out var gm) && gm < g) continue;
                exp++;
                if (nodo >= 0 && nodos[nodo].Tipo == "frontera") nodos[nodo] = nodos[nodo] with { Tipo = "expandido" };
                if (e == Meta)
                {
                    if (nodo >= 0) nodos[nodo] = nodos[nodo] with { Tipo = "meta" };
                    nodoMeta = nodo;
                    var ruta = Reconstruir(padre, e, inicio);
                    return new Resultado(ruta, gen, exp, Arbol(nodos, nodoMeta), truncado);
                }
                foreach (var c in Hijos(e))
                {
                    gen++;
                    var h = e | c;
                    var g2 = g + 1;
                    if (mejorG.TryGetValue(h, out var previo) && previo <= g2) continue;
                    mejorG[h] = g2; padre[h] = (e, c);
                    var hn = H(h);
                    var id = Registrar(h, nodo >= 0 ? nodo : null, g2, Accion(c));
                    abiertos.Enqueue((h, g2, id), (g2 + hn, hn, orden++));
                }
            }
            return new Resultado(null, gen, exp, Arbol(nodos, -1), truncado);
        }

        private static IReadOnlyList<NodoBusqueda> Arbol(
            List<(int Id, int? Padre, int Nivel, string Accion, int Pend, string Tipo)> nodos, int meta)
        {
            var enRuta = new HashSet<int>();
            for (var n = meta; n >= 0; n = nodos[n].Padre ?? -1) { enRuta.Add(n); if (nodos[n].Padre is null) break; }
            return nodos.Select(n => new NodoBusqueda(n.Id, n.Padre, n.Nivel, n.Accion, n.Pend, n.Tipo, enRuta.Contains(n.Id))).ToList();
        }

        private static List<ulong> Reconstruir(Dictionary<ulong, (ulong, ulong)> padre, ulong fin, ulong inicio)
        {
            var ruta = new List<ulong>();
            for (var e = fin; e != inicio;) { var (p, c) = padre[e]; ruta.Add(c); e = p; }
            ruta.Reverse();
            return ruta;
        }

        // ── Conteo exacto de rutas óptimas (programación dinámica sobre el espacio) ──
        private int Minimo(ulong e)
        {
            if (e == Meta) return 0;
            if (_minimo.TryGetValue(e, out var m)) return m;
            var mejor = int.MaxValue / 2;
            foreach (var c in Hijos(e)) mejor = Math.Min(mejor, 1 + Minimo(e | c));
            return _minimo[e] = mejor;
        }

        public int ContarOptimas(ulong inicio)
        {
            var memo = new Dictionary<ulong, long>();
            long Contar(ulong e)
            {
                if (e == Meta) return 1;
                if (memo.TryGetValue(e, out var v)) return v;
                var falta = Minimo(e);
                long total = 0;
                foreach (var c in Hijos(e)) if (Minimo(e | c) == falta - 1) total += Contar(e | c);
                return memo[e] = total;
            }
            return (int)Math.Min(Contar(inicio), int.MaxValue);
        }
    }
}
