using System.Globalization;
using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// ============================================================================
// SEG-02 Usuarios
// ============================================================================
public interface IUsuariosService
{
    Task<ListadoConTope<UsuarioDto>> ListarAsync(string? texto, int? rolId, bool? activo);
    Task<UsuarioDto> ObtenerAsync(int usuarioId);
    Task<IReadOnlyList<OpcionDto>> RolesAsignablesAsync();
    Task<IReadOnlyList<MedicoLigableDto>> MedicosLigablesAsync();
    Task<ContrasenaTemporalDto> CrearAsync(UsuarioCrearRequest r, int usuarioAccionId, string? ip);
    Task<UsuarioDto> EditarAsync(int usuarioId, UsuarioEditarRequest r, int usuarioAccionId, string? ip);
    Task<UsuarioDto> CambiarEstadoAsync(int usuarioId, bool activo, int usuarioAccionId, string? ip);
    Task<ContrasenaTemporalDto> ResetearContrasenaAsync(int usuarioId, int usuarioAccionId, string? ip);
}

/// <summary>
/// Las reglas (último administrador, autodesactivación, rol inactivo) las hace cumplir la base.
/// Toda contraseña que asigna el administrador es temporal, generada por el sistema y mostrada
/// una sola vez (F2-3): al crear y al resetear.
/// </summary>
public sealed class UsuariosService(IUsuarioRepository usuarios, IRolRepository roles, IContrasenaHasher hasher,
    ICatalogosRepository catalogos) : IUsuariosService
{
    public async Task<ListadoConTope<UsuarioDto>> ListarAsync(string? texto, int? rolId, bool? activo)
    {
        const int limite = ListadoConTope<UsuarioDto>.LimitePorDefecto;
        var filas = await usuarios.ListarAsync(texto, rolId, activo, limite);
        var medicos = await MedicosPorUsuarioAsync();
        var sucursales = await usuarios.SucursalesAsignadasAsync(filas.Select(f => f.UsuarioId).ToList());
        return ListadoConTope<UsuarioDto>.Crear(filas, f => f.TotalFilas, f => Mapear(f, medicos, sucursales), limite);
    }

    public async Task<UsuarioDto> ObtenerAsync(int usuarioId)
    {
        var f = await usuarios.ObtenerAsync(usuarioId)
                ?? throw new ReglaNegocioException("El usuario no existe.", StatusCodes.Status404NotFound);
        return Mapear(f, await MedicosPorUsuarioAsync(), await usuarios.SucursalesAsignadasAsync([usuarioId]));
    }

    /// <summary>Médicos activos para ligar (sin exigir MNT-01), con el usuario al que ya están ligados.</summary>
    public async Task<IReadOnlyList<MedicoLigableDto>> MedicosLigablesAsync() =>
        (await catalogos.ListarMedicosAsync(null, true, int.MaxValue))
        .Select(m => new MedicoLigableDto
        {
            MedicoId = m.MedicoId,
            Nombre = m.NombreMostrar,
            UsuarioId = m.UsuarioId,
            NombreUsuario = m.NombreUsuario
        }).ToList();

    private async Task<Dictionary<int, UsuarioMedicoFila>> MedicosPorUsuarioAsync() =>
        (await catalogos.ListarUsuariosMedicoAsync()).ToDictionary(m => m.UsuarioId);

    public async Task<IReadOnlyList<OpcionDto>> RolesAsignablesAsync() =>
        (await roles.ListarAsync()).Where(r => r.Activo)
        .Select(r => new OpcionDto { Id = r.RolId, Nombre = r.Nombre }).ToList();

    public async Task<ContrasenaTemporalDto> CrearAsync(UsuarioCrearRequest r, int usuarioAccionId, string? ip)
    {
        var temporal = GeneradorContrasena.Generar();
        var id = await usuarios.CrearAsync(r.NombreUsuario.Trim(), r.NombreCompleto.Trim(), r.Correo, r.RolId, r.MedicoId,
            r.SucursalIds, hasher.Hash(temporal), usuarioAccionId, ip);
        return new ContrasenaTemporalDto { UsuarioId = id, NombreUsuario = r.NombreUsuario.Trim(), ContrasenaTemporal = temporal };
    }

    public async Task<UsuarioDto> EditarAsync(int usuarioId, UsuarioEditarRequest r, int usuarioAccionId, string? ip)
    {
        await usuarios.EditarAsync(usuarioId, r.NombreCompleto.Trim(), r.Correo, r.RolId, r.MedicoId, r.SucursalIds,
            usuarioAccionId, ip);
        return await ObtenerAsync(usuarioId);
    }

    public async Task<UsuarioDto> CambiarEstadoAsync(int usuarioId, bool activo, int usuarioAccionId, string? ip)
    {
        await usuarios.CambiarEstadoAsync(usuarioId, activo, usuarioAccionId, ip);
        return await ObtenerAsync(usuarioId);
    }

    public async Task<ContrasenaTemporalDto> ResetearContrasenaAsync(int usuarioId, int usuarioAccionId, string? ip)
    {
        var temporal = GeneradorContrasena.Generar();
        await usuarios.ResetearContrasenaAsync(usuarioId, hasher.Hash(temporal), usuarioAccionId, ip);
        var u = await ObtenerAsync(usuarioId);
        return new ContrasenaTemporalDto { UsuarioId = usuarioId, NombreUsuario = u.NombreUsuario, ContrasenaTemporal = temporal };
    }

    private static UsuarioDto Mapear(UsuarioFila f, Dictionary<int, UsuarioMedicoFila> medicos,
        IReadOnlyDictionary<int, int[]> sucursales) => new()
    {
        SucursalIds = sucursales.TryGetValue(f.UsuarioId, out var s) ? s : [],
        MedicoId = medicos.TryGetValue(f.UsuarioId, out var m) ? m.MedicoId : null,
        Medico = m?.MedicoNombre,
        UsuarioId = f.UsuarioId,
        NombreUsuario = f.NombreUsuario,
        NombreCompleto = f.NombreCompleto,
        Correo = f.Correo,
        RolId = f.RolId,
        Rol = f.RolNombre,
        Activo = f.Activo,
        DebeCambiarContrasena = f.DebeCambiarContrasena,
        Bloqueado = f.Bloqueado,
        FechaUltimoAcceso = f.FechaUltimoAcceso
    };
}

