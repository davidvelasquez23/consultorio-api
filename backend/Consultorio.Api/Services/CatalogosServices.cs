using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// MNT-01 a MNT-08. Las reglas, los bloqueos y la bitácora están en la base (cat.fn_*);
// aquí se arma el listado con tope, se devuelve el registro guardado y se revisan las imágenes.

internal static class Catalogo
{
    public const int Limite = ListadoConTope<object>.LimitePorDefecto;

    public static ListadoConTope<T> Listado<T>(IReadOnlyList<T> filas, Func<T, long> total) =>
        ListadoConTope<T>.Crear(filas, total, f => f, Limite);

    /// <summary>El único registro de un listado filtrado por id, o 404.</summary>
    public static T Uno<T>(IReadOnlyList<T> filas, string noExiste) =>
        filas.Count > 0 ? filas[0] : throw new ReglaNegocioException(noExiste, StatusCodes.Status404NotFound);

    public static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

// ---------- MNT-05 Impuestos ----------

public interface IImpuestosService
{
    Task<IReadOnlyList<ImpuestoDto>> ListarAsync();
    Task<ImpuestoDto> EditarAsync(int id, ImpuestoEditarRequest r, int usuarioAccionId, string? ip);
}

public sealed class ImpuestosService(ICatalogosRepository repositorio) : IImpuestosService
{
    public Task<IReadOnlyList<ImpuestoDto>> ListarAsync() => repositorio.ListarImpuestosAsync();

    public async Task<ImpuestoDto> EditarAsync(int id, ImpuestoEditarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarImpuestoAsync(id, r.Nombre, r.Porcentaje, usuarioAccionId, ip);
        return (await ListarAsync()).First(i => i.ImpuestoId == id);
    }
}

// ---------- MNT-04 Categorías de artículos ----------

public interface ICategoriasArticuloService
{
    Task<ListadoConTope<CategoriaArticuloDto>> ListarAsync(string? texto, bool? activo);
    Task<CategoriaArticuloDto> ObtenerAsync(int id);
    Task<CategoriaArticuloDto> CrearAsync(NombreRequest r, int usuarioAccionId, string? ip);
    Task<CategoriaArticuloDto> EditarAsync(int id, NombreRequest r, int usuarioAccionId, string? ip);
    Task<CategoriaArticuloDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
}

public sealed class CategoriasArticuloService(ICatalogosRepository repositorio) : ICategoriasArticuloService
{
    public async Task<ListadoConTope<CategoriaArticuloDto>> ListarAsync(string? texto, bool? activo) =>
        Catalogo.Listado(await repositorio.ListarCategoriasArticuloAsync(texto, activo, Catalogo.Limite), f => f.TotalFilas);

    public async Task<CategoriaArticuloDto> ObtenerAsync(int id) =>
        Catalogo.Uno(await repositorio.ListarCategoriasArticuloAsync(null, null, 1, id), "La categoría de artículos no existe.");

    public async Task<CategoriaArticuloDto> CrearAsync(NombreRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearCategoriaArticuloAsync(r.Nombre, usuarioAccionId, ip));

