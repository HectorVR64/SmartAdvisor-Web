using System.Net.Http.Json;
using System.Text.Json;
using SmartAdvisor.Core.Experto;
using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Models;
using SmartAdvisor.Core.Services;

namespace SmartAdvisor.Web.Services;

public sealed record ResultadoExperto(ExpedienteExperto Expediente, string Origen, string? Aviso);

/// <summary>
/// Sistema experto para el sitio. Si hay una Azure Function configurada (StudentAnalyzer:BaseUrl) le manda los datos
/// por POST /api/experto/{alumno}; si no responde, razona en el propio sitio con el MISMO código de SmartAdvisor.Core.
/// </summary>
public sealed class ExpertoServicio
{
    private readonly RepositorioJson _repo;
    private readonly HttpClient _http;
    private readonly bool _hayFuncion;

    public ExpertoServicio(RepositorioJson repo, HttpClient http, IConfiguration cfg)
    {
        _repo = repo;
        _http = http;
        _hayFuncion = !string.IsNullOrWhiteSpace(cfg["StudentAnalyzer:BaseUrl"]);
    }

    /// <summary>Hechos y reglas de la carpeta de trabajo (hechos.json y reglas_logicas.json).</summary>
    public BaseConocimiento Base() => BaseConocimiento.DesdeCarpeta(_repo.Directorio);

    public async Task<ResultadoExperto> EvaluarAsync(string alumno, string? esp, int k, CancellationToken ct = default)
    {
        var datos = _repo.Cargar();
        if (_hayFuncion)
        {
            try
            {
                var cuerpo = new SolicitudExperto(alumno, datos, esp, k);
                var r = await _http.PostAsJsonAsync("api/experto/" + Uri.EscapeDataString(alumno), cuerpo, JsonConfig.Opciones, ct);
                r.EnsureSuccessStatusCode();
                var e = await r.Content.ReadFromJsonAsync<ExpedienteExperto>(JsonConfig.Opciones, ct);
                if (e is not null) return new ResultadoExperto(e, "Azure Function", null);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ResultadoExperto(SistemaExperto.Evaluar(Base(), datos, alumno, esp, k), "Cálculo local",
                    "No se pudo llamar a la Azure Function (" + ex.Message + "). Se razonó localmente.");
            }
        }
        return new ResultadoExperto(SistemaExperto.Evaluar(Base(), datos, alumno, esp, k), "Cálculo local", null);
    }
}

/// <summary>
/// Ejecuta el flujo "nuevo alumno → recalcular trayectoria → generar plan académico".
/// Con LogicApp:Url lo dispara en Azure Logic Apps; si no está configurada (o falla) lo ejecuta en el sitio.
/// Cada ejecución queda guardada en automatizaciones.json.
/// </summary>
public sealed class AutomatizacionServicio
{
    private const string Archivo = "automatizaciones";
    private readonly RepositorioJson _repo;
    private readonly HttpClient _http;
    private readonly string? _urlLogicApp;

    public AutomatizacionServicio(RepositorioJson repo, HttpClient http, IConfiguration cfg)
    {
        _repo = repo;
        _http = http;
        _urlLogicApp = cfg["LogicApp:Url"];
    }

    public bool HayLogicApp => !string.IsNullOrWhiteSpace(_urlLogicApp);

    public IReadOnlyList<EjecucionAutomatizacion> Historial() =>
        _repo.Leer<EjecucionAutomatizacion>(Archivo).OrderByDescending(e => e.Inicio).ToList();

    public EjecucionAutomatizacion? Buscar(string id) => Historial().FirstOrDefault(e => e.Id == id);

    public async Task<EjecucionAutomatizacion> EjecutarAsync(string alumnoId, CancellationToken ct = default)
    {
        var datos = _repo.Cargar();
        var kb = BaseConocimiento.DesdeCarpeta(_repo.Directorio);
        var ahora = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        var id = "RUN-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        EjecucionAutomatizacion ejecucion;

        if (HayLogicApp)
        {
            try { ejecucion = await ViaLogicAppAsync(datos, alumnoId, ahora, id, ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                var local = Automatizacion.NuevoAlumno(kb, datos, alumnoId, "Local (la Logic App no respondió)", ahora, id);
                ejecucion = local with { Pasos = local.Pasos.Prepend(
                    new PasoAutomatizacion(0, "Llamar a la Logic App", "Azure Logic App", "error", -1, ex.Message)).ToList() };
            }
        }
        else
        {
            ejecucion = Automatizacion.NuevoAlumno(kb, datos, alumnoId, "Local (sin Logic App configurada)", ahora, id);
        }

        Guardar(ejecucion);
        return ejecucion;
    }

    private async Task<EjecucionAutomatizacion> ViaLogicAppAsync(
        DatosAcademicos datos, string alumnoId, string ahora, string id, CancellationToken ct)
    {
        var alumno = datos.Alumnos.FirstOrDefault(a => a.Id == alumnoId)
            ?? throw new InvalidOperationException($"No existe el alumno {alumnoId}.");
        var respuesta = await _http.PostAsJsonAsync(_urlLogicApp, new SolicitudExperto(alumnoId, datos), JsonConfig.Opciones, ct);
        respuesta.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct));
        var raiz = doc.RootElement;
        var tray = raiz.GetProperty("trayectoria").Deserialize<Trayectoria>(JsonConfig.Opciones)
            ?? throw new InvalidOperationException("La Logic App no devolvió la trayectoria.");
        var plan = raiz.GetProperty("plan").Deserialize<PlanAcademico>(JsonConfig.Opciones)
            ?? throw new InvalidOperationException("La Logic App no devolvió el plan.");

        var pasos = new List<PasoAutomatizacion>
        {
            new(1, "Recibir nuevo alumno", "Logic App · disparador HTTP", "ok", -1, $"{alumno.Nombre} · {alumno.Matricula} · promedio {alumno.Promedio}"),
            new(2, "Recalcular trayectoria", "Logic App → TrayectoriaFunction", "ok", -1, tray.Resumen),
            new(3, "Generar plan académico", "Logic App → PlanAcademicoFunction", "ok", -1,
                plan.Especialidad is null ? "Sin especialidad recomendada" : $"Plan hacia {plan.Especialidad}: {plan.Periodos.Count} periodos"),
            new(4, "Responder al sitio", "Logic App · acción Response", "ok", -1, "Plan entregado a SmartAdvisor.Web")
        };
        return new EjecucionAutomatizacion(id, "Nuevo alumno", alumno.Id, alumno.Nombre, "Azure Logic App", "completada", ahora, pasos, plan);
    }

    private void Guardar(EjecucionAutomatizacion e)
    {
        var lista = _repo.Leer<EjecucionAutomatizacion>(Archivo).Prepend(e).Take(30).ToList();
        _repo.Guardar(Archivo, lista);
    }
}
