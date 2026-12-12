using System.Text.Json;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

/// <summary>
/// FAC-01 y FAC-02 (Fase 6A): todo pasa por las funciones fac.fn_* (correlativos, existencias, egreso y
/// bitácora en la base). La sucursal sale siempre de la sesión.
/// </summary>
public interface IFacturacionRepository
{
    Task<ParametrosFacturacionFila> ParametrosAsync();
    Task<CaiActivoFila?> CaiActivoAsync();
    Task<IReadOnlyList<FormaPagoFacDto>> FormasPagoAsync();
    Task<IReadOnlyList<OpcionFacDto>> MedicosAsync();
    Task<IReadOnlyList<ImpuestoFacDto>> ImpuestosAsync();
    Task<IReadOnlyList<ItemFacturableFila>> BuscarItemsAsync(string? texto, int limite);
    /// <summary>soloActivos: false también devuelve inactivos (REP-06, filtro de EGR-02).</summary>
    Task<IReadOnlyList<(int PacienteId, string Nombre, string? Identificacion, string? Rtn, bool Activo, long TotalFilas)>> BuscarPacientesAsync(
        string? texto, int limite, bool soloActivos);
    Task<AtencionFacturableFila?> AtencionAsync(int atencionId);
    Task<int> EmitirAsync(DocumentoEmitirRequest r, int usuarioAccionId, string? ip);
    Task<DocumentoResumenFila?> ResumenAsync(int documentoId);
    Task<string> HojaEmisionAsync(int documentoId, int usuarioId);

    // FAC-03 y FAC-04 (Fase 6B)
    Task<IReadOnlyList<DocumentoListadoFila>> ListarAsync(string? numero, DateTime? desde, DateTime? hasta, string? cliente,
        string? estado, string? tipo, int limite);
    Task<string> DetalleAsync(int documentoId);
    Task<string> ReimprimirAsync(int documentoId, string formato, int usuarioAccionId, string? ip);
    Task<string> AnularAsync(int documentoId, string motivo, int usuarioAccionId, string? ip);
}

public sealed class FacturacionRepository(IDb db, ISucursalSesion sesion) : IFacturacionRepository
{
    public async Task<ParametrosFacturacionFila> ParametrosAsync() =>
        (await db.QueryFirstOrDefaultAsync<ParametrosFacturacionFila>(
            """
            SELECT cfg.fn_ahora()::date AS hoy,
                   cfg.fn_parametro_valor('FACTURAR_SIN_STOCK') AS facturar_sin_stock,
                   cfg.fn_parametro_valor('RECIBO_CALCULA_ISV') AS recibo_calcula_isv,
                   cfg.fn_parametro_valor('CAJA_OBLIGATORIA') AS caja_obligatoria,
                   cfg.fn_parametro_valor('CAI_ALERTA_DIAS')::integer AS cai_alerta_dias,
                   cfg.fn_parametro_valor('CAI_ALERTA_NUMEROS')::integer AS cai_alerta_numeros,
                   (SELECT t.proximo_numero FROM cfg.fn_tipo_documento_listar(@sucursalId) t WHERE t.codigo = 'RECIBO') AS proximo_recibo
            """, new { sucursalId = sesion.Requerida() }))!;

    public Task<CaiActivoFila?> CaiActivoAsync() =>
        db.QueryFirstOrDefaultAsync<CaiActivoFila>(
            """
            SELECT c.cai_id, c.numero_siguiente, c.rango_final, c.fecha_limite,
                   cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, least(c.numero_siguiente, c.rango_final)) AS proximo_numero
            FROM cfg.cai c
            JOIN cfg.tipo_documento t ON t.tipo_documento_id = c.tipo_documento_id AND t.codigo = 'FACTURA'
            WHERE c.sucursal_id = @sucursalId AND c.activo
            """, new { sucursalId = sesion.Requerida() });

    public Task<IReadOnlyList<FormaPagoFacDto>> FormasPagoAsync() =>
        db.QueryAsync<FormaPagoFacDto>(
            "SELECT forma_pago_id AS \"FormaPagoId\", nombre AS \"Nombre\", es_efectivo AS \"EsEfectivo\" FROM cat.forma_pago WHERE activo ORDER BY es_efectivo DESC, nombre");

    public Task<IReadOnlyList<OpcionFacDto>> MedicosAsync() =>
        db.QueryAsync<OpcionFacDto>(
            "SELECT medico_id AS id, cat.fn_medico_nombre_mostrar(titulo, nombre) AS nombre FROM cat.medico WHERE activo ORDER BY nombre");

    public Task<IReadOnlyList<ImpuestoFacDto>> ImpuestosAsync() =>
        db.QueryAsync<ImpuestoFacDto>("SELECT codigo, nombre, porcentaje FROM cat.impuesto ORDER BY orden");

    public Task<IReadOnlyList<ItemFacturableFila>> BuscarItemsAsync(string? texto, int limite) =>
        db.QueryAsync<ItemFacturableFila>("SELECT * FROM fac.fn_item_buscar(@sucursalId, @texto, @limite)",
            new { sucursalId = sesion.Requerida(), texto, limite });

