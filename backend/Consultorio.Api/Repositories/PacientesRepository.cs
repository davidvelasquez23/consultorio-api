using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

/// <summary>PAC-01 y PAC-02: todo pasa por las funciones pac.fn_* (reglas, cruces y bitácora en la base).</summary>
public interface IPacientesRepository
{
    /// <summary>activo: true solo activos, false solo inactivos, null todos.</summary>
    Task<IReadOnlyList<PacienteFila>> ListarPacientesAsync(string? texto, int limite, int? id = null, bool? activo = null);
    Task CambiarEstadoPacienteAsync(int id, bool activo, string motivo, int usuarioAccionId, string? ip);
    Task<int> CrearPacienteAsync(PacienteGuardarRequest r, int usuarioAccionId, string? ip);
    Task EditarPacienteAsync(int id, PacienteGuardarRequest r, int usuarioAccionId, string? ip);

    Task<IReadOnlyList<CitaFila>> ListarCitasAsync(DateTime desde, DateTime hasta, int? medicoId, int? pacienteId,
        string? estado, int limite, int? id = null);
    Task<int> CrearCitaAsync(int pacienteId, int medicoId, DateTime inicio, int duracionMinutos, string? motivo,
        int usuarioAccionId, string? ip);
    Task ReprogramarCitaAsync(int id, int medicoId, DateTime inicio, int duracionMinutos, string? motivo,
        int usuarioAccionId, string? ip);
    Task CancelarCitaAsync(int id, string motivo, int usuarioAccionId, string? ip);
    Task AtenderCitaAsync(int id, int usuarioAccionId, string? ip);

    /// <summary>Médico ligado al usuario (SEG-02), si hay.</summary>
    Task<int?> MedicoDelUsuarioAsync(int usuarioId);
}

public sealed class PacientesRepository(IDb db, ISucursalSesion sesion) : IPacientesRepository
{
    private const string ArgumentosPaciente =
        """
        @TipoIdentificacion, @NumeroIdentificacion, @Nombres, @Apellidos, @fechaNacimiento::date, @Sexo, @TipoSangre,
        @Telefono, @Correo, @Direccion, @ContactoEmergenciaNombre, @ContactoEmergenciaTelefono, @Rtn,
        @ConfirmarDuplicado, @usuarioAccionId, @ip
        """;

    private static object ParametrosPaciente(PacienteGuardarRequest r, int usuarioAccionId, string? ip, int? id = null) => new
    {
        id,
        r.TipoIdentificacion,
        r.NumeroIdentificacion,
        r.Nombres,
        r.Apellidos,
        fechaNacimiento = r.FechaNacimiento!.Value.ToDateTime(TimeOnly.MinValue),
        r.Sexo,
        r.TipoSangre,
        r.Telefono,
        r.Correo,
        r.Direccion,
        r.ContactoEmergenciaNombre,
        r.ContactoEmergenciaTelefono,
        r.Rtn,
        r.ConfirmarDuplicado,
        usuarioAccionId,
        ip
    };

    public Task<IReadOnlyList<PacienteFila>> ListarPacientesAsync(string? texto, int limite, int? id = null, bool? activo = null) =>
        db.QueryAsync<PacienteFila>("SELECT * FROM pac.fn_paciente_buscar(@texto, @limite, @id, @activo)",
            new { texto, limite, id, activo });

    public Task CambiarEstadoPacienteAsync(int id, bool activo, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT pac.fn_paciente_cambiar_estado(@id, @activo, @motivo, @usuarioAccionId, @ip)",
            new { id, activo, motivo, usuarioAccionId, ip });

    public async Task<int> CrearPacienteAsync(PacienteGuardarRequest r, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>($"SELECT pac.fn_paciente_crear({ArgumentosPaciente})",
            ParametrosPaciente(r, usuarioAccionId, ip));

    public Task EditarPacienteAsync(int id, PacienteGuardarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync($"SELECT pac.fn_paciente_editar(@id, {ArgumentosPaciente})", ParametrosPaciente(r, usuarioAccionId, ip, id));

    /// <summary>La agenda de la sucursal de la sesión (con <paramref name="id"/>, la cita sin filtrar por sucursal).</summary>
    public Task<IReadOnlyList<CitaFila>> ListarCitasAsync(DateTime desde, DateTime hasta, int? medicoId, int? pacienteId,
        string? estado, int limite, int? id = null) =>
        db.QueryAsync<CitaFila>(
            """
            SELECT * FROM pac.fn_cita_listar(@sucursalId, @desde::date, @hasta::date, @medicoId, @pacienteId, @estado,
                                             @limite, @id)
            """,
            new { sucursalId = sesion.Requerida(), desde, hasta, medicoId, pacienteId, estado, limite, id });

    /// <summary>En la sucursal de la sesión.</summary>
    public async Task<int> CrearCitaAsync(int pacienteId, int medicoId, DateTime inicio, int duracionMinutos, string? motivo,
        int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT pac.fn_cita_crear(@sucursalId, @pacienteId, @medicoId, @inicio::timestamp, @duracionMinutos, @motivo,
                                     @usuarioAccionId, @ip)
            """,
            new { sucursalId = sesion.Requerida(), pacienteId, medicoId, inicio, duracionMinutos, motivo, usuarioAccionId, ip });

    public Task ReprogramarCitaAsync(int id, int medicoId, DateTime inicio, int duracionMinutos, string? motivo,
        int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            "SELECT pac.fn_cita_reprogramar(@id, @medicoId, @inicio::timestamp, @duracionMinutos, @motivo, @usuarioAccionId, @ip)",
            new { id, medicoId, inicio, duracionMinutos, motivo, usuarioAccionId, ip });

    public Task CancelarCitaAsync(int id, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT pac.fn_cita_cancelar(@id, @motivo, @usuarioAccionId, @ip)", new { id, motivo, usuarioAccionId, ip });

    public Task AtenderCitaAsync(int id, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT pac.fn_cita_atender(@id, @usuarioAccionId, @ip)", new { id, usuarioAccionId, ip });

    public Task<int?> MedicoDelUsuarioAsync(int usuarioId) =>
        db.QueryFirstOrDefaultAsync<int?>("SELECT medico_id FROM seg.usuario WHERE usuario_id = @usuarioId", new { usuarioId });
}
