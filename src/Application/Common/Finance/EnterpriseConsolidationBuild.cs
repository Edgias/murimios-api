using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Finance;
using EnterpriseConsolidationRun = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseConsolidationRun;
using EnterpriseEliminationEntry = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseEliminationEntry;
using EnterpriseCurrencyTranslation = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseCurrencyTranslation;
using EnterpriseTranslationDifference = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseTranslationDifference;

public sealed record EnterpriseConsolidationBuild(
    EnterpriseConsolidationRun Run,
    EnterpriseEliminationEntry[] Entries,
    Guid[] FarmIds,
    Guid[] CompanyIds)
{
    public EnterpriseCurrencyTranslation[] Translations { get; init; } = [];
    public EnterpriseTranslationDifference[] TranslationDifferences { get; init; } = [];
}