// ============================================================================
// SEG-03 Roles
// ============================================================================
public interface IRolesService
{
    /// <summary>activo: true solo activos, false solo inactivos, null todos (Fase 9D). Los roles son pocos: sin tope.</summary>
    Task<IReadOnlyList<RolDto>> ListarAsync(bool? activo = null);
    Task<RolDto> CrearAsync(RolGuardarRequest r, int usuarioAccionId, string? ip);
    Task<RolDto> EditarAsync(int rolId, RolGuardarRequest r, int usuarioAccionId, string? ip);
    Task<RolDto> CambiarEstadoAsync(int rolId, bool activo, int usuarioAccionId, string? ip);
}

public sealed class RolesService(IRolRepository roles, IPermisoService permisos) : IRolesService
{
    public async Task<IReadOnlyList<RolDto>> ListarAsync(bool? activo = null) =>
        (await roles.ListarAsync()).Where(r => activo is null || r.Activo == activo).Select(Mapear).ToList();

    public async Task<RolDto> CrearAsync(RolGuardarRequest r, int usuarioAccionId, string? ip) =>
        await ObtenerAsync(await roles.CrearAsync(r.Nombre.Trim(), r.Descripcion, usuarioAccionId, ip));

    public async Task<RolDto> EditarAsync(int rolId, RolGuardarRequest r, int usuarioAccionId, string? ip)
    {
        await roles.EditarAsync(rolId, r.Nombre.Trim(), r.Descripcion, usuarioAccionId, ip);
        return await ObtenerAsync(rolId);
    }

    public async Task<RolDto> CambiarEstadoAsync(int rolId, bool activo, int usuarioAccionId, string? ip)
    {
        await roles.CambiarEstadoAsync(rolId, activo, usuarioAccionId, ip);
        permisos.Invalidar(rolId); // un rol inactivo no tiene permisos
        return await ObtenerAsync(rolId);
    }

    private async Task<RolDto> ObtenerAsync(int rolId) =>
        (await ListarAsync()).FirstOrDefault(x => x.RolId == rolId)
        ?? throw new ReglaNegocioException("El rol no existe.", StatusCodes.Status404NotFound);

    internal static RolDto Mapear(RolFila f) => new()
    {
        RolId = f.RolId,
        Nombre = f.Nombre,
        Descripcion = f.Descripcion,
        EsSistema = f.EsSistema,
        Activo = f.Activo,
        UsuariosActivos = f.UsuariosActivos,
        UsuariosTotal = f.UsuariosTotal
    };
}

// ============================================================================
// SEG-04 Permisos y menú
// ============================================================================
public interface IPermisosService
{
    Task<MatrizPermisosDto> ObtenerMatrizAsync();
    Task<PermisosRolDto> ObtenerDelRolAsync(int rolId);
    Task<PermisosRolDto> GuardarAsync(int rolId, GuardarPermisosRequest r, int usuarioAccionId, string? ip);
    Task<IReadOnlyList<MenuModuloDto>> MenuAsync(int rolId);
}