    public async Task<CategoriaArticuloDto> EditarAsync(int id, NombreRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarCategoriaArticuloAsync(id, r.Nombre, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<CategoriaArticuloDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoCategoriaArticuloAsync(id, activo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }
}

// ---------- MNT-02 Servicios ----------

public interface IServiciosService
{
    Task<ListadoConTope<ServicioDto>> ListarAsync(string? texto, bool? activo);
    Task<ServicioDto> ObtenerAsync(int id);
    Task<OpcionesServicioDto> OpcionesAsync();
    Task<ServicioDto> CrearAsync(ServicioGuardarRequest r, int usuarioAccionId, string? ip);
    Task<ServicioDto> EditarAsync(int id, ServicioGuardarRequest r, int usuarioAccionId, string? ip);
    Task<ServicioDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
}

public sealed class ServiciosService(ICatalogosRepository repositorio) : IServiciosService
{
    public async Task<ListadoConTope<ServicioDto>> ListarAsync(string? texto, bool? activo) =>
        Catalogo.Listado(await repositorio.ListarServiciosAsync(texto, activo, Catalogo.Limite), f => f.TotalFilas);

    public async Task<ServicioDto> ObtenerAsync(int id) =>
        Catalogo.Uno(await repositorio.ListarServiciosAsync(null, null, 1, id), "El servicio no existe.");

    public async Task<OpcionesServicioDto> OpcionesAsync() =>
        new() { Impuestos = await repositorio.ListarImpuestosAsync() };

    public async Task<ServicioDto> CrearAsync(ServicioGuardarRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearServicioAsync(r, usuarioAccionId, ip));

    public async Task<ServicioDto> EditarAsync(int id, ServicioGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarServicioAsync(id, r, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<ServicioDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoServicioAsync(id, activo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }
}

// ---------- MNT-03 Artículos ----------

public interface IArticulosService
{
    Task<ListadoConTope<ArticuloDto>> ListarAsync(string? texto, int? categoriaArticuloId, bool? activo);
    Task<ArticuloDto> ObtenerAsync(int id);
    Task<OpcionesArticuloDto> OpcionesAsync();
    Task<ArticuloDto> CrearAsync(ArticuloGuardarRequest r, int usuarioAccionId, string? ip);
    Task<ArticuloDto> EditarAsync(int id, ArticuloGuardarRequest r, int usuarioAccionId, string? ip);
    Task<ArticuloDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
}

public sealed class ArticulosService(ICatalogosRepository repositorio) : IArticulosService
{
    public async Task<ListadoConTope<ArticuloDto>> ListarAsync(string? texto, int? categoriaArticuloId, bool? activo) =>
        Catalogo.Listado(await repositorio.ListarArticulosAsync(texto, categoriaArticuloId, activo, Catalogo.Limite),
            f => f.TotalFilas);

    public async Task<ArticuloDto> ObtenerAsync(int id) =>
        Catalogo.Uno(await repositorio.ListarArticulosAsync(null, null, null, 1, id), "El artículo no existe.");

    /// <summary>Todas las categorías (también las inactivas, para el filtro y la edición) e impuestos.</summary>
    public async Task<OpcionesArticuloDto> OpcionesAsync() => new()
    {
        Categorias = (await repositorio.ListarCategoriasArticuloAsync(null, null, int.MaxValue))
            .Select(c => new OpcionDto { Id = c.CategoriaArticuloId, Nombre = c.Nombre, Activo = c.Activo }).ToList(),
        Impuestos = await repositorio.ListarImpuestosAsync()
    };

    public async Task<ArticuloDto> CrearAsync(ArticuloGuardarRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearArticuloAsync(r, usuarioAccionId, ip));

    public async Task<ArticuloDto> EditarAsync(int id, ArticuloGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarArticuloAsync(id, r, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<ArticuloDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoArticuloAsync(id, activo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }
}

// ---------- MNT-01 Médicos ----------

public interface IMedicosService
{
    Task<ListadoConTope<MedicoDto>> ListarAsync(string? texto, bool? activo);
    Task<MedicoDto> ObtenerAsync(int id);
    Task<MedicoDto> CrearAsync(MedicoGuardarRequest r, int usuarioAccionId, string? ip);
    Task<MedicoDto> EditarAsync(int id, MedicoGuardarRequest r, int usuarioAccionId, string? ip);
    Task<MedicoDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
    Task<MedicoDto> GuardarImagenAsync(int id, string tipo, byte[] bytes, int usuarioAccionId, string? ip);
    Task<MedicoDto> QuitarImagenAsync(int id, string tipo, int usuarioAccionId, string? ip);
}

public sealed class MedicosService(ICatalogosRepository repositorio) : IMedicosService
{
    public async Task<ListadoConTope<MedicoDto>> ListarAsync(string? texto, bool? activo) =>
        Catalogo.Listado(await repositorio.ListarMedicosAsync(texto, activo, Catalogo.Limite), f => f.TotalFilas);

    /// <summary>Detalle con la firma y el sello como data URL.</summary>
    public async Task<MedicoDto> ObtenerAsync(int id)
    {
        var m = Catalogo.Uno(await repositorio.ListarMedicosAsync(null, null, 1, id), "El médico no existe.");
        var img = await repositorio.ObtenerImagenesMedicoAsync(id);
        m.Firma = Imagenes.DataUrl(img?.Firma, img?.FirmaTipoMime);
        m.Sello = Imagenes.DataUrl(img?.Sello, img?.SelloTipoMime);
        return m;
    }

    public async Task<MedicoDto> CrearAsync(MedicoGuardarRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearMedicoAsync(r, usuarioAccionId, ip));

    public async Task<MedicoDto> EditarAsync(int id, MedicoGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarMedicoAsync(id, r, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<MedicoDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoMedicoAsync(id, activo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<MedicoDto> GuardarImagenAsync(int id, string tipo, byte[] bytes, int usuarioAccionId, string? ip)
    {
        var tipoImagen = TipoImagen(tipo);
        var tipoMime = Imagenes.Validar(bytes);
        await repositorio.GuardarImagenMedicoAsync(id, tipoImagen, bytes, tipoMime, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<MedicoDto> QuitarImagenAsync(int id, string tipo, int usuarioAccionId, string? ip)
    {
        await repositorio.GuardarImagenMedicoAsync(id, TipoImagen(tipo), null, null, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    /// <summary>Ruta "firma" o "sello" → FIRMA o SELLO.</summary>
    private static string TipoImagen(string tipo) => tipo.ToLowerInvariant() switch
    {
        "firma" => "FIRMA",
        "sello" => "SELLO",
        _ => throw new ReglaNegocioException("La imagen debe ser la firma o el sello.", StatusCodes.Status404NotFound)
    };
}

// ---------- MNT-06 Formas de pago ----------

public interface IFormasPagoService
{
    Task<ListadoConTope<FormaPagoDto>> ListarAsync(string? texto, bool? activo);
    Task<FormaPagoDto> CrearAsync(NombreRequest r, int usuarioAccionId, string? ip);
    Task<FormaPagoDto> EditarAsync(int id, NombreRequest r, int usuarioAccionId, string? ip);
    Task<FormaPagoDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
}

public sealed class FormasPagoService(ICatalogosRepository repositorio) : IFormasPagoService
{
    public async Task<ListadoConTope<FormaPagoDto>> ListarAsync(string? texto, bool? activo) =>
        Catalogo.Listado(await repositorio.ListarFormasPagoAsync(texto, activo, Catalogo.Limite), f => f.TotalFilas);

    private async Task<FormaPagoDto> ObtenerAsync(int id) =>
        Catalogo.Uno(await repositorio.ListarFormasPagoAsync(null, null, 1, id), "La forma de pago no existe.");

    public async Task<FormaPagoDto> CrearAsync(NombreRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearFormaPagoAsync(r.Nombre, usuarioAccionId, ip));

    public async Task<FormaPagoDto> EditarAsync(int id, NombreRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarFormaPagoAsync(id, r.Nombre, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<FormaPagoDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoFormaPagoAsync(id, activo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }
}

// ---------- MNT-07 Categorías de gasto ----------

public interface ICategoriasGastoService
{
    Task<ListadoConTope<CategoriaGastoDto>> ListarAsync(string? texto, bool? activo);
    Task<CategoriaGastoDto> CrearAsync(NombreRequest r, int usuarioAccionId, string? ip);
    Task<CategoriaGastoDto> EditarAsync(int id, NombreRequest r, int usuarioAccionId, string? ip);
    Task<CategoriaGastoDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
}

public sealed class CategoriasGastoService(ICatalogosRepository repositorio) : ICategoriasGastoService
{
    public async Task<ListadoConTope<CategoriaGastoDto>> ListarAsync(string? texto, bool? activo) =>
        Catalogo.Listado(await repositorio.ListarCategoriasGastoAsync(texto, activo, Catalogo.Limite), f => f.TotalFilas);

    private async Task<CategoriaGastoDto> ObtenerAsync(int id) =>
        Catalogo.Uno(await repositorio.ListarCategoriasGastoAsync(null, null, 1, id), "La categoría de gasto no existe.");

    public async Task<CategoriaGastoDto> CrearAsync(NombreRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearCategoriaGastoAsync(r.Nombre, usuarioAccionId, ip));

    public async Task<CategoriaGastoDto> EditarAsync(int id, NombreRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarCategoriaGastoAsync(id, r.Nombre, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<CategoriaGastoDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoCategoriaGastoAsync(id, activo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }
}

// ---------- MNT-08 Proveedores ----------

public interface IProveedoresService
{
    Task<ListadoConTope<ProveedorDto>> ListarAsync(string? texto, bool? activo);
    Task<ProveedorDto> CrearAsync(ProveedorGuardarRequest r, int usuarioAccionId, string? ip);
    Task<ProveedorDto> EditarAsync(int id, ProveedorGuardarRequest r, int usuarioAccionId, string? ip);
    Task<ProveedorDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip);
}

public sealed class ProveedoresService(ICatalogosRepository repositorio) : IProveedoresService
{
    public async Task<ListadoConTope<ProveedorDto>> ListarAsync(string? texto, bool? activo) =>
        Catalogo.Listado(await repositorio.ListarProveedoresAsync(texto, activo, Catalogo.Limite), f => f.TotalFilas);

    private async Task<ProveedorDto> ObtenerAsync(int id) =>
        Catalogo.Uno(await repositorio.ListarProveedoresAsync(null, null, 1, id), "El proveedor no existe.");

    public async Task<ProveedorDto> CrearAsync(ProveedorGuardarRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearProveedorAsync(r, usuarioAccionId, ip));

    public async Task<ProveedorDto> EditarAsync(int id, ProveedorGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarProveedorAsync(id, r, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<ProveedorDto> CambiarEstadoAsync(int id, bool activo, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoProveedorAsync(id, activo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }
}
