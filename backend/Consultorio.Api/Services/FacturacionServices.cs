using System.Text.Json;
using System.Text.Json.Nodes;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// ---------- FAC-01 Facturación y FAC-02 hoja matricial (Fase 6A) ----------

public interface IFacturacionService
{
    Task<OpcionesFacturacionDto> OpcionesAsync(int rolId, int usuarioId);
    Task<ListadoConTope<ItemFacturableDto>> BuscarItemsAsync(string? texto);
    /// <summary>soloActivos: para emitir (Fase 9D); false también trae inactivos (REP-06, filtro de EGR-02).</summary>
    Task<ListadoConTope<PacienteFacDto>> BuscarPacientesAsync(string? texto, bool soloActivos = true);
    Task<AtencionFacDto> AtencionAsync(int atencionId);
    Task<DocumentoEmitidoDto> EmitirAsync(DocumentoEmitirRequest r, int usuarioAccionId, string? ip);
    /// <summary>Hoja del documento recién emitido por el usuario (hoy, en la sucursal), con el total en letras.</summary>
    Task<JsonElement> HojaEmisionAsync(int documentoId, int usuarioId);
}

public sealed class FacturacionService(IFacturacionRepository repositorio, ICajaRepository caja, IPermisoService permisos)
    : IFacturacionService
{
    public async Task<OpcionesFacturacionDto> OpcionesAsync(int rolId, int usuarioId)
    {
        var p = await repositorio.ParametrosAsync();
        var hoy = DateOnly.FromDateTime(p.Hoy);
        CaiFacturacionDto? cai = null;
        if (await repositorio.CaiActivoAsync() is { } c)
        {
            var fechaLimite = DateOnly.FromDateTime(c.FechaLimite);
            var e = EstadoCai.Calcular(true, c.NumeroSiguiente, c.RangoFinal, fechaLimite, hoy, p.CaiAlertaDias, p.CaiAlertaNumeros);
            cai = new CaiFacturacionDto
            {
                Estado = e.Estado,
                PermiteFacturar = e.Estado is not (EstadoCai.Vencido or EstadoCai.Agotado),
                ProximoNumero = c.ProximoNumero,
                FechaLimite = fechaLimite,
                NumerosRestantes = e.NumerosRestantes,
                DiasRestantes = e.DiasRestantes,
                Alertas = e.Alertas
            };
        }

        return new OpcionesFacturacionDto
        {
            Hoy = hoy,
            Cai = cai,
            ProximoRecibo = p.ProximoRecibo,
            FacturarSinStock = p.FacturarSinStock,
            ReciboCalculaIsv = p.ReciboCalculaIsv == "SI",
            CajaObligatoria = p.CajaObligatoria == "SI",
            CajaActual = await caja.ActualAsync(usuarioId) is { } actual ? Clinica.Documento(actual) : null,
            PuedeRecibo = await permisos.TieneAsync(rolId, "FAC-01", Acciones.Recibo),
            PuedeSinStock = await permisos.TieneAsync(rolId, "FAC-01", Acciones.SinStock),
            FormasPago = await repositorio.FormasPagoAsync(),
            Medicos = await repositorio.MedicosAsync(),
            Impuestos = await repositorio.ImpuestosAsync()
        };
    }

    public async Task<ListadoConTope<ItemFacturableDto>> BuscarItemsAsync(string? texto)
    {
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.BuscarItemsAsync(Catalogo.Vacio(texto), limite);
        return ListadoConTope<ItemFacturableDto>.Crear(filas, f => f.TotalFilas, f => new ItemFacturableDto
        {
            Tipo = f.Tipo,
            ItemId = f.ItemId,
            Codigo = f.Codigo,
            Nombre = f.Nombre,
            Presentacion = f.Presentacion,
            Precio = f.Precio,
            ImpuestoCodigo = f.ImpuestoCodigo,
            ImpuestoPorcentaje = f.ImpuestoPorcentaje,
            ControlaInventario = f.ControlaInventario,
            Existencia = f.Existencia
        }, limite);
    }

    public async Task<ListadoConTope<PacienteFacDto>> BuscarPacientesAsync(string? texto, bool soloActivos = true)
    {
        const int limite = 20;
        var filas = await repositorio.BuscarPacientesAsync(Catalogo.Vacio(texto), limite, soloActivos);
        return ListadoConTope<PacienteFacDto>.Crear(filas, f => f.TotalFilas, f => new PacienteFacDto
        {
            PacienteId = f.PacienteId,
            Nombre = f.Nombre,
            Identificacion = f.Identificacion,
            Rtn = f.Rtn,
            Activo = f.Activo
        }, limite);
    }

    public async Task<AtencionFacDto> AtencionAsync(int atencionId)
    {
        var a = await repositorio.AtencionAsync(atencionId)
                ?? throw new ReglaNegocioException("La atención no existe.", StatusCodes.Status404NotFound);
        return new AtencionFacDto
        {
            AtencionId = a.AtencionId,
            Fecha = a.Fecha,
            PacienteId = a.PacienteId,
            Paciente = a.PacienteNombre,
            PacienteRtn = a.PacienteRtn,
            MedicoId = a.MedicoId,
            Medico = a.MedicoNombre
        };
    }

    public async Task<DocumentoEmitidoDto> EmitirAsync(DocumentoEmitirRequest r, int usuarioAccionId, string? ip)
    {
        var id = await repositorio.EmitirAsync(r, usuarioAccionId, ip);
        var f = await repositorio.ResumenAsync(id)
                ?? throw new InvalidOperationException("El documento emitido no se encontró en la sucursal de la sesión.");
        return new DocumentoEmitidoDto
        {
            DocumentoId = f.DocumentoId,
            Tipo = f.Tipo,
            NumeroDocumento = f.NumeroDocumento,
            Fecha = f.Fecha,
            ClienteNombre = f.ClienteNombre,
            Total = f.Total,
            SinStock = f.SinStock,
            EgresoId = f.EgresoId
        };
    }

    public async Task<JsonElement> HojaEmisionAsync(int documentoId, int usuarioId) =>
        ConTotalEnLetras(await repositorio.HojaEmisionAsync(documentoId, usuarioId));

    /// <summary>Agrega totales.totalEnLetras a la hoja que arma la base.</summary>
    internal static JsonElement ConTotalEnLetras(string hoja)
    {
        var nodo = JsonNode.Parse(hoja)!.AsObject();
        var totales = nodo["totales"]!.AsObject();
        totales["totalEnLetras"] = NumeroALetras.Lempiras(totales["total"]!.GetValue<decimal>());
        return JsonSerializer.SerializeToElement(nodo);
    }
}