public sealed class PermisosService(IPermisoRepository repositorio, IRolRepository roles, IPermisoService permisos)
    : IPermisosService
{
    public async Task<MatrizPermisosDto> ObtenerMatrizAsync() => new()
    {
        Roles = (await roles.ListarAsync()).Select(RolesService.Mapear).ToList(),
        Pantallas = (await repositorio.ListarPantallasAsync()).Select(p => new PantallaDto
        {
            ModuloCodigo = p.ModuloCodigo,
            ModuloNombre = p.ModuloNombre,
            Codigo = p.PantallaCodigo,
            Nombre = p.PantallaNombre,
            Habilitada = p.Habilitada,
            Acciones = p.Acciones
        }).ToList()
    };

    public async Task<PermisosRolDto> ObtenerDelRolAsync(int rolId)
    {
        var rol = (await roles.ListarAsync()).FirstOrDefault(r => r.RolId == rolId)
                  ?? throw new ReglaNegocioException("El rol no existe.", StatusCodes.Status404NotFound);
        var lista = await repositorio.ObtenerAsignadosAsync(rolId);
        return new PermisosRolDto
        {
            RolId = rolId,
            EsSistema = rol.EsSistema,
            Permisos = lista.Select(p => new PermisoDto { Pantalla = p.Pantalla, Accion = p.Accion }).ToList()
        };
    }

    public async Task<PermisosRolDto> GuardarAsync(int rolId, GuardarPermisosRequest r, int usuarioAccionId, string? ip)
    {
        var json = JsonSerializer.Serialize(
            r.Permisos.Select(p => new { pantalla = p.Pantalla, accion = p.Accion }).Distinct());
        await repositorio.GuardarAsync(rolId, json, usuarioAccionId, ip);
        permisos.Invalidar(rolId);
        return await ObtenerDelRolAsync(rolId);
    }

    public async Task<IReadOnlyList<MenuModuloDto>> MenuAsync(int rolId) =>
        (await repositorio.MenuAsync(rolId))
        .GroupBy(p => (p.ModuloCodigo, p.ModuloNombre))
        .Select(g => new MenuModuloDto
        {
            Codigo = g.Key.ModuloCodigo,
            Nombre = g.Key.ModuloNombre,
            Pantallas = g.Select(p => new MenuPantallaDto
            {
                Codigo = p.PantallaCodigo,
                Nombre = p.PantallaNombre,
                Ruta = p.Ruta ?? "",
                Acciones = p.Acciones
            }).ToList()
        }).ToList();
}

// ============================================================================
// SEG-06 Bitácora
// ============================================================================
public interface IBitacoraService
{
    Task<Pagina<BitacoraDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? usuarioId, string? pantalla,
        string? accion, int pagina);
    Task<BitacoraFiltrosDto> FiltrosAsync();
}

public sealed class BitacoraService(IBitacoraRepository bitacora, IUsuarioRepository usuarios, IPermisoRepository pantallas)
    : IBitacoraService
{
    /// <summary>Filas por página (F2-4).</summary>
    public const int TamanoPagina = 50;

    public async Task<Pagina<BitacoraDto>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? usuarioId,
        string? pantalla, string? accion, int pagina)
    {
        if (desde is not null && hasta is not null && desde > hasta)
            throw new ReglaNegocioException("La fecha inicial no puede ser mayor que la final.", StatusCodes.Status400BadRequest);

        pagina = Math.Max(pagina, 1);
        var filas = await bitacora.ListarAsync(desde?.ToDateTime(TimeOnly.MinValue), hasta?.ToDateTime(TimeOnly.MinValue),
            usuarioId, Vacio(pantalla), Vacio(accion), pagina, TamanoPagina);

        return new Pagina<BitacoraDto>
        {
            Items = filas.Select(f => new BitacoraDto
            {
                BitacoraId = f.BitacoraId,
                Fecha = f.Fecha.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                UsuarioId = f.UsuarioId,
                NombreUsuario = f.NombreUsuario,
                Pantalla = f.PantallaCodigo,
                Accion = f.Accion,
                Entidad = f.Entidad,
                EntidadId = f.EntidadId,
                Detalle = f.Detalle is null ? null : JsonDocument.Parse(f.Detalle).RootElement.Clone(),
                DireccionIp = f.DireccionIp
            }).ToList(),
            TotalFilas = filas.Count == 0 ? 0 : filas[0].TotalFilas,
            NumeroPagina = pagina,
            Tamano = TamanoPagina
        };
    }

    public async Task<BitacoraFiltrosDto> FiltrosAsync() => new()
    {
        Usuarios = (await usuarios.ListarAsync(null, null, null, 10_000))
            .Select(u => new OpcionDto { Id = u.UsuarioId, Nombre = $"{u.NombreUsuario} · {u.NombreCompleto}" }).ToList(),
        Pantallas = (await pantallas.ListarPantallasAsync())
            .Select(p => new PantallaDto { Codigo = p.PantallaCodigo, Nombre = p.PantallaNombre, ModuloNombre = p.ModuloNombre })
            .Prepend(new PantallaDto { Codigo = "SEG-05", Nombre = "Cambio de contraseña", ModuloNombre = "Seguridad" })
            .Prepend(new PantallaDto { Codigo = "SEG-01", Nombre = "Login", ModuloNombre = "Seguridad" })
            .ToList(),
        Acciones = await bitacora.AccionesAsync()
    };

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
