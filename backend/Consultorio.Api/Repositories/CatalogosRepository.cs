using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;

namespace Consultorio.Api.Repositories;

/// <summary>Firma y sello de un médico (cat.fn_medico_imagenes).</summary>
public sealed class MedicoImagenesFila
{
    public byte[]? Firma { get; init; }
    public string? FirmaTipoMime { get; init; }
    public byte[]? Sello { get; init; }
    public string? SelloTipoMime { get; init; }
}

/// <summary>Usuario ligado a un médico (seg.fn_usuario_medico_listar).</summary>
public sealed class UsuarioMedicoFila
{
    public int UsuarioId { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public bool MedicoActivo { get; init; }
}

/// <summary>
/// MNT-01 a MNT-08. Toda escritura pasa por las funciones cat.fn_* (reglas, bloqueos y bitácora
/// en la base). Los listados reciben p_id para traer un solo registro con las mismas columnas.
/// </summary>
public interface ICatalogosRepository
{
    // MNT-05
    Task<IReadOnlyList<ImpuestoDto>> ListarImpuestosAsync();
    Task EditarImpuestoAsync(int id, string nombre, decimal porcentaje, int usuarioAccionId, string? ip);

    // MNT-04
    Task<IReadOnlyList<CategoriaArticuloDto>> ListarCategoriasArticuloAsync(string? texto, bool? activo, int limite, int? id = null);
    Task<int> CrearCategoriaArticuloAsync(string nombre, int usuarioAccionId, string? ip);
    Task EditarCategoriaArticuloAsync(int id, string nombre, int usuarioAccionId, string? ip);
    Task CambiarEstadoCategoriaArticuloAsync(int id, bool activo, int usuarioAccionId, string? ip);

    // MNT-02
    Task<IReadOnlyList<ServicioDto>> ListarServiciosAsync(string? texto, bool? activo, int limite, int? id = null);
    Task<int> CrearServicioAsync(ServicioGuardarRequest r, int usuarioAccionId, string? ip);
    Task EditarServicioAsync(int id, ServicioGuardarRequest r, int usuarioAccionId, string? ip);
    Task CambiarEstadoServicioAsync(int id, bool activo, int usuarioAccionId, string? ip);

    // MNT-03
    Task<IReadOnlyList<ArticuloDto>> ListarArticulosAsync(string? texto, int? categoriaArticuloId, bool? activo, int limite, int? id = null);
    Task<int> CrearArticuloAsync(ArticuloGuardarRequest r, int usuarioAccionId, string? ip);
    Task EditarArticuloAsync(int id, ArticuloGuardarRequest r, int usuarioAccionId, string? ip);
    Task CambiarEstadoArticuloAsync(int id, bool activo, int usuarioAccionId, string? ip);

    // MNT-01
    Task<IReadOnlyList<MedicoDto>> ListarMedicosAsync(string? texto, bool? activo, int limite, int? id = null);
    Task<MedicoImagenesFila?> ObtenerImagenesMedicoAsync(int id);
    Task<int> CrearMedicoAsync(MedicoGuardarRequest r, int usuarioAccionId, string? ip);
    Task EditarMedicoAsync(int id, MedicoGuardarRequest r, int usuarioAccionId, string? ip);
    Task CambiarEstadoMedicoAsync(int id, bool activo, int usuarioAccionId, string? ip);
    Task GuardarImagenMedicoAsync(int id, string tipo, byte[]? imagen, string? tipoMime, int usuarioAccionId, string? ip);

    // MNT-06
    Task<IReadOnlyList<FormaPagoDto>> ListarFormasPagoAsync(string? texto, bool? activo, int limite, int? id = null);
    Task<int> CrearFormaPagoAsync(string nombre, int usuarioAccionId, string? ip);
    Task EditarFormaPagoAsync(int id, string nombre, int usuarioAccionId, string? ip);
    Task CambiarEstadoFormaPagoAsync(int id, bool activo, int usuarioAccionId, string? ip);

