using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// EGR-01 Gastos y EGR-02 Consumo interno (Fase 7). Las reglas, los bloqueos, los movimientos de
// inventario, los egresos y la bitácora están en la base (egr.fn_*); aquí se valida el comprobante,
// se guarda en el almacén y se arma la respuesta.

internal static class Egresos
{
    public static readonly string[] Origenes = ["MANUAL", "COMPRA", "DOCUMENTO", "CONSUMO"];
    public static readonly string[] Estados = ["VIGENTE", "ANULADO"];

    public static DateTime? Dia(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    public static void Rango(DateOnly? desde, DateOnly? hasta)
    {
        if (desde is not null && hasta is not null && hasta < desde)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
    }

    public static string? Estado(string? estado)
    {
        var e = Catalogo.Vacio(estado)?.ToUpperInvariant();
        if (e is not null && !Estados.Contains(e))
            throw new ReglaNegocioException("El estado debe ser VIGENTE o ANULADO.", StatusCodes.Status400BadRequest);
        return e;
    }
}

// ---------- EGR-01 Gastos ----------

public interface IGastosService
{
    Task<ListadoConTope<EgresoDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, string? origen, int? categoriaGastoId,
        int? proveedorId, string? estado, string? texto);
    Task<EgresoDto> ObtenerAsync(int id);
    Task<OpcionesGastosDto> OpcionesAsync();
    Task<EgresoDto> CrearAsync(GastoGuardarRequest r, string? nombreArchivo, byte[]? archivo, int usuarioAccionId, string? ip);
    Task<EgresoDto> EditarAsync(int id, GastoGuardarRequest r, int usuarioAccionId, string? ip);
    Task<EgresoDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip);
    Task<EgresoDto> ComprobanteAsync(int id, string? nombreArchivo, byte[]? archivo, int usuarioAccionId, string? ip);
    Task<ArchivoAdjunto> AbrirComprobanteAsync(int comprobanteId, bool verEnNavegador, int usuarioAccionId, string? ip);
}

