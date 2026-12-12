namespace Consultorio.Api.Dtos;

/// <summary>Artículo del filtro de REP-08.</summary>
public sealed record ArticuloRepDto(int ArticuloId, string? Codigo, string Nombre, string? Presentacion, bool Activo);