// ---------- FAC-03 Consulta y reimpresión, FAC-04 Anulación (Fase 6B) ----------

public interface IDocumentosService
{
    Task<ListadoConTope<DocumentoListadoDto>> ListarAsync(string? numero, DateOnly? desde, DateOnly? hasta, string? cliente,
        string? estado, string? tipo);
    /// <summary>Detalle del documento de la sucursal: líneas, pagos, egreso, efectivo cobrado, si no se puede anular por
    /// qué, y qué pasaría con el efectivo si lo anula este usuario (devolucion, Fase 9B).</summary>
    Task<JsonElement> DetalleAsync(int documentoId, int usuarioId);
    /// <summary>Hoja del documento (siempre COPIA) en MATRICIAL o CARTA, con el total en letras. Queda en la bitácora.</summary>
    Task<JsonElement> ReimprimirAsync(int documentoId, string formato, int usuarioAccionId, string? ip);
    /// <summary>Anula el documento y devuelve su detalle actualizado, con resultadoCaja: lo que pasó con el efectivo
    /// ({modo, cajaSesionId, cajaSalidaId, monto}).</summary>
    Task<JsonElement> AnularAsync(int documentoId, string motivo, int usuarioAccionId, string? ip);
}

public sealed class DocumentosService(IFacturacionRepository repositorio, ICajaRepository caja) : IDocumentosService
{
    public static readonly string[] Estados = ["VIGENTE", "ANULADO"];
    public static readonly string[] Tipos = ["FACTURA", "RECIBO"];

