using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Consultorio.Api.Dtos;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

// Reportes REP-01 a REP-06 (Fase 8A). El cálculo está en la base (rep.fn_*); aquí se resuelve la sucursal del filtro,
// se arma la impresión (encabezado del consultorio + reporte) y el Excel de REP-04.

/// <summary>Filtro de sucursal de los reportes: ninguno = la de la sesión; <c>Todas</c> solo para quien las tiene todas.</summary>
public sealed record FiltroSucursal(int? SucursalId, bool Todas);

public interface IReportesService
{
    Task<JsonElement> OpcionesAsync(int usuarioId);
    Task<JsonElement> IngresosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, string? tipo, string? agrupar,
        bool impresion);
    Task<JsonElement> EgresosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, string? origen,
        int? categoriaGastoId, int? proveedorId, string? agrupar, bool impresion);
    Task<JsonElement> UtilidadAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, bool impresion);
    Task<JsonElement> ContadorAsync(int usuarioId, FiltroSucursal f, int? anio, int? mes, bool impresion);
    Task<ArchivoAdjunto> ContadorExcelAsync(int usuarioId, FiltroSucursal f, int? anio, int? mes);
    Task<JsonElement> RecibosAsync(int usuarioId, FiltroSucursal f, int? anio, int? mes, bool impresion);
    Task<JsonElement> HistorialAsync(int usuarioId, FiltroSucursal f, int pacienteId, DateOnly? desde, DateOnly? hasta);
    Task<JsonElement> HistorialImprimirAsync(int usuarioId, FiltroSucursal f, int pacienteId, DateOnly? desde, DateOnly? hasta,
        string? ip);

    // Fase 8B
    Task<IReadOnlyList<OpcionFacDto>> CategoriasArticuloAsync();
    Task<ListadoConTope<ArticuloRepDto>> BuscarArticulosAsync(string? texto);
    Task<JsonElement> ExistenciasAsync(int usuarioId, FiltroSucursal f, int? categoriaArticuloId, string? texto, bool impresion);
    Task<JsonElement> MovimientosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, string? tipo,
        int? articuloId, bool impresion);
    Task<JsonElement> ConsumoAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, string? agrupar,
        bool impresion);
    Task<JsonElement> ArticulosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, int? top, bool impresion);
}

public sealed class ReportesService(IReportesRepository repositorio) : IReportesService
{
    /// <summary>Tope de las listas de detalle en pantalla (en la impresión, 5000).</summary>
    public const int LimiteDetalle = ListadoConTope<object>.LimitePorDefecto;
    public const int LimiteImpresion = 5000;

    public async Task<JsonElement> OpcionesAsync(int usuarioId) => Json(await repositorio.OpcionesAsync(usuarioId));

