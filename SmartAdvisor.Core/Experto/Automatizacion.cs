using System.Diagnostics;
using System.Text;
using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Models;

namespace SmartAdvisor.Core.Experto;

public sealed record PlanAcademico(
    string AlumnoId, string Alumno, string Matricula, string Generado,
    string? EspecialidadId, string? Especialidad, string Estado, decimal? Afinidad,
    IReadOnlyList<PeriodoPlan> Periodos, IReadOnlyList<string> Certificaciones, IReadOnlyList<string> Cursos,
    IReadOnlyList<string> Refuerzo, string Explicacion, string Resumen)
{
    /// <summary>Texto listo para correo o para mostrar (lo que enviaría la Logic App).</summary>
    public string Texto()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"PLAN ACADÉMICO · {Alumno} ({Matricula})");
        sb.AppendLine($"Generado: {Generado}");
        sb.AppendLine();
        sb.AppendLine(Resumen);
        if (Periodos.Count > 0)
        {
            sb.AppendLine();
            foreach (var p in Periodos)
                sb.AppendLine($"  {p.Periodo}: " + string.Join(" · ", p.Materias.Select(m => m.Nombre)) + $"  ({p.Creditos} créditos)");
        }
        if (Refuerzo.Count > 0) { sb.AppendLine(); sb.AppendLine("Refuerzo: " + string.Join(" | ", Refuerzo)); }
        if (Certificaciones.Count > 0) sb.AppendLine("Certificaciones sugeridas: " + string.Join(", ", Certificaciones));
        if (Cursos.Count > 0) sb.AppendLine("Cursos sugeridos: " + string.Join(", ", Cursos));
        sb.AppendLine();
        sb.AppendLine("Por qué: " + Explicacion);
        return sb.ToString().TrimEnd();
    }
}

public sealed record PasoAutomatizacion(int Orden, string Nombre, string Servicio, string Estado, long Ms, string Detalle);

public sealed record EjecucionAutomatizacion(
    string Id, string Disparador, string AlumnoId, string Alumno, string Origen, string Estado, string Inicio,
    IReadOnlyList<PasoAutomatizacion> Pasos, PlanAcademico? Plan);

/// <summary>
/// Flujo automatizado del Parcial 4 (lo orquesta Azure Logic Apps en la nube):
///   nuevo alumno → recalcular trayectoria → generar plan académico.
/// Aquí viven los pasos como funciones puras; la Logic App solo los encadena por HTTP y el sitio
/// puede ejecutarlos igual en local (fallback) cuando la Logic App no está configurada.
/// </summary>
public static class Automatizacion
{
    public static Trayectoria Recalcular(BaseConocimiento kb, DatosAcademicos datos, string alumno,
        string? especialidad = null, int maxPorPeriodo = 3, string periodoInicial = "2027-1")
    {
        var e = SistemaExperto.Evaluar(kb, datos, alumno, especialidad, maxPorPeriodo, periodoInicial);
        return e.Trayectoria ?? new Trayectoria(e.AlumnoId, e.Alumno, "", "", maxPorPeriodo, Array.Empty<PeriodoPlan>(), 0, 0, 1,
            Array.Empty<ResultadoBusqueda>(), Array.Empty<NodoBusqueda>(), false, Array.Empty<RutaAlternativa>(),
            $"{e.Alumno}: ninguna especialidad coincide con sus intereses; no hay trayectoria que calcular.");
    }

    public static PlanAcademico GenerarPlan(BaseConocimiento kb, DatosAcademicos datos, string alumno, string ahora,
        string? especialidad = null, int maxPorPeriodo = 3, string periodoInicial = "2027-1")
    {
        var e = SistemaExperto.Evaluar(kb, datos, alumno, especialidad, maxPorPeriodo, periodoInicial);
        var alu = datos.Alumnos.FirstOrDefault(a => a.Id == e.AlumnoId);
        var esp = datos.Especialidades.FirstOrDefault(x => Atomos.DeId(x.Id) == e.EspecialidadId);
        var certs = esp is null ? new List<string>()
            : datos.Certificaciones.Where(c => esp.CertificacionesIds.Contains(c.Id)).Select(c => c.Nombre).ToList();
        var cursos = esp is null ? new List<string>()
            : datos.Cursos.Where(c => esp.CursosIds.Contains(c.Id)).Select(c => $"{c.Nombre} ({c.Plataforma})").ToList();
        var refuerzo = e.Refuerzo.Materias.Select(m =>
            $"{m.Nombre}: refuerzo {m.Nivel}, repasar {string.Join(" y ", m.Temas.Select(t => t.Nombre))}").ToList();

        var explicacion = e.Explicaciones.Count > 0 ? e.Explicaciones[0].Resumen : e.Inferencia.Explicacion;
        var resumen = e.Trayectoria is { Periodos.Count: > 0 } t ? t.Resumen
            : e.EspecialidadId is null ? $"{e.Alumno}: sin especialidad recomendada todavía; se sugiere sesión de tutoría para explorar intereses."
            : e.Trayectoria?.Resumen ?? e.Inferencia.Explicacion;

        return new PlanAcademico(e.AlumnoId, e.Alumno, alu?.Matricula ?? "", ahora, e.EspecialidadId, e.Especialidad,
            e.Estado, e.Afinidad, e.Trayectoria?.Periodos ?? Array.Empty<PeriodoPlan>(), certs, cursos, refuerzo, explicacion, resumen);
    }

    /// <summary>Flujo completo en un solo llamado (lo que hace la Logic App, pero en proceso).</summary>
    public static EjecucionAutomatizacion NuevoAlumno(BaseConocimiento kb, DatosAcademicos datos, string alumno,
        string origen, string ahora, string idEjecucion)
    {
        var pasos = new List<PasoAutomatizacion>();
        var sw = Stopwatch.StartNew();
        var alu = datos.Alumnos.FirstOrDefault(a => a.Id.Equals(alumno, StringComparison.OrdinalIgnoreCase));
        if (alu is null)
        {
            pasos.Add(new(1, "Recibir nuevo alumno", "Disparador HTTP", "error", 0, $"No existe el alumno {alumno}."));
            return new(idEjecucion, "Nuevo alumno", alumno, alumno, origen, "fallida", ahora, pasos, null);
        }
        pasos.Add(new(1, "Recibir nuevo alumno", "Disparador HTTP", "ok", sw.ElapsedMilliseconds, $"{alu.Nombre} · {alu.Matricula} · promedio {alu.Promedio}"));

        sw.Restart();
        var sync = Sincronizacion.Sincronizar(kb, datos);
        pasos.Add(new(2, "Sincronizar base de hechos", "SmartAdvisor.Core", "ok", sw.ElapsedMilliseconds,
            $"{sync.Hechos.Count} hechos generados desde los JSON"));

        sw.Restart();
        var tray = Recalcular(kb, datos, alumno);
        pasos.Add(new(3, "Recalcular trayectoria", "Azure Function · TrayectoriaFunction", "ok", sw.ElapsedMilliseconds,
            tray.Resumen));

        sw.Restart();
        var plan = GenerarPlan(kb, datos, alumno, ahora);
        pasos.Add(new(4, "Generar plan académico", "Azure Function · PlanAcademicoFunction", "ok", sw.ElapsedMilliseconds,
            plan.Especialidad is null ? "Sin especialidad recomendada" : $"Plan hacia {plan.Especialidad}: {plan.Periodos.Count} periodos"));

        return new(idEjecucion, "Nuevo alumno", alu.Id, alu.Nombre, origen, "completada", ahora, pasos, plan);
    }
}
