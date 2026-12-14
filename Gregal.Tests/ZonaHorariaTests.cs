using Gregal.Diagnostics;

namespace Gregal.Tests;

public class ZonaHorariaTests {
    // Ids de Windows (los PCs de las salas son Windows).
    [Theory]
    [InlineData("Romance Standard Time", true)]        // (UTC+01:00) Bruselas, Copenhague, Madrid, París
    [InlineData("W. Europe Standard Time", true)]      // misma hora que Madrid
    [InlineData("Pacific Standard Time", false)]       // la de fábrica en Terrassa, 2026-12-11
    [InlineData("GMT Standard Time", false)]           // Londres / Canarias
    [InlineData("UTC", false)]
    public void EsLaDeEspaña_SegunLaZona(string id, bool esperado) {
        Assert.Equal(esperado, ZonaHoraria.EsLaDeEspaña(TimeZoneInfo.FindSystemTimeZoneById(id)));
    }
}