    public async Task<JsonElement> IngresosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, string? tipo,
        string? agrupar, bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        var reporte = await repositorio.IngresosAsync(sucursal, desde, hasta, Codigo(tipo), Codigo(agrupar));
        return await ArmarAsync(sucursal, reporte, impresion);
    }

    public async Task<JsonElement> EgresosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, string? origen,
        int? categoriaGastoId, int? proveedorId, string? agrupar, bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        var reporte = await repositorio.EgresosAsync(sucursal, desde, hasta, Codigo(origen), categoriaGastoId, proveedorId,
            Codigo(agrupar), impresion ? LimiteImpresion : LimiteDetalle);
        return await ArmarAsync(sucursal, reporte, impresion);
    }

    public async Task<JsonElement> UtilidadAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return await ArmarAsync(sucursal, await repositorio.UtilidadAsync(sucursal, desde, hasta), impresion);
    }

    public async Task<JsonElement> ContadorAsync(int usuarioId, FiltroSucursal f, int? anio, int? mes, bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return await ArmarAsync(sucursal, await repositorio.ContadorAsync(sucursal, anio ?? 0, mes ?? 0), impresion);
    }

    public async Task<ArchivoAdjunto> ContadorExcelAsync(int usuarioId, FiltroSucursal f, int? anio, int? mes)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        var reporte = Json(await repositorio.ContadorAsync(sucursal, anio ?? 0, mes ?? 0));
        var encabezado = Json(await repositorio.EncabezadoAsync(sucursal));
        var contenido = ExcelContador.Generar(reporte, encabezado);
        var nombre = $"REP-04_{anio:0000}-{mes:00}.xlsx";
        return new ArchivoAdjunto(new MemoryStream(contenido), nombre, ExcelContador.TipoMime);
    }

    public async Task<JsonElement> RecibosAsync(int usuarioId, FiltroSucursal f, int? anio, int? mes, bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return await ArmarAsync(sucursal, await repositorio.RecibosAsync(sucursal, anio ?? 0, mes ?? 0), impresion);
    }

    public async Task<JsonElement> HistorialAsync(int usuarioId, FiltroSucursal f, int pacienteId, DateOnly? desde, DateOnly? hasta)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return Json(await repositorio.HistorialAsync(sucursal, pacienteId, desde, hasta, LimiteDetalle));
    }

    public async Task<JsonElement> HistorialImprimirAsync(int usuarioId, FiltroSucursal f, int pacienteId, DateOnly? desde,
        DateOnly? hasta, string? ip)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return await ArmarAsync(sucursal,
            await repositorio.HistorialImprimirAsync(sucursal, pacienteId, desde, hasta, usuarioId, ip), impresion: true);
    }

    // ---------- Fase 8B: REP-07 a REP-10 ----------

    /// <summary>Ranking de REP-10 por omisión.</summary>
    public const int TopPorDefecto = 20;

    public Task<IReadOnlyList<OpcionFacDto>> CategoriasArticuloAsync() => repositorio.CategoriasArticuloAsync();

    public async Task<ListadoConTope<ArticuloRepDto>> BuscarArticulosAsync(string? texto)
    {
        var filas = await repositorio.BuscarArticulosAsync(Catalogo.Vacio(texto), LimiteDetalle);
        return ListadoConTope<ArticuloRepDto>.Crear(filas, f => f.TotalFilas,
            f => new ArticuloRepDto(f.ArticuloId, f.Codigo, f.Nombre, f.Presentacion, f.Activo), LimiteDetalle);
    }

    public async Task<JsonElement> ExistenciasAsync(int usuarioId, FiltroSucursal f, int? categoriaArticuloId, string? texto,
        bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        var reporte = await repositorio.ExistenciasAsync(sucursal, categoriaArticuloId, Catalogo.Vacio(texto),
            impresion ? LimiteImpresion : LimiteDetalle);
        return await ArmarAsync(sucursal, reporte, impresion);
    }

    public async Task<JsonElement> MovimientosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta,
        string? tipo, int? articuloId, bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        var reporte = await repositorio.MovimientosAsync(sucursal, desde, hasta, Codigo(tipo), articuloId,
            impresion ? LimiteImpresion : LimiteDetalle);
        return await ArmarAsync(sucursal, reporte, impresion);
    }

    public async Task<JsonElement> ConsumoAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta,
        string? agrupar, bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        var reporte = await repositorio.ConsumoAsync(sucursal, desde, hasta, Codigo(agrupar),
            impresion ? LimiteImpresion : LimiteDetalle);
        return await ArmarAsync(sucursal, reporte, impresion);
    }

    public async Task<JsonElement> ArticulosAsync(int usuarioId, FiltroSucursal f, DateOnly? desde, DateOnly? hasta, int? top,
        bool impresion)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        var reporte = await repositorio.ArticulosAsync(sucursal, desde, hasta, top ?? TopPorDefecto);
        return await ArmarAsync(sucursal, reporte, impresion);
    }

    /// <summary>En pantalla, el reporte; en la impresión, <c>{ encabezado, reporte }</c> con el encabezado de la sucursal del filtro.</summary>
    private async Task<JsonElement> ArmarAsync(int? sucursal, string reporte, bool impresion)
    {
        if (!impresion) return Json(reporte);
        var encabezado = await repositorio.EncabezadoAsync(sucursal);
        return Json($"{{\"encabezado\":{encabezado},\"reporte\":{reporte}}}");
    }

    private static string? Codigo(string? valor) => Catalogo.Vacio(valor)?.ToUpperInvariant();

    internal static JsonElement Json(string texto)
    {
        using var doc = JsonDocument.Parse(texto);
        return doc.RootElement.Clone();
    }
}

/// <summary>
/// Excel de REP-04 (decisión D10: ClosedXML): hojas Resumen (por CAI), Facturas (anuladas en cero) y Saltos.
/// Formato provisional, pendiente de revisar con el contador con un mes real (especificación §9, punto 6).
/// </summary>
public static class ExcelContador
{
    public const string TipoMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string Moneda = "#,##0.00";