    public async Task<ListadoConTope<DocumentoListadoDto>> ListarAsync(string? numero, DateOnly? desde, DateOnly? hasta,
        string? cliente, string? estado, string? tipo)
    {
        if (desde is not null && hasta is not null && hasta < desde)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
        var e = Filtro(estado, Estados, "El estado debe ser VIGENTE o ANULADO.");
        var t = Filtro(tipo, Tipos, "El tipo debe ser FACTURA o RECIBO.");
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarAsync(Catalogo.Vacio(numero), desde?.ToDateTime(TimeOnly.MinValue),
            hasta?.ToDateTime(TimeOnly.MinValue), Catalogo.Vacio(cliente), e, t, limite);
        return ListadoConTope<DocumentoListadoDto>.Crear(filas, f => f.TotalFilas, f => new DocumentoListadoDto
        {
            DocumentoId = f.DocumentoId,
            Tipo = f.Tipo,
            NumeroDocumento = f.NumeroDocumento,
            Fecha = f.Fecha,
            PacienteId = f.PacienteId,
            PacienteNombre = f.PacienteNombre,
            ClienteNombre = f.ClienteNombre,
            ClienteRtn = f.ClienteRtn,
            MedicoNombre = f.MedicoNombre,
            Total = f.Total,
            Estado = f.Estado,
            SinStock = f.SinStock,
            MotivoAnulacion = f.MotivoAnulacion,
            FechaAnulacion = f.FechaAnulacion,
            UsuarioAnulacion = f.UsuarioAnulacion,
            UsuarioNombre = f.UsuarioNombre
        }, limite);
    }

    public async Task<JsonElement> DetalleAsync(int documentoId, int usuarioId)
    {
        var nodo = JsonNode.Parse(await repositorio.DetalleAsync(documentoId))!.AsObject();
        nodo["devolucion"] = JsonNode.Parse(await caja.DevolucionAsync(documentoId, usuarioId));
        return JsonSerializer.SerializeToElement(nodo);
    }

    public async Task<JsonElement> ReimprimirAsync(int documentoId, string formato, int usuarioAccionId, string? ip) =>
        FacturacionService.ConTotalEnLetras(await repositorio.ReimprimirAsync(documentoId, formato, usuarioAccionId, ip));

    public async Task<JsonElement> AnularAsync(int documentoId, string motivo, int usuarioAccionId, string? ip)
    {
        var resultado = JsonNode.Parse(await repositorio.AnularAsync(documentoId, motivo, usuarioAccionId, ip))!;
        var nodo = JsonNode.Parse(await repositorio.DetalleAsync(documentoId))!.AsObject();
        nodo["resultadoCaja"] = resultado["devolucion"]?.DeepClone();
        return JsonSerializer.SerializeToElement(nodo);
    }

    private static string? Filtro(string? valor, string[] admitidos, string mensaje)
    {
        var v = Catalogo.Vacio(valor)?.ToUpperInvariant();
        if (v is not null && !admitidos.Contains(v))
            throw new ReglaNegocioException(mensaje, StatusCodes.Status400BadRequest);
        return v;
    }
}

// ---------- FAC-05 Caja (Fase 9B) ----------

public interface ICajaService
{
    Task<OpcionesCajaDto> OpcionesAsync();
    /// <summary>La caja abierta del usuario (en cualquier sucursal) o null.</summary>
    Task<JsonElement?> ActualAsync(int usuarioId);
    /// <summary>Sesiones de la sucursal: las del usuario o, si es administrador, todas.</summary>
    Task<ListadoConTope<CajaListadoDto>> ListarAsync(int usuarioId, DateOnly? desde, DateOnly? hasta, string? estado);
    Task<JsonElement> DetalleAsync(int cajaSesionId, int usuarioId);
    Task<JsonElement> AbrirAsync(CajaAbrirRequest r, int usuarioAccionId, string? ip);
    Task<JsonElement> RegistrarSalidaAsync(CajaSalidaRequest r, int usuarioAccionId, string? ip);
    Task<JsonElement> AnularSalidaAsync(int cajaSalidaId, string motivo, int usuarioAccionId, string? ip);
    Task<JsonElement> CerrarAsync(int cajaSesionId, CajaCerrarRequest r, int usuarioAccionId, string? ip);
    /// <summary>Cuadre (cerrada) o corte parcial (abierta), con el encabezado de la sucursal. Queda en la bitácora.</summary>
    Task<JsonElement> ImprimirAsync(int cajaSesionId, int usuarioAccionId, string? ip);
}