    // MNT-07
    Task<IReadOnlyList<CategoriaGastoDto>> ListarCategoriasGastoAsync(string? texto, bool? activo, int limite, int? id = null);
    Task<int> CrearCategoriaGastoAsync(string nombre, int usuarioAccionId, string? ip);
    Task EditarCategoriaGastoAsync(int id, string nombre, int usuarioAccionId, string? ip);
    Task CambiarEstadoCategoriaGastoAsync(int id, bool activo, int usuarioAccionId, string? ip);

    // MNT-08
    Task<IReadOnlyList<ProveedorDto>> ListarProveedoresAsync(string? texto, bool? activo, int limite, int? id = null);
    Task<int> CrearProveedorAsync(ProveedorGuardarRequest r, int usuarioAccionId, string? ip);
    Task EditarProveedorAsync(int id, ProveedorGuardarRequest r, int usuarioAccionId, string? ip);
    Task CambiarEstadoProveedorAsync(int id, bool activo, int usuarioAccionId, string? ip);

    // SEG-02: vínculos usuario → médico
    Task<IReadOnlyList<UsuarioMedicoFila>> ListarUsuariosMedicoAsync();
}

public sealed class CatalogosRepository(IDb db) : ICatalogosRepository
{
    private async Task<int> IdAsync(string sql, object parametros) => await db.QueryFirstOrDefaultAsync<int>(sql, parametros);

    // ---------- MNT-05 ----------

    public Task<IReadOnlyList<ImpuestoDto>> ListarImpuestosAsync() =>
        db.QueryAsync<ImpuestoDto>("SELECT * FROM cat.fn_impuesto_listar()");

    public Task EditarImpuestoAsync(int id, string nombre, decimal porcentaje, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_impuesto_editar(@id, @nombre, @porcentaje, @usuarioAccionId, @ip)",
            new { id, nombre, porcentaje, usuarioAccionId, ip });

    // ---------- MNT-04 ----------

    public Task<IReadOnlyList<CategoriaArticuloDto>> ListarCategoriasArticuloAsync(string? texto, bool? activo, int limite, int? id = null) =>
        db.QueryAsync<CategoriaArticuloDto>("SELECT * FROM cat.fn_categoria_articulo_listar(@texto, @activo, @limite, @id)",
            new { texto, activo, limite, id });

    public Task<int> CrearCategoriaArticuloAsync(string nombre, int usuarioAccionId, string? ip) =>
        IdAsync("SELECT cat.fn_categoria_articulo_crear(@nombre, @usuarioAccionId, @ip)", new { nombre, usuarioAccionId, ip });

    public Task EditarCategoriaArticuloAsync(int id, string nombre, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_categoria_articulo_editar(@id, @nombre, @usuarioAccionId, @ip)",
            new { id, nombre, usuarioAccionId, ip });

    public Task CambiarEstadoCategoriaArticuloAsync(int id, bool activo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_categoria_articulo_cambiar_estado(@id, @activo, @usuarioAccionId, @ip)",
            new { id, activo, usuarioAccionId, ip });

    // ---------- MNT-02 ----------

    public Task<IReadOnlyList<ServicioDto>> ListarServiciosAsync(string? texto, bool? activo, int limite, int? id = null) =>
        db.QueryAsync<ServicioDto>("SELECT * FROM cat.fn_servicio_listar(@texto, @activo, @limite, @id)",
            new { texto, activo, limite, id });

    public Task<int> CrearServicioAsync(ServicioGuardarRequest r, int usuarioAccionId, string? ip) =>
        IdAsync("SELECT cat.fn_servicio_crear(@Nombre, @Precio, @ImpuestoId, @usuarioAccionId, @ip)",
            new { r.Nombre, r.Precio, r.ImpuestoId, usuarioAccionId, ip });

    public Task EditarServicioAsync(int id, ServicioGuardarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_servicio_editar(@id, @Nombre, @Precio, @ImpuestoId, @usuarioAccionId, @ip)",
            new { id, r.Nombre, r.Precio, r.ImpuestoId, usuarioAccionId, ip });