    private static readonly string[] Meses =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public static byte[] Generar(JsonElement r, JsonElement encabezado)
    {
        using var libro = new XLWorkbook();
        var periodo = $"{Meses[r.GetProperty("mes").GetInt32() - 1]} de {r.GetProperty("anio").GetInt32()}";
        var sucursal = r.GetProperty("sucursal").GetProperty("nombre").GetString();
        var cais = r.GetProperty("cais").EnumerateArray().ToList();
        var caiPorId = cais.ToDictionary(c => c.GetProperty("caiId").GetInt32(), c => c.GetProperty("cai").GetString());

        // ---------- Resumen ----------
        var hoja = libro.Worksheets.Add("Resumen");
        var fila = Titulo(hoja, encabezado, "Reporte para el contador: facturas SAR por CAI", periodo, sucursal);
        string[] columnas = ["CAI", "Sucursal", "Rango autorizado desde", "Rango autorizado hasta", "Fecha límite",
            "Primer número", "Último número", "Emitidas", "Vigentes", "Anuladas", "Exento", "Gravado 15 %", "Gravado 18 %",
            "ISV 15 %", "ISV 18 %", "Total", "Saltos"];
        Encabezados(hoja, fila, columnas);
        var inicio = ++fila;
        foreach (var c in cais)
        {
            var col = 1;
            hoja.Cell(fila, col++).Value = Texto(c, "cai");
            hoja.Cell(fila, col++).Value = Texto(c, "sucursal");
            hoja.Cell(fila, col++).Value = Texto(c, "rangoDesde");
            hoja.Cell(fila, col++).Value = Texto(c, "rangoHasta");
            Fecha(hoja.Cell(fila, col++), c, "fechaLimite");
            hoja.Cell(fila, col++).Value = Texto(c, "primerNumero");
            hoja.Cell(fila, col++).Value = Texto(c, "ultimoNumero");
            foreach (var p in new[] { "emitidas", "vigentes", "anuladas" })
                hoja.Cell(fila, col++).Value = c.GetProperty(p).GetInt32();
            foreach (var p in new[] { "exento", "gravado15", "gravado18", "isv15", "isv18", "total" })
                Monto(hoja.Cell(fila, col++), c.GetProperty(p).GetDecimal());
            hoja.Cell(fila, col).Value = c.GetProperty("saltos").GetArrayLength();
            fila++;
        }
        var t = r.GetProperty("totales");
        hoja.Cell(fila, 1).Value = "Total";
        var colTotal = 8;
        foreach (var p in new[] { "emitidas", "vigentes", "anuladas" })
            hoja.Cell(fila, colTotal++).Value = t.GetProperty(p).GetInt32();
        foreach (var p in new[] { "exento", "gravado15", "gravado18", "isv15", "isv18", "total" })
            Monto(hoja.Cell(fila, colTotal++), t.GetProperty(p).GetDecimal());
        hoja.Row(fila).Style.Font.Bold = true;
        if (cais.Count == 0) hoja.Cell(inicio, 1).Value = "Sin facturas en el mes.";
        Anchos(hoja, [40, 18, 22, 22, 12, 22, 22, 9, 9, 9, 14, 14, 14, 14, 14, 14, 8]);

        // ---------- Facturas ----------
        hoja = libro.Worksheets.Add("Facturas");
        fila = Titulo(hoja, encabezado, "Facturas SAR del mes (las anuladas en cero)", periodo, sucursal);
        Encabezados(hoja, fila, ["Fecha", "Número", "CAI", "Cliente", "RTN", "Exento", "Gravado 15 %", "Gravado 18 %", "ISV 15 %",
            "ISV 18 %", "Total", "Estado", "Motivo de anulación"]);
        fila++;
        foreach (var d in r.GetProperty("facturas").EnumerateArray())
        {
            var col = 1;
            FechaHora(hoja.Cell(fila, col++), d, "fecha");
            hoja.Cell(fila, col++).Value = Texto(d, "numeroDocumento");
            hoja.Cell(fila, col++).Value = caiPorId.GetValueOrDefault(d.GetProperty("caiId").GetInt32());
            hoja.Cell(fila, col++).Value = Texto(d, "clienteNombre");
            hoja.Cell(fila, col++).Value = Texto(d, "clienteRtn");
            foreach (var p in new[] { "exento", "gravado15", "gravado18", "isv15", "isv18", "total" })
                Monto(hoja.Cell(fila, col++), d.GetProperty(p).GetDecimal());
            hoja.Cell(fila, col++).Value = d.GetProperty("estado").GetString() == "ANULADO" ? "Anulada" : "Vigente";
            hoja.Cell(fila, col).Value = Texto(d, "motivoAnulacion");
            fila++;
        }
        hoja.Cell(fila, 1).Value = "Total";
        var colF = 6;
        foreach (var p in new[] { "exento", "gravado15", "gravado18", "isv15", "isv18", "total" })
            Monto(hoja.Cell(fila, colF++), t.GetProperty(p).GetDecimal());
        hoja.Row(fila).Style.Font.Bold = true;
        Anchos(hoja, [17, 22, 40, 35, 16, 14, 14, 14, 14, 14, 14, 10, 40]);

        // ---------- Saltos ----------
        hoja = libro.Worksheets.Add("Saltos");
        fila = Titulo(hoja, encabezado, "Saltos en la numeración (números del rango que no se emitieron)", periodo, sucursal);
        Encabezados(hoja, fila, ["CAI", "Desde", "Hasta", "Cantidad"]);
        fila++;
        var haySaltos = false;
        foreach (var c in cais)
            foreach (var s in c.GetProperty("saltos").EnumerateArray())
            {
                haySaltos = true;
                hoja.Cell(fila, 1).Value = Texto(c, "cai");
                hoja.Cell(fila, 2).Value = Texto(s, "desde");
                hoja.Cell(fila, 3).Value = Texto(s, "hasta");
                hoja.Cell(fila, 4).Value = s.GetProperty("cantidad").GetInt32();
                fila++;
            }
        if (!haySaltos) hoja.Cell(fila, 1).Value = "Sin saltos.";
        Anchos(hoja, [40, 22, 22, 10]);

        using var ms = new MemoryStream();
        libro.SaveAs(ms);
        return ms.ToArray();
    }