public sealed class CajaService(ICajaRepository repositorio, IFacturacionRepository facturacion, ICatalogosRepository catalogos)
    : ICajaService
{
    public static readonly string[] Estados = ["ABIERTA", "CERRADA"];

    public async Task<OpcionesCajaDto> OpcionesAsync() => new()
    {
        Categorias = (await catalogos.ListarCategoriasGastoAsync(null, true, Catalogo.Limite)).Where(c => !c.EsSistema).ToList(),
        Proveedores = await catalogos.ListarProveedoresAsync(null, true, Catalogo.Limite),
        CajaObligatoria = (await facturacion.ParametrosAsync()).CajaObligatoria == "SI"
    };

    public async Task<JsonElement?> ActualAsync(int usuarioId) =>
        await repositorio.ActualAsync(usuarioId) is { } actual ? Clinica.Documento(actual) : null;

    public async Task<ListadoConTope<CajaListadoDto>> ListarAsync(int usuarioId, DateOnly? desde, DateOnly? hasta, string? estado)
    {
        if (desde is not null && hasta is not null && hasta < desde)
            throw new ReglaNegocioException("La fecha final no puede ser anterior a la inicial.", StatusCodes.Status400BadRequest);
        var e = Catalogo.Vacio(estado)?.ToUpperInvariant();
        if (e is not null && !Estados.Contains(e))
            throw new ReglaNegocioException("El estado debe ser ABIERTA o CERRADA.", StatusCodes.Status400BadRequest);
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.ListarAsync(usuarioId, desde?.ToDateTime(TimeOnly.MinValue),
            hasta?.ToDateTime(TimeOnly.MinValue), e, limite);
        return ListadoConTope<CajaListadoDto>.Crear(filas, f => f.TotalFilas, f => new CajaListadoDto
        {
            CajaSesionId = f.CajaSesionId,
            UsuarioId = f.UsuarioId,
            Usuario = f.UsuarioNombre,
            FechaApertura = f.FechaApertura,
            MontoApertura = f.MontoApertura,
            Estado = f.Estado,
            FechaCierre = f.FechaCierre,
            UsuarioCierre = f.UsuarioCierre,
            EfectivoEsperado = f.EfectivoEsperado,
            Diferencia = f.Diferencia
        }, limite);
    }

    public async Task<JsonElement> DetalleAsync(int cajaSesionId, int usuarioId) =>
        Clinica.Documento(await repositorio.DetalleAsync(cajaSesionId, usuarioId));

    public async Task<JsonElement> AbrirAsync(CajaAbrirRequest r, int usuarioAccionId, string? ip) =>
        await DetalleAsync(await repositorio.AbrirAsync(r.MontoApertura, usuarioAccionId, ip), usuarioAccionId);

    public async Task<JsonElement> RegistrarSalidaAsync(CajaSalidaRequest r, int usuarioAccionId, string? ip)
    {
        var salida = await repositorio.RegistrarSalidaAsync(r, usuarioAccionId, ip);
        return await DetalleAsync(await repositorio.CajaDeSalidaAsync(salida), usuarioAccionId);
    }

    public async Task<JsonElement> AnularSalidaAsync(int cajaSalidaId, string motivo, int usuarioAccionId, string? ip)
    {
        await repositorio.AnularSalidaAsync(cajaSalidaId, motivo, usuarioAccionId, ip);
        return await DetalleAsync(await repositorio.CajaDeSalidaAsync(cajaSalidaId), usuarioAccionId);
    }

    public async Task<JsonElement> CerrarAsync(int cajaSesionId, CajaCerrarRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.CerrarAsync(cajaSesionId, r, usuarioAccionId, ip);
        return await DetalleAsync(cajaSesionId, usuarioAccionId);
    }

    public async Task<JsonElement> ImprimirAsync(int cajaSesionId, int usuarioAccionId, string? ip) =>
        Clinica.Documento(await repositorio.ImprimirAsync(cajaSesionId, usuarioAccionId, ip));
}