    public Task<IReadOnlyList<(int PacienteId, string Nombre, string? Identificacion, string? Rtn, bool Activo, long TotalFilas)>> BuscarPacientesAsync(
        string? texto, int limite, bool soloActivos) =>
        db.QueryAsync<(int, string, string?, string?, bool, long)>(
            """
            SELECT paciente_id, nombres || ' ' || apellidos, identificacion, rtn::varchar, activo, total_filas
            FROM pac.fn_paciente_buscar(@texto, @limite, NULL, @activo)
            """, new { texto, limite, activo = soloActivos ? true : (bool?)null });

    public Task<AtencionFacturableFila?> AtencionAsync(int atencionId) =>
        db.QueryFirstOrDefaultAsync<AtencionFacturableFila>(
            """
            SELECT a.atencion_id, a.fecha, p.paciente_id, p.nombres || ' ' || p.apellidos AS paciente_nombre,
                   p.rtn::varchar AS paciente_rtn, m.medico_id, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre) AS medico_nombre
            FROM cli.atencion a
            JOIN pac.paciente p ON p.paciente_id = a.paciente_id
            JOIN cat.medico m ON m.medico_id = a.medico_id
            WHERE a.atencion_id = @atencionId
            """, new { atencionId });

    public async Task<int> EmitirAsync(DocumentoEmitirRequest r, int usuarioAccionId, string? ip)
    {
        var lineas = JsonSerializer.Serialize(r.Lineas.Select(l => new Dictionary<string, object?>
        {
            ["servicio_id"] = l.ServicioId,
            ["articulo_id"] = l.ArticuloId,
            ["cantidad"] = l.Cantidad,
            ["descuento"] = l.Descuento,
            ["no_cobrado"] = l.NoCobrado
        }));
        var pagos = JsonSerializer.Serialize(r.Pagos.Select(p => new Dictionary<string, object?>
        {
            ["forma_pago_id"] = p.FormaPagoId,
            ["monto"] = p.Monto
        }));
        return await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT fac.fn_documento_emitir(@sucursalId, @tipo, @pacienteId, @clienteNombre, @clienteRtn, @medicoId, @atencionId,
                                           @lineas::jsonb, @pagos::jsonb, @confirmar, @usuarioAccionId, @ip)
            """,
            new
            {
                sucursalId = sesion.Requerida(),
                tipo = r.Tipo,
                pacienteId = r.PacienteId,
                clienteNombre = r.ClienteNombre,
                clienteRtn = string.IsNullOrWhiteSpace(r.ClienteRtn) ? null : r.ClienteRtn,
                medicoId = r.MedicoId,
                atencionId = r.AtencionId,
                lineas,
                pagos,
                confirmar = r.ConfirmarSinStock,
                usuarioAccionId,
                ip
            });
    }

    public Task<DocumentoResumenFila?> ResumenAsync(int documentoId) =>
        db.QueryFirstOrDefaultAsync<DocumentoResumenFila>("SELECT * FROM fac.fn_documento_resumen(@sucursalId, @documentoId)",
            new { sucursalId = sesion.Requerida(), documentoId });

    public async Task<string> HojaEmisionAsync(int documentoId, int usuarioId) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT fac.fn_documento_hoja_emision(@sucursalId, @documentoId, @usuarioId)::text",
            new { sucursalId = sesion.Requerida(), documentoId, usuarioId }))!;

    public Task<IReadOnlyList<DocumentoListadoFila>> ListarAsync(string? numero, DateTime? desde, DateTime? hasta, string? cliente,
        string? estado, string? tipo, int limite) =>
        db.QueryAsync<DocumentoListadoFila>(
            "SELECT * FROM fac.fn_documento_listar(@sucursalId, @numero, @desde::date, @hasta::date, @cliente, @estado, @tipo, @limite)",
            new { sucursalId = sesion.Requerida(), numero, desde, hasta, cliente, estado, tipo, limite });

    public async Task<string> DetalleAsync(int documentoId) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT fac.fn_documento_detalle(@sucursalId, @documentoId)::text",
            new { sucursalId = sesion.Requerida(), documentoId }))!;

    public async Task<string> ReimprimirAsync(int documentoId, string formato, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT fac.fn_documento_reimprimir(@sucursalId, @documentoId, @formato, @usuarioAccionId, @ip)::text",
            new { sucursalId = sesion.Requerida(), documentoId, formato, usuarioAccionId, ip }))!;

    public async Task<string> AnularAsync(int documentoId, string motivo, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT fac.fn_documento_anular(@sucursalId, @documentoId, @motivo, @usuarioAccionId, @ip)::text",
            new { sucursalId = sesion.Requerida(), documentoId, motivo, usuarioAccionId, ip }))!;
}

/// <summary>
/// FAC-05 Caja (Fase 9B): todo pasa por las funciones fac.fn_caja_* (esperado, salidas con gasto, cierre y bitácora
/// en la base). La sucursal sale siempre de la sesión. También la vista previa de la devolución al anular (FAC-04).
/// </summary>
public interface ICajaRepository
{
    Task<string?> ActualAsync(int usuarioId);
    Task<IReadOnlyList<CajaListadoFila>> ListarAsync(int usuarioId, DateTime? desde, DateTime? hasta, string? estado, int limite);
    Task<string> DetalleAsync(int cajaSesionId, int usuarioId);
    Task<int> AbrirAsync(decimal montoApertura, int usuarioAccionId, string? ip);
    Task<int> RegistrarSalidaAsync(CajaSalidaRequest r, int usuarioAccionId, string? ip);
    Task<int> CajaDeSalidaAsync(int cajaSalidaId);
    Task AnularSalidaAsync(int cajaSalidaId, string motivo, int usuarioAccionId, string? ip);
    Task CerrarAsync(int cajaSesionId, CajaCerrarRequest r, int usuarioAccionId, string? ip);
    Task<string> ImprimirAsync(int cajaSesionId, int usuarioAccionId, string? ip);
    Task<string> DevolucionAsync(int documentoId, int usuarioId);
}

public sealed class CajaRepository(IDb db, ISucursalSesion sesion) : ICajaRepository
{
    public Task<string?> ActualAsync(int usuarioId) =>
        db.QueryFirstOrDefaultAsync<string?>("SELECT fac.fn_caja_actual(@sucursalId, @usuarioId)::text",
            new { sucursalId = sesion.Requerida(), usuarioId });

    public Task<IReadOnlyList<CajaListadoFila>> ListarAsync(int usuarioId, DateTime? desde, DateTime? hasta, string? estado,
        int limite) =>
        db.QueryAsync<CajaListadoFila>(
            "SELECT * FROM fac.fn_caja_listar(@sucursalId, @usuarioId, @desde::date, @hasta::date, @estado, @limite)",
            new { sucursalId = sesion.Requerida(), usuarioId, desde, hasta, estado, limite });

    public async Task<string> DetalleAsync(int cajaSesionId, int usuarioId) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT fac.fn_caja_detalle(@sucursalId, @cajaSesionId, @usuarioId)::text",
            new { sucursalId = sesion.Requerida(), cajaSesionId, usuarioId }))!;

    public Task<int> AbrirAsync(decimal montoApertura, int usuarioAccionId, string? ip) =>
        db.QueryFirstOrDefaultAsync<int>("SELECT fac.fn_caja_abrir(@sucursalId, @montoApertura, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), montoApertura, usuarioAccionId, ip });

    public Task<int> RegistrarSalidaAsync(CajaSalidaRequest r, int usuarioAccionId, string? ip) =>
        db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT fac.fn_caja_salida_registrar(@sucursalId, @monto, @concepto, @categoriaGastoId, @proveedorId, @numeroDocumento,
                                                @usuarioAccionId, @ip)
            """,
            new
            {
                sucursalId = sesion.Requerida(),
                monto = r.Monto,
                concepto = r.Concepto,
                categoriaGastoId = r.CategoriaGastoId,
                proveedorId = r.ProveedorId,
                numeroDocumento = string.IsNullOrWhiteSpace(r.NumeroDocumento) ? null : r.NumeroDocumento,
                usuarioAccionId,
                ip
            });

