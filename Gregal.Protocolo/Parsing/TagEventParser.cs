using Gregal.Protocolo.Models;

namespace Gregal.Protocolo.Parsing;

// Decodifica UN fragmento ya separado por el delimitador '#' del protocolo
// *CODIGO<valor># en su código + valor. Sin estado y sin lógica de negocio,
// igual que CsvGregalParser pero para un único evento del stream.
public static class TagEventParser {
    // Caracteres ASCII de relleno que se pueden colar alrededor de una trama
    // de texto por ruido de línea serie. OJO: no usar el Trim() genérico de
    // .NET aquí — también recorta U+0085/U+00A0, que son valores de BYTE
    // legítimos (0x85/0xA0) dentro del payload binario del evento 'e'
    // (EstadoPartidaDecoder); recortarlos corrompería ese mensaje.
    private static readonly char[] RellenoAsciiTolerado = { ' ', '\t', '\r', '\n' };

    public readonly record struct Troceo(string? Basura, IReadOnlyList<string> Eventos);

    // Separa un trozo del stream ya cortado por '#' en eventos, usando también
    // '*' como inicio de evento: si la línea pierde un '#' (p.ej. llega
    // "*H4000*F"), el '*F' se recupera en vez de quedarse dentro del valor del
    // evento anterior y dejar la partida sin cerrar. Es seguro porque '*' no
    // aparece nunca dentro de un evento: ni en los valores de texto vistos en
    // capturas reales, ni en la cadena de estado 'e', cuyos bytes llevan todos
    // el bit 0x80. Lo que haya antes del primer '*' no puede ser un evento
    // completo (es la cola de uno ya empezado, o ruido) y se devuelve como
    // Basura para que quien llame lo descarte.
    public static Troceo Trocear(string fragmento) {
        int primera = fragmento.IndexOf('*');
        if (primera < 0) return new Troceo(NullSiVacio(fragmento), Array.Empty<string>());

        var eventos = new List<string>();
        foreach (string trozo in fragmento[(primera + 1)..].Split('*')) {
            string evento = trozo.Trim(RellenoAsciiTolerado);
            if (evento.Length > 0) eventos.Add("*" + evento);
        }
        return new Troceo(NullSiVacio(fragmento[..primera]), eventos);
    }

    // Basura hecha solo de bytes de control (< 0x20 o 0x7F). Un MCB la manda
    // en cada ciclo de espera entre partidas; no es un evento con su '*'
    // perdido, que dejaría letras o cifras.
    public static bool SoloControl(string texto) =>
        texto.Length > 0 && texto.All(c => c < ' ' || c == '\u007F');

    // Texto de la impresora de tickets colado en la línea: en Terrassa
    // (2026-12-03) la máquina manda por el mismo cable el ticket de premio,
    // con sus órdenes ESC/POS ("\x1B@", "\x1B!"...) y líneas como
    // "*TOTAL:" o "*P.LINEA:" que parecían eventos T y P. El protocolo nunca
    // manda ESC: el payload binario de 'e' lleva todos sus bytes >= 0x80.
    public static bool EsTextoDeImpresora(string trozo) => trozo.Contains('\u001B');

    // De un trozo con texto de impresora solo puede ser un evento real el
    // último (pegado al ticket si se perdió un '#'), y solo si no lleva bytes
    // de control como las líneas del ticket.
    public static IReadOnlyList<string> EventosTrasTextoDeImpresora(IReadOnlyList<string> eventos) =>
        eventos.Count > 0 && !TieneControl(eventos[^1]) ? new[] { eventos[^1] } : Array.Empty<string>();

    private static bool TieneControl(string texto) => texto.Any(c => c < ' ' || c == '\u007F');

    // Para el log: los bytes de control como \xNN, que si no salen invisibles.
    public static string Visible(string texto) =>
        string.Concat(texto.Select(c => c < ' ' || c == '\u007F' ? $"\\x{(int)c:X2}" : c.ToString()));

    private static string? NullSiVacio(string texto) {
        string limpio = texto.Trim(RellenoAsciiTolerado);
        return limpio.Length == 0 ? null : limpio;
    }

    public static TagEvent? Parse(string rawFragment) {
        if (string.IsNullOrEmpty(rawFragment)) return null;

        string fragment = rawFragment.TrimStart('*').Trim(RellenoAsciiTolerado);
        if (fragment.Length == 0) return null;

        char code = fragment[0];
        string value = fragment.Length > 1 ? fragment[1..] : string.Empty;
        return new TagEvent(code, value);
    }
}
