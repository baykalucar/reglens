using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.Knowledge;

public class ValueInterpretationTests
{
    [Theory]
    [InlineData("16", 16UL)]
    [InlineData("0x10", 16UL)]
    [InlineData("0X0000000a", 10UL)]
    [InlineData(" 7 ", 7UL)]
    public void ParsesDecimalAndHex(string text, ulong expected)
    {
        Assert.True(ValueInterpretationHelper.TryParseNumber(text, out var n));
        Assert.Equal(expected, n);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Enabled")]
    [InlineData("0xZZ")]
    public void RejectsNonNumbers(string text) => Assert.False(ValueInterpretationHelper.TryParseNumber(text, out _));

    [Fact]
    public void MatchesDwordAgainstDecimalAndHexDefinitions()
    {
        var value = RegistryValueData.FromDWord("X", 2);
        Assert.True(ValueInterpretationHelper.Matches(new SupportedValueDefinition { Value = "2" }, value));
        Assert.True(ValueInterpretationHelper.Matches(new SupportedValueDefinition { Value = "0x2" }, value));
        Assert.False(ValueInterpretationHelper.Matches(new SupportedValueDefinition { Value = "1" }, value));
    }

    [Fact]
    public void MinusOneMatchesAllBitsDword()
    {
        var value = RegistryValueData.FromDWord("X", uint.MaxValue);
        Assert.True(ValueInterpretationHelper.Matches(new SupportedValueDefinition { Value = "-1" }, value));
    }

    [Fact]
    public void StringMatchIsCaseInsensitive()
    {
        var value = RegistryValueData.FromString("ThreadingModel", "Apartment");
        Assert.True(ValueInterpretationHelper.Matches(new SupportedValueDefinition { Value = "apartment" }, value));
        Assert.False(ValueInterpretationHelper.Matches(new SupportedValueDefinition { Value = "Both" }, value));
    }

    [Fact]
    public void BitmaskFlagsAndUndocumentedBits()
    {
        var knowledge = new RegistryValueKnowledge
        {
            BitmaskFlags =
            [
                new BitmaskFlagDefinition { Mask = "0x1", Meaning = "A" },
                new BitmaskFlagDefinition { Mask = "0x4", Meaning = "C" },
            ],
        };
        var value = RegistryValueData.FromDWord("Flags", 0x7);
        Assert.True(ValueInterpretationHelper.IsFlagSet(knowledge.BitmaskFlags[0], value));
        Assert.True(ValueInterpretationHelper.IsFlagSet(knowledge.BitmaskFlags[1], value));
        Assert.Equal(0x2UL, ValueInterpretationHelper.UndocumentedBits(knowledge, value));
        Assert.Null(ValueInterpretationHelper.IsFlagSet(knowledge.BitmaskFlags[0], RegistryValueData.FromString("S", "x")));
    }

    [Fact]
    public void RangeCheckRequiresDocumentedRange()
    {
        var value = RegistryValueData.FromDWord("N", 50);
        Assert.Null(ValueInterpretationHelper.IsWithinRange(new RegistryValueKnowledge(), value));
        Assert.True(ValueInterpretationHelper.IsWithinRange(new RegistryValueKnowledge { MinValue = 0, MaxValue = 100 }, value));
        Assert.False(ValueInterpretationHelper.IsWithinRange(new RegistryValueKnowledge { MinValue = 60 }, value));
    }
}
