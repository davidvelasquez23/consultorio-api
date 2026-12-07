namespace Consultorio.Api.Dtos;

/// <summary>
/// Listado con tope (especificación §3): como máximo <see cref="Limite"/> filas y el total.
/// Si <see cref="Truncado"/>, la pantalla avisa "Mostrando N de M; ajusta los filtros".
/// </summary>
public sealed class ListadoConTope<T>
{
    /// <summary>Tope de filas de los listados (F2-4).</summary>
    public const int LimitePorDefecto = 200;

    public IReadOnlyList<T> Items { get; init; } = [];
    public long TotalFilas { get; init; }
    public int Limite { get; init; }
    public bool Truncado { get; init; }

    /// <summary>
    /// Arma el listado a partir de filas que traen el total (count(*) OVER () en la función).
    /// </summary>
    public static ListadoConTope<T> Crear<TFila>(IReadOnlyList<TFila> filas, Func<TFila, long> total,
        Func<TFila, T> mapear, int limite)
    {
        var totalFilas = filas.Count == 0 ? 0 : total(filas[0]);
        return new ListadoConTope<T>
        {
            Items = filas.Select(mapear).ToList(),
            TotalFilas = totalFilas,
            Limite = limite,
            Truncado = totalFilas > filas.Count
        };
    }
}

/// <summary>Listado paginado (bitácora).</summary>
public sealed class Pagina<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];
    public long TotalFilas { get; init; }
    public int NumeroPagina { get; init; }
    public int Tamano { get; init; }
    public int TotalPaginas => Tamano <= 0 ? 0 : (int)Math.Ceiling(TotalFilas / (double)Tamano);
}
