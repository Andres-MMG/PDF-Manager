using PdfManager.Core;

namespace PdfManager.Tests;

public sealed class ChileanIdNameTests
{
    [Fact]
    public void TryExtract_RecognizesACardHeadingPrintedAcrossTwoLines()
    {
        const string text = "CÉDULA DE\nIDENTIDAD\nAPELLIDOS\nEjemplo\nPrueba\nNOMBRES\nAlba Luz\nNACIONALIDAD\nCHILENA";

        Assert.Equal("Alba Luz Ejemplo Prueba", ChileanIdName.TryExtract(text));
    }

    [Theory]
    [InlineData("ALBA ESTRELLA", "EJEMPLO<PRUEBA<<ALBA<ESTRELLA<", "ALBA ESTRELLA EJEMPLO PRUEBA")]
    [InlineData("ALEJANDRA ESTRELLA", "EJEMPLO<PRUEBA<<ALEJANDRA<ESTR", "ALEJANDRA ESTRELLA EJEMPLO PRUEBA")]
    [InlineData("ALEJANDRA ESTRELLA", "EJEMPLO<PRUEBA<<ALEJANDRALESTR", "ALEJANDRA ESTRELLA EJEMPLO PRUEBA")]
    [InlineData("ALEJANDRA ESTRELLA", "EJEMPLO<PRUEBA<<ALEJANDRA<ESTX", null)]
    public void ConfirmPrintedName_ChecksTheCompleteOrTruncatedMachineLine(string names, string machineLine, string? expected)
    {
        Assert.Equal(expected, ChileanIdName.ConfirmPrintedName(machineLine, "EJEMPLO", "PRUEBA", names));
    }

    [Fact]
    public void TryExtract_ReturnsNamesAndSurnamesFromChileanIdLabels()
    {
        const string text = "REPUBLICA DE CHILE\nCEDULA DE IDENTIDAD\nNOMBRES\nMaría José\nAPELLIDOS\nGonzález Fuentes\nRUN 12.345.678-9";

        Assert.Equal("María José González Fuentes", ChileanIdName.TryExtract(text));
    }

    [Fact]
    public void TryExtract_PreservesCompoundSurnamesAndAccents()
    {
        const string text = "CÉDULA DE IDENTIDAD\nNOMBRES: Ana María\nAPELLIDOS: De la Cruz Ñanculef\nNACIONALIDAD: CHILENA";

        Assert.Equal("Ana María De la Cruz Ñanculef", ChileanIdName.TryExtract(text));
    }

    [Fact]
    public void TryExtract_CollectsStackedSurnamesUntilTheNextField()
    {
        const string text = "CEDULA DE IDENTIDAD\nNOMBRES\nBruno\nAPELLIDOS\nRuth\nPérez\nNACIONALIDAD\nCHILENA";

        Assert.Equal("Bruno Ruth Pérez", ChileanIdName.TryExtract(text));
    }

    [Fact]
    public void TryExtract_CombinesSeparatelyLabeledSurnames()
    {
        const string text = "CEDULA DE IDENTIDAD\nNOMBRES\nMaría José\nPRIMER APELLIDO\nGonzález\nSEGUNDO APELLIDO\nFuentes\nNACIONALIDAD\nCHILENA";

        Assert.Equal("María José González Fuentes", ChileanIdName.TryExtract(text));
    }

    [Fact]
    public void TryExtract_ReturnsNullWhenTheIdentityCardLabelsAreAbsent()
    {
        const string text = "Contrato de arriendo\nNombre del propietario: María González\nDirección: Santiago";

        Assert.Null(ChileanIdName.TryExtract(text));
    }

    [Fact]
    public void TryExtract_ReturnsNullWhenTheNameCandidateContainsAnIdentifier()
    {
        const string text = "CEDULA DE IDENTIDAD\nNOMBRES: MARIA 12.345.678-9\nAPELLIDOS: GONZALEZ";

        Assert.Null(ChileanIdName.TryExtract(text));
    }

    [Fact]
    public void TryExtract_ReturnsNullWhenTheCardHasNoCompleteName()
    {
        const string text = "CEDULA DE IDENTIDAD\nNOMBRES: María\nAPELLIDOS:\nFECHA DE NACIMIENTO: 01 ENE 1990";

        Assert.Null(ChileanIdName.TryExtract(text));
    }
}
