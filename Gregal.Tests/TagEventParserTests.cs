using Gregal.Protocolo.Parsing;

namespace Gregal.Tests;

public class TagEventParserTests {
    [Theory]
    [InlineData("\u0000", true)]
    [InlineData("\u0001\u0002\u007F", true)]
    [InlineData("", false)]
    [InlineData("\u0000E19", false)] // un evento con el '*' perdido deja letras/cifras
    public void SoloControl_SoloConBytesDeControl(string texto, bool esperado) {
        Assert.Equal(esperado, TagEventParser.SoloControl(texto));
    }

    [Fact]
    public void Visible_EscribeLosBytesDeControlEnHexadecimal() {
        Assert.Equal(@"\x00E1\x7F", TagEventParser.Visible("\u0000E1\u007F"));
    }

    // Trozo real de Terrassa (2026-12-03), recortado: un ticket de premio
    // ESC/POS colado en la línea del protocolo.
    private const string TicketDeImpresora =
        "\u001B@\u001B!\u0000\u001B!\u0010*********\u001B! \n\u001B! *!   GRAN BINGO RUBÍ   ! \n" +
        "*P.LINEA:       0\u001B! \n*TOTAL:\u001B! \n\n\n\ni";

    [Fact]
    public void EsTextoDeImpresora_ReconoceElTicketPeroNoLosEventos() {
        Assert.True(TagEventParser.EsTextoDeImpresora(TicketDeImpresora));
        Assert.False(TagEventParser.EsTextoDeImpresora("*E19"));
        Assert.False(TagEventParser.EsTextoDeImpresora("*e\u00C0\u00C0\u00E1")); // 'e' binario: bytes >= 0x80
    }

    [Fact]
    public void EventosTrasTextoDeImpresora_DescartaElTicket() {
        var troceo = TagEventParser.Trocear(TicketDeImpresora);

        Assert.Empty(TagEventParser.EventosTrasTextoDeImpresora(troceo.Eventos));
    }

    [Fact]
    public void EventosTrasTextoDeImpresora_ConservaUnEventoPegadoAlFinal() {
        // Si se pierde el '#' de después del ticket, el evento siguiente
        // llega en el mismo trozo.
        var troceo = TagEventParser.Trocear(TicketDeImpresora + "*F");

        Assert.Equal(new[] { "*F" }, TagEventParser.EventosTrasTextoDeImpresora(troceo.Eventos));
    }

    [Fact]
    public void Parse_ConCodigoYValor_SeparaCorrectamente() {
        var evt = TagEventParser.Parse("*E19");

        Assert.NotNull(evt);
        Assert.Equal('E', evt!.Value.Code);
        Assert.Equal("19", evt.Value.Value);
    }

    [Fact]
    public void Parse_SinValor_DevuelveValorVacio() {
        var evt = TagEventParser.Parse("*D");

        Assert.NotNull(evt);
        Assert.Equal('D', evt!.Value.Code);
        Assert.Equal(string.Empty, evt.Value.Value);
    }

    [Fact]
    public void Parse_SinAsteriscoInicial_FuncionaIgual() {
        var evt = TagEventParser.Parse("F");

        Assert.NotNull(evt);
        Assert.Equal('F', evt!.Value.Code);
        Assert.Equal(string.Empty, evt.Value.Value);
    }

    [Fact]
    public void Trocear_RecuperaElEventoFTrasUnDelimitadorPerdido() {
        var troceo = TagEventParser.Trocear("*H4000sdajfhg*F");

        Assert.Null(troceo.Basura);
        Assert.Equal(new[] { "*H4000sdajfhg", "*F" }, troceo.Eventos);
    }

    [Fact]
    public void Trocear_DescartaLaColaAnteriorAlPrimerAsterisco() {
        var troceo = TagEventParser.Trocear("sdajfhg*F");

        Assert.Equal("sdajfhg", troceo.Basura);
        Assert.Equal(new[] { "*F" }, troceo.Eventos);
    }

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("   ")]
    public void Parse_SinContenidoUtil_DevuelveNull(string rawFragment) {
        Assert.Null(TagEventParser.Parse(rawFragment));
    }
}
