namespace Consultorio.Api.Services;

/// <summary>
/// Total en letras de la hoja matricial (FAC-02), decisión 8 del usuario:
/// "UN MIL DOSCIENTOS TREINTA Y CUATRO LEMPIRAS CON 50/100". Montos de 0 a 99 999 999.99.
/// </summary>
public static class NumeroALetras
{
    private static readonly string[] Unidades =
    [
        "", "UNO", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE", "DIEZ", "ONCE", "DOCE", "TRECE",
        "CATORCE", "QUINCE", "DIECISÉIS", "DIECISIETE", "DIECIOCHO", "DIECINUEVE", "VEINTE", "VEINTIUNO", "VEINTIDÓS",
        "VEINTITRÉS", "VEINTICUATRO", "VEINTICINCO", "VEINTISÉIS", "VEINTISIETE", "VEINTIOCHO", "VEINTINUEVE"
    ];

    private static readonly string[] Decenas =
        ["", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"];

    private static readonly string[] Centenas =
    [
        "", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS", "SEISCIENTOS", "SETECIENTOS",
        "OCHOCIENTOS", "NOVECIENTOS"
    ];

    public static string Lempiras(decimal monto)
    {
        if (monto < 0 || monto > 99_999_999.99m)
            throw new ArgumentOutOfRangeException(nameof(monto), "El monto debe estar entre 0 y 99 999 999.99.");
        monto = Math.Round(monto, 2, MidpointRounding.AwayFromZero);
        var entero = (long)Math.Truncate(monto);
        var centavos = (int)((monto - entero) * 100);
        var moneda = entero == 1 ? "LEMPIRA" : entero > 0 && entero % 1_000_000 == 0 ? "DE LEMPIRAS" : "LEMPIRAS";
        return $"{Entero(entero)} {moneda} CON {centavos:00}/100";
    }

    /// <summary>El entero en letras, con "UN" (no "UNO") porque va delante de la moneda.</summary>
    public static string Entero(long n)
    {
        if (n == 0) return "CERO";
        var partes = new List<string>();
        var millones = n / 1_000_000;
        var miles = n / 1_000 % 1_000;
        var resto = n % 1_000;
        if (millones > 0) partes.Add(millones == 1 ? "UN MILLÓN" : Grupo((int)millones) + " MILLONES");
        if (miles > 0) partes.Add(Grupo((int)miles) + " MIL");
        if (resto > 0) partes.Add(Grupo((int)resto));
        return string.Join(' ', partes);
    }

    /// <summary>De 1 a 999, con apócope: "UN", "VEINTIÚN", "TREINTA Y UN".</summary>
    private static string Grupo(int n)
    {
        if (n == 100) return "CIEN";
        var c = n / 100;
        var r = n % 100;
        var texto = c > 0 ? Centenas[c] : "";
        if (r == 0) return texto;
        string dos;
        if (r < 30)
            dos = r == 1 ? "UN" : r == 21 ? "VEINTIÚN" : Unidades[r];
        else
        {
            var u = r % 10;
            dos = Decenas[r / 10] + (u == 0 ? "" : " Y " + (u == 1 ? "UN" : Unidades[u]));
        }
        return c > 0 ? texto + " " + dos : dos;
    }
}
