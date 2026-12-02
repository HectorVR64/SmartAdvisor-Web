using System.Globalization;
using System.Text;
using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Models;
using SmartAdvisor.Core.Services;

namespace SmartAdvisor.Core.Experto;

/// <summary>Convierte los Id del modelo funcional (MAT-301, ESP-IA, Redes) en átomos del modelo lógico (mat_301, esp_ia, redes).</summary>
public static class Atomos
{
    public static string DeId(string id) => Limpiar(id);
    public static string DeArea(string area) => Limpiar(area);

    private static string Limpiar(string texto)
    {
        var d = texto.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        }
        var s = sb.ToString();
        return s.Length > 0 && char.IsDigit(s[0]) ? "x" + s : s;
    }
}

/// <summary>
/// Sincroniza la base de hechos con los datos funcionales (alumnos.json, historial.json, ...).
/// Así un alumno NUEVO dado de alta en el sitio ya existe para el motor de inferencia, sin editar hechos.json a mano.
/// Resuelve la mejora pendiente del Parcial 3 ("generar los hechos automáticamente desde el historial").
/// Se conservan del archivo original el catálogo de refuerzo (tema, actividad) y las reprobadas/calificaciones.
/// </summary>
public static class Sincronizacion
{
    private static readonly HashSet<string> Conservar = new() { "tema", "actividad", "reprobada", "calificacion" };

    public static BaseConocimiento Sincronizar(BaseConocimiento kb, DatosAcademicos d)
    {
        var ids = new Dictionary<string, string>(kb.IdsAlumno, StringComparer.OrdinalIgnoreCase);
        var nombres = new Dictionary<string, string>(kb.Nombres);
        var textos = new List<string>();

        string Alumno(Alumno a)
        {
            if (!ids.TryGetValue(a.Id, out var at)) ids[a.Id] = at = Atomos.DeId(a.Id);
            nombres[at] = a.Nombre;
            return at;
        }
        static string N(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        foreach (var m in d.Materias)
        {
            var am = Atomos.DeId(m.Id);
            nombres[am] = m.Nombre;
            textos.Add($"area_materia({am}, {Atomos.DeArea(m.Area)})");
            foreach (var p in m.Prerrequisitos) textos.Add($"prerrequisito({am}, {Atomos.DeId(p)})");
        }
        foreach (var e in d.Especialidades)
        {
            var ae = Atomos.DeId(e.Id);
            nombres[ae] = e.Nombre;
            foreach (var ar in e.AreasClave) textos.Add($"area_clave({ae}, {Atomos.DeArea(ar)})");
            foreach (var m in e.MateriasIds) textos.Add($"materia_de({ae}, {Atomos.DeId(m)})");
        }
        foreach (var a in d.Alumnos)
        {
            var at = Alumno(a);
            textos.Add($"alumno({at})");
            textos.Add($"promedio({at}, {N(a.Promedio)})");
            foreach (var i in a.Intereses) textos.Add($"interes({at}, {Atomos.DeArea(i)})");
        }
        foreach (var h in d.Historial)
        {
            var alumno = d.Alumnos.FirstOrDefault(x => x.Id == h.AlumnoId);
            if (alumno is null) continue;
            var at = Alumno(alumno);
            var am = Atomos.DeId(h.MateriaId);
            switch (h.Estatus)
            {
                case "aprobada": textos.Add($"aprobada({at}, {am})"); break;
                case "cursando": textos.Add($"cursando({at}, {am})"); break;
                case "reprobada":
                    textos.Add($"reprobada({at}, {am})");
                    if (h.Calificacion is decimal c) textos.Add($"calificacion({at}, {am}, {N(c)})");
                    break;
            }
        }

        var hechos = new List<Clausula>();
        var vistos = new HashSet<string>();
        var n = 0;
        foreach (var t in textos)
        {
            var c = Parser.Clausula(t, $"S{++n:000}");
            if (vistos.Add(c.ToString())) hechos.Add(c);
        }
        foreach (var c in kb.Hechos.Where(x => Conservar.Contains(x.Cabeza.Functor)))
            if (vistos.Add(c.ToString())) hechos.Add(c);

        return new BaseConocimiento(hechos, kb.Reglas, nombres, ids);
    }
}