    public Task CambiarEstadoServicioAsync(int id, bool activo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_servicio_cambiar_estado(@id, @activo, @usuarioAccionId, @ip)",
            new { id, activo, usuarioAccionId, ip });

    // ---------- MNT-03 ----------

    public Task<IReadOnlyList<ArticuloDto>> ListarArticulosAsync(string? texto, int? categoriaArticuloId, bool? activo, int limite,
        int? id = null) =>
        db.QueryAsync<ArticuloDto>("SELECT * FROM cat.fn_articulo_listar(@texto, @categoriaArticuloId, @activo, @limite, @id)",
            new { texto, categoriaArticuloId, activo, limite, id });

    public Task<int> CrearArticuloAsync(ArticuloGuardarRequest r, int usuarioAccionId, string? ip) =>
        IdAsync(
            """
            SELECT cat.fn_articulo_crear(@Codigo, @Nombre, @Presentacion, @CategoriaArticuloId, @ImpuestoId, @Precio,
                                         @CostoPromedio, @ControlaInventario, @ExistenciaMinima, @usuarioAccionId, @ip)
            """,
            new
            {
                r.Codigo, r.Nombre, r.Presentacion, r.CategoriaArticuloId, r.ImpuestoId, r.Precio, r.CostoPromedio,
                r.ControlaInventario, r.ExistenciaMinima, usuarioAccionId, ip
            });

    public Task EditarArticuloAsync(int id, ArticuloGuardarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            """
            SELECT cat.fn_articulo_editar(@id, @Codigo, @Nombre, @Presentacion, @CategoriaArticuloId, @ImpuestoId, @Precio,
                                          @CostoPromedio, @ControlaInventario, @ExistenciaMinima, @usuarioAccionId, @ip)
            """,
            new
            {
                id, r.Codigo, r.Nombre, r.Presentacion, r.CategoriaArticuloId, r.ImpuestoId, r.Precio, r.CostoPromedio,
                r.ControlaInventario, r.ExistenciaMinima, usuarioAccionId, ip
            });

    public Task CambiarEstadoArticuloAsync(int id, bool activo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_articulo_cambiar_estado(@id, @activo, @usuarioAccionId, @ip)",
            new { id, activo, usuarioAccionId, ip });

    // ---------- MNT-01 ----------

    public Task<IReadOnlyList<MedicoDto>> ListarMedicosAsync(string? texto, bool? activo, int limite, int? id = null) =>
        db.QueryAsync<MedicoDto>("SELECT * FROM cat.fn_medico_listar(@texto, @activo, @limite, @id)",
            new { texto, activo, limite, id });

    public Task<MedicoImagenesFila?> ObtenerImagenesMedicoAsync(int id) =>
        db.QueryFirstOrDefaultAsync<MedicoImagenesFila>("SELECT * FROM cat.fn_medico_imagenes(@id)", new { id });

    public Task<int> CrearMedicoAsync(MedicoGuardarRequest r, int usuarioAccionId, string? ip) =>
        IdAsync("SELECT cat.fn_medico_crear(@Titulo, @Nombre, @Especialidad, @NumeroColegiacion, @Telefono, @usuarioAccionId, @ip)",
            new { r.Titulo, r.Nombre, r.Especialidad, r.NumeroColegiacion, r.Telefono, usuarioAccionId, ip });

    public Task EditarMedicoAsync(int id, MedicoGuardarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            "SELECT cat.fn_medico_editar(@id, @Titulo, @Nombre, @Especialidad, @NumeroColegiacion, @Telefono, @usuarioAccionId, @ip)",
            new { id, r.Titulo, r.Nombre, r.Especialidad, r.NumeroColegiacion, r.Telefono, usuarioAccionId, ip });

    public Task CambiarEstadoMedicoAsync(int id, bool activo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_medico_cambiar_estado(@id, @activo, @usuarioAccionId, @ip)",
            new { id, activo, usuarioAccionId, ip });

