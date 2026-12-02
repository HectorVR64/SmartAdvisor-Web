// Verificación sin NuGet: ejecuta con `dotnet run --project SmartAdvisor.Verificacion` (no necesita xUnit).
using SmartAdvisor.Core.Experto;
using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Models;
using SmartAdvisor.Core.Services;

var carpeta = Path.Combine(AppContext.BaseDirectory, "Data");
var kb = BaseConocimiento.DesdeCarpeta(carpeta);
var datos = new RepositorioJson(carpeta).Cargar();
int ok = 0, mal = 0;
void Check(string nombre, bool cond, string extra = "")
{
    if (cond) ok++; else mal++;
    Console.WriteLine($"{(cond ? "  OK " : " FALLA")} {nombre} {extra}");
}

Console.WriteLine("== Recursión: requiere/2 ==");
var motor = new Motor(kb.Clausulas);
var req = motor.Resolver("requiere(mat_401, P)").Select(s => s.Valor(new Variable("P")).ToString()).OrderBy(x => x).ToList();
Check("mat_401 requiere (mat_205, mat_301)", string.Join(",", req) == "mat_205,mat_301", string.Join(",", req));
var req2 = motor.Resolver("requiere(mat_330, P)").Select(s => s.Valor(new Variable("P")).ToString()).OrderBy(x => x).ToList();
Check("mat_330 requiere 3 niveles (mat_101, mat_110, mat_220)", string.Join(",", req2) == "mat_101,mat_110,mat_220", string.Join(",", req2));
Check("el motor midió profundidad de recursión > 0", motor.ProfundidadAlcanzada > 0, $"prof={motor.ProfundidadAlcanzada} inf={motor.Inferencias}");
Check("regla requiere detectada como recursiva", kb.Reglas.Count(SistemaExperto.EsRecursiva) == 1);

Console.WriteLine("== Control: límite de inferencias ==");
bool corto = false;
try { new Motor(kb.Clausulas, 5).Resolver("requiere(mat_401, P)").ToList(); } catch (InvalidOperationException) { corto = true; }
Check("el límite de inferencias corta la búsqueda", corto);

Console.WriteLine("== Sincronización hechos <- JSON ==");
var sync = Sincronizacion.Sincronizar(kb, datos);
string[] clave = { "aprobada", "cursando", "promedio", "interes", "prerrequisito", "materia_de" };
foreach (var f in clave)
{
    var estaticos = kb.Hechos.Where(h => h.Cabeza.Functor == f).Select(h => h.ToString()).ToHashSet();
    var generados = sync.Hechos.Where(h => h.Cabeza.Functor == f).Select(h => h.ToString()).ToHashSet();
    Check($"hechos {f}: los generados cubren los del archivo", estaticos.IsSubsetOf(generados), $"{estaticos.Count} vs {generados.Count}");
}
// los resultados del Parcial 3 no cambian
foreach (var (a, esperada) in new[] { ("ana", "esp_ia"), ("luis", "esp_des"), ("sofia", ""), ("diego", "") })
{
    var antes = Inferencia.Inferir(kb, a); var despues = Inferencia.Inferir(sync, a);
    Check($"{a}: misma recomendación antes/después de sincronizar ({antes.Recomendada?.Id ?? "ninguna"})",
        antes.Recomendada?.Id == despues.Recomendada?.Id && antes.MateriasSugeridas.Count == despues.MateriasSugeridas.Count);
    Check($"{a}: recomendada esperada", (antes.Recomendada?.Id ?? "") == esperada);
}

Console.WriteLine("== Expediente: Ana (IA) ==");
var ana = SistemaExperto.Evaluar(kb, datos, "ALU-001");
Console.WriteLine(ana.Inferencia.Explicacion);
Check("Ana: objetivo = esp_ia, recomendada", ana.EspecialidadId == "esp_ia" && ana.Estado == "recomendada");
Check("Ana: explicación con árbol", ana.Explicaciones.Count == 1 && ana.Explicaciones[0].Arbol.Hijos.Count >= 3, ana.Explicaciones[0].Resumen);
Check("Ana: pendientes = 401 y 402 (después de 301 aprobada)", ana.Trayectoria is { } t0 && t0.TotalMaterias == 2, ana.Trayectoria?.Resumen ?? "");
Check("Ana: materias 401/402 sugeridas", ana.Materias.Count(m => m.Estado == "sugerida") == 2);
Console.WriteLine(ana.Explicaciones[0].Arbol.Meta + " ← " + ana.Explicaciones[0].Arbol.Origen);

Console.WriteLine("== Expediente: Sofía (condicionada) ==");
var sof = SistemaExperto.Evaluar(kb, datos, "ALU-003");
Check("Sofía: condicionada en Datos", sof.Estado == "condicionada" && sof.EspecialidadId == "esp_dat");
var pq = sof.PorQueNo.FirstOrDefault();
Check("Sofía: por qué no -> falla 78 ≥ 80", pq is not null && pq.Condiciones.Any(c => c.Estado == "falla" && c.Texto.Contains("78") && c.Texto.Contains("80")),
    string.Join(" | ", (pq?.Condiciones.Select(c => c.Estado + ":" + c.Texto) ?? Array.Empty<string>())));