public sealed class GastosService(IEgresosRepository repositorio, ICatalogosRepository catalogos, IAlmacenArchivos almacen,
    RelojHonduras reloj, ILogger<GastosService> logger) : IGastosService
{
    public async Task<ListadoConTope<EgresoDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, string? origen, int? categoriaGastoId,
        int? proveedorId, string? estado, string? texto)
    {
        Egresos.Rango(desde, hasta);
        var o = Catalogo.Vacio(origen)?.ToUpperInvariant();
        if (o is not null && !Egresos.Origenes.Contains(o))
            throw new ReglaNegocioException("El origen debe ser MANUAL, COMPRA, DOCUMENTO o CONSUMO.", StatusCodes.Status400BadRequest);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarEgresosAsync(Egresos.Dia(desde), Egresos.Dia(hasta), o, categoriaGastoId, proveedorId,
            Egresos.Estado(estado), Catalogo.Vacio(texto), limite);
        return ListadoConTope<EgresoDto>.Crear(filas, f => f.TotalFilas, f => Mapear(f, null), limite);
    }

    public async Task<EgresoDto> ObtenerAsync(int id)
    {
        var fila = Catalogo.Uno(await repositorio.ListarEgresosAsync(null, null, null, null, null, null, null, 1, id),
            "El egreso no existe en esta sucursal.");
        var historial = fila.Origen == "MANUAL"
            ? (await repositorio.ListarComprobantesAsync(id)).Select(c => new ComprobanteDto
            {
                ComprobanteId = c.EgresoComprobanteId,
                NombreArchivo = c.NombreArchivo,
                TipoMime = c.TipoMime,
                TamanoBytes = c.TamanoBytes,
                Vigente = c.Vigente,
                FechaCreacion = c.FechaCreacion,
                Usuario = c.UsuarioNombre,
                FechaReemplazo = c.FechaReemplazo,
                UsuarioReemplazo = c.UsuarioReemplazo
            }).ToList()
            : [];
        return Mapear(fila, historial);
    }

    public async Task<OpcionesGastosDto> OpcionesAsync() => new()
    {
        // Todas las activas: las de sistema (Compras, Consumo de insumos…) sirven para el filtro; el formulario las excluye.
        Categorias = await catalogos.ListarCategoriasGastoAsync(null, true, Catalogo.Limite),
        Proveedores = await catalogos.ListarProveedoresAsync(null, true, Catalogo.Limite)
    };

    public async Task<EgresoDto> CrearAsync(GastoGuardarRequest r, string? nombreArchivo, byte[]? archivo, int usuarioAccionId,
        string? ip)
    {
        // Sin archivo, el gasto se registra sin comprobante (se agrega después). Un archivo vacío sí se rechaza.
        if (archivo is null)
            return await ObtenerAsync(await repositorio.RegistrarGastoAsync(Limpio(r), null, usuarioAccionId, ip));

        var comprobante = await GuardarArchivoAsync(nombreArchivo, archivo);
        var id = await RegistrarODescartarAsync(comprobante,
            () => repositorio.RegistrarGastoAsync(Limpio(r), comprobante, usuarioAccionId, ip));
        return await ObtenerAsync(id);
    }

    public async Task<EgresoDto> EditarAsync(int id, GastoGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarGastoAsync(id, Limpio(r), usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<EgresoDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip)
    {
        await repositorio.AnularGastoAsync(id, motivo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    /// <summary>Agrega o reemplaza el comprobante; el anterior se conserva como no vigente.</summary>
    public async Task<EgresoDto> ComprobanteAsync(int id, string? nombreArchivo, byte[]? archivo, int usuarioAccionId, string? ip)
    {
        var comprobante = await GuardarArchivoAsync(nombreArchivo, archivo);
        await RegistrarODescartarAsync(comprobante,
            () => repositorio.GuardarComprobanteAsync(id, comprobante, usuarioAccionId, ip));
        return await ObtenerAsync(id);
    }

    public async Task<ArchivoAdjunto> AbrirComprobanteAsync(int comprobanteId, bool verEnNavegador, int usuarioAccionId, string? ip)
    {
        var d = await repositorio.AbrirComprobanteAsync(comprobanteId, verEnNavegador ? "VER" : "DESCARGAR", usuarioAccionId, ip)
                ?? throw new ReglaNegocioException("El comprobante no existe.", StatusCodes.Status404NotFound);
        var contenido = await almacen.AbrirAsync(d.Clave);
        if (contenido is null)
        {
            logger.LogError("Falta en el almacén el archivo del comprobante {ComprobanteId}.", comprobanteId);
            throw new ReglaNegocioException("El archivo no está disponible en el almacén. Avise al administrador.",
                StatusCodes.Status404NotFound);
        }
        return new ArchivoAdjunto(contenido, d.NombreArchivo, d.TipoMime);
    }

    /// <summary>Valida el archivo por su contenido (PDF, JPG o PNG de hasta 10 MB) y lo guarda en el almacén.</summary>
    private async Task<ComprobanteNuevo> GuardarArchivoAsync(string? nombreArchivo, byte[]? archivo)
    {
        var tipo = ArchivosClinicos.Validar(archivo);
        var clave = ClaveAlmacen.Nueva(reloj.Hoy(), ArchivosClinicos.Extension(tipo), ClaveAlmacen.Comprobantes);
        await almacen.GuardarAsync(clave, archivo!);
        return new ComprobanteNuevo(ArchivosClinicos.NombreLimpio(nombreArchivo), tipo, archivo!.Length, clave);
    }

    /// <summary>Si el registro en la base falla, el archivo recién guardado se descarta.</summary>
    private async Task<int> RegistrarODescartarAsync(ComprobanteNuevo comprobante, Func<Task<int>> registrar)
    {
        try
        {
            return await registrar();
        }
        catch
        {
            try { await almacen.DescartarAsync(comprobante.Clave); }
            catch (Exception e) { logger.LogWarning(e, "No se pudo descartar un comprobante cuyo registro falló."); }
            throw;
        }
    }

    private static GastoGuardarRequest Limpio(GastoGuardarRequest r) => new()
    {
        CategoriaGastoId = r.CategoriaGastoId,
        Fecha = r.Fecha,
        Monto = r.Monto,
        ProveedorId = r.ProveedorId,
        NumeroDocumento = Catalogo.Vacio(r.NumeroDocumento),
        Descripcion = r.Descripcion.Trim()
    };

    private static EgresoDto Mapear(EgresoFila f, IReadOnlyList<ComprobanteDto>? historial) => new()
    {
        EgresoId = f.EgresoId,
        Origen = f.Origen,
        OrigenId = f.OrigenId,
        OrigenReferencia = f.OrigenReferencia,
        CategoriaGastoId = f.CategoriaGastoId,
        Categoria = f.CategoriaNombre,
        Fecha = DateOnly.FromDateTime(f.Fecha),
        ProveedorId = f.ProveedorId,
        Proveedor = f.ProveedorNombre,
        NumeroDocumento = f.NumeroDocumento,
        Descripcion = f.Descripcion,
        Monto = f.Monto,
        Estado = f.Estado,
        MotivoAnulacion = f.MotivoAnulacion,
        FechaAnulacion = f.FechaAnulacion,
        UsuarioAnulacion = f.UsuarioAnulacion,
        Usuario = f.UsuarioNombre,
        FechaCreacion = f.FechaCreacion,
        FechaModificacion = f.FechaModificacion,
        UsuarioModificacion = f.UsuarioModificacion,
        Comprobante = f.ComprobanteId is int cid
            ? new ComprobanteDto { ComprobanteId = cid, NombreArchivo = f.ComprobanteNombre ?? "", TipoMime = f.ComprobanteTipo ?? "", Vigente = true }
            : null,
        Comprobantes = f.Comprobantes,
        MesCerrado = f.MesCerrado,
        EditableFechaMonto = f.EditableFechaMonto,
        Historial = historial
    };
}

// ---------- EGR-02 Consumo interno ----------

public interface IConsumosService
{
    Task<ListadoConTope<ConsumoDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? pacienteId, string? estado);
    Task<ConsumoDto> ObtenerAsync(int id);
    Task<ConsumoDto> CrearAsync(ConsumoCrearRequest r, int usuarioAccionId, string? ip);
    Task<ConsumoDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip);
    Task<ListadoConTope<ExistenciaDto>> BuscarArticulosAsync(string? texto);
    /// <summary>todos: también inactivos (filtro del listado); para registrar, solo activos (Fase 9D).</summary>
    Task<ListadoConTope<PacienteFacDto>> BuscarPacientesAsync(string? texto, bool todos);
    Task<AtencionFacDto> AtencionAsync(int atencionId);
}

