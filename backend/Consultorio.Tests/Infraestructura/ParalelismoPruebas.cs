// Como mucho 4 pruebas corren a la vez (por omisión, una por procesador). Todas usan la misma base de Render y,
// con más, la base se quedó sin memoria y entró en recuperación (Fase 8A). Las colecciones que ya desactivan el
// paralelismo (concurrencia de inventario y de sucursales) siguen igual.
[assembly: Xunit.v3.Parallelization(MaxThreads = Consultorio.Tests.Infraestructura.ParalelismoPruebas.Maximo)]

namespace Consultorio.Tests.Infraestructura;

public static class ParalelismoPruebas
{
    public const int Maximo = 4;
}
