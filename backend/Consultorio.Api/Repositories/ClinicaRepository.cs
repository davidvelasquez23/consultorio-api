using System.Text.Json;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

/// <summary>
/// CLI-01 a CLI-05 e IMP-01 a IMP-03: todo pasa por las funciones cli.fn_* (reglas, bitácora e
/// impresiones en la base).
/// </summary>
public interface IClinicaRepository
{
    Task<IReadOnlyList<AntecedenteDto>> ListarAntecedentesAsync(int? pacienteId, int? id = null);
    Task<int> CrearAntecedenteAsync(AntecedenteCrearRequest r, int usuarioAccionId, string? ip);
    Task EditarAntecedenteAsync(int id, AntecedenteEditarRequest r, int usuarioAccionId, string? ip);

    Task<IReadOnlyList<SignoVitalFila>> ListarSignosVitalesAsync();
    Task<bool> EsAdministradorAsync(int usuarioId);
    Task<IReadOnlyList<AtencionFila>> ListarAtencionesAsync(int? pacienteId, int limite, int usuarioId, int? id = null);
    Task<int> CrearAtencionAsync(AtencionCrearRequest r, int usuarioAccionId, string? ip);
    Task EditarAtencionAsync(int id, AtencionEditarRequest r, int usuarioAccionId, string? ip);

    Task<IReadOnlyList<RecetaFila>> ListarRecetasAsync(int? pacienteId, int? atencionId, int limite, int? id = null);
    Task<int> CrearRecetaAsync(RecetaCrearRequest r, int usuarioAccionId, string? ip);
    Task AnularRecetaAsync(int id, string motivo, int usuarioAccionId, string? ip);

    Task<IReadOnlyList<AdjuntoFila>> ListarAdjuntosAsync(int? pacienteId, int limite, int? id = null);
    Task<int> CrearAdjuntoAsync(int pacienteId, int? atencionId, string nombreArchivo, string tipoMime, int tamanoBytes,
        string clave, string? descripcion, int usuarioAccionId, string? ip);
    Task AnularAdjuntoAsync(int id, string motivo, int usuarioAccionId, string? ip);
    /// <summary>accion: DESCARGAR o VER (en el navegador); queda en la bitácora.</summary>
    Task<AdjuntoDescarga?> AbrirAdjuntoAsync(int id, string accion, int usuarioAccionId, string? ip);

    /// <summary>Con <paramref name="documentos"/> (FAC-03 · VER) incluye facturas y recibos con sus pagos.</summary>
    Task<IReadOnlyList<HistorialFila>> ListarHistorialAsync(int pacienteId, DateTime desde, DateTime hasta, int limite, bool documentos,
        bool insumos);

    /// <summary>CLI-05 · ELIMINAR: borra el historial clínico; JSON con los conteos y las claves de los archivos.</summary>
    Task<string> EliminarHistorialAsync(int pacienteId, string motivo, string nombreConfirmacion, int usuarioAccionId, string? ip);

    // ---------- Notas aclaratorias, constancias e incapacidades (Fase 9A) ----------
    Task<AtencionAccionesFila?> AccionesAtencionAsync(int atencionId, int usuarioId);
    Task<IReadOnlyList<NotaAclaratoriaDto>> ListarNotasAsync(int? atencionId, int? id = null);
    Task<int> CrearNotaAsync(NotaAclaratoriaCrearRequest r, int usuarioAccionId, string? ip);
    Task<IReadOnlyList<ConstanciaFila>> ListarConstanciasAsync(int? pacienteId, int? atencionId, int limite, int usuarioId, int? id = null);
    Task<int> CrearConstanciaAsync(ConstanciaCrearRequest r, int usuarioAccionId, string? ip);
    Task AnularConstanciaAsync(int id, string motivo, int usuarioAccionId, string? ip);

    /// <summary>Datos de la impresión en JSON (la función registra la impresión en la bitácora).</summary>
    Task<string> ImprimirConstanciaAsync(int id, int usuarioAccionId, string? ip);
    Task<string> ImprimirRecetaAsync(int id, int usuarioAccionId, string? ip);
    Task<string> ImprimirAtencionAsync(int id, int usuarioAccionId, string? ip);
    Task<string> ImprimirExpedienteAsync(int pacienteId, DateTime desde, DateTime hasta, int usuarioAccionId, string? ip);
}

public sealed class ClinicaRepository(IDb db, ISucursalSesion sesion) : IClinicaRepository
{
    // ---------- CLI-01 ----------

    public Task<IReadOnlyList<AntecedenteDto>> ListarAntecedentesAsync(int? pacienteId, int? id = null) =>
        db.QueryAsync<AntecedenteDto>("SELECT * FROM cli.fn_antecedente_listar(@pacienteId, @id)", new { pacienteId, id });

    public async Task<int> CrearAntecedenteAsync(AntecedenteCrearRequest r, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            "SELECT cli.fn_antecedente_crear(@PacienteId, @Tipo, @Descripcion, @Notas, @usuarioAccionId, @ip)",
            new { r.PacienteId, r.Tipo, r.Descripcion, r.Notas, usuarioAccionId, ip });

