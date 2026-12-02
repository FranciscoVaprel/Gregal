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
