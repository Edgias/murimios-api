using EdgIQ.MurimiOS.Application;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Domain.Common;



namespace EdgIQ.MurimiOS.Application.UnitTests;

public sealed class DomainBoundaryTests
{
    [Fact]
    public void Application_facing_contracts_belong_to_application_not_domain()
    {
        Type[] contracts =
        [
            typeof(ITenantContext), typeof(IAuditActorContext), typeof(IAppLogger<>),
            typeof(IFileSystem), typeof(IMessagingService)
        ];

        Assert.All(contracts, contract =>
        {
            Assert.True(contract.IsInterface);
            Assert.Equal(typeof(ApplicationAssemblyMarker).Assembly, contract.Assembly);
            Assert.Equal("EdgIQ.MurimiOS.Application.Common.Abstractions", contract.Namespace);
        });
    }

    [Fact]
    public void Domain_does_not_reference_application_infrastructure_http_or_ef()
    {
        string[] references = typeof(TenantEntity).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty).ToArray();

        Assert.DoesNotContain("Application", references);
        Assert.DoesNotContain("Infrastructure", references);
        Assert.DoesNotContain("API", references);
        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("MediatR", StringComparison.Ordinal));
    }

    [Fact]
    public void Domain_exports_use_the_approved_namespace_prefix()
    {
        Assert.All(typeof(TenantEntity).Assembly.GetExportedTypes(), type =>
            Assert.StartsWith("EdgIQ.MurimiOS.Domain.", type.Namespace));
    }
}
