using System.Text.Json;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// INV-01, INV-03, INV-04 e INV-05 (Fase 5A). Las reglas (artículos que entran al inventario, existencia
// no negativa, inventario inicial, número sin huecos, mes abierto, sucursal activa, bloqueos) y la
// bitácora están en la base (inv.fn_*); aquí se arman los listados y se devuelve lo guardado.

internal static class Inventario
{
    /// <summary>Estados de existencia que acepta el filtro de INV-01.</summary>
    public static readonly string[] Estados = ["NORMAL", "BAJO_MINIMO", "AGOTADO"];

    /// <summary>Tope de la búsqueda de artículos para una línea de ajuste o el kárdex.</summary>
    public const int LimiteBusqueda = 20;

    public static ExistenciaDto Mapear(ExistenciaFila f) => new()
    {
        ArticuloId = f.ArticuloId,
        Codigo = f.Codigo,
        Nombre = f.Nombre,
        Presentacion = f.Presentacion,
        Categoria = f.CategoriaNombre,
        Activo = f.Activo,
        Existencia = f.Existencia,
        ExistenciaMinima = f.ExistenciaMinima,
        CostoPromedio = f.CostoPromedio,
        Estado = f.Estado
    };

    public static DateTime Fecha(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);
}

// ---------- INV-01 Existencias e INV-05 Alertas ----------

public interface IExistenciasService
{
    Task<ListadoConTope<ExistenciaDto>> ListarAsync(string? texto, int? categoriaArticuloId, string? estado);
    /// <summary>INV-05: activos bajo mínimo o agotados, primero los agotados.</summary>
    Task<ListadoConTope<ExistenciaDto>> AlertasAsync(string? texto, int? categoriaArticuloId);
    Task<OpcionesInventarioDto> OpcionesAsync();
    /// <summary>Artículos activos con control de inventario, con su existencia (líneas de ajuste y kárdex).</summary>
    Task<ListadoConTope<ExistenciaDto>> BuscarArticulosAsync(string? texto);
}

public sealed class ExistenciasService(IInventarioRepository repositorio, ICatalogosRepository catalogos) : IExistenciasService
{
    public async Task<ListadoConTope<ExistenciaDto>> ListarAsync(string? texto, int? categoriaArticuloId, string? estado)
    {
        var e = Catalogo.Vacio(estado)?.ToUpperInvariant();
        if (e is not null && !Inventario.Estados.Contains(e))
            throw new ReglaNegocioException("El estado debe ser NORMAL, BAJO_MINIMO o AGOTADO.", StatusCodes.Status400BadRequest);
        return await Listado(texto, categoriaArticuloId, e);
    }

    public Task<ListadoConTope<ExistenciaDto>> AlertasAsync(string? texto, int? categoriaArticuloId) =>
        Listado(texto, categoriaArticuloId, "ALERTA");

    public async Task<OpcionesInventarioDto> OpcionesAsync() => new()
    {
        Categorias = await catalogos.ListarCategoriasArticuloAsync(null, null, Catalogo.Limite),
        Motivos = (await repositorio.ListarMotivosAsync()).Select(m => new OpcionCodigoDto { Codigo = m.Codigo, Nombre = m.Nombre }).ToList()
    };

    public async Task<ListadoConTope<ExistenciaDto>> BuscarArticulosAsync(string? texto)
    {
        // Pide uno más que el tope: los inactivos con existencia salen en INV-01 pero no se eligen aquí.
        var filas = (await repositorio.ListarExistenciasAsync(Catalogo.Vacio(texto), null, null, Inventario.LimiteBusqueda + 1))
            .Where(f => f.Activo).ToList();
        return new ListadoConTope<ExistenciaDto>
        {
            Items = filas.Take(Inventario.LimiteBusqueda).Select(Inventario.Mapear).ToList(),
            TotalFilas = filas.Count,
            Limite = Inventario.LimiteBusqueda,
            Truncado = filas.Count > Inventario.LimiteBusqueda
        };
    }

    private async Task<ListadoConTope<ExistenciaDto>> Listado(string? texto, int? categoriaArticuloId, string? estado)
    {
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarExistenciasAsync(Catalogo.Vacio(texto), categoriaArticuloId, estado, limite);
        return ListadoConTope<ExistenciaDto>.Crear(filas, f => f.TotalFilas, Inventario.Mapear, limite);
    }
}

// ---------- INV-03 Ajustes ----------

public interface IAjustesService
{
    Task<ListadoConTope<AjusteDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, string? motivo);
    Task<AjusteDto> ObtenerAsync(int id);
    Task<AjusteDto> CrearAsync(AjusteCrearRequest r, int usuarioAccionId, string? ip);
    Task<JsonElement> ImprimirAsync(int id, int usuarioAccionId, string? ip);
}