    public Task GuardarImagenMedicoAsync(int id, string tipo, byte[]? imagen, string? tipoMime, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_medico_imagen_guardar(@id, @tipo, @imagen, @tipoMime, @usuarioAccionId, @ip)",
            new { id, tipo, imagen, tipoMime, usuarioAccionId, ip });

    // ---------- MNT-06 ----------

    public Task<IReadOnlyList<FormaPagoDto>> ListarFormasPagoAsync(string? texto, bool? activo, int limite, int? id = null) =>
        db.QueryAsync<FormaPagoDto>("SELECT * FROM cat.fn_forma_pago_listar(@texto, @activo, @limite, @id)",
            new { texto, activo, limite, id });

    public Task<int> CrearFormaPagoAsync(string nombre, int usuarioAccionId, string? ip) =>
        IdAsync("SELECT cat.fn_forma_pago_crear(@nombre, @usuarioAccionId, @ip)", new { nombre, usuarioAccionId, ip });

    public Task EditarFormaPagoAsync(int id, string nombre, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_forma_pago_editar(@id, @nombre, @usuarioAccionId, @ip)",
            new { id, nombre, usuarioAccionId, ip });

    public Task CambiarEstadoFormaPagoAsync(int id, bool activo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_forma_pago_cambiar_estado(@id, @activo, @usuarioAccionId, @ip)",
            new { id, activo, usuarioAccionId, ip });

    // ---------- MNT-07 ----------

    public Task<IReadOnlyList<CategoriaGastoDto>> ListarCategoriasGastoAsync(string? texto, bool? activo, int limite, int? id = null) =>
        db.QueryAsync<CategoriaGastoDto>("SELECT * FROM cat.fn_categoria_gasto_listar(@texto, @activo, @limite, @id)",
            new { texto, activo, limite, id });

    public Task<int> CrearCategoriaGastoAsync(string nombre, int usuarioAccionId, string? ip) =>
        IdAsync("SELECT cat.fn_categoria_gasto_crear(@nombre, @usuarioAccionId, @ip)", new { nombre, usuarioAccionId, ip });

    public Task EditarCategoriaGastoAsync(int id, string nombre, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_categoria_gasto_editar(@id, @nombre, @usuarioAccionId, @ip)",
            new { id, nombre, usuarioAccionId, ip });

    public Task CambiarEstadoCategoriaGastoAsync(int id, bool activo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_categoria_gasto_cambiar_estado(@id, @activo, @usuarioAccionId, @ip)",
            new { id, activo, usuarioAccionId, ip });

    // ---------- MNT-08 ----------

    public Task<IReadOnlyList<ProveedorDto>> ListarProveedoresAsync(string? texto, bool? activo, int limite, int? id = null) =>
        db.QueryAsync<ProveedorDto>("SELECT * FROM cat.fn_proveedor_listar(@texto, @activo, @limite, @id)",
            new { texto, activo, limite, id });

    public Task<int> CrearProveedorAsync(ProveedorGuardarRequest r, int usuarioAccionId, string? ip) =>
        IdAsync("SELECT cat.fn_proveedor_crear(@Nombre, @Rtn, @Telefono, @Contacto, @usuarioAccionId, @ip)",
            new { r.Nombre, r.Rtn, r.Telefono, r.Contacto, usuarioAccionId, ip });

    public Task EditarProveedorAsync(int id, ProveedorGuardarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_proveedor_editar(@id, @Nombre, @Rtn, @Telefono, @Contacto, @usuarioAccionId, @ip)",
            new { id, r.Nombre, r.Rtn, r.Telefono, r.Contacto, usuarioAccionId, ip });

    public Task CambiarEstadoProveedorAsync(int id, bool activo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cat.fn_proveedor_cambiar_estado(@id, @activo, @usuarioAccionId, @ip)",
            new { id, activo, usuarioAccionId, ip });

    // ---------- SEG-02 ----------

    public Task<IReadOnlyList<UsuarioMedicoFila>> ListarUsuariosMedicoAsync() =>
        db.QueryAsync<UsuarioMedicoFila>("SELECT * FROM seg.fn_usuario_medico_listar()");
}
