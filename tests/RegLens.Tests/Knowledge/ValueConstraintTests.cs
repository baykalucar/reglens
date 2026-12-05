using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.Knowledge;

public class ValueConstraintTests
{
    private static KnowledgeResolutionResult Result(RegistryValueKnowledge record, VerificationStatus status)
    {
        record.Verification.Status = status;
        record.Target.Path = @"HKEY_LOCAL_MACHINE\SOFTWARE\Test";
        record.Target.ValueName = "V";
        return new KnowledgeResolutionResult
        {
            Identity = RegistryEntryIdentity.ForValue(RegistryPath.Parse(@"HKLM\SOFTWARE\Test"), "V", 4, RegistryViewKind.Registry64),
            Primary = new ResolvedKnowledge(record, KnowledgeMatchType.Exact, 10, CompatibilityStatus.Compatible, null),
        };
    }

    private static RegistryValueKnowledge Enumeration() => new()
    {
        Title = "Test setting",
        Interpretation = ValueInterpretation.Enumeration,
        SupportedValues = [new() { Value = "0", Meaning = "Off" }, new() { Value = "1", Meaning = "On" }],
    };

    [Fact]
    public void Warns_when_data_is_not_a_documented_value()
    {
        var warnings = ValueConstraintChecker.Check(Result(Enumeration(), VerificationStatus.Verified), RegistryValueData.FromDWord("V", 7));
        Assert.Single(warnings);
        Assert.Contains("not one of the documented values", warnings[0]);
        Assert.Empty(ValueConstraintChecker.Check(Result(Enumeration(), VerificationStatus.Verified), RegistryValueData.FromDWord("V", 1)));
    }

    [Theory]
    [InlineData(VerificationStatus.AIInferred)]
    [InlineData(VerificationStatus.CommunityValidated)]
    [InlineData(VerificationStatus.Unknown)]
    public void Unverified_knowledge_never_produces_warnings(VerificationStatus status)
    {
        Assert.Empty(ValueConstraintChecker.Check(Result(Enumeration(), status), RegistryValueData.FromDWord("V", 7)));
    }

    [Fact]
    public void Checks_range_type_and_bitmask()
    {
        var range = new RegistryValueKnowledge { Interpretation = ValueInterpretation.IntegerRange, MinValue = 1, MaxValue = 10 };
        Assert.Contains(ValueConstraintChecker.Check(Result(range, VerificationStatus.Verified), RegistryValueData.FromDWord("V", 11)),
            w => w.Contains("outside the documented range"));

        var typed = Enumeration();
        typed.Target.ValueTypes = ["REG_DWORD"];
        Assert.Contains(ValueConstraintChecker.Check(Result(typed, VerificationStatus.Verified), RegistryValueData.FromString("V", "1")),
            w => w.Contains("REG_DWORD"));

        var mask = new RegistryValueKnowledge
        {
            Interpretation = ValueInterpretation.Bitmask,
            BitmaskFlags = [new() { Mask = "0x1", Meaning = "A" }, new() { Mask = "0x2", Meaning = "B" }],
        };
        Assert.Empty(ValueConstraintChecker.Check(Result(mask, VerificationStatus.Verified), RegistryValueData.FromDWord("V", 3)));
        Assert.Contains(ValueConstraintChecker.Check(Result(mask, VerificationStatus.Verified), RegistryValueData.FromDWord("V", 4)),
            w => w.Contains("0x4"));
    }

    [Fact]
    public void No_knowledge_means_no_warnings()
    {
        Assert.Empty(ValueConstraintChecker.Check(null, RegistryValueData.FromDWord("V", 7)));
    }
}
