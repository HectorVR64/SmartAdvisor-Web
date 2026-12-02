using SmartAdvisor.Core.Models;

namespace SmartAdvisor.Core.Experto;

/// <summary>
/// Cuerpo que reciben las Functions del sistema experto (y la Logic App). Todo es opcional:
/// si no viene Datos, la Function usa los JSON de ejemplo incluidos en el despliegue.
/// </summary>
public sealed record SolicitudExperto(
    string? AlumnoId = null,
    DatosAcademicos? Datos = null,
    string? Especialidad = null,
    int? MaxPorPeriodo = null);
