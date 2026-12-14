using Gregal.Config;
using Gregal.Protocolo.Config;
using Gregal.Protocolo.Models;
using Gregal.Protocolo.Parsing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gregal.Tests;

public class PartidaAccumulatorTests {
    private sealed class RecordingLogger<T> : ILogger<T> {
        public List<string> Warnings { get; } = new();
        public List<string> Informations { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) {
            if (logLevel == LogLevel.Warning) Warnings.Add(formatter(state, exception));
            if (logLevel == LogLevel.Information) Informations.Add(formatter(state, exception));
        }
    }

    // IOptionsMonitor<T> no tiene una factoría de pruebas en el proyecto;
    // este doble mínimo basta porque PartidaAccumulator solo lee CurrentValue.
    private sealed class FakeMonitor<T> : IOptionsMonitor<T> {
        public FakeMonitor(T value) => CurrentValue = value;
        public T CurrentValue { get; }
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    // Con una partida ya empezada (*T1#): sin T, el acumulador no devuelve la
    // partida al llegar F (no sabe su número), y la mayoría de tests no van de eso.
    private static PartidaAccumulator CreateAccumulator(TagProtocolSettings? settings = null, ILogger<PartidaAccumulator>? logger = null) {
        var acumulador = CreateAccumulatorSinT(settings, logger);
        acumulador.Feed(new TagEvent('T', "1"));
        return acumulador;
    }

    private static PartidaAccumulator CreateAccumulatorSinT(TagProtocolSettings? settings = null, ILogger<PartidaAccumulator>? logger = null) {
        var monitor = new FakeMonitor<TagProtocolSettings>(settings ?? new TagProtocolSettings());
        return new PartidaAccumulator(logger ?? NullLogger<PartidaAccumulator>.Instance, monitor);
    }

    private static TagEvent EventoDe(string rawFragmentConHash) {
        var evt = TagEventParser.Parse(rawFragmentConHash.TrimEnd('#'));
        Assert.NotNull(evt);
        return evt!.Value;
    }

    // Ejemplo de partida completa aportado para diseñar este parser, antes de
    // tener datos reales: precio/caja/venta, decenas de bolas, una línea y un
    // bingo que resultan incorrectos, y fin de partida. Incluye "*K2#" para
    // que las comprobaciones de céntimos (confirmadas más tarde con tickets
    // reales, ver Feed_ConPartidaRealCompleta...) interpreten C/L/B/R igual
    // que lo haría el hardware real.
    private static readonly string[] EjemploPartida = {
        "*T1#", "*K2#", "*B769#", "*L588#", "*P3167#", "*R9165#", "*C307#", "*V110#", "*J3888#", "*D#",
        "*E19#","*E27#","*E29#","*E40#","*E50#","*E64#","*E73#","*E48#","*E23#","*E76#",
        "*E31#","*E52#","*E65#","*E68#","*E70#","*E6#","*E46#","*E58#","*E37#","*E42#",
        "*E23#","*E44#","*E77#","*E75#","*E9#","*E60#","*E75#","*E45#","*E65#","*E28#",
        "*E21#","*E46#","*E13#","*E17#","*E83#","*E51#","*E60#","*E12#","*E72#","*E41#",
        "*E44#","*E89#","*E28#","*E4#","*E63#",
        "*D717#","*u717#","*Y#","*H#",
        "*E21#","*E3#","*E29#","*E85#","*E33#","*E33#","*E36#","*E88#","*E39#","*E53#",
        "*E65#","*E39#","*E44#","*E32#","*E80#","*E78#","*E28#","*E72#","*E85#","*E55#",
        "*E75#","*E39#","*E48#","*E74#","*E19#","*E36#","*E34#","*E75#","*E86#","*E88#",
        "*E24#","*E16#","*E74#","*E12#","*E78#","*E57#","*E47#","*E49#","*E32#","*E85#",
        "*E75#","*E47#","*E64#","*E54#",
        "*H1400#","*h1400#","*Y#","*F#"
    };

    private static HistoricoDto FeedEjemplo(PartidaAccumulator acumulador) {
        HistoricoDto? resultado = null;
        foreach (string frame in EjemploPartida) {
            var dto = acumulador.Feed(EventoDe(frame));
            if (dto != null) resultado = dto;
        }
        Assert.NotNull(resultado);
        return resultado!;
    }

    [Fact]
    public void Feed_CicloDeEsperaMcb_NoAbrePartida() {
        // Lo que repite un MCB dos veces por segundo entre partidas (Cambrils,
        // 2026-11-05). El receptor deja de anotarlo en el log mientras no haya
        // partida en curso, así que no puede abrir una.
        var acumulador = CreateAccumulatorSinT();

        foreach (string frame in new[] { "*f#", "*f1#", "*~aB18672#" }) {
            Assert.Null(acumulador.Feed(EventoDe(frame)));
        }

        Assert.False(acumulador.HayPartidaEnCurso);
    }

    [Fact]
    public void Feed_MientrasNoLlegaElEventoF_DevuelveNull() {
        var acumulador = CreateAccumulator();

        var resultado = acumulador.Feed(EventoDe("*C307#"));

        Assert.Null(resultado);
    }

    [Fact]
    public void Feed_ConValorDeBingoNoNumerico_AvisaYNoGuardaCartonParcial() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulator(logger: logger);
        var troceo = TagEventParser.Trocear("*H4000sdajfhg*F");
        HistoricoDto? dto = null;

        foreach (string fragmento in troceo.Eventos) {
            var evt = TagEventParser.Parse(fragmento);
            Assert.NotNull(evt);
            dto = acumulador.Feed(evt!.Value) ?? dto;
        }

        Assert.NotNull(dto);
        Assert.Null(dto!.CartBingo);
        Assert.Contains(logger.Warnings, warning =>
            warning.Contains("evento tag H", StringComparison.Ordinal) &&
            warning.Contains("4000sdajfhg", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("*E4e1#")]   // notación científica: antes se leía como bola 40
    [InlineData("*E4,5#")]   // separador de miles
    [InlineData("*E(45)#")]  // negativo contable
    [InlineData("*E 45#")]   // espacio dentro del valor
    public void Feed_ConBolaConFormatoNoNumerico_LaDescartaYAvisa(string trama) {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulator(logger: logger);

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe(trama));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal("10", dto!.Bolas);
        Assert.Single(logger.Warnings);
    }

    [Theory]
    [InlineData("*D123fsdjkfh34#", "123fsdjkfh34")]
    [InlineData("*Dx123#", "x123")] // el dígito de tipo también tiene que ser un dígito
    public void Feed_ConLineaConBasura_AvisaConElValorCompleto(string trama, string valorEnElAviso) {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulator(logger: logger);

        acumulador.Feed(EventoDe(trama));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Null(dto!.CartLinea);
        Assert.Contains(logger.Warnings, w => w.Contains($"'{valorEnElAviso}'", StringComparison.Ordinal));
    }