    public Task EditarAntecedenteAsync(int id, AntecedenteEditarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cli.fn_antecedente_editar(@id, @Tipo, @Descripcion, @Notas, @Vigente, @usuarioAccionId, @ip)",
            new { id, r.Tipo, r.Descripcion, r.Notas, r.Vigente, usuarioAccionId, ip });

    // ---------- CLI-02 ----------

    public Task<IReadOnlyList<SignoVitalFila>> ListarSignosVitalesAsync() =>
        db.QueryAsync<SignoVitalFila>("SELECT codigo, nombre, unidad, minimo, maximo, decimales FROM cli.signo_vital ORDER BY orden");

    public async Task<bool> EsAdministradorAsync(int usuarioId) =>
        await db.QueryFirstOrDefaultAsync<bool>("SELECT seg.fn_usuario_es_administrador(@usuarioId)", new { usuarioId });

    public Task<IReadOnlyList<AtencionFila>> ListarAtencionesAsync(int? pacienteId, int limite, int usuarioId, int? id = null) =>
        db.QueryAsync<AtencionFila>("SELECT * FROM cli.fn_atencion_listar(@pacienteId, @limite, @id, @usuarioId)",
            new { pacienteId, limite, id, usuarioId });

    public async Task<int> CrearAtencionAsync(AtencionCrearRequest r, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT cli.fn_atencion_crear(@sucursalId, @PacienteId, @MedicoId, @CitaId, @Motivo, @signos::jsonb, @Examen,
                                         @Diagnostico, @Tratamiento, @usuarioAccionId, @ip)
            """,
            new
            {
                sucursalId = sesion.Requerida(),
                r.PacienteId, r.MedicoId, r.CitaId, r.Motivo, signos = SignosJson(r.Signos), r.Examen, r.Diagnostico,
                r.Tratamiento, usuarioAccionId, ip
            });

    public Task EditarAtencionAsync(int id, AtencionEditarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            """
            SELECT cli.fn_atencion_editar(@id, @Motivo, @signos::jsonb, @Examen, @Diagnostico, @Tratamiento,
                                          @usuarioAccionId, @ip)
            """,
            new { id, r.Motivo, signos = SignosJson(r.Signos), r.Examen, r.Diagnostico, r.Tratamiento, usuarioAccionId, ip });

    /// <summary>Signos con las claves de cli.signo_vital (columnas de cli.atencion).</summary>
    public static string SignosJson(SignosVitalesDto? s) => JsonSerializer.Serialize(new Dictionary<string, decimal?>
    {
        ["presion_sistolica"] = s?.PresionSistolica,
        ["presion_diastolica"] = s?.PresionDiastolica,
        ["frecuencia_cardiaca"] = s?.FrecuenciaCardiaca,
        ["frecuencia_respiratoria"] = s?.FrecuenciaRespiratoria,
        ["temperatura"] = s?.Temperatura,
        ["peso"] = s?.Peso,
        ["talla"] = s?.Talla,
        ["saturacion_o2"] = s?.SaturacionO2,
        ["glucosa_capilar"] = s?.GlucosaCapilar
    });

    // ---------- CLI-03 ----------

    public Task<IReadOnlyList<RecetaFila>> ListarRecetasAsync(int? pacienteId, int? atencionId, int limite, int? id = null) =>
        db.QueryAsync<RecetaFila>("SELECT * FROM cli.fn_receta_listar(@pacienteId, @atencionId, @limite, @id)",
            new { pacienteId, atencionId, limite, id });

    public async Task<int> CrearRecetaAsync(RecetaCrearRequest r, int usuarioAccionId, string? ip)
    {
        var lineas = JsonSerializer.Serialize(r.Lineas.Select(l => new Dictionary<string, object?>
        {
            ["articulo_id"] = l.ArticuloId,
            ["medicamento"] = l.Medicamento,
            ["presentacion"] = l.Presentacion,
            ["indicaciones"] = l.Indicaciones,
            ["duracion"] = l.Duracion,
            ["cantidad"] = l.Cantidad
        }));
        return await db.QueryFirstOrDefaultAsync<int>("SELECT cli.fn_receta_crear(@AtencionId, @lineas::jsonb, @usuarioAccionId, @ip)",
            new { r.AtencionId, lineas, usuarioAccionId, ip });
    }

    public Task AnularRecetaAsync(int id, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cli.fn_receta_anular(@id, @motivo, @usuarioAccionId, @ip)", new { id, motivo, usuarioAccionId, ip });

    // ---------- CLI-04 ----------

    public Task<IReadOnlyList<AdjuntoFila>> ListarAdjuntosAsync(int? pacienteId, int limite, int? id = null) =>
        db.QueryAsync<AdjuntoFila>("SELECT * FROM cli.fn_adjunto_listar(@pacienteId, @limite, @id)", new { pacienteId, limite, id });

    public async Task<int> CrearAdjuntoAsync(int pacienteId, int? atencionId, string nombreArchivo, string tipoMime, int tamanoBytes,
        string clave, string? descripcion, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT cli.fn_adjunto_crear(@sucursalId, @pacienteId, @atencionId, @nombreArchivo, @tipoMime, @tamanoBytes, @clave,
                                        @descripcion, @usuarioAccionId, @ip)
            """,
            new { sucursalId = sesion.Requerida(), pacienteId, atencionId, nombreArchivo, tipoMime, tamanoBytes, clave, descripcion, usuarioAccionId, ip });

