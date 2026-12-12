using System.Globalization;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// PAC-01 y PAC-02. Las reglas (identificación, posible duplicado, cruces, horario, días, pasado)
// y la bitácora están en la base (pac.fn_*); aquí se arman los listados y se devuelve lo guardado.

// ---------- PAC-01 Pacientes ----------

public interface IPacientesService
{
    /// <summary>activo: true solo activos, false solo inactivos, null todos.</summary>
    Task<ListadoConTope<PacienteDto>> ListarAsync(string? texto, bool? activo, int limite = ListadoConTope<object>.LimitePorDefecto);
    Task<PacienteDto> ObtenerAsync(int id);
    Task<PacienteDto> CrearAsync(PacienteGuardarRequest r, int usuarioAccionId, string? ip);
    Task<PacienteDto> EditarAsync(int id, PacienteGuardarRequest r, int usuarioAccionId, string? ip);
    Task<PacienteDto> CambiarEstadoAsync(int id, PacienteEstadoRequest r, int usuarioAccionId, string? ip);
}

public sealed class PacientesService(IPacientesRepository repositorio) : IPacientesService
{
    public async Task<ListadoConTope<PacienteDto>> ListarAsync(string? texto, bool? activo,
        int limite = ListadoConTope<object>.LimitePorDefecto) =>
        ListadoConTope<PacienteDto>.Crear(await repositorio.ListarPacientesAsync(texto, limite, null, activo), f => f.TotalFilas,
            Mapear, limite);

    public async Task<PacienteDto> ObtenerAsync(int id) =>
        Mapear(Catalogo.Uno(await repositorio.ListarPacientesAsync(null, 1, id), "El paciente no existe."));

    public async Task<PacienteDto> CrearAsync(PacienteGuardarRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearPacienteAsync(r, usuarioAccionId, ip));