    [Fact]
    public void Feed_ConDSinValor_NoAvisa() {
        // "*D#" llega en cada partida MCB como marcador, no es basura.
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulator(logger: logger);

        acumulador.Feed(EventoDe("*D#"));
        acumulador.Feed(EventoDe("*F#"));

        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void Feed_AlTerminarPartida_MapeaPrecioCajaYVendidos() {
        var dto = FeedEjemplo(CreateAccumulator());

        Assert.Equal(3.07m, dto.Precio); // *C307# son céntimos (K2) -> 3,07€
        Assert.Equal(110, dto.Vendidos);
    }

    [Fact]
    public void Feed_AlTerminarPartida_AcumulaTodasLasBolasEnOrden() {
        var dto = FeedEjemplo(CreateAccumulator());

        // EjemploPartida (anterior a tener datos reales) repite algunas bolas;
        // las repeticiones se ignoran, así que se espera cada bola una vez, en
        // el orden de su primera aparición.
        var bolasEsperadas = EjemploPartida
            .Where(f => f.StartsWith("*E"))
            .Select(f => f[2..^1])
            .Distinct()
            .ToList();

        Assert.Equal(bolasEsperadas.Count, dto.Extracciones);
        Assert.Equal(string.Join(",", bolasEsperadas), dto.Bolas);
        Assert.StartsWith("19,27,29", dto.Bolas);
    }

    [Fact]
    public void Feed_ConCadenaDeEstadoRealDeMetronia_NoAvisaNiMarcaRecuperada() {
        // Las 18 bolas reales previas a esa cadena, en su orden de salida.
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulator(logger: logger);
        foreach (int bola in new[] { 68, 85, 30, 29, 63, 65, 48, 59, 22, 88, 25, 32, 80, 86, 35, 54, 47, 52 }) {
            acumulador.Feed(EventoDe($"*E{bola}#"));
        }
        string payload = new string(EstadoPartidaDecoderTests.CadenaRealMetronia.Split(' ')
            .Select(h => (char)Convert.ToByte(h, 16)).ToArray());

        acumulador.Feed(new TagEvent('e', payload));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Empty(logger.Warnings);
        Assert.Null(dto!.Reclamacion);
        Assert.Equal(18, dto.Extracciones);
    }

    [Fact]
    public void Feed_ConBolaRepetida_LaIgnoraYAvisa() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulator(logger: logger);

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*E20#"));
        acumulador.Feed(EventoDe("*E10#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal("10,20", dto!.Bolas);
        Assert.Equal(2, dto.Extracciones);
        Assert.Contains(logger.Warnings, w => w.Contains("Bola 10 repetida", StringComparison.Ordinal));
    }

    [Fact]
    public void Feed_ConBolaBorradaYVueltaARecibir_LaAceptaSinAviso() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulator(logger: logger);

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*Z10#"));
        acumulador.Feed(EventoDe("*E10#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal("10", dto!.Bolas);
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void Feed_ConLineaYBingoCantadosIncorrectamente_NoDejaCartonGanadorFijado() {
        var dto = FeedEjemplo(CreateAccumulator());

        Assert.Null(dto.CartLinea);
        Assert.Equal(0, dto.NumLineas ?? 0);
        Assert.Null(dto.CartBingo);
        Assert.Equal(0, dto.NumBingos ?? 0);
    }

    [Fact]
    public void Feed_ConCodigoDePremioMapeado_AsignaAlIndiceConfigurado() {
        var settings = new TagProtocolSettings();

        var dto = FeedEjemplo(CreateAccumulator(settings));

        // Céntimos (K2) -> euros, igual que Precio. R ya no se mapea (el
        // operador de la sala confirmó "R ignorar" el 2026-10-14, tercera
        // ronda) aunque EjemploPartida todavía incluye "*R9165#" de cuando
        // se diseñó este test sin datos reales.
        Assert.Equal(5.88m, dto.Premios[settings.PremioCodeMap["L"]]);
        Assert.Equal(7.69m, dto.Premios[settings.PremioCodeMap["B"]]);
    }

    [Fact]
    public void Feed_ConCantoCorrectoNoDesmentido_DejaElCartonGanadorFijado() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E10#"));
        // El primer dígito es el tipo de línea (fila del cartón), no forma
        // parte del número de cartón — confirmado con tickets reales
        // (*D12363# de una partida real == cartón 2363 en el ticket impreso).
        acumulador.Feed(EventoDe("*D1555#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("555", dto!.CartLinea);
        Assert.Equal(1, dto.NumLineas);
        Assert.Equal(1, dto.BolaLinea);
    }

    [Fact]
    public void Feed_ConDosBingosEnLaMismaPartida_GuardaAmbosCartones() {
        // Confirmado con un ticket real (partida 6 de "7 partidas Metronia"):
        // puede haber más de un cartón de bingo válido en la misma partida.
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*H2891#"));
        acumulador.Feed(EventoDe("*H3468#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("2891,3468", dto!.CartBingo);
        Assert.Equal(2, dto.NumBingos);
    }

    [Fact]
    public void Feed_ConDecimalesImposiblesPorRuido_AsumeDosYNoContaminaLaSiguiente() {
        // *K99# hacía desbordar 10^K en Finalizar() antes de vaciar la partida:
        // la siguiente heredaba sus bolas.
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*T1#"));
        acumulador.Feed(EventoDe("*K99#"));
        acumulador.Feed(EventoDe("*C200#"));
        acumulador.Feed(EventoDe("*E5#"));
        var primera = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(primera);
        Assert.Null(primera!.NumDecimales); // como sin K: FilaHistorico guarda 2
        Assert.Equal(2.00m, primera.Precio);

        acumulador.Feed(EventoDe("*T2#"));
        acumulador.Feed(EventoDe("*E7#"));
        var segunda = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(segunda);
        Assert.Equal(2, segunda!.PartidaDia);
        Assert.Equal("7", segunda.Bolas);
    }

    [Fact]
    public void Feed_ConCamposConfirmadosPorTicketsReales_LosMapeaCorrectamente() {
        // Reproduce la cabecera real de la partida 1 de "7 partidas Metronia"
        // (sin empalme de serie), cruzada contra el ticket impreso por la
        // máquina para esa misma partida.
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*K2#"));
        acumulador.Feed(EventoDe("*P2051#"));
        acumulador.Feed(EventoDe("*U2800#"));
        acumulador.Feed(EventoDe("*X00179689#"));
        acumulador.Feed(EventoDe("*J3864#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal(2, dto!.NumDecimales);
        Assert.Equal(2051, dto.Del1);
        Assert.Equal(2800, dto.Al1);
        Assert.Equal(179689, dto.Serie1);
        Assert.Null(dto.Serie2);
        Assert.Equal("EB", dto.Letra1);
        Assert.Null(dto.Letra2); // sin empalme, no se duplica la letra
    }

    [Fact]
    public void Feed_ConEmpalmeDeSerie_AsignaLaMismaLetraALasDosSeries() {
        // Confirmado con el ticket de la partida 4 ("7 partidas Metronia"):
        // dos series del mismo tipo de edición ("EB-00179689"/"EB-00179690").
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*X00179689,00179690#"));
        acumulador.Feed(EventoDe("*J3864#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal(179689, dto!.Serie1);
        Assert.Equal(179690, dto.Serie2);
        Assert.Equal("EB", dto.Letra1);
        Assert.Equal("EB", dto.Letra2);
    }

    [Fact]
    public void Feed_TrasFinalizarUnaPartida_ReinicializaElEstadoParaLaSiguiente() {
        var acumulador = CreateAccumulator();
        FeedEjemplo(acumulador);

        var resultado = acumulador.Feed(EventoDe("*C500#"));

        Assert.Null(resultado); // la nueva partida empieza limpia, aún acumulando
    }

    // Hora local fija para los tests (zona UTC para que GetLocalNow devuelva tal cual).
    private sealed class RelojFijo(DateTime hora) : TimeProvider {
        public DateTime Hora { get; set; } = hora;
        public override DateTimeOffset GetUtcNow() => new(Hora, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public void Feed_ConTextoDeTicketEnMitadDePartida_NoPisaLaCabecera() {
        // Terrassa, 2026-12-03: por la línea llega también el ticket de premio,
        // con "*P.LINEA:", "*PREMIOS:" y "*TOTAL:". Antes ponían a 0 el número
        // de partida y Del1, y la partida se cerraba como "sin T".
        var reloj = new RelojFijo(new DateTime(2026, 12, 3, 10, 17, 0));
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        foreach (string frame in new[] { "*K2#", "*T7#", "*C200#", "*P1#", "*U50#", "*V50#", "*X12#", "*E70#" })
            acumulador.Feed(EventoDe(frame));
        reloj.Hora = new DateTime(2026, 12, 3, 10, 30, 0);
        foreach (string frame in new[] { "*P.LINEA:       0#", "*PREMIOS:#", "*TOTAL:#", "*C1,50#", "*X#" })
            Assert.Null(acumulador.Feed(EventoDe(frame)));
        acumulador.Feed(EventoDe("*E76#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal(7, dto!.PartidaDia);
        Assert.Equal("10:17:00", dto.HoraVenta);
        Assert.Equal(1, dto.Del1);
        Assert.Equal(50, dto.Al1);
        Assert.Equal(2m, dto.Precio);
        Assert.Equal(12, dto.Serie1);
        Assert.Null(dto.Reclamacion);
    }

    [Fact]
    public void Feed_ConCantosDeLineaYBingo_GuardaLaHoraDeCadaCanto() {
        var reloj = new RelojFijo(new DateTime(2026, 10, 30, 18, 0, 0));
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        acumulador.Feed(EventoDe("*T5#"));
        acumulador.Feed(EventoDe("*L9000#"));  // importes: no marcan ninguna hora
        acumulador.Feed(EventoDe("*B75000#"));
        acumulador.Feed(EventoDe("*E10#"));
        reloj.Hora = new DateTime(2026, 10, 30, 18, 5, 10);
        acumulador.Feed(EventoDe("*D12363#"));
        reloj.Hora = new DateTime(2026, 10, 30, 18, 6, 0);
        acumulador.Feed(EventoDe("*D22940#")); // segundo ganador: se queda la hora del primero
        acumulador.Feed(EventoDe("*H#"));
        reloj.Hora = new DateTime(2026, 10, 30, 18, 12, 30);
        acumulador.Feed(EventoDe("*H2264#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal("18:00:00", dto!.HoraVenta);
        Assert.Equal("18:05:10", dto.HoraLinea);
        Assert.Equal("18:12:30", dto.HoraBingo);
    }

    [Fact]
    public void Feed_ConCantoErroneoYSinOtroGanador_BorraLaHora() {
        var reloj = new RelojFijo(new DateTime(2026, 10, 30, 18, 0, 0));
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        acumulador.Feed(EventoDe("*T5#"));
        acumulador.Feed(EventoDe("*D1717#"));
        acumulador.Feed(EventoDe("*u1717#"));
        acumulador.Feed(EventoDe("*H1400#"));
        acumulador.Feed(EventoDe("*h1400#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Null(dto!.HoraLinea);
        Assert.Null(dto.HoraBingo);
    }

    [Fact]
    public void Feed_ConEventoT_AsignaFechaYHorasDeVentaYCierreAlInicio() {
        var inicio = new DateTime(2026, 10, 30, 17, 45, 12);
        var reloj = new RelojFijo(inicio);
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        acumulador.Feed(EventoDe("*T1234#"));
        acumulador.Feed(EventoDe("*E5#"));
        reloj.Hora = new DateTime(2026, 10, 30, 17, 51, 40);
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal(inicio, dto!.Fecha);
        Assert.Equal("17:45:12", dto.HoraVenta);
        Assert.Equal("17:45:12", dto.HoraCierre);
        // HORA_FIN y la fecha de sesión: las del cierre (*F#), según el reloj.
        Assert.Equal("17:51:40", dto.HoraFin);
        Assert.Equal("2026-10-30", dto.FechaSesion);
    }

    [Fact]
    public void Feed_SinEventoT_NoTieneFechaNiHorasDeInicio() {
        var acumulador = CreateAccumulatorSinT();

        acumulador.Feed(EventoDe("*E5#"));
        acumulador.Feed(EventoDe("*F#"));
        var recuperada = acumulador.Feed(EventoDe("*T8#"));

        Assert.Null(recuperada!.Fecha);
        Assert.Null(recuperada.HoraVenta);
        Assert.Null(recuperada.HoraCierre);
    }

    [Fact]
    public void Feed_ConMetronia_IgnoraZyY() {
        var acumulador = CreateAccumulator(); // Fabricante por defecto: Metronia

        acumulador.Feed(EventoDe("*X00179689#"));
        acumulador.Feed(EventoDe("*z272327#"));
        acumulador.Feed(EventoDe("*y272328#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal(179689, dto!.Serie1);
        Assert.Null(dto.Serie2);
    }

    [Fact]
    public void Feed_AsumeFechaSesionDeHoy() {
        var dto = FeedEjemplo(CreateAccumulator());

        Assert.Equal(SesionBingo.FechaDe(DateTime.Now).ToString("yyyy-MM-dd"), dto.FechaSesion);
    }

    // Las sesiones acaban a las 07:00: lo jugado de madrugada es de la sesión
    // del día anterior (salas, 2026-11-15: partidas 67-71 de 00:04 a 00:30).
    [Theory]
    [InlineData("2026-11-15 00:30:00", "2026-11-15 00:36:00", "2026-11-14")]
    [InlineData("2026-11-15 06:58:00", "2026-11-15 07:03:00", "2026-11-14")] // manda la T
    [InlineData("2026-11-15 07:00:00", "2026-11-15 07:05:00", "2026-11-15")]
    [InlineData("2026-11-15 17:08:00", "2026-11-15 17:14:00", "2026-11-15")]
    [InlineData("2026-11-15 23:58:00", "2026-11-16 00:04:00", "2026-11-15")]
    public void Feed_FechaSesion_SeCambiaALas7DeLaManana(string inicioT, string cierreF, string esperada) {
        var reloj = new RelojFijo(DateTime.Parse(inicioT, System.Globalization.CultureInfo.InvariantCulture));
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        acumulador.Feed(EventoDe("*T67#"));
        acumulador.Feed(EventoDe("*E5#"));
        reloj.Hora = DateTime.Parse(cierreF, System.Globalization.CultureInfo.InvariantCulture);
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal(esperada, dto!.FechaSesion);
        Assert.Equal(DateTime.Parse(inicioT, System.Globalization.CultureInfo.InvariantCulture), dto.Fecha); // FECHA no cambia
    }

    [Fact]
    public void Feed_PartidaSinTDeMadrugada_UsaElCierreParaLaSesion() {
        var reloj = new RelojFijo(new DateTime(2026, 11, 15, 0, 20, 0));
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        acumulador.Feed(EventoDe("*E5#"));
        acumulador.Feed(EventoDe("*F#"));
        var recuperada = acumulador.Feed(EventoDe("*T8#"));

        Assert.Equal("2026-11-14", recuperada!.FechaSesion);
    }

    [Fact]
    public void Feed_ConHoraCambioSesionConfigurada_LaRespeta() {
        var reloj = new RelojFijo(new DateTime(2026, 11, 15, 0, 30, 0));
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings { HoraCambioSesion = TimeSpan.Zero }), reloj);

        acumulador.Feed(EventoDe("*T1#"));
        acumulador.Feed(EventoDe("*E5#"));

        Assert.Equal("2026-11-15", acumulador.Feed(EventoDe("*F#"))!.FechaSesion);
    }

    [Fact]
    public void Feed_ConCodigoT_UsaElValorRecibido() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*T42#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal(42, dto!.PartidaDia);
    }

    [Fact]
    public void Feed_ConDobleFDeMcb_IgnoraElSegundoF() {
        var acumulador = CreateAccumulatorSinT();

        acumulador.Feed(EventoDe("*T3#"));
        acumulador.Feed(EventoDe("*E10#"));
        var partida = acumulador.Feed(EventoDe("*F#"));
        acumulador.Feed(EventoDe("*f#"));
        var segundoF = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal(3, partida!.PartidaDia);
        Assert.Null(segundoF);
    }

    [Fact]
    public void Feed_ConCapturaRealDeMcb_DevuelveSoloLasOncePartidas() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulatorSinT(new TagProtocolSettings { Fabricante = Fabricante.MCB }, logger);

        var partidas = ReproducirCaptura(acumulador, LeerCaptura("Volcado MCB.txt"));

        Assert.Equal(Enumerable.Range(1, 11), partidas.Select(p => p.PartidaDia));
        Assert.DoesNotContain(logger.Warnings, w => w.Contains("estado de partida"));

        // Bola plus (*E101#): en PREMIO17, las bolas salidas en ese momento.
        Assert.Equal(new decimal?[] { null, 41, null, 6, null, null, 57, 26, null, 6, null },
            partidas.Select(p => p.Premios[16]));

        // VENTA = VENDIDOS x PRECIO (2,00 en todas las partidas de la captura).
        Assert.Equal(new[] { 400m, 200m, 100m, 500m, 1628m, 2200m, 3300m, 7128m, 2228m, 7728m, 2700m },
            partidas.Select(p => p.Venta));

        // MCB manda la serie en *z# (serie 1) y *y# (serie 2 si hay empalme).
        Assert.Equal(new int?[] { 272327, 272327, 272327, 272327, 272327, 272328, 272328, 272328, 272329, 272330, 272331 },
            partidas.Select(p => p.Serie1));
        Assert.Equal(new int?[] { null, null, null, null, 272328, null, null, 272329, 272330, 272331, null },
            partidas.Select(p => p.Serie2));
        // La letra de la serie (J3864 -> EB) también va a la segunda serie cuando la hay.
        Assert.All(partidas, p => Assert.Equal("EB", p.Letra1));
        Assert.Equal("EB", partidas[4].Letra2);
        Assert.Null(partidas[5].Letra2);
        // La 11 se cierra sin ninguna bola (la captura acaba ahí), pero con su T.
        Assert.All(partidas.Take(10), p => Assert.NotNull(p.Bolas));
        Assert.Null(partidas[10].Bolas);
    }

    private static List<HistoricoDto> ReproducirCaptura(PartidaAccumulator acumulador, string captura) {
        var partidas = new List<HistoricoDto>();
        foreach (string trozo in captura.Split('#')) {
            foreach (string fragmento in TagEventParser.Trocear(trozo).Eventos) {
                var evt = TagEventParser.Parse(fragmento);
                if (evt == null) continue;
                var dto = acumulador.Feed(evt.Value);
                if (dto != null) partidas.Add(dto);
            }
        }
        return partidas;
    }

    // Las capturas son texto UTF-8 de los bytes leídos como Windows-1252: se
    // deshace eso para tener cada byte original como un char, igual que lo
    // entrega el puerto serie con Encoding.Latin1 (load-bearing para 'e').
    private static string LeerCaptura(string nombre) {
        string texto = File.ReadAllText(Path.Combine(DirectorioDeEsteFichero(), "..", "Gregal", "Docs", nombre));
        byte[] bytes = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(texto);
        return System.Text.Encoding.Latin1.GetString(bytes);
    }

    private static string LeerCapturaMetronia() => LeerCaptura("Volcado Metronia.txt");

    [Fact]
    public void Feed_ConCapturaRealDeMetronia_DevuelveLasSietePartidasSinRecuperar() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var partidas = ReproducirCaptura(CreateAccumulatorSinT(logger: logger), LeerCapturaMetronia());

        Assert.Equal(Enumerable.Range(1, 7), partidas.Select(p => p.PartidaDia));
        Assert.DoesNotContain(logger.Warnings, w => w.Contains("estado de partida"));
        Assert.All(partidas, p => Assert.Null(p.Reclamacion));
    }

    [Fact]
    public void Feed_ConCapturaDeMetroniaEmpezadaAMitadDePartida_RecuperaLaPartidaUnoAlLlegarT2() {
        string captura = LeerCapturaMetronia();
        var completa = ReproducirCaptura(CreateAccumulatorSinT(), captura);

        // Empezamos a escuchar justo en la 10ª bola de la partida 1: se pierden
        // T1, la cabecera (precio, cartones, premios) y las 9 primeras *E#.
        int corte = System.Text.RegularExpressions.Regex.Matches(captura, @"\*E\d+#")[9].Index;
        var partidas = ReproducirCaptura(CreateAccumulatorSinT(), captura[corte..]);

        Assert.Equal(Enumerable.Range(1, 7), partidas.Select(p => p.PartidaDia));
        var recuperada = partidas[0];
        // Las 9 bolas anteriores vuelven gracias a la cadena de estado 'e'
        // (en otro orden), y se marca en RECLAMACION.
        Assert.Equal(completa[0].Extracciones, recuperada.Extracciones);
        Assert.Equal(completa[0].Bolas!.Split(',').Order(), recuperada.Bolas!.Split(',').Order());
        Assert.Equal("PARTIDA A MEDIAS: Nº DEDUCIDO, SIN CABECERA, BOLAS APROX.", recuperada.Reclamacion);
        Assert.All(partidas.Skip(1), p => Assert.Null(p.Reclamacion));
        Assert.Equal(completa[0].CartBingo, recuperada.CartBingo);
        Assert.Equal(0m, recuperada.Precio); // la cabecera no se puede recuperar
        Assert.Equal(completa.Skip(1).Select(p => p.Bolas), partidas.Skip(1).Select(p => p.Bolas));
    }

    private static string DirectorioDeEsteFichero([System.Runtime.CompilerServices.CallerFilePath] string ruta = "") =>
        Path.GetDirectoryName(ruta)!;

    [Fact]
    public void Feed_SinCodigoT_EsperaALaSiguienteTYSeGuardaComoLaAnterior() {
        var acumulador = CreateAccumulatorSinT();

        // La captura empieza a mitad de partida: no llegó su *T#.
        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*E20#"));
        Assert.Null(acumulador.Feed(EventoDe("*F#")));
        acumulador.Feed(EventoDe("*f#"));

        var recuperada = acumulador.Feed(EventoDe("*T7#"));

        Assert.NotNull(recuperada);
        Assert.Equal(6, recuperada!.PartidaDia);
        Assert.Equal("10,20", recuperada.Bolas);
        Assert.Equal("PARTIDA A MEDIAS: Nº DEDUCIDO, SIN CABECERA", recuperada.Reclamacion);

        // La partida 7 sigue su curso con normalidad.
        acumulador.Feed(EventoDe("*E5#"));
        var siguiente = acumulador.Feed(EventoDe("*F#"));
        Assert.Equal(7, siguiente!.PartidaDia);
        Assert.Equal("5", siguiente.Bolas);
        Assert.Null(siguiente.Reclamacion);
    }

    [Fact]
    public void Feed_SinCodigoTYSiguienteT1_DescartaLaPartidaConAviso() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulatorSinT(logger: logger);

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*F#"));
        var resultado = acumulador.Feed(EventoDe("*T1#"));

        Assert.Null(resultado);
        Assert.Contains(logger.Warnings, w => w.Contains("Se descarta la partida sin T") && w.Contains("10"));
    }

    [Fact]
    public void Feed_ConFPerdidoYLlegaF_CierraLaPartida() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulatorSinT(logger: logger);

        acumulador.Feed(EventoDe("*T4#"));
        acumulador.Feed(EventoDe("*E10#"));
        // Se pierde el *F#; lo siguiente es el *f# de entre partidas.
        var dto = acumulador.Feed(EventoDe("*f#"));

        Assert.Equal(4, dto!.PartidaDia);
        Assert.Equal("10", dto.Bolas);
        Assert.Contains(logger.Warnings, w => w.Contains("se perdió su *F#"));
        Assert.Null(acumulador.Feed(EventoDe("*f#"))); // los siguientes *f# no hacen nada
    }

    // Revisión de bolas de las salas (logs 2026-11-10/15): con el bombo entre
    // partidas, una bola y su *f#, otra y su *f#..., a veces varias seguidas.
    private static void FeedRevisionDeBolas(PartidaAccumulator acumulador, params int[][] tramos) {
        foreach (var tramo in tramos) {
            foreach (int bola in tramo) Assert.Null(acumulador.Feed(EventoDe($"*E{bola}#")));
            Assert.Null(acumulador.Feed(EventoDe("*f#")));
        }
    }

    [Fact]
    public void Feed_RevisionDeBolasAntesDeLaPrimera_SeDescartaSinAvisosYNoEntraEnLaPartida() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulatorSinT(logger: logger);

        FeedRevisionDeBolas(acumulador, [56], [66], [38, 61, 3], [64]);
        Assert.False(acumulador.HayPartidaEnCurso);

        Assert.Null(acumulador.Feed(EventoDe("*T1#")));
        acumulador.Feed(EventoDe("*E7#"));
        var partida = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal(1, partida!.PartidaDia);
        Assert.Equal("7", partida.Bolas);
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void Feed_RevisionDeBolasDelMismoDia_ResumeSoloConLaHora() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var reloj = new RelojFijo(new DateTime(2026, 11, 18, 16, 50, 0));
        var acumulador = new PartidaAccumulator(logger,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        FeedRevisionDeBolas(acumulador, [56]);
        reloj.Hora = new DateTime(2026, 11, 18, 17, 0, 50);
        FeedRevisionDeBolas(acumulador, [66]);
        acumulador.Feed(EventoDe("*T1#"));

        Assert.Contains(logger.Informations, i => i.StartsWith("Revisión de bolas de 16:50:00 a 17:00:50: 2 bolas"));
    }

    [Fact]
    public void Feed_RevisionDeBolasQuePasaDeUnDiaAOtro_ResumeConLaFecha() {
        // Blanes, 2026-11-17/18: Gregal no se apagó por la noche y la revisión de
        // cierre del 17 y la de apertura del 18 salieron en un solo resumen.
        var logger = new RecordingLogger<PartidaAccumulator>();
        var reloj = new RelojFijo(new DateTime(2026, 11, 17, 20, 21, 27));
        var acumulador = new PartidaAccumulator(logger,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        FeedRevisionDeBolas(acumulador, [56]);
        reloj.Hora = new DateTime(2026, 11, 18, 17, 0, 50);
        FeedRevisionDeBolas(acumulador, [66]);
        acumulador.Feed(EventoDe("*T1#"));

        Assert.Contains(logger.Informations,
            i => i.StartsWith("Revisión de bolas de 17/11/2026 20:21:27 a 18/11/2026 17:00:50: 2 bolas"));
    }

    // Revisión de bolas de Metronia (Terrassa, 2026-12-11): las 90 bolas
    // seguidas, como una partida, sin *T# y cerrada con *F#.
    private static void FeedRevisionMetronia(PartidaAccumulator acumulador) {
        foreach (int bola in Enumerable.Range(1, 90).Reverse())
            Assert.Null(acumulador.Feed(EventoDe($"*E{bola}#")));
        Assert.Null(acumulador.Feed(EventoDe("*F#")));
    }

    [Fact]
    public void Feed_RevisionDeBolasDeMetroniaCerradaConF_SeDescartaSinAvisos() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulatorSinT(logger: logger);

        FeedRevisionMetronia(acumulador);
        Assert.False(acumulador.HayPartidaEnCurso);   // no queda pendiente de la T

        Assert.Null(acumulador.Feed(EventoDe("*T1#")));
        acumulador.Feed(EventoDe("*E7#"));
        var partida = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal(1, partida!.PartidaDia);
        Assert.Equal("7", partida.Bolas);
        Assert.Empty(logger.Warnings);
        Assert.Contains(logger.Informations, i => i.Contains("90 bolas sueltas"));
    }

    [Fact]
    public void Feed_RevisionDeBolasDeMetroniaTrasReiniciarGregal_NoMachacaLaPartidaAnterior() {
        // Gregal recién arrancado a mitad de sesión (no sabe qué T llegaron):
        // antes, la revisión se guardaba como "la anterior a la T siguiente".
        var acumulador = CreateAccumulatorSinT();

        FeedRevisionMetronia(acumulador);

        Assert.Null(acumulador.Feed(EventoDe("*T8#")));   // nada que guardar como partida 7
    }

    [Fact]
    public void Feed_BolasSueltasJustoAntesDeLaT_NoEntranEnLaPartida() {
        var acumulador = CreateAccumulatorSinT();

        acumulador.Feed(EventoDe("*E73#"));        // sin *f# antes de la T
        Assert.Null(acumulador.Feed(EventoDe("*T1#")));
        acumulador.Feed(EventoDe("*E7#"));
        var partida = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal("7", partida!.Bolas);
    }

    [Fact]
    public void Feed_RevisionDeBolasAMitadDeSesion_NoMachacaLaPartidaAnterior() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulatorSinT(logger: logger);

        acumulador.Feed(EventoDe("*T30#"));
        acumulador.Feed(EventoDe("*E5#"));
        Assert.Equal(30, acumulador.Feed(EventoDe("*F#"))!.PartidaDia);
        acumulador.Feed(EventoDe("*f#"));

        FeedRevisionDeBolas(acumulador, [12], [44]);

        // Antes se guardaba la última bola suelta como partida 30.
        Assert.Null(acumulador.Feed(EventoDe("*T31#")));
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void Feed_PartidaSinTCuyoNumeroYaLlegoConSuT_SeDescartaConAviso() {
        var logger = new RecordingLogger<PartidaAccumulator>();
        var acumulador = CreateAccumulatorSinT(logger: logger);

        acumulador.Feed(EventoDe("*T5#"));
        acumulador.Feed(EventoDe("*E9#"));
        Assert.Equal(5, acumulador.Feed(EventoDe("*F#"))!.PartidaDia);

        // Bolas sin T cerradas con *F#: se esperaría guardarlas como T-1 = 5.
        acumulador.Feed(EventoDe("*E10#"));
        Assert.Null(acumulador.Feed(EventoDe("*F#")));

        Assert.Null(acumulador.Feed(EventoDe("*T6#")));
        Assert.Contains(logger.Warnings, w => w.Contains("ya llegó entera") && w.Contains('5'));
    }

    [Fact]
    public void Feed_PartidaConLaTPerdida_SeSigueGuardandoComoLaAnterior() {
        var acumulador = CreateAccumulatorSinT();

        acumulador.Feed(EventoDe("*T4#"));
        acumulador.Feed(EventoDe("*E9#"));
        acumulador.Feed(EventoDe("*F#"));

        // La partida 5 llega sin su *T# (perdida por el camino).
        acumulador.Feed(EventoDe("*E10#"));
        Assert.Null(acumulador.Feed(EventoDe("*F#")));

        var recuperada = acumulador.Feed(EventoDe("*T6#"));
        Assert.Equal(5, recuperada!.PartidaDia);
        Assert.Equal("10", recuperada.Bolas);
    }

    // Construye el payload binario del evento 'e' (sin "última bola") con las
    // bolas indicadas marcadas como salidas, igual que EstadoPartidaDecoderTests.
    private static string ConstruirPayloadEstadoPartida(IEnumerable<int> bolas) {
        var datos = new byte[14];
        datos[0] = 0x8D;
        foreach (int numero in bolas) {
            int idx = numero - 1;
            datos[(idx / 7) + 1] |= (byte)(1 << (idx % 7));
        }
        for (int i = 1; i <= 13; i++) datos[i] |= 0x80;

        int checksum = 0;
        for (int i = 1; i <= 13; i++) checksum += datos[i] & 0x7F;

        var payload = new char[16];
        for (int i = 0; i < 14; i++) payload[i] = (char)datos[i];
        payload[14] = (char)((checksum & 0xFF) | 0x80);
        payload[15] = (char)(((checksum >> 7) & 0xFF) | 0x80);

        return new string(payload);
    }

    [Fact]
    public void Feed_ConEventoEstadoPartida_IncorporaSoloLasBolasQueNoConociamos() {
        var acumulador = CreateAccumulator();

        // Nos conectamos a mitad de partida: ya vimos los *E# reales de 5 y 10...
        acumulador.Feed(EventoDe("*E5#"));
        acumulador.Feed(EventoDe("*E10#"));

        // ...llega un 'e' que dice que también han salido 5, 10 (ya las sabíamos), 20 y 30 (nuevas).
        acumulador.Feed(new TagEvent('e', ConstruirPayloadEstadoPartida(new[] { 5, 10, 20, 30 })));

        // La partida continúa con normalidad tras la reconciliación.
        acumulador.Feed(EventoDe("*E40#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("5,10,20,30,40", dto!.Bolas);
        Assert.Equal(5, dto.Extracciones);
        Assert.NotNull(dto.Reclamacion);
        Assert.Contains("RECUPERADA A MEDIAS", dto.Reclamacion);
    }

    [Fact]
    public void Feed_ConEventoEstadoPartidaQueNoAportaNada_NoMarcaLaPartidaComoRecuperada() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E5#"));
        // El 'e' solo confirma lo que ya sabíamos: no debería marcar nada.
        acumulador.Feed(new TagEvent('e', ConstruirPayloadEstadoPartida(new[] { 5 })));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("5", dto!.Bolas);
        Assert.Null(dto.Reclamacion);
    }

    // Secuencia real completa de la "Partida 1" de la captura "7 partidas
    // Metronia.txt" (2026-10-14), sin los eventos 'e' (snapshot binario — ver
    // nota en PartidaAccumulator.AplicarEstadoPartida sobre por qué no se
    // pueden reproducir fielmente desde esa captura de texto) ni los '*f#'
    // de relleno tras el *F# final. Los valores esperados salen del ticket
    // que la propia máquina imprimió para esta partida.
    private static readonly string[] Partida1Real = {
        "*K2#", "*T1#", "*L9000#", "*B75000#", "*C200#", "*P2051#", "*U2800#", "*V750#",
        "*X00179689#", "*J3864#", "*p500#", "*A15000#", "*M55#",
        "*E68#", "*º0#", "*E85#", "*º0#", "*E30#", "*º0#", "*E29#", "*º0#", "*E63#", "*º0#",
        "*E65#", "*º0#", "*E48#", "*º0#", "*E59#", "*º0#", "*E22#", "*º0#", "*E88#", "*º0#",
        "*E25#", "*º0#", "*E32#", "*º0#", "*E80#", "*º0#", "*E86#", "*º0#", "*E35#", "*º0#",
        "*E54#", "*º0#", "*E47#", "*º0#", "*E52#", "*º0#",
        "*Y#", "*D12363#", "*H#",
        "*E6#", "*º0#", "*E26#", "*º0#", "*E27#", "*º0#", "*E12#", "*º0#", "*E20#", "*º0#",
        "*E74#", "*º0#", "*E75#", "*º0#", "*E10#", "*º0#", "*E70#", "*º0#", "*E56#", "*º0#",
        "*E58#", "*º0#", "*E41#", "*º0#", "*E82#", "*º0#", "*E46#", "*º0#", "*E77#", "*º0#",
        "*E87#", "*º0#", "*E43#", "*º0#", "*E60#", "*º0#", "*E18#", "*º0#", "*E64#", "*º0#",
        "*E45#", "*º0#", "*E4#", "*º0#", "*E3#", "*º0#", "*E37#", "*º0#", "*E16#", "*º0#",
        "*E81#", "*º0#", "*E24#", "*º0#", "*E36#", "*º0#", "*E21#", "*º0#", "*E78#", "*º0#",
        "*E33#", "*º0#", "*E57#", "*º0#", "*E72#", "*º0#", "*E34#", "*º0#", "*E23#", "*º0#",
        "*E42#", "*º0#", "*E15#", "*º0#", "*E71#", "*º0#", "*E66#", "*º0#", "*E7#", "*º0#",
        "*E2#", "*º0#",
        "*Y#", "*H2264#", "*H#", "*F#"
    };

    [Fact]
    public void Feed_ConPartidaRealCompleta_CoincideConElTicketImpresoPorLaMaquina() {
        var acumulador = CreateAccumulator();

        HistoricoDto? dto = null;
        foreach (string frame in Partida1Real) {
            var resultado = acumulador.Feed(EventoDe(frame));
            if (resultado != null) dto = resultado;
        }

        Assert.NotNull(dto);
        Assert.Equal(1, dto!.PartidaDia);
        Assert.Equal(2, dto.NumDecimales);
        Assert.Equal(2m, dto.Precio); // *C200# = 200 céntimos
        Assert.Equal(750, dto.Vendidos);
        Assert.Equal(1500m, dto.Venta); // 750 cartones x 2,00
        Assert.Equal(2051, dto.Del1);
        Assert.Equal(2800, dto.Al1);
        Assert.Equal(179689, dto.Serie1);
        Assert.Equal("EB", dto.Letra1);

        var settings = new TagProtocolSettings();
        Assert.Equal(90m, dto.Premios[settings.PremioCodeMap["L"]]); // *L9000# = 9000 céntimos
        Assert.Equal(750m, dto.Premios[settings.PremioCodeMap["B"]]);
        Assert.Equal(150m, dto.Premios[settings.PremioCodeMap["A"]]);
        Assert.Equal(5m, dto.Premios[settings.PremioCodeMap["p"]]);

        Assert.Equal(59, dto.Extracciones);
        Assert.Equal(
            "68,85,30,29,63,65,48,59,22,88,25,32,80,86,35,54,47,52," +
            "6,26,27,12,20,74,75,10,70,56,58,41,82,46,77,87,43,60,18,64,45,4,3,37,16,81,24,36,21,78,33,57,72,34,23,42,15,71,66,7,2",
            dto.Bolas);

        Assert.Equal("2363", dto.CartLinea); // *D12363# -> tipo "1" + cartón "2363" (ticket: "2363-S")
        Assert.Equal(18, dto.BolaLinea);
        Assert.Equal(1, dto.NumLineas);

        Assert.Equal("2264", dto.CartBingo); // *H2264# (ticket: "2264-B")
        Assert.Equal(59, dto.BolaBingo);
        Assert.Equal(1, dto.NumBingos);

        Assert.Null(dto.Reclamacion); // sin reconexión a mitad de partida
    }

    [Fact]
    public void Feed_ConEventoEstadoPartidaCorrupto_SeIgnoraSinRomperLaPartida() {
        var acumulador = CreateAccumulator();
        string payload = ConstruirPayloadEstadoPartida(new[] { 5 });
        string corrupto = payload[..5] + (char)0x00 + payload[6..]; // rompe el checksum

        acumulador.Feed(EventoDe("*E1#"));
        acumulador.Feed(new TagEvent('e', corrupto));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("1", dto!.Bolas); // el evento 'e' corrupto no afectó a nada
        Assert.Null(dto.Reclamacion);
    }

    [Fact]
    public void Feed_ConEventoM_GuardaLaBolaTopeDePrimaComoPremio7SinDividirPorCentimos() {
        // Confirmado por el operador de la sala (2026-10-14): M es la "bola
        // tope de prima" y se guarda como PREMIO7 (Premios[6]) — a diferencia
        // del resto de premios de PremioCodeMap, es un número de bola, no un
        // importe en céntimos, así que no debe dividirse al finalizar.
        var acumulador = CreateAccumulator();
        var settings = new TagProtocolSettings();

        acumulador.Feed(EventoDe("*K2#"));
        acumulador.Feed(EventoDe("*M55#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal(55m, dto!.Premios[settings.PremioCodeMap["M"]]);
    }

    [Fact]
    public void Feed_ConEventoZ_BorraUnaBolaYaRegistrada() {
        // Confirmado por el operador de la sala: el borrado de una bola es el
        // código 'Z' (la documentación original decía 'X' por error de
        // transcripción). Sin tráfico real que lo confirme, se prueba aquí
        // con el comportamiento más simple: quita la bola de la lista como si
        // nunca hubiera llegado.
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E5#"));
        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*E15#"));
        acumulador.Feed(EventoDe("*Z10#")); // bola 10 mal leída, se borra
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("5,15", dto!.Bolas);
        Assert.Equal(2, dto.Extracciones);
    }

    [Fact]
    public void Feed_ConEventoZDeUnaBolaNoRegistrada_NoHaceNada() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E5#"));
        acumulador.Feed(EventoDe("*Z77#")); // nunca llegó la bola 77
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("5", dto!.Bolas);
        Assert.Equal(1, dto.Extracciones);
    }

    // Variante de protocolo confirmada por el operador de la sala (2026-10-14,
    // tercera ronda): un mismo código *Y<cartón># para línea y bingo, sin
    // dígito de tipo, distinguido por si ya llegó el *H# que marca la fase
    // de bingo. Convive con *D#/*H# (confirmado antes con tickets reales).

    [Fact]
    public void Feed_ConEventoYAntesDeLaFaseDeBingo_SeInterpretaComoLinea() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*Y2363#")); // todavía no ha llegado *H#
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("2363", dto!.CartLinea);
        Assert.Equal(1, dto.NumLineas);
        Assert.Null(dto.CartBingo);
    }

    [Fact]
    public void Feed_ConEventoYDespuesDeLaFaseDeBingo_SeInterpretaComoBingo() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*Y2363#")); // línea
        acumulador.Feed(EventoDe("*H#"));     // entra en fase de bingo
        acumulador.Feed(EventoDe("*E20#"));
        acumulador.Feed(EventoDe("*Y2264#")); // ahora es bingo
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("2363", dto!.CartLinea);
        Assert.Equal("2264", dto.CartBingo);
        Assert.Equal(1, dto.NumBingos);
    }

    // Secuencia real de MCB Blanes (captura 2026-10-29, partida 1): la línea
    // y el bingo llegan solo como *Y<cartón>#, precedidos de un *Y# suelto.
    [Fact]
    public void Feed_ConCantosConEventoY_GuardaLaHoraDeCadaCanto() {
        var reloj = new RelojFijo(new DateTime(2026, 10, 29, 17, 13, 30));
        var acumulador = new PartidaAccumulator(NullLogger<PartidaAccumulator>.Instance,
            new FakeMonitor<TagProtocolSettings>(new TagProtocolSettings()), reloj);

        acumulador.Feed(EventoDe("*T1#"));
        acumulador.Feed(EventoDe("*E26#"));
        acumulador.Feed(EventoDe("*Y#"));
        reloj.Hora = new DateTime(2026, 10, 29, 17, 15, 5);
        acumulador.Feed(EventoDe("*Y3383#"));
        acumulador.Feed(EventoDe("*H#"));
        acumulador.Feed(EventoDe("*E48#"));
        acumulador.Feed(EventoDe("*Y#"));
        reloj.Hora = new DateTime(2026, 10, 29, 17, 17, 40);
        acumulador.Feed(EventoDe("*Y3371#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal("3383", dto!.CartLinea);
        Assert.Equal("3371", dto.CartBingo);
        Assert.Equal("17:15:05", dto.HoraLinea);
        Assert.Equal("17:17:40", dto.HoraBingo);
    }

    [Fact]
    public void Feed_ConEventoYSinValor_NoTieneEfectoEnElDto() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E10#"));
        acumulador.Feed(EventoDe("*Y#")); // "entrando en comprobación"
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Null(dto!.CartLinea);
        Assert.Null(dto.CartBingo);
    }

    [Fact]
    public void Feed_ConJConBasuraTrasLosCuatroDigitos_IgnoraElResto() {
        // Confirmado por el operador: J puede llevar basura detrás de los 4
        // dígitos de longitud de serie, p.ej. "386400001&BIPLUSE1.255".
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*X179689#"));
        acumulador.Feed(EventoDe("*J386400001&BIPLUSE1.255#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("EB", dto!.Letra1);
    }

    [Fact]
    public void Feed_ConBolaFueraDeRango_SeIgnoraComoRuido() {
        var acumulador = CreateAccumulator();

        acumulador.Feed(EventoDe("*E45#"));
        acumulador.Feed(EventoDe("*E91#"));
        acumulador.Feed(EventoDe("*E0#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal("45", dto!.Bolas);
        Assert.Equal(1, dto.Extracciones);
        Assert.Null(dto.Premios[16]);
    }

    [Fact]
    public void Feed_ConBolaPlus_NoCuentaComoBolaYAnotaEnPremio17LasBolasSalidas() {
        var acumulador = CreateAccumulator(); // sin *K#: se asumen 2 decimales

        acumulador.Feed(EventoDe("*E45#"));
        acumulador.Feed(EventoDe("*E7#"));
        acumulador.Feed(EventoDe("*E101#")); // bola plus tras 2 bolas
        acumulador.Feed(EventoDe("*E20#"));
        acumulador.Feed(EventoDe("*E101#")); // repetida: vale la primera
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.Equal("45,7,20", dto!.Bolas);
        Assert.Equal(3, dto.Extracciones);
        Assert.Equal(2m, dto.Premios[16]); // PREMIO17, sin dividir entre 100
    }

    // Confirmado (2026-10-14, cuarta ronda): hay dos fabricantes distintos
    // (Metronia y MCB) con protocolos parecidos. En MCB, A/M/p no llevan un
    // valor fiable (aparecen como ruido constante); en Metronia sí (ver
    // Feed_ConPartidaRealCompleta...). Se elige con TagProtocolSettings.Fabricante.
    [Fact]
    public void Feed_ConFabricanteMcb_IgnoraAMyPAunqueEstenEnElMapa() {
        var settings = new TagProtocolSettings { Fabricante = Fabricante.MCB }; // mapa por defecto, con p/A/M
        var acumulador = CreateAccumulator(settings);

        acumulador.Feed(EventoDe("*L2400#"));
        acumulador.Feed(EventoDe("*A15000#"));
        acumulador.Feed(EventoDe("*M55#"));
        acumulador.Feed(EventoDe("*p38000#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal(24m, dto!.Premios[settings.PremioCodeMap["L"]]);
        Assert.Null(dto.Premios[settings.PremioCodeMap["A"]]);
        Assert.Null(dto.Premios[settings.PremioCodeMap["M"]]);
        Assert.Null(dto.Premios[settings.PremioCodeMap["p"]]);
    }

    [Fact]
    public void Feed_ConAoMNoConfiguradosEnEstaSala_SeIgnoranEnSilencio() {
        var settingsEstiloMcb = new TagProtocolSettings {
            PremioCodeMap = new Dictionary<string, int> { ["L"] = 0, ["B"] = 1 }
        };
        var acumulador = CreateAccumulator(settingsEstiloMcb);

        acumulador.Feed(EventoDe("*L2400#"));
        acumulador.Feed(EventoDe("*A000#"));
        acumulador.Feed(EventoDe("*M0#"));
        acumulador.Feed(EventoDe("*p38000#"));
        var dto = acumulador.Feed(EventoDe("*F#"));

        Assert.NotNull(dto);
        Assert.Equal(24m, dto!.Premios[0]); // L sí está configurado en esta sala
        Assert.Equal(1, dto.Premios.Count(p => p.HasValue)); // A/M/p no escriben nada
    }
}
