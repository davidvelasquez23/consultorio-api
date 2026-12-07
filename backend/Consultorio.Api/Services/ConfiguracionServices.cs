using System.Globalization;
using System.Text.Json;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// ---------- CFG-01 ----------

public interface IConsultorioService
{
    Task<ConsultorioDto> ObtenerAsync();
    Task<ConsultorioDto> EditarAsync(ConsultorioEditarRequest r, int usuarioAccionId, string? ip);
    Task<ConsultorioDto> GuardarLogoAsync(string tipo, byte[] bytes, int usuarioAccionId, string? ip);
    Task<ConsultorioDto> QuitarLogoAsync(string tipo, int usuarioAccionId, string? ip);
    Task<ConsultorioDto> GuardarColoresAsync(ColoresRequest r, int usuarioAccionId, string? ip);
    Task<ConsultorioDto> RestaurarColoresAsync(int usuarioAccionId, string? ip);
}

/// <summary>CFG-01. Las reglas y la bitácora están en la base; aquí, el tipo real de las imágenes.</summary>
public sealed class ConsultorioService(IConfiguracionRepository repositorio) : IConsultorioService
{
    public const string ColorPrimarioPredeterminado = "#1F5F8B";
    public const string ColorSecundarioPredeterminado = "#2A9D8F";

    public async Task<ConsultorioDto> ObtenerAsync()
    {
        var c = await repositorio.ObtenerConsultorioAsync()
                ?? throw new InvalidOperationException("cfg.consultorio no tiene la fila de datos del consultorio.");
        return new ConsultorioDto
        {
            Nombre = c.Nombre,
            Direccion = c.Direccion,
            Telefonos = c.Telefonos,
            Correo = c.Correo,
            Rtn = c.Rtn,
            LeyendaFactura = c.LeyendaFactura,
            LeyendaRecibo = c.LeyendaRecibo,
            ColorPrimario = c.ColorPrimario,
            ColorSecundario = c.ColorSecundario,
            LogoLogin = Imagenes.DataUrl(c.LogoLogin, c.LogoLoginTipoMime),
            LogoFactura = Imagenes.DataUrl(c.LogoFactura, c.LogoFacturaTipoMime),
            ColorPrimarioPredeterminado = ColorPrimarioPredeterminado,
            ColorSecundarioPredeterminado = ColorSecundarioPredeterminado
        };
    }

    public async Task<ConsultorioDto> EditarAsync(ConsultorioEditarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarConsultorioAsync(r.Nombre, r.Direccion, r.Telefonos, r.Correo, Vacio(r.Rtn),
            r.LeyendaFactura, r.LeyendaRecibo, usuarioAccionId, ip);
        return await ObtenerAsync();
    }

    public async Task<ConsultorioDto> GuardarLogoAsync(string tipo, byte[] bytes, int usuarioAccionId, string? ip)
    {
        var tipoMime = Imagenes.Validar(bytes);
        await repositorio.GuardarLogoAsync(TipoLogo(tipo), bytes, tipoMime, usuarioAccionId, ip);
        return await ObtenerAsync();
    }

    public async Task<ConsultorioDto> QuitarLogoAsync(string tipo, int usuarioAccionId, string? ip)
    {
        await repositorio.GuardarLogoAsync(TipoLogo(tipo), null, null, usuarioAccionId, ip);
        return await ObtenerAsync();
    }

    public async Task<ConsultorioDto> GuardarColoresAsync(ColoresRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.GuardarColoresAsync(r.ColorPrimario, r.ColorSecundario, usuarioAccionId, ip);
        return await ObtenerAsync();
    }

    public async Task<ConsultorioDto> RestaurarColoresAsync(int usuarioAccionId, string? ip)
    {
        await repositorio.RestaurarColoresAsync(usuarioAccionId, ip);
        return await ObtenerAsync();
    }

    /// <summary>Ruta "login" o "factura" → LOGIN o FACTURA.</summary>
    private static string TipoLogo(string tipo) => tipo.ToLowerInvariant() switch
    {
        "login" => "LOGIN",
        "factura" => "FACTURA",
        _ => throw new ReglaNegocioException("El logo debe ser el de login o el de factura.", StatusCodes.Status404NotFound)
    };

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

// ---------- CFG-02 ----------

public interface ICaiService
{
    Task<ListadoConTope<CaiDto>> ListarAsync();
    Task<CaiDto> CrearAsync(CaiGuardarRequest r, int usuarioAccionId, string? ip);
    Task<CaiDto> CorregirAsync(int caiId, CaiGuardarRequest r, int usuarioAccionId, string? ip);
}

public sealed class CaiService(IConfiguracionRepository repositorio, ISistemaRepository sistema) : ICaiService
{
    public async Task<ListadoConTope<CaiDto>> ListarAsync()
    {
        var filas = await repositorio.ListarCaiAsync(ListadoConTope<CaiDto>.LimitePorDefecto);
        var hoy = DateOnly.FromDateTime(await sistema.ObtenerAhoraAsync());
        var parametros = (await repositorio.ListarParametrosAsync()).ToDictionary(p => p.Codigo, p => p.Valor);
        var dias = int.Parse(parametros["CAI_ALERTA_DIAS"], CultureInfo.InvariantCulture);
        var numeros = int.Parse(parametros["CAI_ALERTA_NUMEROS"], CultureInfo.InvariantCulture);
        return ListadoConTope<CaiDto>.Crear(filas, f => f.TotalFilas, f => Mapear(f, hoy, dias, numeros),
            ListadoConTope<CaiDto>.LimitePorDefecto);
    }