    public async Task<PacienteDto> EditarAsync(int id, PacienteGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.EditarPacienteAsync(id, r, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<PacienteDto> CambiarEstadoAsync(int id, PacienteEstadoRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.CambiarEstadoPacienteAsync(id, r.Activo, r.Motivo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    private static PacienteDto Mapear(PacienteFila f) => new()
    {
        PacienteId = f.PacienteId,
        TipoIdentificacion = f.TipoIdentificacion,
        NumeroIdentificacion = f.NumeroIdentificacion,
        Identificacion = f.Identificacion,
        Nombres = f.Nombres,
        Apellidos = f.Apellidos,
        FechaNacimiento = DateOnly.FromDateTime(f.FechaNacimiento),
        Sexo = f.Sexo,
        TipoSangre = f.TipoSangre,
        Telefono = f.Telefono,
        Correo = f.Correo,
        Direccion = f.Direccion,
        ContactoEmergenciaNombre = f.ContactoEmergenciaNombre,
        ContactoEmergenciaTelefono = f.ContactoEmergenciaTelefono,
        Rtn = f.Rtn,
        Activo = f.Activo,
        FechaEstado = f.FechaEstado,
        UsuarioEstado = f.UsuarioEstado,
        MotivoEstado = f.MotivoEstado
    };
}

// ---------- PAC-02 Agenda ----------

public interface IAgendaService
{
    Task<AgendaOpcionesDto> OpcionesAsync(int usuarioId);
    Task<ListadoConTope<CitaDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? medicoId, int? pacienteId, string? estado);
    Task<CitaDto> ObtenerAsync(int id);
    Task<CitaDto> CrearAsync(CitaCrearRequest r, int usuarioAccionId, string? ip);
    Task<CitaDto> ReprogramarAsync(int id, CitaReprogramarRequest r, int usuarioAccionId, string? ip);
    Task<CitaDto> CancelarAsync(int id, CitaCancelarRequest r, int usuarioAccionId, string? ip);
    Task<CitaDto> AtenderAsync(int id, int usuarioAccionId, string? ip);
}

public sealed class AgendaService(IPacientesRepository repositorio, ICatalogosRepository catalogos,
    IConfiguracionRepository configuracion) : IAgendaService
{
    /// <summary>Rango máximo de un listado de citas (la vista más amplia es la semana).</summary>
    public const int MaximoDias = 31;

    private static readonly string[] Estados = ["PROGRAMADA", "ATENDIDA", "CANCELADA"];

    public async Task<AgendaOpcionesDto> OpcionesAsync(int usuarioId)
    {
        var parametros = (await configuracion.ListarParametrosAsync()).ToDictionary(p => p.Codigo, p => p.Valor);
        var medicos = await catalogos.ListarMedicosAsync(null, true, ListadoConTope<object>.LimitePorDefecto);
        return new AgendaOpcionesDto
        {
            Medicos = medicos.Select(m => new MedicoAgendaDto
            {
                MedicoId = m.MedicoId,
                Nombre = m.NombreMostrar,
                Especialidad = m.Especialidad
            }).ToList(),
            HoraInicio = parametros["AGENDA_HORA_INICIO"],
            HoraFin = parametros["AGENDA_HORA_FIN"],
            DuracionMinutos = int.Parse(parametros["CITA_DURACION_MINUTOS"], CultureInfo.InvariantCulture),
            Dias = parametros["AGENDA_DIAS"].Split(',', StringSplitOptions.RemoveEmptyEntries),
            MedicoIdUsuario = await repositorio.MedicoDelUsuarioAsync(usuarioId)
        };
    }

    public async Task<ListadoConTope<CitaDto>> ListarAsync(DateOnly? desdeFiltro, DateOnly? hastaFiltro, int? medicoId,
        int? pacienteId, string? estado)
    {
        if (desdeFiltro is not { } desde || hastaFiltro is not { } hasta)
            throw new ReglaNegocioException("Indique las fechas desde y hasta.", StatusCodes.Status400BadRequest);
        if (hasta < desde)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
        if (hasta.DayNumber - desde.DayNumber + 1 > MaximoDias)
            throw new ReglaNegocioException($"El rango de fechas no puede pasar de {MaximoDias} días.", StatusCodes.Status400BadRequest);
        estado = Catalogo.Vacio(estado)?.ToUpperInvariant();
        if (estado is not null && !Estados.Contains(estado))
            throw new ReglaNegocioException("El estado debe ser PROGRAMADA, ATENDIDA o CANCELADA.", StatusCodes.Status400BadRequest);

        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarCitasAsync(desde.ToDateTime(TimeOnly.MinValue), hasta.ToDateTime(TimeOnly.MinValue),
            medicoId, pacienteId, estado, limite);
        return ListadoConTope<CitaDto>.Crear(filas, f => f.TotalFilas, Mapear, limite);
    }

    public async Task<CitaDto> ObtenerAsync(int id) =>
        Mapear(Catalogo.Uno(await repositorio.ListarCitasAsync(DateTime.MinValue, DateTime.MinValue, null, null, null, 1, id),
            "La cita no existe."));

    public async Task<CitaDto> CrearAsync(CitaCrearRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await repositorio.CrearCitaAsync(r.PacienteId, r.MedicoId, HoraLocal(r.Inicio!.Value),
            r.DuracionMinutos, Catalogo.Vacio(r.Motivo), usuarioAccionId, ip));

    public async Task<CitaDto> ReprogramarAsync(int id, CitaReprogramarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.ReprogramarCitaAsync(id, r.MedicoId, HoraLocal(r.Inicio!.Value), r.DuracionMinutos,
            Catalogo.Vacio(r.Motivo), usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<CitaDto> CancelarAsync(int id, CitaCancelarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.CancelarCitaAsync(id, r.Motivo, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    public async Task<CitaDto> AtenderAsync(int id, int usuarioAccionId, string? ip)
    {
        await repositorio.AtenderCitaAsync(id, usuarioAccionId, ip);
        return await ObtenerAsync(id);
    }

    /// <summary>
    /// La hora de la cita es hora de Honduras sin zona. Si llega con zona (por ejemplo "Z"), se rechaza:
    /// convertirla en silencio movería la cita de hora.
    /// </summary>
    internal static DateTime HoraLocal(DateTime inicio) =>
        inicio.Kind == DateTimeKind.Unspecified
            ? inicio
            : throw new ReglaNegocioException("La hora de la cita va sin zona horaria (hora de Honduras), por ejemplo 2026-12-07T09:00.",
                StatusCodes.Status400BadRequest);

    private static CitaDto Mapear(CitaFila f) => new()
    {
        CitaId = f.CitaId,
        PacienteId = f.PacienteId,
        PacienteNombre = f.PacienteNombre,
        PacienteIdentificacion = f.PacienteIdentificacion,
        PacienteTelefono = f.PacienteTelefono,
        MedicoId = f.MedicoId,
        MedicoNombre = f.MedicoNombre,
        Inicio = f.Inicio,
        Fin = f.Fin,
        DuracionMinutos = (int)(f.Fin - f.Inicio).TotalMinutes,
        Motivo = f.Motivo,
        Estado = f.Estado,
        MotivoCancelacion = f.MotivoCancelacion,
        SucursalId = f.SucursalId,
        Sucursal = f.SucursalNombre
    };
}
