using Microsoft.AspNetCore.Mvc.ApiExplorer;

namespace EdgIQ.MurimiOS.API.Infrastructure.Filters;

/// <summary>
/// Keeps one documented response per status code. An endpoint that declares both
/// group validation metadata and its own <c>Produces(400)</c> is described twice by
/// the API explorer, which Swashbuckle rejects as a duplicate key. The typed
/// description wins because it carries the response schema.
/// </summary>
public sealed class SingleResponsePerStatusCodeProvider : IApiDescriptionProvider
{
    // Run after the built-in endpoint metadata provider has populated responses.
    public int Order => 1000;

    public void OnProvidersExecuting(ApiDescriptionProviderContext context)
    {
        foreach (ApiDescription description in context.Results)
        {
            IList<ApiResponseType> responses = description.SupportedResponseTypes;
            if (responses.Select(r => (r.StatusCode, r.IsDefaultResponse)).Distinct().Count() == responses.Count)
            {
                continue;
            }

            List<ApiResponseType> kept = responses
                .GroupBy(r => (r.StatusCode, r.IsDefaultResponse))
                .Select(g => g.FirstOrDefault(r => r.Type is not null && r.Type != typeof(void)) ?? g.First())
                .ToList();
            responses.Clear();
            foreach (ApiResponseType response in kept)
            {
                responses.Add(response);
            }
        }
    }

    public void OnProvidersExecuted(ApiDescriptionProviderContext context)
    {
    }
}