    public async Task<CaiDto> CrearAsync(CaiGuardarRequest r, int usuarioAccionId, string? ip)
    {
        var id = await repositorio.CrearCaiAsync(r.Cai, r.Establecimiento, r.PuntoEmision, r.Tipo, r.RangoInicial,
            r.RangoFinal, r.FechaLimite!.Value.ToDateTime(TimeOnly.MinValue), usuarioAccionId, ip);
        return await UnoAsync(id);
    }

    public async Task<CaiDto> CorregirAsync(int caiId, CaiGuardarRequest r, int usuarioAccionId, string? ip)
    {
        if (r.NumeroSiguiente is null)
            throw new ReglaNegocioException("El número siguiente es obligatorio al corregir el CAI.", StatusCodes.Status400BadRequest);
        await repositorio.CorregirCaiAsync(caiId, r.Cai, r.Establecimiento, r.PuntoEmision, r.Tipo, r.RangoInicial,
            r.RangoFinal, r.NumeroSiguiente.Value, r.FechaLimite!.Value.ToDateTime(TimeOnly.MinValue), usuarioAccionId, ip);
        return await UnoAsync(caiId);
    }

    private async Task<CaiDto> UnoAsync(int caiId) =>
        (await ListarAsync()).Items.First(c => c.CaiId == caiId);

    private static CaiDto Mapear(CaiFila f, DateOnly hoy, int alertaDias, int alertaNumeros)
    {
        var fechaLimite = DateOnly.FromDateTime(f.FechaLimite);
        var e = EstadoCai.Calcular(f.Activo, f.NumeroSiguiente, f.RangoFinal, fechaLimite, hoy, alertaDias, alertaNumeros);
        return new CaiDto
        {
            CaiId = f.CaiId,
            Cai = f.Cai,
            Establecimiento = f.Establecimiento,
            PuntoEmision = f.PuntoEmision,
            Tipo = f.Tipo,
            RangoInicial = f.RangoInicial,
            RangoFinal = f.RangoFinal,
            NumeroSiguiente = f.NumeroSiguiente,
            NumeroDesde = f.NumeroDesde,
            NumeroHasta = f.NumeroHasta,
            FechaLimite = fechaLimite.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Activo = f.Activo,
            FacturasEmitidas = f.FacturasEmitidas,
            Estado = e.Estado,
            NumerosRestantes = e.NumerosRestantes,
            DiasRestantes = e.DiasRestantes,
            Alertas = e.Alertas,
            SePuedeCorregir = f.Activo && f.FacturasEmitidas == 0
        };
    }
}

// ---------- CFG-03 ----------

public interface ITiposDocumentoService
{
    Task<IReadOnlyList<TipoDocumentoDto>> ListarAsync();
    Task<TipoDocumentoDto> EditarAsync(int tipoDocumentoId, TipoDocumentoEditarRequest r, int usuarioAccionId, string? ip);
}

public sealed class TiposDocumentoService(IConfiguracionRepository repositorio) : ITiposDocumentoService
{
    public async Task<IReadOnlyList<TipoDocumentoDto>> ListarAsync() =>
        (await repositorio.ListarTiposDocumentoAsync()).Select(t => new TipoDocumentoDto
        {
            TipoDocumentoId = t.TipoDocumentoId,
            Codigo = t.Codigo,
            Nombre = t.Nombre,
            EsFiscal = t.EsFiscal,
            Prefijo = t.Prefijo,
            Digitos = t.Digitos,
            NumeroSiguiente = t.NumeroSiguiente,
            ProximoNumero = t.ProximoNumero
        }).ToList();

