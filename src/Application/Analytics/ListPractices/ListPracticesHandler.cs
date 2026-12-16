using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Analytics;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Analytics.ListPractices;
using PracticeTaxonomy = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTaxonomy;

public sealed record PracticeTaxonomyResponse(string TaxonomyVersion, PracticeCatalogueEntry[] Practices);

public sealed class ListPracticesHandler(IPlatformDbContext db) : IRequestHandler<ListPracticesQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListPracticesQuery message, CancellationToken cancellationToken)
    {
        PracticeCatalogueEntry[] practices = await ManagementPractices.LoadCatalogueAsync(db, cancellationToken);
        if (!string.IsNullOrWhiteSpace(message.category))
        {
            string category = message.category.Trim().ToLowerInvariant();
            practices = practices.Where(x => x.Category == category).ToArray();
        }

        return UseCaseResults.Ok(new PracticeTaxonomyResponse(PracticeTaxonomy.Version, practices));
    }
}