    public Task<int> CajaDeSalidaAsync(int cajaSalidaId) =>
        db.QueryFirstOrDefaultAsync<int>("SELECT caja_sesion_id FROM fac.caja_salida WHERE caja_salida_id = @cajaSalidaId",
            new { cajaSalidaId });

    public Task AnularSalidaAsync(int cajaSalidaId, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT fac.fn_caja_salida_anular(@sucursalId, @cajaSalidaId, @motivo, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), cajaSalidaId, motivo, usuarioAccionId, ip });

    public Task CerrarAsync(int cajaSesionId, CajaCerrarRequest r, int usuarioAccionId, string? ip)
    {
        var contado = JsonSerializer.Serialize(r.Contado.Select(c => new Dictionary<string, object?>
        {
            ["forma_pago_id"] = c.FormaPagoId,
            ["monto"] = c.Monto
        }));
        return db.ExecuteAsync(
            "SELECT fac.fn_caja_cerrar(@sucursalId, @cajaSesionId, @contado::jsonb, @observacion, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), cajaSesionId, contado, observacion = r.Observacion, usuarioAccionId, ip });
    }

    public async Task<string> ImprimirAsync(int cajaSesionId, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT fac.fn_caja_imprimir(@sucursalId, @cajaSesionId, @usuarioAccionId, @ip)::text",
            new { sucursalId = sesion.Requerida(), cajaSesionId, usuarioAccionId, ip }))!;

    public async Task<string> DevolucionAsync(int documentoId, int usuarioId) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT fac.fn_documento_devolucion(@sucursalId, @documentoId, @usuarioId)::text",
            new { sucursalId = sesion.Requerida(), documentoId, usuarioId }))!;
}
