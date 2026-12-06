using RegLens.Core.Knowledge;
using RegLens.Core.Privacy;
using RegLens.Core.Registry;
using RegLens.Core.Safety;

namespace RegLens.Tests.Core;

public class SafetyAndPrivacyTests
{
    [Theory]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet\Control\Lsa", RiskLevel.Critical)]
    [InlineData(@"HKLM\SYSTEM\ControlSet001\Control\Lsa", RiskLevel.Critical)]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet\Services\Spooler", RiskLevel.High)]
    [InlineData(@"HKLM\SOFTWARE\Contoso", RiskLevel.Medium)]
    [InlineData(@"HKCU\Software\Contoso", RiskLevel.Low)]
    [InlineData(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", RiskLevel.Medium)]
    [InlineData(@"HKLM\SAM\SAM", RiskLevel.Critical)]
    [InlineData(@"HKCR\CLSID\{00000000-0000-0000-0000-000000000000}", RiskLevel.High)]
    public void Classifies_locations(string path, RiskLevel expected) =>
        Assert.Equal(expected, RiskClassifier.Classify(RegistryPath.Parse(path)).Level);

    [Fact]
    public void Deleting_keys_raises_risk_and_top_level_is_critical()
    {
        var path = RegistryPath.Parse(@"HKCU\Software\Contoso\App");
        Assert.Equal(RiskLevel.Low, RiskClassifier.Classify(path, RegistryOperationKind.SetValue).Level);
        Assert.Equal(RiskLevel.Medium, RiskClassifier.Classify(path, RegistryOperationKind.DeleteKey).Level);
        Assert.Equal(RiskLevel.Critical, RiskClassifier.Classify(RegistryPath.Parse(@"HKCU\Software"), RegistryOperationKind.DeleteKey).Level);
    }

    [Fact]
    public void Knowledge_risk_raises_but_never_lowers()
    {
        var path = RegistryPath.Parse(@"HKCU\Software\Contoso");
        var raised = RiskClassifier.Classify(path, RegistryOperationKind.SetValue, RiskLevel.High);
        Assert.Equal(RiskLevel.High, raised.Level);
        Assert.True(raised.RequiresStrongConfirmation);
        var lsa = RegistryPath.Parse(@"HKLM\SYSTEM\CurrentControlSet\Control\Lsa");
        Assert.Equal(RiskLevel.Critical, RiskClassifier.Classify(lsa, RegistryOperationKind.SetValue, RiskLevel.Low).Level);
    }

    [Fact]
    public void Redacts_sids_profiles_emails_device_instances_and_names()
    {
        var redactor = new SensitiveDataRedactor("alice.smith", "WORKSTATION-42");
        var r = redactor.Redact(@"HKEY_USERS\S-1-5-21-1111111111-2222222222-3333333333-1001\Software C:\Users\alice.smith\AppData bob@example.com on WORKSTATION-42");
        Assert.DoesNotContain("1111111111", r.Text);
        Assert.Contains("S-1-5-21-<SID>", r.Text);
        Assert.Contains(@"C:\Users\<user>\AppData", r.Text);
        Assert.Contains("<email>", r.Text);
        Assert.Contains("<computer>", r.Text);
        Assert.DoesNotContain("alice", r.Text, StringComparison.OrdinalIgnoreCase);
        Assert.True(r.WasRedacted);

        var device = redactor.Redact(@"HKLM\SYSTEM\CurrentControlSet\Enum\USB\VID_046D&PID_C52B\5&2A3B4C5D&0&1");
        Assert.EndsWith(@"VID_046D&PID_C52B\<device-instance>", device.Text);
    }

    [Fact]
    public void Keeps_well_known_sids_guids_and_shared_profiles()
    {
        var redactor = new SensitiveDataRedactor("zz_nobody_zz", "zz_nohost_zz");
        var input = @"HKEY_USERS\S-1-5-18 {01234567-89AB-CDEF-0123-456789ABCDEF} C:\Users\Public\Desktop";
        var r = redactor.Redact(input);
        Assert.Equal(input, r.Text);
        Assert.False(r.WasRedacted);
    }

    [Fact]
    public void Redacts_long_tokens()
    {
        var redactor = new SensitiveDataRedactor("zz_nobody_zz", "zz_nohost_zz");
        var r = redactor.Redact("token=" + new string('A', 30) + "bcdefghijklmnopqrstuv0123456789");
        Assert.Contains("<token>", r.Text);
    }

    [Theory]
    [InlineData("Source: Predefined Keys <https://learn.microsoft.com/en-us/windows/win32/sysinfo/predefined-keys>")]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet\Services\EventLog\Microsoft-Windows-Kernel-Power-Diagnostics-Operational")]
    public void Keeps_readable_url_paths_and_long_names(string input)
    {
        var r = new SensitiveDataRedactor("zz_nobody_zz", "zz_nohost_zz").Redact(input);
        Assert.Equal(input, r.Text);
        Assert.False(r.WasRedacted);
    }

    [Theory]
    [InlineData("sig=" + "dGhpcyBpcyBhIHNlY3JldCB0b2tlbiB2YWx1ZQ/x9Zk4Pq")]
    [InlineData("3f9a7c2e5b8d1f4a6c9e2b5d8f1a4c7e9b2d5f8a")]
    [InlineData("ab12-cd34ef56-gh78ij90-kl12mn34-op56qr78st")]
    public void Still_redacts_random_tokens_with_separators(string input)
    {
        var r = new SensitiveDataRedactor("zz_nobody_zz", "zz_nohost_zz").Redact(input);
        Assert.Contains("<token>", r.Text);
    }

    private static RegistryValueKnowledge Record(VerificationStatus status, KnowledgeOrigin origin, params KnowledgeSource[] sources) => new()
    {
        Id = "x",
        Target = new KnowledgeTarget { Path = @"HKEY_CURRENT_USER\Software\X", ValueName = "Y" },
        ShortDescription = "d",
        Origin = origin,
        Sources = sources.ToList(),
        Verification = new KnowledgeVerification { Status = status },
    };

    [Fact]
    public void Verification_requires_authoritative_evidence()
    {
        var official = new KnowledgeSource { Title = "Doc", Url = "https://learn.microsoft.com/x", Authority = SourceAuthority.Official };
        var community = new KnowledgeSource { Title = "Review", Url = "https://example.org", Authority = SourceAuthority.Community };

        Assert.Equal(VerificationStatus.Verified, VerificationRules.Evaluate(Record(VerificationStatus.Verified, KnowledgeOrigin.Curated, official)).Status);
        Assert.Equal(VerificationStatus.CommunityValidated, VerificationRules.Evaluate(Record(VerificationStatus.Verified, KnowledgeOrigin.Curated, community)).Status);
        Assert.Equal(VerificationStatus.Unknown, VerificationRules.Evaluate(Record(VerificationStatus.Verified, KnowledgeOrigin.Curated)).Status);
        Assert.Equal(VerificationStatus.Unknown, VerificationRules.Evaluate(Record(VerificationStatus.CommunityValidated, KnowledgeOrigin.Curated)).Status);
        // AI output can never claim to be verified, even with an official-looking source.
        Assert.Equal(VerificationStatus.AIInferred, VerificationRules.Evaluate(Record(VerificationStatus.Verified, KnowledgeOrigin.AI, official)).Status);

        var record = Record(VerificationStatus.Verified, KnowledgeOrigin.Curated);
        VerificationRules.Apply(record);
        Assert.Equal(VerificationStatus.Unknown, record.Verification.Status);
        Assert.False(string.IsNullOrEmpty(record.Verification.Notes));
    }
}
