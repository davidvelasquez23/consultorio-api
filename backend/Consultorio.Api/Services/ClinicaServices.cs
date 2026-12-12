using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// CLI-01 a CLI-05 e IMP-01 a IMP-03. Las reglas (médico fijo, mismo día, quién edita, receta que no
// se edita, rangos de signos, adjuntos) y la bitácora están en la base (cli.fn_*); aquí se arman
// los listados, se guarda el archivo de los adjuntos y se devuelve lo guardado.

internal static class Clinica
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static JsonElement Documento(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>presion_sistolica → presionSistolica; saturacion_o2 → saturacionO2.</summary>
    public static string CamelCase(string snake)
    {
        var partes = snake.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return partes[0] + string.Concat(partes.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    }
}

// ---------- CLI-01 Antecedentes ----------

public interface IAntecedentesService
{
    Task<IReadOnlyList<AntecedenteDto>> ListarAsync(int pacienteId);
    Task<AntecedenteDto> CrearAsync(AntecedenteCrearRequest r, int usuarioAccionId, string? ip);
    Task<AntecedenteDto> EditarAsync(int id, AntecedenteEditarRequest r, int usuarioAccionId, string? ip);
}

public sealed class AntecedentesService(IClinicaRepository repositorio) : IAntecedentesService
{
    public Task<IReadOnlyList<AntecedenteDto>> ListarAsync(int pacienteId) => repositorio.ListarAntecedentesAsync(pacienteId);

    private async Task<AntecedenteDto> ObtenerAsync(int id) =>
        Catalogo.Uno(await repositorio.ListarAntecedentesAsync(null, id), "El antecedente no existe.");

    public async Task<AntecedenteDto> CrearAsync(AntecedenteCrearRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearAntecedenteAsync(r, usuarioAccionId, ip));

    public async Task<AntecedenteDto> EditarAsync(int id, AntecedenteEditarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarAntecedenteAsync(id, r, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }
}

// ---------- CLI-02 Atención ----------

public interface IAtencionesService
{
    Task<AtencionOpcionesDto> OpcionesAsync(int usuarioId);
    Task<ListadoConTope<AtencionDto>> ListarAsync(int pacienteId, int usuarioId);
    Task<AtencionDto> ObtenerAsync(int id, int usuarioId);
    Task<AtencionDto> CrearAsync(AtencionCrearRequest r, int usuarioAccionId, string? ip);
    Task<AtencionDto> EditarAsync(int id, AtencionEditarRequest r, int usuarioAccionId, string? ip);
    Task<JsonElement> ImprimirAsync(int id, int usuarioAccionId, string? ip);
}

public sealed class AtencionesService(IClinicaRepository repositorio, IPacientesRepository pacientes,
    ICatalogosRepository catalogos) : IAtencionesService
{
    public async Task<AtencionOpcionesDto> OpcionesAsync(int usuarioId)
    {
        var medicos = await catalogos.ListarMedicosAsync(null, true, ListadoConTope<object>.LimitePorDefecto);
        var signos = await repositorio.ListarSignosVitalesAsync();
        return new AtencionOpcionesDto
        {
            Medicos = medicos.Select(m => new MedicoAgendaDto { MedicoId = m.MedicoId, Nombre = m.NombreMostrar, Especialidad = m.Especialidad })
                .ToList(),
            MedicoIdUsuario = await pacientes.MedicoDelUsuarioAsync(usuarioId),
            EsAdministrador = await repositorio.EsAdministradorAsync(usuarioId),
            Signos = signos.Select(s => new SignoVitalRangoDto
            {
                Codigo = Clinica.CamelCase(s.Codigo),
                Nombre = s.Nombre,
                Unidad = s.Unidad,
                Minimo = s.Minimo,
                Maximo = s.Maximo,
                Decimales = s.Decimales
            }).ToList()
        };
    }

    public async Task<ListadoConTope<AtencionDto>> ListarAsync(int pacienteId, int usuarioId)
    {
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        return ListadoConTope<AtencionDto>.Crear(await repositorio.ListarAtencionesAsync(pacienteId, limite, usuarioId),
            f => f.TotalFilas, Mapear, limite);
    }

    public async Task<AtencionDto> ObtenerAsync(int id, int usuarioId) =>
        Mapear(Catalogo.Uno(await repositorio.ListarAtencionesAsync(null, 1, usuarioId, id), "La atención no existe."));

    public async Task<AtencionDto> CrearAsync(AtencionCrearRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearAtencionAsync(r, usuarioAccionId, ip), usuarioAccionId);

    public async Task<AtencionDto> EditarAsync(int id, AtencionEditarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarAtencionAsync(id, r, usuarioAccionId, ip);
        return await ObtenerAsync(id, usuarioAccionId);
    }

    public async Task<JsonElement> ImprimirAsync(int id, int usuarioAccionId, string? ip) =>
        Clinica.Documento(await repositorio.ImprimirAtencionAsync(id, usuarioAccionId, ip));

    private static AtencionDto Mapear(AtencionFila f) => new()
    {
        AtencionId = f.AtencionId,
        PacienteId = f.PacienteId,
        PacienteNombre = f.PacienteNombre,
        MedicoId = f.MedicoId,
        MedicoNombre = f.MedicoNombre,
        CitaId = f.CitaId,
        Fecha = f.Fecha,
        Motivo = f.Motivo,
        Signos = new SignosVitalesDto
        {
            PresionSistolica = f.PresionSistolica,
            PresionDiastolica = f.PresionDiastolica,
            FrecuenciaCardiaca = f.FrecuenciaCardiaca,
            FrecuenciaRespiratoria = f.FrecuenciaRespiratoria,
            Temperatura = f.Temperatura,
            Peso = f.Peso,
            Talla = f.Talla,
            SaturacionO2 = f.SaturacionO2,
            GlucosaCapilar = f.GlucosaCapilar,
            Imc = f.Imc
        },
        Examen = f.Examen,
        Diagnostico = f.Diagnostico,
        Tratamiento = f.Tratamiento,
        PuedeEditar = f.PuedeEditar
    };
}

// ---------- CLI-02 Notas aclaratorias, constancias e incapacidades (Fase 9A) ----------

public interface INotasConstanciasService
{
    Task<AtencionAccionesDto> AccionesAsync(int atencionId, int usuarioId);
    Task<IReadOnlyList<NotaAclaratoriaDto>> ListarNotasAsync(int atencionId);
    Task<NotaAclaratoriaDto> CrearNotaAsync(NotaAclaratoriaCrearRequest r, int usuarioAccionId, string? ip);
    Task<ListadoConTope<ConstanciaDto>> ListarConstanciasAsync(int? pacienteId, int? atencionId, int usuarioId);
    Task<ConstanciaDto> ObtenerConstanciaAsync(int id, int usuarioId);
    Task<ConstanciaDto> CrearConstanciaAsync(ConstanciaCrearRequest r, int usuarioAccionId, string? ip);
    Task<ConstanciaDto> AnularConstanciaAsync(int id, string motivo, int usuarioAccionId, string? ip);
    Task<JsonElement> ImprimirConstanciaAsync(int id, int usuarioAccionId, string? ip);
}

/// <summary>
/// Quién puede crear o anular, los plazos y la bitácora están en la base (cli.fn_nota_*, cli.fn_constancia_*);
/// aquí se arman los listados y se devuelve lo guardado.
/// </summary>
public sealed class NotasConstanciasService(IClinicaRepository repositorio) : INotasConstanciasService
{
    public async Task<AtencionAccionesDto> AccionesAsync(int atencionId, int usuarioId)
    {
        var f = await repositorio.AccionesAtencionAsync(atencionId, usuarioId)
            ?? throw new ReglaNegocioException("La atención no existe.", StatusCodes.Status404NotFound);
        return new AtencionAccionesDto
        {
            AtencionId = f.AtencionId,
            PuedeNota = f.PuedeNota,
            PuedeConstancia = f.PuedeConstancia,
            PuedeIncapacidad = f.PuedeIncapacidad,
            InicioMinimo = DateOnly.FromDateTime(f.InicioMinimo),
            InicioMaximo = DateOnly.FromDateTime(f.InicioMaximo)
        };
    }

    public Task<IReadOnlyList<NotaAclaratoriaDto>> ListarNotasAsync(int atencionId) => repositorio.ListarNotasAsync(atencionId);

    public async Task<NotaAclaratoriaDto> CrearNotaAsync(NotaAclaratoriaCrearRequest r, int usuarioAccionId, string? ip)
    {
        var id = await repositorio.CrearNotaAsync(r, usuarioAccionId, ip);
        return Catalogo.Uno(await repositorio.ListarNotasAsync(null, id), "La nota no existe.");
    }

    public async Task<ListadoConTope<ConstanciaDto>> ListarConstanciasAsync(int? pacienteId, int? atencionId, int usuarioId)
    {
        if (pacienteId is null && atencionId is null)
            throw new ReglaNegocioException("Indique el paciente o la atención.", StatusCodes.Status400BadRequest);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        return ListadoConTope<ConstanciaDto>.Crear(
            await repositorio.ListarConstanciasAsync(pacienteId, atencionId, limite, usuarioId), f => f.TotalFilas, Mapear, limite);
    }

    public async Task<ConstanciaDto> ObtenerConstanciaAsync(int id, int usuarioId) =>
        Mapear(Catalogo.Uno(await repositorio.ListarConstanciasAsync(null, null, 1, usuarioId, id), "La constancia no existe."));

    public async Task<ConstanciaDto> CrearConstanciaAsync(ConstanciaCrearRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerConstanciaAsync(await repositorio.CrearConstanciaAsync(r, usuarioAccionId, ip), usuarioAccionId);

    public async Task<ConstanciaDto> AnularConstanciaAsync(int id, string motivo, int usuarioAccionId, string? ip)
    {
        await repositorio.AnularConstanciaAsync(id, motivo, usuarioAccionId, ip);
        return await ObtenerConstanciaAsync(id, usuarioAccionId);
    }

    public async Task<JsonElement> ImprimirConstanciaAsync(int id, int usuarioAccionId, string? ip) =>
        Clinica.Documento(await repositorio.ImprimirConstanciaAsync(id, usuarioAccionId, ip));

    private static ConstanciaDto Mapear(ConstanciaFila f) => new()
    {
        ConstanciaId = f.ConstanciaId,
        Numero = f.Numero,
        Tipo = f.Tipo,
        AtencionId = f.AtencionId,
        AtencionFecha = f.AtencionFecha,
        PacienteId = f.PacienteId,
        MedicoId = f.MedicoId,
        MedicoNombre = f.MedicoNombre,
        Fecha = f.Fecha,
        Texto = f.Texto,
        DiasReposo = f.DiasReposo,
        FechaInicio = f.FechaInicio is { } i ? DateOnly.FromDateTime(i) : null,
        FechaFin = f.FechaFin is { } fin ? DateOnly.FromDateTime(fin) : null,
        Estado = f.Estado,
        MotivoAnulacion = f.MotivoAnulacion,
        FechaAnulacion = f.FechaAnulacion,
        PuedeAnular = f.PuedeAnular
    };
}

// ---------- CLI-03 Recetas ----------

public interface IRecetasService
{
    Task<ListadoConTope<RecetaDto>> ListarAsync(int? pacienteId, int? atencionId);
    Task<RecetaDto> ObtenerAsync(int id);
    Task<RecetaDto> CrearAsync(RecetaCrearRequest r, int usuarioAccionId, string? ip);
    Task<RecetaDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip);
    Task<JsonElement> ImprimirAsync(int id, int usuarioAccionId, string? ip);
    Task<ListadoConTope<ArticuloRecetaDto>> BuscarArticulosAsync(string? texto);
}

public sealed class RecetasService(IClinicaRepository repositorio, ICatalogosRepository catalogos) : IRecetasService
{
    /// <summary>Tope de la búsqueda de artículos al recetar.</summary>
    public const int LimiteArticulos = 20;

    public async Task<ListadoConTope<RecetaDto>> ListarAsync(int? pacienteId, int? atencionId)
    {
        if (pacienteId is null && atencionId is null)
            throw new ReglaNegocioException("Indique el paciente o la atención.", StatusCodes.Status400BadRequest);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        return ListadoConTope<RecetaDto>.Crear(await repositorio.ListarRecetasAsync(pacienteId, atencionId, limite),
            f => f.TotalFilas, Mapear, limite);
    }

    public async Task<RecetaDto> ObtenerAsync(int id) =>
        Mapear(Catalogo.Uno(await repositorio.ListarRecetasAsync(null, null, 1, id), "La receta no existe."));

    public async Task<RecetaDto> CrearAsync(RecetaCrearRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearRecetaAsync(r, usuarioAccionId, ip));

    public async Task<RecetaDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip)
    {
        await repositorio.AnularRecetaAsync(id, motivo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<JsonElement> ImprimirAsync(int id, int usuarioAccionId, string? ip) =>
        Clinica.Documento(await repositorio.ImprimirRecetaAsync(id, usuarioAccionId, ip));

    public async Task<ListadoConTope<ArticuloRecetaDto>> BuscarArticulosAsync(string? texto)
    {
        var filas = await catalogos.ListarArticulosAsync(Catalogo.Vacio(texto), null, true, LimiteArticulos);
        return ListadoConTope<ArticuloRecetaDto>.Crear(filas, f => f.TotalFilas,
            f => new ArticuloRecetaDto { ArticuloId = f.ArticuloId, Nombre = f.Nombre, Presentacion = f.Presentacion }, LimiteArticulos);
    }

    private static RecetaDto Mapear(RecetaFila f) => new()
    {
        RecetaId = f.RecetaId,
        Numero = f.Numero,
        AtencionId = f.AtencionId,
        PacienteId = f.PacienteId,
        MedicoId = f.MedicoId,
        MedicoNombre = f.MedicoNombre,
        Fecha = f.Fecha,
        Estado = f.Estado,
        MotivoAnulacion = f.MotivoAnulacion,
        FechaAnulacion = f.FechaAnulacion,
        Lineas = JsonSerializer.Deserialize<List<RecetaLineaDto>>(f.Lineas, Clinica.Json) ?? []
    };
}

// ---------- CLI-04 Adjuntos ----------

/// <summary>Archivo para descargar.</summary>
public sealed record ArchivoAdjunto(Stream Contenido, string NombreArchivo, string TipoMime);

public interface IAdjuntosService
{
    Task<ListadoConTope<AdjuntoDto>> ListarAsync(int pacienteId);
    Task<AdjuntoDto> SubirAsync(int pacienteId, int? atencionId, string? descripcion, string? nombreArchivo, byte[] contenido,
        int usuarioAccionId, string? ip);
    Task<AdjuntoDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip);
    /// <summary>verEnNavegador: queda en la bitácora como VER; si no, como DESCARGAR.</summary>
    Task<ArchivoAdjunto> AbrirAsync(int id, bool verEnNavegador, int usuarioAccionId, string? ip);
}

public sealed class AdjuntosService(IClinicaRepository repositorio, IAlmacenArchivos almacen, RelojHonduras reloj,
    ILogger<AdjuntosService> logger) : IAdjuntosService
{
    public async Task<ListadoConTope<AdjuntoDto>> ListarAsync(int pacienteId)
    {
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        return ListadoConTope<AdjuntoDto>.Crear(await repositorio.ListarAdjuntosAsync(pacienteId, limite), f => f.TotalFilas,
            Mapear, limite);
    }

    private async Task<AdjuntoDto> ObtenerAsync(int id) =>
        Mapear(Catalogo.Uno(await repositorio.ListarAdjuntosAsync(null, 1, id), "El adjunto no existe."));

    /// <summary>
    /// Guarda el archivo y luego registra sus metadatos. Si el registro falla (paciente inexistente,
    /// atención de otro paciente…), el archivo recién guardado se descarta.
    /// </summary>
    public async Task<AdjuntoDto> SubirAsync(int pacienteId, int? atencionId, string? descripcion, string? nombreArchivo,
        byte[] contenido, int usuarioAccionId, string? ip)
    {
        var tipo = ArchivosClinicos.Validar(contenido);
        var descripcionLimpia = Catalogo.Vacio(descripcion);
        if (descripcionLimpia?.Length > 300)
            throw new ReglaNegocioException("La descripción no puede tener más de 300 caracteres.");

        var clave = ClaveAlmacen.Nueva(reloj.Hoy(), ArchivosClinicos.Extension(tipo));
        await almacen.GuardarAsync(clave, contenido);
        int id;
        try
        {
            id = await repositorio.CrearAdjuntoAsync(pacienteId, atencionId, ArchivosClinicos.NombreLimpio(nombreArchivo), tipo,
                contenido.Length, clave, descripcionLimpia, usuarioAccionId, ip);
        }
        catch
        {
            try { await almacen.DescartarAsync(clave); }
            catch (Exception e) { logger.LogWarning(e, "No se pudo descartar un adjunto cuyo registro falló."); }
            throw;
        }
        return await ObtenerAsync(id);
    }

    public async Task<AdjuntoDto> AnularAsync(int id, string motivo, int usuarioAccionId, string? ip)
    {
        await repositorio.AnularAdjuntoAsync(id, motivo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<ArchivoAdjunto> AbrirAsync(int id, bool verEnNavegador, int usuarioAccionId, string? ip)
    {
        var d = await repositorio.AbrirAdjuntoAsync(id, verEnNavegador ? "VER" : "DESCARGAR", usuarioAccionId, ip)
            ?? throw new ReglaNegocioException("El adjunto no existe.", StatusCodes.Status404NotFound);
        var contenido = await almacen.AbrirAsync(d.Clave);
        if (contenido is null)
        {
            logger.LogError("Falta en el almacén el archivo del adjunto {AdjuntoId}.", id);
            throw new ReglaNegocioException("El archivo no está disponible en el almacén. Avise al administrador.",
                StatusCodes.Status404NotFound);
        }
        return new ArchivoAdjunto(contenido, d.NombreArchivo, d.TipoMime);
    }

    private static AdjuntoDto Mapear(AdjuntoFila f) => new()
    {
        AdjuntoId = f.AdjuntoId,
        PacienteId = f.PacienteId,
        AtencionId = f.AtencionId,
        AtencionFecha = f.AtencionFecha,
        NombreArchivo = f.NombreArchivo,
        TipoMime = f.TipoMime,
        TamanoBytes = f.TamanoBytes,
        Descripcion = f.Descripcion,
        Estado = f.Estado,
        MotivoAnulacion = f.MotivoAnulacion,
        FechaAnulacion = f.FechaAnulacion,
        FechaCreacion = f.FechaCreacion
    };
}

// ---------- CLI-05 Historial e IMP-03 ----------

public interface IHistorialService
{
    /// <summary>Línea de tiempo; las facturas y los recibos (con montos) solo si el rol tiene FAC-03 · VER.</summary>
    Task<HistorialDto> ListarAsync(int pacienteId, DateOnly? desde, DateOnly? hasta, int rolId);
    Task<JsonElement> ImprimirExpedienteAsync(int pacienteId, DateOnly? desde, DateOnly? hasta, int usuarioAccionId, string? ip);
    Task<HistorialEliminadoDto> EliminarAsync(HistorialEliminarRequest r, int usuarioAccionId, string? ip);
}

public sealed class HistorialService(IClinicaRepository repositorio, RelojHonduras reloj, IAlmacenArchivos almacen, IPermisoService permisos,
    ILogger<HistorialService> logger) : IHistorialService
{
    private sealed record Eliminado(int Antecedentes, int Atenciones, int Recetas, int LineasReceta, int Notas, int Constancias,
        int Adjuntos, string[] Claves);

    /// <summary>
    /// CLI-05 · ELIMINAR (excepción a "nada se borra"). La base borra todo en una transacción y la
    /// confirma; después se quitan los archivos del almacén. Si alguno no se puede quitar, se cuenta y
    /// queda en el log solo su clave (sin datos clínicos).
    /// </summary>
    public async Task<HistorialEliminadoDto> EliminarAsync(HistorialEliminarRequest r, int usuarioAccionId, string? ip)
    {
        var e = JsonSerializer.Deserialize<Eliminado>(
            await repositorio.EliminarHistorialAsync(r.PacienteId, r.Motivo, r.NombreConfirmacion, usuarioAccionId, ip), Clinica.Json)!;
        var noBorrados = 0;
        foreach (var clave in e.Claves)
        {
            try { await almacen.DescartarAsync(clave); }
            catch (Exception ex)
            {
                noBorrados++;
                logger.LogError(ex, "No se pudo borrar del almacén el archivo {Clave} de un historial eliminado.", clave);
            }
        }
        return new HistorialEliminadoDto
        {
            Antecedentes = e.Antecedentes,
            Atenciones = e.Atenciones,
            Recetas = e.Recetas,
            LineasReceta = e.LineasReceta,
            Notas = e.Notas,
            Constancias = e.Constancias,
            Adjuntos = e.Adjuntos,
            ArchivosNoBorrados = noBorrados
        };
    }

    public async Task<HistorialDto> ListarAsync(int pacienteId, DateOnly? desdeFiltro, DateOnly? hastaFiltro, int rolId)
    {
        var (desde, hasta) = Rango(desdeFiltro, hastaFiltro);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarHistorialAsync(pacienteId, desde.ToDateTime(TimeOnly.MinValue),
            hasta.ToDateTime(TimeOnly.MinValue), limite, await permisos.TieneAsync(rolId, "FAC-03", Acciones.Ver),
            await permisos.TieneAsync(rolId, "EGR-02", Acciones.Ver));
        return new HistorialDto
        {
            Desde = desde,
            Hasta = hasta,
            Eventos = ListadoConTope<HistorialItemDto>.Crear(filas, f => f.TotalFilas, f => new HistorialItemDto
            {
                Fecha = f.Fecha,
                Tipo = f.Tipo,
                ReferenciaId = f.ReferenciaId,
                Titulo = f.Titulo,
                Detalle = f.Detalle,
                MedicoNombre = f.MedicoNombre,
                Estado = f.Estado,
                Monto = f.Monto,
                Sucursal = f.Sucursal
            }, limite)
        };
    }

    public async Task<JsonElement> ImprimirExpedienteAsync(int pacienteId, DateOnly? desdeFiltro, DateOnly? hastaFiltro,
        int usuarioAccionId, string? ip)
    {
        var (desde, hasta) = Rango(desdeFiltro, hastaFiltro);
        return Clinica.Documento(await repositorio.ImprimirExpedienteAsync(pacienteId, desde.ToDateTime(TimeOnly.MinValue),
            hasta.ToDateTime(TimeOnly.MinValue), usuarioAccionId, ip));
    }

    /// <summary>Sin rango máximo; por defecto el último año (F4B-8).</summary>
    private (DateOnly Desde, DateOnly Hasta) Rango(DateOnly? desde, DateOnly? hasta)
    {
        var h = hasta ?? reloj.Hoy();
        var d = desde ?? h.AddYears(-1);
        if (h < d)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
        return (d, h);
    }
}
