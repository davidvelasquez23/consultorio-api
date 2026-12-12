using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>SEG-02 Usuarios.</summary>
[Route("api/seg/usuarios")]
public sealed class UsuariosController(IUsuariosService servicio, ISucursalesService sucursales) : ConsultorioControllerBase
{
    private const string P = "SEG-02";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<UsuarioDto>>>> Listar(
        [FromQuery] string? texto, [FromQuery] int? rolId, [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, rolId, activo)));

    [HttpGet("{usuarioId:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<UsuarioDto>>> Obtener(int usuarioId) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(usuarioId)));

    /// <summary>Roles activos para asignar (sin exigir SEG-03).</summary>
    [HttpGet("roles-asignables")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OpcionDto>>>> RolesAsignables() =>
        Ok(ApiResponse.Ok(await servicio.RolesAsignablesAsync()));

    /// <summary>Médicos activos para ligar (sin exigir MNT-01).</summary>
    [HttpGet("medicos-ligables")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MedicoLigableDto>>>> MedicosLigables() =>
        Ok(ApiResponse.Ok(await servicio.MedicosLigablesAsync()));

    /// <summary>Sucursales activas para asignar (sin exigir CFG-06). La interfaz las muestra si hay más de una.</summary>
    [HttpGet("sucursales-asignables")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OpcionDto>>>> SucursalesAsignables() =>
        Ok(ApiResponse.Ok(await sucursales.ActivasAsync()));

    /// <summary>Crea el usuario con una contraseña temporal que se muestra una sola vez.</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ContrasenaTemporalDto>>> Crear([FromBody] UsuarioCrearRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Usuario creado."));

    [HttpPut("{usuarioId:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<UsuarioDto>>> Editar(int usuarioId, [FromBody] UsuarioEditarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(usuarioId, request, UsuarioId, Ip), "Usuario actualizado."));

    /// <summary>Activar o desactivar usa EDITAR.</summary>
    [HttpPut("{usuarioId:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<UsuarioDto>>> CambiarEstado(int usuarioId, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(usuarioId, request.Activo, UsuarioId, Ip),
            request.Activo ? "Usuario activado." : "Usuario desactivado."));

    [HttpPost("{usuarioId:int}/resetear-contrasena")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ContrasenaTemporalDto>>> ResetearContrasena(int usuarioId) =>
        Ok(ApiResponse.Ok(await servicio.ResetearContrasenaAsync(usuarioId, UsuarioId, Ip), "Contraseña reseteada."));
}

/// <summary>SEG-03 Roles.</summary>
[Route("api/seg/roles")]
public sealed class RolesController(IRolesService servicio) : ConsultorioControllerBase
{
    private const string P = "SEG-03";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<RolDto>>>> Listar([FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(activo)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<RolDto>>> Crear([FromBody] RolGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Rol creado."));

    [HttpPut("{rolId:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<RolDto>>> Editar(int rolId, [FromBody] RolGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(rolId, request, UsuarioId, Ip), "Rol actualizado."));

    [HttpPut("{rolId:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<RolDto>>> CambiarEstado(int rolId, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(rolId, request.Activo, UsuarioId, Ip),
            request.Activo ? "Rol activado." : "Rol desactivado."));
}

/// <summary>SEG-04 Permisos.</summary>
[Route("api/seg/permisos")]
public sealed class PermisosController(IPermisosService servicio) : ConsultorioControllerBase
{
    private const string P = "SEG-04";

    /// <summary>Roles y pantallas con sus acciones aplicables.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<MatrizPermisosDto>>> Matriz() =>
        Ok(ApiResponse.Ok(await servicio.ObtenerMatrizAsync()));

    [HttpGet("{rolId:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<PermisosRolDto>>> DelRol(int rolId) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerDelRolAsync(rolId)));

    [HttpPut("{rolId:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<PermisosRolDto>>> Guardar(int rolId, [FromBody] GuardarPermisosRequest request) =>
        Ok(ApiResponse.Ok(await servicio.GuardarAsync(rolId, request, UsuarioId, Ip), "Permisos guardados."));
}

/// <summary>Menú del usuario: pantallas habilitadas con VER para su rol.</summary>
[Route("api/seg/menu")]
public sealed class MenuController(IPermisosService servicio) : ConsultorioControllerBase
{
    [HttpGet]
    [CualquierUsuario]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MenuModuloDto>>>> Menu() =>
        Ok(ApiResponse.Ok(await servicio.MenuAsync(Sesion.RolId)));
}

/// <summary>SEG-06 Bitácora.</summary>
[Route("api/seg/bitacora")]
public sealed class BitacoraController(IBitacoraService servicio) : ConsultorioControllerBase
{
    private const string P = "SEG-06";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<Pagina<BitacoraDto>>>> Listar(
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] int? usuarioId,
        [FromQuery] string? pantalla, [FromQuery] string? accion, [FromQuery] int pagina = 1) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(desde, hasta, usuarioId, pantalla, accion, pagina)));

    [HttpGet("filtros")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<BitacoraFiltrosDto>>> Filtros() =>
        Ok(ApiResponse.Ok(await servicio.FiltrosAsync()));
}
