// Copyright 2026 Yubico AB
// Licensed under the Apache License, Version 2.0.

using Yubico.YubiKit.Cli.Shared.Output;

namespace Yubico.YubiKit.Cli.Shared.UnitTests.Output;

public sealed class ConsoleTextTests
{
    [Theory]
    [InlineData("Key\nName", "Key\uFFFDName")]
    [InlineData("Key\rName", "Key\uFFFDName")]
    [InlineData("Key\tName", "Key\uFFFDName")]
    [InlineData("Key\u001b[2JName", "Key\uFFFD[2JName")]
    [InlineData("Key\u0085\u009bName", "Key\uFFFD\uFFFDName")]
    [InlineData("Key\u2028Name\u2029", "Key\uFFFDName\uFFFD")]
    [InlineData("\0", "\uFFFD")]
    public void Sanitize_WhenTextHasControlOrSeparatorCharacters_ReplacesEachWithReplacementCharacter(string text, string expected)
    {
        Assert.Equal(expected, ConsoleText.Sanitize(text));
    }

    [Theory]
    [InlineData("YubiKey 5C NFC - Enhanced PIN")]
    [InlineData("Ключ 😀")]
    [InlineData(" [blue]e\u0301[/] ")]
    [InlineData("")]
    public void Sanitize_WhenTextHasNoControlCharacters_ReturnsItUnchanged(string text)
    {
        Assert.Same(text, ConsoleText.Sanitize(text));
    }

    [Fact]
    public void Sanitize_WhenTextIsNull_ReturnsNull()
    {
        Assert.Null(ConsoleText.Sanitize(null));
    }
}