Console.WriteLine("== Expediente: Diego (sin especialidad) ==");
var die = SistemaExperto.Evaluar(kb, datos, "ALU-004");
Check("Diego: sin objetivo ni trayectoria", die.EspecialidadId is null && die.Trayectoria is null);

Console.WriteLine("== Trayectorias: alumno sin historial hacia IA ==");
var nuevo = new Alumno("ALU-005", "202610005", "Mara Nueva", 1, 92m, new[] { "IA" }, "activo");
var datos2 = datos with { Alumnos = datos.Alumnos.Append(nuevo).ToList() };
var m = SistemaExperto.Evaluar(kb, datos2, "ALU-005");
var t = m.Trayectoria!;
Console.WriteLine(t.Resumen);
foreach (var p in t.Periodos) Console.WriteLine($"   {p.Periodo}: " + string.Join(" + ", p.Materias.Select(x => x.Clave + " (" + x.Razon + ")")));
Check("Nueva: reconocida por el motor y recomendada IA", m.EspecialidadId == "esp_ia" && m.Estado == "recomendada");
Check("Nueva: 7 materias (IA ×4 + 205, 110, 101)", t.TotalMaterias == 7, $"{t.TotalMaterias}");
Check("A*: encuentra plan", t.Estrategias[2].Encontrada);
Check("BFS y A* dan el mismo número de periodos (óptimo)", t.Estrategias[0].Periodos == t.Estrategias[2].Periodos, $"{t.Estrategias[0].Periodos} {t.Estrategias[2].Periodos}");
Check("DFS no baja del óptimo", t.Estrategias[1].Periodos >= t.Estrategias[2].Periodos);
Check("A* expande <= BFS", t.Estrategias[2].NodosExpandidos <= t.Estrategias[0].NodosExpandidos, $"{t.Estrategias[2].NodosExpandidos} vs {t.Estrategias[0].NodosExpandidos}");
Check("rutas óptimas >= 1", t.RutasOptimas >= 1, $"{t.RutasOptimas}");
Check("plan respeta K=3 por periodo", t.Periodos.All(p => p.Materias.Count <= 3));
// prerrequisitos respetados en el plan
var pos = t.Periodos.SelectMany(p => p.Materias.Select(x => (x.Id, p.Numero))).ToDictionary(x => x.Id, x => x.Numero);
bool prereqOk = datos2.Materias.Where(x => pos.ContainsKey(x.Id)).All(x => x.Prerrequisitos.All(pr => !pos.ContainsKey(pr) || pos[pr] < pos[x.Id]));
Check("ninguna materia antes que su prerrequisito", prereqOk);
Check("etiquetas de periodo consecutivas", t.Periodos[0].Periodo == "2027-1" && t.Periodos[1].Periodo == "2027-2" && t.Periodos[2].Periodo == "2028-1");
Check("árbol de búsqueda con ruta marcada", t.Arbol.Count > 1 && t.Arbol.Any(n => n.Tipo == "meta" && n.EnRuta));
Check("alternativas: una por especialidad", t.Alternativas.Count == 3);
// K=1: cada periodo una materia
var k1 = SistemaExperto.Evaluar(kb, datos2, "ALU-005", maxPorPeriodo: 1).Trayectoria!;
Check("K=1 → 7 periodos", k1.Periodos.Count == 7);
var k6 = SistemaExperto.Evaluar(kb, datos2, "ALU-005", maxPorPeriodo: 6).Trayectoria!;
Check("K=6 → periodos = cadena crítica (3)", k6.Periodos.Count == 3, $"{k6.Periodos.Count}");

Console.WriteLine("== Plan y automatización ==");
var ejec = Automatizacion.NuevoAlumno(kb, datos2, "ALU-005", "Local", "2026-12-01T00:00:00Z", "RUN-1");
Check("flujo: 4 pasos ok", ejec.Estado == "completada" && ejec.Pasos.Count == 4 && ejec.Pasos.All(p => p.Estado == "ok"));
Check("plan con certificaciones y cursos", ejec.Plan!.Certificaciones.Count > 0 && ejec.Plan.Cursos.Count > 0);
Console.WriteLine(ejec.Plan!.Texto());
var falla = Automatizacion.NuevoAlumno(kb, datos2, "ALU-999", "Local", "x", "RUN-2");
Check("flujo con alumno inexistente falla limpio", falla.Estado == "fallida");

Console.WriteLine("== Serialización JSON (Function/Web) ==");
var json = JsonConfig.Serializar(m);
var vuelta = JsonConfig.Deserializar<ExpedienteExperto>(json);
Check("ExpedienteExperto ida y vuelta JSON", vuelta is not null && vuelta.Trayectoria!.TotalMaterias == 7 && vuelta.Explicaciones.Count == 1);

foreach (var kk in new[] { 1, 2, 3, 4 })
{
    var tk = SistemaExperto.Evaluar(kb, datos2, "ALU-005", maxPorPeriodo: kk).Trayectoria!;
    Console.WriteLine($"K={kk}: periodos={tk.Periodos.Count} rutas óptimas={tk.RutasOptimas} | " + string.Join(" | ", tk.Estrategias.Select(e => $"{e.Estrategia.Split(' ')[0]} per={e.Periodos} gen={e.NodosGenerados} exp={e.NodosExpandidos}")));
}
Console.WriteLine($"\nRESULTADO: {ok} OK, {mal} fallas");
return mal == 0 ? 0 : 1;
