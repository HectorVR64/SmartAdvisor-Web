using Microsoft.AspNetCore.Mvc;
using SmartAdvisor.Core.Services;
using SmartAdvisor.Web.Models;
using SmartAdvisor.Web.Services;

namespace SmartAdvisor.Web.Controllers;

/// <summary>Automatización: flujo nuevo alumno → recalcular trayectoria → generar plan (Azure Logic Apps o en local).</summary>
[Route("automatizacion")]
public class AutomatizacionController : Controller
{
    private readonly RepositorioJson _repo;
    private readonly AutomatizacionServicio _auto;

    public AutomatizacionController(RepositorioJson repo, AutomatizacionServicio auto)
    {
        _repo = repo;
        _auto = auto;
    }

    [HttpGet("")]
    public IActionResult Index() =>
        View(new AutomatizacionVm(_auto.Historial(), _repo.Cargar().Alumnos.OrderBy(a => a.Id).ToList(), _auto.HayLogicApp));

    [HttpPost("ejecutar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Ejecutar(string alumnoId, CancellationToken ct)
    {
        var e = await _auto.EjecutarAsync(alumnoId, ct);
        return RedirectToAction(nameof(Detalle), new { id = e.Id });
    }

    [HttpGet("ejecucion/{id}")]
    public IActionResult Detalle(string id)
    {
        var e = _auto.Buscar(id);
        return e is null ? NotFound() : View(e);
    }
}