    public Task AnularAdjuntoAsync(int id, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cli.fn_adjunto_anular(@id, @motivo, @usuarioAccionId, @ip)", new { id, motivo, usuarioAccionId, ip });

    public Task<AdjuntoDescarga?> AbrirAdjuntoAsync(int id, string accion, int usuarioAccionId, string? ip) =>
        db.QueryFirstOrDefaultAsync<AdjuntoDescarga>("SELECT * FROM cli.fn_adjunto_abrir(@id, @accion, @usuarioAccionId, @ip)",
            new { id, accion, usuarioAccionId, ip });

    // ---------- CLI-05 ----------

    public Task<IReadOnlyList<HistorialFila>> ListarHistorialAsync(int pacienteId, DateTime desde, DateTime hasta, int limite,
        bool documentos, bool insumos) =>
        db.QueryAsync<HistorialFila>(
            "SELECT * FROM cli.fn_historial_listar(@pacienteId, @desde::date, @hasta::date, @limite, @documentos, @insumos)",
            new { pacienteId, desde, hasta, limite, documentos, insumos });

    public async Task<string> EliminarHistorialAsync(int pacienteId, string motivo, string nombreConfirmacion, int usuarioAccionId,
        string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT cli.fn_historial_eliminar(@pacienteId, @motivo, @nombreConfirmacion, @usuarioAccionId, @ip)::text",
            new { pacienteId, motivo, nombreConfirmacion, usuarioAccionId, ip }))!;

    // ---------- Notas aclaratorias, constancias e incapacidades (Fase 9A) ----------

    public Task<AtencionAccionesFila?> AccionesAtencionAsync(int atencionId, int usuarioId) =>
        db.QueryFirstOrDefaultAsync<AtencionAccionesFila>("SELECT * FROM cli.fn_atencion_acciones(@atencionId, @usuarioId)",
            new { atencionId, usuarioId });

    public Task<IReadOnlyList<NotaAclaratoriaDto>> ListarNotasAsync(int? atencionId, int? id = null) =>
        db.QueryAsync<NotaAclaratoriaDto>("SELECT * FROM cli.fn_nota_listar(@atencionId, @id)", new { atencionId, id });

    public async Task<int> CrearNotaAsync(NotaAclaratoriaCrearRequest r, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>("SELECT cli.fn_nota_crear(@AtencionId, @Texto, @usuarioAccionId, @ip)",
            new { r.AtencionId, r.Texto, usuarioAccionId, ip });

    public Task<IReadOnlyList<ConstanciaFila>> ListarConstanciasAsync(int? pacienteId, int? atencionId, int limite, int usuarioId,
        int? id = null) =>
        db.QueryAsync<ConstanciaFila>("SELECT * FROM cli.fn_constancia_listar(@pacienteId, @atencionId, @limite, @id, @usuarioId)",
            new { pacienteId, atencionId, limite, id, usuarioId });

    public async Task<int> CrearConstanciaAsync(ConstanciaCrearRequest r, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT cli.fn_constancia_crear(@sucursalId, @AtencionId, @Tipo, @Texto, @DiasReposo, @fechaInicio::date,
                                           @usuarioAccionId, @ip)
            """,
            new
            {
                sucursalId = sesion.Requerida(), r.AtencionId, r.Tipo, r.Texto, r.DiasReposo,
                fechaInicio = r.FechaInicio?.ToDateTime(TimeOnly.MinValue), usuarioAccionId, ip
            });

    public Task AnularConstanciaAsync(int id, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cli.fn_constancia_anular(@id, @motivo, @usuarioAccionId, @ip)", new { id, motivo, usuarioAccionId, ip });

    // ---------- Impresiones ----------

    public async Task<string> ImprimirConstanciaAsync(int id, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT cli.fn_constancia_imprimir(@id, @usuarioAccionId, @ip)::text",
            new { id, usuarioAccionId, ip }))!;

    public async Task<string> ImprimirRecetaAsync(int id, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT cli.fn_receta_imprimir(@id, @usuarioAccionId, @ip)::text",
            new { id, usuarioAccionId, ip }))!;

    public async Task<string> ImprimirAtencionAsync(int id, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT cli.fn_atencion_imprimir(@id, @usuarioAccionId, @ip)::text",
            new { id, usuarioAccionId, ip }))!;

    public async Task<string> ImprimirExpedienteAsync(int pacienteId, DateTime desde, DateTime hasta, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT cli.fn_expediente_imprimir(@pacienteId, @desde::date, @hasta::date, @usuarioAccionId, @ip)::text",
            new { pacienteId, desde, hasta, usuarioAccionId, ip }))!;
}
