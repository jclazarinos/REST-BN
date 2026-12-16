namespace RestSistem.Application.Common.Tiempo;

/// <summary>
/// Fecha del restaurante. El servidor vive en UTC, pero "hoy" para el negocio es la fecha de Lima:
/// a las 21:30 del 11 en Lima ya son las 02:30 del 12 en UTC. Usar la fecha UTC haría, por ejemplo,
/// que un plato marcado "agotado hoy" vuelva a estar disponible a las 7 p. m. (RN-63).
/// Todas las sedes están en Perú (UTC−5, sin horario de verano desde 1994).
/// </summary>
public static class HoraLocal
{
    public const string ZonaId = "America/Lima";

    /// <summary>Funciona en Windows y en Linux (.NET resuelve los ids IANA en ambos). Verificado en la imagen aspnet:10.0.</summary>
    private static readonly TimeZoneInfo Zona = TimeZoneInfo.FindSystemTimeZoneById(ZonaId);

    /// <summary>Fecha de hoy en el restaurante, según el reloj inyectado (en los tests se puede fijar).</summary>
    public static DateOnly HoyEnLima(this TimeProvider reloj) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), Zona).DateTime);

    /// <summary>
    /// Las 00:00 de esa fecha en Lima, en UTC (las 05:00 UTC). Para filtrar por "día del restaurante" columnas que se
    /// guardan en UTC, como creado_en: [InicioDelDiaUtc(f), InicioDelDiaUtc(f + 1 día)).
    /// </summary>
    public static DateTime InicioDelDiaUtc(DateOnly fecha) =>
        TimeZoneInfo.ConvertTimeToUtc(fecha.ToDateTime(TimeOnly.MinValue), Zona);

    /// <summary>Una fecha y hora de Lima ("el 20 a las 20:30"), en UTC para guardarla.</summary>
    public static DateTime DesdeLima(DateOnly fecha, TimeOnly hora) =>
        TimeZoneInfo.ConvertTimeToUtc(fecha.ToDateTime(hora), Zona);

    /// <summary>Un instante guardado en UTC, como fecha y hora de Lima para mostrarlo.</summary>
    public static (DateOnly Fecha, TimeOnly Hora) ALima(DateTime utc)
    {
        var lima = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zona);
        return (DateOnly.FromDateTime(lima), TimeOnly.FromDateTime(lima));
    }
}
