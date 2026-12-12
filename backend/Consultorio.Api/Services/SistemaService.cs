using System.Globalization;
using Consultorio.Api.Dtos;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

public interface ISistemaService
{
    Task<FechaSistemaDto> ObtenerFechaAsync();
    Task<ConsultorioPublicoDto> ObtenerConsultorioPublicoAsync();
}

public sealed class SistemaService(ISistemaRepository repositorio, ICierreMesRepository cierres) : ISistemaService
{
    /// <summary>"Hoy" de Honduras sale de la base (cfg.fn_ahora()), nunca del reloj del navegador.</summary>
    public async Task<FechaSistemaDto> ObtenerFechaAsync()
    {
        var ahora = await repositorio.ObtenerAhoraAsync();
        return new FechaSistemaDto
        {
            Hoy = ahora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Ahora = ahora.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            UltimoMesCerrado = await cierres.UltimoCerradoAsync() // yyyy-MM o null (CFG-05)
        };
    }

    /// <summary>Nombre, logo y colores para la pantalla de login (sin token).</summary>
    public async Task<ConsultorioPublicoDto> ObtenerConsultorioPublicoAsync()
    {
        var c = await repositorio.ObtenerConsultorioPublicoAsync()
                ?? throw new InvalidOperationException("cfg.consultorio no tiene la fila de datos del consultorio.");
        return new ConsultorioPublicoDto
        {
            Nombre = c.Nombre,
            Logo = c.LogoLogin is { Length: > 0 } && c.LogoLoginTipoMime is not null
                ? $"data:{c.LogoLoginTipoMime};base64,{Convert.ToBase64String(c.LogoLogin)}"
                : null,
            ColorPrimario = c.ColorPrimario,
            ColorSecundario = c.ColorSecundario
        };
    }
}
