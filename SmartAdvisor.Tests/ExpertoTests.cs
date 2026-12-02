using SmartAdvisor.Core.Experto;
using SmartAdvisor.Core.Logica;
using SmartAdvisor.Core.Services;
using Xunit;

namespace SmartAdvisor.Tests;

public class ExpertoTests
{
    private static (BaseConocimiento kb, SmartAdvisor.Core.Models.DatosAcademicos datos) Cargar()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Data");
        var repo = new RepositorioJson(dir);
        return (BaseConocimiento.DesdeCarpeta(dir), repo.Cargar());
    }

    [Fact]
    public void ReglaRecursiva_RequiereEsTransitiva()
    {
        var (kb, _) = Cargar();
        var motor = new Motor(kb.Clausulas);
        Assert.True(motor.Resolver("requiere(M, P)").Any());
        Assert.True(kb.Reglas.Any(SistemaExperto.EsRecursiva));
    }

    [Fact]
    public void Motor_RespetaElLimiteDeInferencias()
    {
        var (kb, _) = Cargar();
        var motor = new Motor(kb.Clausulas, limiteInferencias: 3);
        Assert.Throws<InvalidOperationException>(() => motor.Resolver("requiere(M, P)").ToList());
    }

    [Fact]
    public void Expediente_ExplicaConArbolYTrayectoria()
    {
        var (kb, datos) = Cargar();
        var e = SistemaExperto.Evaluar(kb, datos, datos.Alumnos.First().Id);
        Assert.NotEmpty(e.Explicaciones);
        Assert.NotNull(e.Trayectoria);
        Assert.True(e.Metricas.Inferencias > 0);
    }

    [Fact]
    public void AEstrella_EncuentraElMinimoDePeriodos()
    {
        var (kb, datos) = Cargar();
        foreach (var a in datos.Alumnos)
        {
            var t = SistemaExperto.Evaluar(kb, datos, a.Id, null, 2).Trayectoria;
            if (t is null) continue;
            var bfs = t.Estrategias.First(s => s.Estrategia.StartsWith("Anchura"));
            var aes = t.Estrategias.First(s => s.Estrategia.StartsWith("A*"));
            Assert.Equal(bfs.Periodos, aes.Periodos);
        }
    }

    [Fact]
    public void NuevoAlumno_EjecutaElFlujoCompleto()
    {
        var (kb, datos) = Cargar();
        var run = Automatizacion.NuevoAlumno(kb, datos, datos.Alumnos.First().Id, "prueba", "2027-01-01T00:00:00Z", "RUN-TEST");
        Assert.Equal("completada", run.Estado);
        Assert.Equal(4, run.Pasos.Count);
        Assert.NotNull(run.Plan);
    }
}