public sealed class AjustesService(IInventarioRepository repositorio) : IAjustesService
{
    public async Task<ListadoConTope<AjusteDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, string? motivo)
    {
        if (desde is not null && hasta is not null && hasta < desde)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarAjustesAsync(desde is null ? null : Inventario.Fecha(desde.Value),
            hasta is null ? null : Inventario.Fecha(hasta.Value), Catalogo.Vacio(motivo), limite);
        return ListadoConTope<AjusteDto>.Crear(filas, f => f.TotalFilas, f => Mapear(f, null), limite);
    }

    public async Task<AjusteDto> ObtenerAsync(int id)
    {
        var fila = Catalogo.Uno(await repositorio.ListarAjustesAsync(null, null, null, 1, id), "El ajuste no existe en esta sucursal.");
        var lineas = await repositorio.ListarLineasAjusteAsync(id);
        return Mapear(fila, lineas.Select(l => new AjusteLineaDto
        {
            Orden = l.Orden,
            ArticuloId = l.ArticuloId,
            Codigo = l.Codigo,
            Nombre = l.Nombre,
            Presentacion = l.Presentacion,
            Cantidad = l.Cantidad,
            CostoUnitario = l.CostoUnitario,
            Valor = l.Valor,
            ExistenciaResultante = l.ExistenciaResultante
        }).ToList());
    }

    public async Task<AjusteDto> CrearAsync(AjusteCrearRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.RegistrarAjusteAsync(r, usuarioAccionId, ip));

    public async Task<JsonElement> ImprimirAsync(int id, int usuarioAccionId, string? ip) =>
        Clinica.Documento(await repositorio.ImprimirAjusteAsync(id, usuarioAccionId, ip));

    private static AjusteDto Mapear(AjusteFila f, IReadOnlyList<AjusteLineaDto>? detalle) => new()
    {
        AjusteId = f.AjusteId,
        Numero = f.Numero,
        Fecha = f.Fecha,
        Motivo = f.Motivo,
        MotivoNombre = f.MotivoNombre,
        Observacion = f.Observacion,
        Lineas = f.Lineas,
        UnidadesSuman = f.UnidadesSuman,
        UnidadesRestan = f.UnidadesRestan,
        Valor = f.Valor,
        Usuario = f.UsuarioNombre,
        Detalle = detalle
    };
}

// ---------- INV-04 Kárdex ----------

public interface IKardexService
{
    Task<KardexDto> ConsultarAsync(int articuloId, DateOnly? desde, DateOnly? hasta);
    Task<JsonElement> ImprimirAsync(KardexImprimirRequest r, int usuarioAccionId, string? ip);
}

public sealed class KardexService(IInventarioRepository repositorio, ICatalogosRepository catalogos, RelojHonduras reloj)
    : IKardexService
{
    public async Task<KardexDto> ConsultarAsync(int articuloId, DateOnly? desdeFiltro, DateOnly? hastaFiltro)
    {
        var (desde, hasta) = Rango(desdeFiltro, hastaFiltro);
        var articulo = await ArticuloAsync(articuloId);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarKardexAsync(articuloId, Inventario.Fecha(desde), Inventario.Fecha(hasta), limite);
        return new KardexDto
        {
            Articulo = articulo,
            Desde = desde,
            Hasta = hasta,
            SaldoInicial = await repositorio.SaldoInicialKardexAsync(articuloId, Inventario.Fecha(desde)),
            Movimientos = ListadoConTope<KardexMovimientoDto>.Crear(filas, f => f.TotalFilas, f => new KardexMovimientoDto
            {
                MovimientoId = f.MovimientoId,
                Fecha = f.Fecha,
                Tipo = f.Tipo,
                OrigenTabla = f.OrigenTabla,
                OrigenId = f.OrigenId,
                Documento = f.Documento,
                Entrada = f.Entrada,
                Salida = f.Salida,
                CostoUnitario = f.CostoUnitario,
                Existencia = f.ExistenciaResultante,
                Usuario = f.UsuarioNombre
            }, limite)
        };
    }

    public async Task<JsonElement> ImprimirAsync(KardexImprimirRequest r, int usuarioAccionId, string? ip)
    {
        var (desde, hasta) = Rango(r.Desde, r.Hasta);
        return Clinica.Documento(await repositorio.ImprimirKardexAsync(r.ArticuloId, Inventario.Fecha(desde), Inventario.Fecha(hasta),
            usuarioAccionId, ip));
    }

    /// <summary>
    /// Encabezado del kárdex: la existencia de la sucursal si el artículo aparece en INV-01; si no (inactivo
    /// sin existencia, o sin control de inventario), sus datos del catálogo con existencia 0.
    /// </summary>
    private async Task<ExistenciaDto> ArticuloAsync(int articuloId)
    {
        var filas = await repositorio.ListarExistenciasAsync(null, null, null, 1, articuloId);
        if (filas.Count > 0)
            return Inventario.Mapear(filas[0]);
        var a = Catalogo.Uno(await catalogos.ListarArticulosAsync(null, null, null, 1, articuloId), "El artículo no existe.");
        return new ExistenciaDto
        {
            ArticuloId = a.ArticuloId,
            Codigo = a.Codigo,
            Nombre = a.Nombre,
            Presentacion = a.Presentacion,
            Categoria = a.CategoriaNombre,
            Activo = a.Activo,
            Existencia = 0,
            ExistenciaMinima = a.ExistenciaMinima,
            CostoPromedio = a.CostoPromedio,
            Estado = "AGOTADO"
        };
    }

    /// <summary>Por defecto, del primer día del mes en curso a hoy (hora de Honduras).</summary>
    private (DateOnly Desde, DateOnly Hasta) Rango(DateOnly? desde, DateOnly? hasta)
    {
        var h = hasta ?? reloj.Hoy();
        var d = desde ?? new DateOnly(h.Year, h.Month, 1);
        if (h < d)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
        return (d, h);
    }
}

