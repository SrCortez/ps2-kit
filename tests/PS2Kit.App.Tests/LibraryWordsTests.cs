using PS2Kit.App.Services;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.Tests;

/// <summary>On the network library no failure nor space check speaks of a pendrive.</summary>
public sealed class LibraryWordsTests
{
    [Theory]
    [InlineData("Falta espaço: o pendrive tem 2 GB. Libere espaço ou escolha outro pendrive.",
        "Falta espaço: a biblioteca de rede tem 2 GB. Libere espaço ou escolha outra biblioteca de rede.")]
    [InlineData("Feche o que estiver usando o pendrive e tente de novo.", "Feche o que estiver usando a biblioteca de rede e tente de novo.")]
    [InlineData("O pendrive não está mais conectado.", "A biblioteca de rede não está mais conectada.")]
    [InlineData("O pendrive não foi encontrado. Ponha o pendrive de volta.", "A biblioteca de rede não foi encontrada. Ponha a biblioteca de rede de volta.")]
    [InlineData("Já existe no pendrive escolhido.", "Já existe na biblioteca de rede escolhida.")]
    [InlineData("A pasta fica fora do pendrive verificado.", "A pasta fica fora da biblioteca de rede verificada.")]
    [InlineData("Copie para o pendrive.", "Copie para a biblioteca de rede.")]
    [InlineData("Use um pendrive para isso.", "Use um pendrive para isso.")]
    public void Pendrive_becomes_the_network_library(string from, string to) => Assert.Equal(to, LibraryWords.Fix(from));

    [Theory]
    [InlineData("Not enough space: the USB drive has 2 GB. Free up space or choose another USB drive.",
        "Not enough space: the network library has 2 GB. Free up space or choose another network library.")]
    [InlineData("This file is not inside the chosen USB drive. Check this USB drive.",
        "This file is not inside the chosen network library. Check this network library.")]
    [InlineData("The USB drive was not found. Your USB drive is gone.", "The network library was not found. Your network library is gone.")]
    [InlineData("Use a USB drive for that.", "Use a USB drive for that.")]
    public void In_english_the_usb_drive_becomes_the_network_library(string from, string to) =>
        Assert.Equal(to, LibraryWords.Fix(from, Language.English));

    [Theory]
    [InlineData("No hay espacio: la memoria USB tiene 2 GB. Libera espacio o elige otra memoria USB.",
        "No hay espacio: la biblioteca de red tiene 2 GB. Libera espacio o elige otra biblioteca de red.")]
    [InlineData("Este archivo no está dentro de la memoria USB elegida. Comprueba esta memoria USB.",
        "Este archivo no está dentro de la biblioteca de red elegida. Comprueba esta biblioteca de red.")]
    [InlineData("Usa una memoria USB para eso.", "Usa una memoria USB para eso.")]
    public void In_spanish_la_memoria_usb_becomes_the_network_library(string from, string to) =>
        Assert.Equal(to, LibraryWords.Fix(from, Language.Spanish));

    [Fact]
    public void The_texts_of_the_core_that_reach_the_library_lose_the_pendrive()
    {
        foreach (var text in new[]
                 {
                     StickGameEdits.MissingGameText, StickGameEdits.StickMissingText,
                 })
        {
            var fixedText = LibraryWords.Fix(text)!;
            Assert.DoesNotMatch(@"(?<!\bum |\bem )pendrive", fixedText);
        }
        Assert.Null(LibraryWords.Fix(null));
    }
}
