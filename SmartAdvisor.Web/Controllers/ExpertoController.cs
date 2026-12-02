using Microsoft.AspNetCore.Mvc;
using SmartAdvisor.Core.Experto;
using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Services;
using SmartAdvisor.Web.Models;
using SmartAdvisor.Web.Services;

namespace SmartAdvisor.Web.Controllers;

/// <summary>Sistema experto: explicación (árboles de inferencia), trayectorias, búsqueda de rutas y consola lógica.</summary>
[Route("experto")]
public class ExpertoController : Controller
{
    private readonly RepositorioJson _repo;
    private readonly ExpertoServicio _experto;

    public ExpertoController(RepositorioJson repo, ExpertoServicio experto)
    {
        _repo = repo;
        _experto = experto;
    }

    // Panorama: una tarjeta por alumno con su conclusión.
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var datos = _repo.Cargar();
        var filas = new List<ExpedienteExperto>();
        string origen = "Cálculo local";
        foreach (var a in datos.Alumnos.OrderBy(a => a.Id))
        {
            var r = await _experto.EvaluarAsync(a.Id, null, 2, ct);
            filas.Add(r.Expediente); origen = r.Origen;
        }
        return View(new ExpertoIndexVm(filas, origen, _experto.Base()));
    }

    [HttpGet("explicacion/{id?}")]
    public Task<IActionResult> Explicacion(string? id, CancellationToken ct) => Pagina("Explicacion", id, null, 2, ct);

    [HttpGet("trayectoria/{id?}")]
    public Task<IActionResult> Trayectoria(string? id, string? esp, int k = 2, CancellationToken ct = default) => Pagina("Trayectoria", id, esp, k, ct);

    [HttpGet("busqueda/{id?}")]
    public Task<IActionResult> Busqueda(string? id, string? esp, int k = 2, CancellationToken ct = default) => Pagina("Busqueda", id, esp, k, ct);

    private async Task<IActionResult> Pagina(string vista, string? id, string? esp, int k, CancellationToken ct)
    {
        var datos = _repo.Cargar();
        if (datos.Alumnos.Count == 0) return NotFound();
        // Sin alumno: se toma el primero que tenga especialidad (para que la sección del dock nunca quede vacía).
        var alumno = datos.Alumnos.FirstOrDefault(a => a.Id == id)?.Id;
        if (alumno is null)
        {
            if (!string.IsNullOrEmpty(id)) return NotFound();
            alumno = datos.Alumnos.OrderBy(a => a.Id).First().Id;
        }
        k = Math.Clamp(k, 1, 4);
        var r = await _experto.EvaluarAsync(alumno, esp, k, ct);
        return View(vista, new ExpertoVm(r.Expediente, datos.Alumnos.OrderBy(a => a.Id).ToList(), datos.Especialidades, k, esp, r.Origen, r.Aviso));
    }

    // Consola lógica: consultas libres sobre la base de hechos y reglas (también la usa la barra superior).
    [HttpGet("consola")]
    public IActionResult Consola(string? q)
    {
        var kb = Sincronizacion.Sincronizar(_experto.Base(), _repo.Cargar());
        RespuestaConsulta? respuesta = null;
        string? error = null;
        if (!string.IsNullOrWhiteSpace(q))
        {
            try { respuesta = Inferencia.Consultar(kb, q); }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException) { error = ex.Message; }
        }
        return View(new ConsolaVm(kb, q, respuesta, error));
    }
}