public sealed class ConsumosService(IEgresosRepository repositorio, IExistenciasService existencias, IFacturacionService facturacion)
    : IConsumosService
{
    public async Task<ListadoConTope<ConsumoDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? pacienteId, string? estado)
    {
        Egresos.Rango(desde, hasta);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarConsumosAsync(Egresos.Dia(desde), Egresos.Dia(hasta), pacienteId, Egresos.Estado(estado),
            limite);
        return ListadoConTope<ConsumoDto>.Crear(filas, f => f.TotalFilas, f => Mapear(f, null), limite);
    }

    public async Task<ConsumoDto> ObtenerAsync(int id)
    {
        var fila = Catalogo.Uno(await repositorio.ListarConsumosAsync(null, null, null, null, 1, id),
            "El consumo no existe en esta sucursal.");
        var lineas = await repositorio.ListarLineasConsumoAsync(id);
        return Mapear(fila, lineas.Select(l => new ConsumoLineaDto
        {
            ArticuloId = l.ArticuloId,
            Codigo = l.Codigo,
            Nombre = l.Nombre,
            Presentacion = l.Presentacion,
            Cantidad = l.Cantidad,
            CostoUnitario = l.CostoUnitario,
            Importe = l.Importe,
            ExistenciaResultante = l.ExistenciaResultante
        }).ToList());
    }

    public async Task<ConsumoDto> CrearAsync(ConsumoCrearRequest r, int usuarioAccionId, string? ip)
    {
        var limpio = new ConsumoCrearRequest
        {
            PacienteId = r.PacienteId,
            AtencionId = r.AtencionId,
            Observacion = Catalogo.Vacio(r.Observacion),
            Lineas = r.Lineas
        };
        return await ObtenerAsync(await repositorio.RegistrarConsumoAsync(limpio, usuarioAccionId, ip));
    }

    public async Task<ConsumoDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip)
    {
        await repositorio.AnularConsumoAsync(id, motivo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public Task<ListadoConTope<ExistenciaDto>> BuscarArticulosAsync(string? texto) => existencias.BuscarArticulosAsync(texto);

    public Task<ListadoConTope<PacienteFacDto>> BuscarPacientesAsync(string? texto, bool todos) =>
        facturacion.BuscarPacientesAsync(texto, soloActivos: !todos);

    public Task<AtencionFacDto> AtencionAsync(int atencionId) => facturacion.AtencionAsync(atencionId);

    private static ConsumoDto Mapear(ConsumoFila f, IReadOnlyList<ConsumoLineaDto>? detalle) => new()
    {
        ConsumoId = f.ConsumoId,
        Fecha = DateOnly.FromDateTime(f.Fecha),
        PacienteId = f.PacienteId,
        Paciente = f.PacienteNombre,
        AtencionId = f.AtencionId,
        AtencionFecha = f.AtencionFecha,
        Observacion = f.Observacion,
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
