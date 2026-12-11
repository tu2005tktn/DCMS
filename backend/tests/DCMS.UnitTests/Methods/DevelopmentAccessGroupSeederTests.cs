using DCMS.Application.Features.SystemSettings;
using DCMS.Domain.Features.Accounts;
using DCMS.Infrastructure.Features.SystemSettings;
using Xunit;

namespace DCMS.UnitTests.Methods;

public sealed class DevelopmentAccessGroupSeederTests
{
    [Fact]
    public void SeedGroups_UseKnownGrantsWithTheirParents()
    {
        foreach (var group in DevelopmentAccessGroupSeeder.Groups)
        {
            Assert.All(group.Grants, key => Assert.True(SettingsGrants.Exists(key), $"{group.Code}: {key}"));
            Assert.Equal(group.Grants.Length, group.Grants.Distinct().Count());
            foreach (var definition in SettingsGrants.Definitions.Where(x => group.Grants.Contains(x.Key) && x.Parent != null))
                Assert.Contains(definition.Parent!, group.Grants);
        }
    }

    [Fact]
    public void SeedGroups_FollowTheMatrixBoundaries()
    {
        var admin = DevelopmentAccessGroupSeeder.Groups.Single(x => x.BaseRole == AccountRoles.Admin).Grants;
        var dentist = DevelopmentAccessGroupSeeder.Groups.Single(x => x.BaseRole == AccountRoles.Dentist).Grants;
        var assistant = DevelopmentAccessGroupSeeder.Groups.Single(x => x.BaseRole == AccountRoles.ClinicAssistant).Grants;
        Assert.DoesNotContain(admin, x => x.StartsWith("treatment.") || x.StartsWith("appointments.") || x.StartsWith("examinations."));
        Assert.Contains("finance.statistics.read", admin);
        Assert.DoesNotContain("appointments.create", dentist);
        Assert.DoesNotContain("finance.payments.create", dentist);
        Assert.Contains("documents.review", dentist);
        Assert.Contains("finance.payments.create", assistant);
        Assert.Contains("treatment.lab.track", assistant);
        Assert.DoesNotContain(assistant, x => x is "treatment.lab.manage" or "examinations.manage" or "documents.review" or "prescriptions.manage" or "working-schedules.manage");
    }
}