// ---------- INV-02 Compras (Fase 5B) ----------

public interface IComprasService
{
    Task<ListadoConTope<CompraDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? proveedorId, string? factura, string? estado);
    Task<CompraDto> ObtenerAsync(int id);
    Task<CompraDto> CrearAsync(CompraCrearRequest r, int usuarioAccionId, string? ip);
    Task<CompraDto> AnularAsync(int id, CompraAnularRequest r, int usuarioAccionId, string? ip);
    /// <summary>Proveedores activos para el formulario y el filtro de compras.</summary>
    Task<ListadoConTope<ProveedorDto>> ProveedoresAsync(string? texto);
}

public sealed class ComprasService(IInventarioRepository repositorio, ICatalogosRepository catalogos) : IComprasService
{
    /// <summary>Estados que acepta el filtro de INV-02.</summary>
    public static readonly string[] Estados = ["VIGENTE", "ANULADA"];

    public async Task<ListadoConTope<CompraDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? proveedorId, string? factura,
        string? estado)
    {
        if (desde is not null && hasta is not null && hasta < desde)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
        var e = Catalogo.Vacio(estado)?.ToUpperInvariant();
        if (e is not null && !Estados.Contains(e))
            throw new ReglaNegocioException("El estado debe ser VIGENTE o ANULADA.", StatusCodes.Status400BadRequest);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarComprasAsync(desde is null ? null : Inventario.Fecha(desde.Value),
            hasta is null ? null : Inventario.Fecha(hasta.Value), proveedorId, Catalogo.Vacio(factura), e, limite);
        return ListadoConTope<CompraDto>.Crear(filas, f => f.TotalFilas, f => Mapear(f, null), limite);
    }

    public async Task<CompraDto> ObtenerAsync(int id)
    {
        var fila = Catalogo.Uno(await repositorio.ListarComprasAsync(null, null, null, null, null, 1, id),
            "La compra no existe en esta sucursal.");
        var lineas = await repositorio.ListarLineasCompraAsync(id);
        return Mapear(fila, lineas.Select(l => new CompraLineaDto
        {
            Orden = l.Orden,
            ArticuloId = l.ArticuloId,
            Codigo = l.Codigo,
            Nombre = l.Nombre,
            Presentacion = l.Presentacion,
            Cantidad = l.Cantidad,
            Total = l.Total,
            CostoUnitario = l.CostoUnitario,
            CostoPromedioAnterior = l.CostoPromedioAnterior,
            CostoPromedioNuevo = l.CostoPromedioNuevo,
            ExistenciaResultante = l.ExistenciaResultante
        }).ToList());
    }

    public async Task<CompraDto> CrearAsync(CompraCrearRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.RegistrarCompraAsync(r, usuarioAccionId, ip));

    public async Task<CompraDto> AnularAsync(int id, CompraAnularRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.AnularCompraAsync(id, r.Motivo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<ListadoConTope<ProveedorDto>> ProveedoresAsync(string? texto)
    {
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await catalogos.ListarProveedoresAsync(Catalogo.Vacio(texto), true, limite);
        return ListadoConTope<ProveedorDto>.Crear(filas, f => f.TotalFilas, f => f, limite);
    }

    private static CompraDto Mapear(CompraFila f, IReadOnlyList<CompraLineaDto>? detalle) => new()
    {
        CompraId = f.CompraId,
        Fecha = DateOnly.FromDateTime(f.Fecha),
        ProveedorId = f.ProveedorId,
        Proveedor = f.ProveedorNombre,
        ProveedorRtn = f.ProveedorRtn,
        NumeroFactura = f.NumeroFactura,
        Total = f.Total,
        Estado = f.Estado,
        Lineas = f.Lineas,
        Unidades = f.Unidades,
        MotivoAnulacion = f.MotivoAnulacion,
        FechaAnulacion = f.FechaAnulacion,
        UsuarioAnulacion = f.UsuarioAnulacion,
        Usuario = f.UsuarioNombre,
        FechaCreacion = f.FechaCreacion,
        EgresoId = f.EgresoId,
        EgresoEstado = f.EgresoEstado,
        Detalle = detalle
    };
}
