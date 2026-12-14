namespace Gregal.Diagnostics;

// Comprueba que el PC tenga la zona horaria de España peninsular. Gregal pone
// la hora del PC en FECHA, HORA_VENTA, HORA_LINEA, HORA_BINGO, HORA_FIN y en
// FECHA_SESION (cambio de sesión a las 07:00). En Terrassa (2026-12-11) el PC
// tenía la zona del Pacífico (UTC-8) de fábrica: las horas salían 9 horas
// atrasadas hasta que alguien la corrigió a mitad de sesión.
public static class ZonaHoraria {
    // Madrid: UTC+1 en invierno y UTC+2 en verano. Cualquier zona con la misma
    // regla (Romance, W. Europe, Central Europe Standard Time…) da la misma
    // hora, así que no se exige un Id concreto.
    public static bool EsLaDeEspaña(TimeZoneInfo zona) =>
        zona.BaseUtcOffset == TimeSpan.FromHours(1) && zona.SupportsDaylightSavingTime;

    public static string Describir(TimeZoneInfo zona) => zona.DisplayName;
}