    public async Task<TipoDocumentoDto> EditarAsync(int tipoDocumentoId, TipoDocumentoEditarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarTipoDocumentoAsync(tipoDocumentoId, r.Nombre,
            string.IsNullOrWhiteSpace(r.Prefijo) ? null : r.Prefijo, r.NumeroSiguiente, usuarioAccionId, ip);
        return (await ListarAsync()).First(t => t.TipoDocumentoId == tipoDocumentoId);
    }
}

// ---------- CFG-04 ----------

public interface IParametrosService
{
    Task<IReadOnlyList<ParametroDto>> ListarAsync();
    Task<IReadOnlyList<ParametroDto>> GuardarAsync(ParametrosGuardarRequest r, int usuarioAccionId, string? ip);
}

public sealed class ParametrosService(IConfiguracionRepository repositorio) : IParametrosService
{
    public async Task<IReadOnlyList<ParametroDto>> ListarAsync() =>
        (await repositorio.ListarParametrosAsync()).Select(p => new ParametroDto
        {
            Codigo = p.Codigo,
            Grupo = p.Grupo,
            Nombre = p.Nombre,
            Descripcion = p.Descripcion,
            Tipo = p.Tipo,
            Opciones = p.Opciones ?? [],
            Multiple = p.Multiple,
            Minimo = p.Minimo,
            Maximo = p.Maximo,
            Valor = p.Valor
        }).ToList();

    public async Task<IReadOnlyList<ParametroDto>> GuardarAsync(ParametrosGuardarRequest r, int usuarioAccionId, string? ip)
    {
        var json = JsonSerializer.Serialize(r.Parametros.Select(p => new { codigo = p.Codigo, valor = p.Valor }));
        await repositorio.GuardarParametrosAsync(json, usuarioAccionId, ip);
        return await ListarAsync();
    }
}

// ---------- CFG-06 ----------

public interface ISucursalesService
{
    Task<ListadoConTope<SucursalDto>> ListarAsync(string? texto, bool? activo);
    Task<SucursalDto> CrearAsync(SucursalGuardarRequest r, int usuarioAccionId, string? ip);
    Task<SucursalDto> EditarAsync(int id, SucursalGuardarRequest r, int usuarioAccionId, string? ip);
    Task<SucursalDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
    /// <summary>Activas, para las casillas de SEG-02 (se muestran si hay más de una).</summary>
    Task<IReadOnlyList<OpcionDto>> ActivasAsync();
    Task<SucursalSesionDto> DeLaSesionAsync();
}

/// <summary>Las reglas (únicos, última activa, establecimiento con CAI) las hace cumplir la base.</summary>
public sealed class SucursalesService(IConfiguracionRepository repositorio, ISucursalSesion sesion) : ISucursalesService
{
    public async Task<ListadoConTope<SucursalDto>> ListarAsync(string? texto, bool? activo) =>
        ListadoConTope<SucursalDto>.Crear(
            await repositorio.ListarSucursalesAsync(texto, activo, ListadoConTope<SucursalDto>.LimitePorDefecto),
            f => f.TotalFilas, Mapear, ListadoConTope<SucursalDto>.LimitePorDefecto);

    private async Task<SucursalFila> FilaAsync(int id) =>
        (await repositorio.ListarSucursalesAsync(null, null, 1, id)).FirstOrDefault()
        ?? throw new ReglaNegocioException("La sucursal no existe.", StatusCodes.Status404NotFound);

    public async Task<SucursalDto> CrearAsync(SucursalGuardarRequest r, int usuarioAccionId, string? ip) =>
        Mapear(await FilaAsync(await repositorio.CrearSucursalAsync(r.Codigo, r.Nombre, r.Direccion, r.Telefono,
            r.Establecimiento, usuarioAccionId, ip)));

    public async Task<SucursalDto> EditarAsync(int id, SucursalGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarSucursalAsync(id, r.Codigo, r.Nombre, r.Direccion, r.Telefono, r.Establecimiento,
            usuarioAccionId, ip);
        return Mapear(await FilaAsync(id));
    }

    public async Task<SucursalDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoSucursalAsync(id, activo, usuarioAccionId, ip);
        return Mapear(await FilaAsync(id));
    }

    public async Task<IReadOnlyList<OpcionDto>> ActivasAsync() =>
        (await repositorio.ListarSucursalesAsync(null, true, int.MaxValue))
        .Select(s => new OpcionDto { Id = s.SucursalId, Nombre = s.Nombre }).ToList();

    public async Task<SucursalSesionDto> DeLaSesionAsync()
    {
        var s = await FilaAsync(sesion.Requerida());
        return new SucursalSesionDto
        {
            SucursalId = s.SucursalId, Codigo = s.Codigo, Nombre = s.Nombre, Establecimiento = s.Establecimiento
        };
    }

    private static SucursalDto Mapear(SucursalFila f) => new()
    {
        SucursalId = f.SucursalId,
        Codigo = f.Codigo,
        Nombre = f.Nombre,
        Direccion = f.Direccion,
        Telefono = f.Telefono,
        Establecimiento = f.Establecimiento,
        Activo = f.Activo,
        TieneCai = f.TieneCai,
        Usuarios = f.Usuarios
    };
}
