using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using SmartAdvisor.Core.Experto;
using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Models;
using SmartAdvisor.Core.Services;

namespace SmartAdvisor.Functions;

/// <summary>
/// Funciones del SISTEMA EXPERTO (Parcial 4). Son las que encadena la Logic App:
/// nuevo alumno → recalcular trayectoria → generar plan académico.
///
///   GET|POST /api/experto/{alumno}                  -> expediente: inferencia + árboles de explicación + trayectoria + métricas
///   GET|POST /api/trayectoria/{alumno}              -> trayectoria (búsqueda de rutas de formación)
///   GET|POST /api/plan/{alumno}                     -> plan académico completo
///   POST     /api/automatizacion/nuevo-alumno       -> el flujo entero en una sola llamada
///
/// POST recibe una SolicitudExperto: { alumnoId, datos, especialidad, maxPorPeriodo }. Si no trae "datos" se usan los
/// JSON de ejemplo. Query opcional en GET: ?esp=esp_dat&amp;k=2
/// </summary>
public class ExpertoFunctions
{
    private readonly BaseConocimiento _kb;
    private readonly RepositorioJson _repositorio;

    public ExpertoFunctions(BaseConocimiento kb, RepositorioJson repositorio)
    {
        _kb = kb;
        _repositorio = repositorio;
    }

    [Function("ExpertoExpediente")]
    public async Task<IActionResult> Expediente(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "experto/{alumno?}")] HttpRequest req,
        string? alumno) =>
        await Ejecutar(req, alumno, (datos, id, esp, k) => SistemaExperto.Evaluar(_kb, datos, id, esp, k));

    [Function("TrayectoriaFunction")]
    public async Task<IActionResult> Trayectoria(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "trayectoria/{alumno?}")] HttpRequest req,
        string? alumno) =>
        await Ejecutar(req, alumno, (datos, id, esp, k) => Automatizacion.Recalcular(_kb, datos, id, esp, k));

    [Function("PlanAcademicoFunction")]
    public async Task<IActionResult> Plan(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "plan/{alumno?}")] HttpRequest req,
        string? alumno) =>
        await Ejecutar(req, alumno, (datos, id, esp, k) =>
            Automatizacion.GenerarPlan(_kb, datos, id, DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), esp, k));

    [Function("AutomatizacionNuevoAlumno")]
    public async Task<IActionResult> NuevoAlumno(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "automatizacion/nuevo-alumno")] HttpRequest req) =>
        await Ejecutar(req, null, (datos, id, esp, k) =>
            Automatizacion.NuevoAlumno(_kb, datos, id, "Azure Function",
                DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), "RUN-" + Guid.NewGuid().ToString("N")[..8]));

    // ---------------------------------------------------------------- utilidades

    private async Task<IActionResult> Ejecutar(
        HttpRequest req, string? alumnoRuta, Func<DatosAcademicos, string, string?, int, object> accion)
    {
        SolicitudExperto? cuerpo = null;
        if (HttpMethods.IsPost(req.Method))
        {
            try
            {
                cuerpo = await JsonSerializer.DeserializeAsync<SolicitudExperto>(
                    req.Body, JsonConfig.Opciones, req.HttpContext.RequestAborted);
            }
            catch (JsonException ex)
            {
                return Json(new { error = "El cuerpo no es una SolicitudExperto válida.", detalle = ex.Message }, 400);
            }
        }

        var id = !string.IsNullOrWhiteSpace(alumnoRuta) ? alumnoRuta : cuerpo?.AlumnoId;
        if (string.IsNullOrWhiteSpace(id))
            return Json(new { error = "Falta el alumno: /api/.../{alumno} o { \"alumnoId\": \"ALU-001\" } en el cuerpo." }, 400);

        var esp = req.Query["esp"].ToString();
        var especialidad = string.IsNullOrWhiteSpace(esp) ? cuerpo?.Especialidad : esp;
        var k = int.TryParse(req.Query["k"], out var kq) ? kq : cuerpo?.MaxPorPeriodo ?? 3;

        var datos = cuerpo?.Datos ?? _repositorio.Cargar();
        try
        {
            return Json(accion(datos, id!, especialidad, k));
        }
        catch (KeyNotFoundException ex)
        {
            return Json(new { error = ex.Message }, 404);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        {
            return Json(new { error = "No se pudo razonar con esos datos.", detalle = ex.Message }, 400);
        }
    }

    private static ContentResult Json(object valor, int estado = 200) => new()
    {
        Content = JsonConfig.Serializar(valor),
        ContentType = "application/json; charset=utf-8",
        StatusCode = estado
    };
}