    private static int Titulo(IXLWorksheet hoja, JsonElement encabezado, string titulo, string periodo, string? sucursal)
    {
        hoja.Cell(1, 1).Value = Texto(encabezado, "nombre");
        hoja.Cell(1, 1).Style.Font.Bold = true;
        hoja.Cell(1, 1).Style.Font.FontSize = 13;
        var rtn = Texto(encabezado, "rtn");
        hoja.Cell(2, 1).Value = rtn is null ? "" : $"RTN {rtn}";
        hoja.Cell(3, 1).Value = titulo;
        hoja.Cell(3, 1).Style.Font.Bold = true;
        hoja.Cell(4, 1).Value = $"Período: {periodo} · Sucursal: {sucursal}";
        return 6;
    }

    private static void Encabezados(IXLWorksheet hoja, int fila, string[] columnas)
    {
        for (var i = 0; i < columnas.Length; i++) hoja.Cell(fila, i + 1).Value = columnas[i];
        var rango = hoja.Range(fila, 1, fila, columnas.Length);
        rango.Style.Font.Bold = true;
        rango.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF3");
        hoja.SheetView.FreezeRows(fila);
    }

    private static void Anchos(IXLWorksheet hoja, int[] anchos)
    {
        for (var i = 0; i < anchos.Length; i++) hoja.Column(i + 1).Width = anchos[i];
    }

    private static string? Texto(JsonElement e, string propiedad) =>
        e.TryGetProperty(propiedad, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static void Monto(IXLCell celda, decimal valor)
    {
        celda.Value = valor;
        celda.Style.NumberFormat.Format = Moneda;
    }

    private static void Fecha(IXLCell celda, JsonElement e, string propiedad)
    {
        if (Texto(e, propiedad) is not { } t) return;
        celda.Value = DateTime.ParseExact(t[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        celda.Style.NumberFormat.Format = "dd/mm/yyyy";
    }

    private static void FechaHora(IXLCell celda, JsonElement e, string propiedad)
    {
        if (Texto(e, propiedad) is not { } t) return;
        celda.Value = DateTime.Parse(t, CultureInfo.InvariantCulture);
        celda.Style.NumberFormat.Format = "dd/mm/yyyy hh:mm";
    }
}
