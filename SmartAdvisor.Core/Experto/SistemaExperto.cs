using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Models;
using SmartAdvisor.Core.Services;

namespace SmartAdvisor.Core.Experto;

public sealed record ExplicacionPositiva(string Titulo, string Resumen, NodoInferencia Arbol);

/// <summary>Situación de una materia de la especialidad objetivo: aprobada · en curso · sugerida · bloqueada.</summary>
public sealed record EstadoMateria(string Id, string Nombre, string Estado, string Razon);

/// <summary>Medidas del CONTROL del motor: cuánto trabajó y qué tan hondo fue la recursión.</summary>
public sealed record MetricasMotor(int Inferencias, int Unificaciones, int ProfundidadMaxima, int Hechos, int Reglas, int ReglasRecursivas);

public sealed record ExpedienteExperto(
    string AlumnoId, string Alumno, string? EspecialidadId, string? Especialidad, string Estado, decimal? Afinidad,
    ResultadoInferencia Inferencia,
    IReadOnlyList<ExplicacionPositiva> Explicaciones,
    IReadOnlyList<ExplicacionNegativa> PorQueNo,
    IReadOnlyList<EstadoMateria> Materias,
    Trayectoria? Trayectoria,
    ResultadoRefuerzo Refuerzo,
    MetricasMotor Metricas);

/// <summary>
/// SISTEMA EXPERTO ACADÉMICO: integra las tres capas del proyecto.
///   Funcional (Parcial 2): afinidad y análisis LINQ  →  ordena cuando varias reglas aplican.
///   Lógica    (Parcial 3): hechos + reglas + resolución →  decide qué se puede demostrar.
///   Experto   (Parcial 4): recursividad, trayectorias, explicación con árboles de inferencia y búsqueda de rutas.
/// </summary>
public static class SistemaExperto
{
    public static ExpedienteExperto Evaluar(
        BaseConocimiento baseKb, DatosAcademicos datos, string alumno,
        string? especialidad = null, int maxPorPeriodo = 3, string periodoInicial = "2027-1")
    {
        var kb = Sincronizacion.Sincronizar(baseKb, datos);
        var atomo = kb.AtomoDeAlumno(alumno) ?? throw new KeyNotFoundException($"No existe el alumno {alumno}.");
        var motor = new Motor(kb.Clausulas);

        var alu = datos.Alumnos.FirstOrDefault(a => kb.IdsAlumno.TryGetValue(a.Id, out var at) && at == atomo);
        var inferencia = Inferencia.Inferir(kb, atomo, alu is null ? null : Inferencia.AfinidadDesde(alu, datos), motor);
        var refuerzo = Inferencia.Refuerzo(kb, atomo, motor);

        // Especialidad objetivo: la pedida, o la recomendada, o la condicionada de mayor afinidad.
        var objetivo = especialidad is not null ? kb.Nombres.Keys.FirstOrDefault(k => k.Equals(especialidad, StringComparison.OrdinalIgnoreCase))
                                                  ?? Atomos.DeId(especialidad)
                       : inferencia.Recomendada?.Id ?? inferencia.Condicionadas.FirstOrDefault()?.Id;
        var estado = objetivo is null ? "sin-recomendacion"
                   : inferencia.Recomendables.Any(r => r.Id == objetivo) ? "recomendada"
                   : inferencia.Condicionadas.Any(r => r.Id == objetivo) ? "condicionada" : "elegida";
        var afinidad = objetivo is null ? null
            : (inferencia.Recomendables.Concat(inferencia.Condicionadas).FirstOrDefault(e => e.Id == objetivo)?.Afinidad
               ?? (alu is null ? null : Inferencia.AfinidadDesde(alu, datos)(objetivo)));

        // 1) EXPLICACIÓN con árboles de inferencia (por qué se recomienda / condiciona).
        var explicaciones = new List<ExplicacionPositiva>();
        foreach (var s in motor.Resolver($"recomienda({atomo}, E)"))
        {
            var e = s.Valor(new Variable("E")).ToString();
            var arbol = Explicacion.Arbol(s.Pruebas[0], s.Sustitucion, kb);
            explicaciones.Add(new($"¿Por qué se recomienda {kb.NombreDe(e)}?", $"Porque {Explicacion.Porque(arbol)}.", arbol));
        }
        foreach (var s in motor.Resolver($"condicionada({atomo}, E)"))
        {
            var e = s.Valor(new Variable("E")).ToString();
            var arbol = Explicacion.Arbol(s.Pruebas[0], s.Sustitucion, kb);
            explicaciones.Add(new($"¿Por qué {kb.NombreDe(e)} queda condicionada?",
                $"Porque {Explicacion.Porque(arbol)}.", arbol));
        }
        var porQueNo = inferencia.Condicionadas
            .SelectMany(c => Explicacion.PorQueNoRecomienda(kb, motor, atomo, c.Id)).ToList();

        // 2) Estado de las materias de la especialidad objetivo.
        var materias = objetivo is null ? new List<EstadoMateria>() : EstadoMaterias(kb, motor, atomo, objetivo);

        // 3) Trayectoria (búsqueda de rutas de formación).
        Trayectoria? tray = objetivo is null ? null
            : Trayectorias.Calcular(kb, datos, atomo, objetivo, maxPorPeriodo, periodoInicial, motor);

        var metricas = new MetricasMotor(motor.Inferencias, motor.Unificaciones, motor.ProfundidadAlcanzada,
            kb.Hechos.Count, kb.Reglas.Count, kb.Reglas.Count(r => EsRecursiva(r)));

        return new ExpedienteExperto(
            alu?.Id ?? atomo, kb.NombreDe(atomo), objetivo, objetivo is null ? null : kb.NombreDe(objetivo),
            estado, afinidad, inferencia, explicaciones, porQueNo, materias, tray, refuerzo, metricas);
    }

    /// <summary>Una regla es recursiva si su cuerpo contiene una meta con el mismo functor que su cabeza.</summary>
    public static bool EsRecursiva(Clausula r) =>
        r.Cuerpo.Any(g => g is Compuesto c && c.Functor == r.Cabeza.Functor && c.Aridad == r.Cabeza.Aridad);

    private static List<EstadoMateria> EstadoMaterias(BaseConocimiento kb, Motor motor, string alumno, string esp)
    {
        var lista = new List<EstadoMateria>();
        var m = new Variable("M");
        var ids = motor.Resolver($"materia_de({esp}, M)").Select(s => s.Valor(m).ToString()).Distinct().ToList();
        foreach (var id in ids.OrderBy(x => x, StringComparer.Ordinal))
        {
            var nombre = kb.NombreDe(id);
            if (motor.Resolver($"aprobada({alumno}, {id})").Any())
                lista.Add(new(id, nombre, "aprobada", "ya la aprobó"));
            else if (motor.Resolver($"cursando({alumno}, {id})").Any())
                lista.Add(new(id, nombre, "en-curso", "la cursa actualmente"));
            else if (motor.Resolver($"sugerida({alumno}, {id})").Any())
                lista.Add(new(id, nombre, "sugerida", "cumple todos sus prerrequisitos"));
            else
            {
                var p = new Variable("P");
                var faltan = motor.Resolver($"falta({alumno}, {id}, P)").Select(s => kb.NombreDe(s.Valor(p).ToString())).Distinct().ToList();
                lista.Add(new(id, nombre, "bloqueada", faltan.Count > 0 ? "falta aprobar " + string.Join(", ", faltan) : "bloqueada"));
            }
        }
        return lista;
    }
}
