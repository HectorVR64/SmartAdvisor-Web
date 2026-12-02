using SmartAdvisor.Core.Logica;

namespace SmartAdvisor.Core.Experto;

/// <summary>
/// Nodo del ÁRBOL DE INFERENCIA que explica una conclusión: cada nodo es una meta demostrada y sus hijos son
/// las submetas que hubo que demostrar. Tipo: regla · hecho · negacion · comparacion · unificacion.
/// </summary>
public sealed record NodoInferencia(
    string Tipo, string Meta, string Texto, string Origen, string Regla, IReadOnlyList<NodoInferencia> Hijos);

public sealed record CondicionEvaluada(string Texto, string Estado); // cumple · falla · no-evaluada

/// <summary>Explica por qué NO se concluyó algo: la regla y cada una de sus condiciones con ✓ / ✗.</summary>
public sealed record ExplicacionNegativa(string Pregunta, string Regla, string Descripcion, IReadOnlyList<CondicionEvaluada> Condiciones);

public static class Explicacion
{
    public static NodoInferencia Arbol(Prueba p, Sustitucion s, BaseConocimiento kb)
    {
        var tipo = p.Origen.StartsWith("hecho") ? "hecho"
                 : p.Origen.StartsWith("regla") ? "regla"
                 : p.Origen.StartsWith("negación") ? "negacion"
                 : p.Origen.StartsWith("comparación") ? "comparacion" : "unificacion";
        var id = tipo is "hecho" or "regla" ? p.Origen[(p.Origen.IndexOf(' ') + 1)..] : "";
        var descripcion = tipo == "regla" ? kb.Reglas.FirstOrDefault(r => r.Id == id)?.Descripcion ?? "" : "";
        var meta = s.Aplicar(p.Meta);
        return new NodoInferencia(tipo, meta.ToString(), Frase(meta, kb), p.Origen, descripcion,
            p.Hijos.Select(h => Arbol(h, s, kb)).ToList());
    }

    /// <summary>Resumen en lenguaje natural: las hojas del árbol (hechos y comparaciones) que sostienen la conclusión.</summary>
    public static string Porque(NodoInferencia n)
    {
        var hojas = new List<string>();
        void Recorrer(NodoInferencia x)
        {
            if (x.Tipo is "hecho" or "comparacion" or "negacion")
            {
                if (!x.Meta.StartsWith("alumno(") && !hojas.Contains(x.Texto)) hojas.Add(x.Texto);
            }
            else foreach (var h in x.Hijos) Recorrer(h);
        }
        Recorrer(n);
        return string.Join("; ", hojas);
    }

    public static string Frase(Termino t, BaseConocimiento kb)
    {
        string Nom(Termino x) => x switch
        {
            Atomo a => a.Nombre is "ia" ? "IA" : kb.Nombres.TryGetValue(a.Nombre, out var n) ? n
                       : a.Nombre.Length > 0 ? char.ToUpper(a.Nombre[0]) + a.Nombre[1..].Replace('_', ' ') : a.Nombre,
            Numero n => n.ToString(),
            _ => x.ToString()
        };

        if (t is not Compuesto c) return t.ToString();
        var a0 = c.Args.Count > 0 ? Nom(c.Args[0]) : "";
        var a1 = c.Args.Count > 1 ? Nom(c.Args[1]) : "";
        return c.Functor switch
        {
            "alumno" => $"{a0} es alumno registrado",
            "promedio" => $"su promedio es {a1}",
            "interes" => $"tiene interés en {a1}",
            "aprobada" => $"aprobó {a1}",
            "cursando" => $"cursa {a1} actualmente",
            "reprobada" => $"reprobó {a1}",
            "calificacion" => $"obtuvo {Nom(c.Args[2])} en {a1}",
            "prerrequisito" => $"{a0} requiere {a1}",
            "requiere" => $"{a0} requiere (directa o indirectamente) {a1}",
            "materia_de" => $"{a1} pertenece a {a0}",
            "area_clave" => $"el área clave de {a0} es {a1}",
            "area_materia" => $"{a0} es del área {a1}",
            "recomienda" => $"se recomienda {a1}",
            "condicionada" => $"{a1} queda condicionada",
            "objetivo" => $"{a1} es la especialidad objetivo",
            "sugerida" => $"se sugiere cursar {a1}",
            "falta" => $"falta aprobar {Nom(c.Args[2])} para cursar {a1}",
            "falta_prerrequisito" => $"le falta un prerrequisito de {a1}",
            "necesaria" => $"{Nom(c.Args[2])} es necesaria para {a1}",
            "necesita_refuerzo" => $"necesita refuerzo en {a1}",
            "not" => "no se puede demostrar que " + Frase(c.Args[0], kb),
            ">=" or "<=" or ">" or "<" or "=" or "!=" => c.ToString().Replace(">=", "≥").Replace("<=", "≤").Replace("!=", "≠"),
            _ => c.ToString()
        };
    }

    /// <summary>
    /// ¿Por qué NO se recomienda E? Se toma cada regla recomienda(_, E) y se evalúan sus condiciones en orden:
    /// la primera que no se puede demostrar es la causa.
    /// </summary>
    public static IReadOnlyList<ExplicacionNegativa> PorQueNoRecomienda(BaseConocimiento kb, Motor motor, string alumno, string esp)
    {
        var resultado = new List<ExplicacionNegativa>();
        var meta = Parser.Meta($"recomienda({alumno}, {esp})");
        foreach (var regla in kb.Reglas.Where(r => r.Cabeza.Functor == "recomienda"))
        {
            var s0 = Unificacion.Unificar(regla.Cabeza, meta, Sustitucion.Vacia);
            if (s0 is null) continue;
            var metas = regla.Cuerpo.Select(g => s0.Aplicar(g)).ToList();
            var condiciones = new List<CondicionEvaluada>();
            var falla = false;
            Solucion? previa = null;
            for (var i = 0; i < metas.Count; i++)
            {
                if (falla) { condiciones.Add(new(Frase(metas[i], kb), "no-evaluada")); continue; }
                var prefijo = motor.Resolver(metas.Take(i + 1).ToList()).FirstOrDefault();
                if (prefijo is not null)
                {
                    condiciones.Add(new(Frase(prefijo.Sustitucion.Aplicar(metas[i]), kb), "cumple"));
                    previa = prefijo;
                }
                else
                {
                    var texto = previa is null ? Frase(metas[i], kb) : Frase(previa.Sustitucion.Aplicar(metas[i]), kb);
                    condiciones.Add(new(texto, "falla"));
                    falla = true;
                }
            }
            resultado.Add(new ExplicacionNegativa(
                $"¿Por qué no se recomienda {kb.NombreDe(esp)}?", regla.Id, regla.Descripcion, condiciones));
        }
        return resultado;
    }
}
