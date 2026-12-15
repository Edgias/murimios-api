using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Domain.ComplianceStandardVersion;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Compliance;
using ComplianceStandardVersion = global::EdgIQ.MurimiOS.Domain.ComplianceStandardVersion.ComplianceStandardVersion;

using ComplianceControlApplicability = global::EdgIQ.MurimiOS.Domain.ComplianceStandardVersion.ComplianceControlApplicability;
using ComplianceEvidenceType = global::EdgIQ.MurimiOS.Domain.ComplianceStandardVersion.ComplianceEvidenceType;

public sealed class ComplianceStandardPackCatalog
{
    public IReadOnlyList<ComplianceStandardPack> Packs { get; } = CreatePacks();
    public ComplianceStandardPack? Find(string key) => Packs.SingleOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<ComplianceStandardPack> CreatePacks() =>
    [
        Pack("globalgap-ifa-v6-smart-fv", "GLOBALGAP-IFA-FV", "IFA v6 Smart readiness – fruit and vegetables", "GLOBALG.A.P.", "v6 Smart", 1, 95,
            new DateOnly(2024, 1, 1), null, "https://globalgap.org/what-we-offer/solutions/ifa-fruit-and-vegetables/",
            C("FV-SITE-01", "Production sites and fields are identified", "Verify that production units have current digital boundaries.", 20, true, "farm.fields.boundaries"),
            C("FV-OPS-02", "Crop operations are recorded", "Verify that crop-zone field operations retain dates, operators and inputs.", 20, true, "crop.operations.records"),
            C("FV-INP-03", "Agricultural inputs are traceable", "Verify input stock and movement records supporting product use.", 20, true, "inputs.traceability"),
            C("FV-TRC-04", "Harvest and dispatch are traceable", "Verify harvest lots and downstream traceability records.", 25, true, "harvest.traceability"),
            E("FV-DOC-05", "Required farm-assurance evidence is current", "Verify current supporting documentation for the assessment.", 15, false, "evidence.minimum", "FV-DOC", "Farm assurance documentation", 1, 365)),

        Pack("codex-haccp-cxc1-2022", "CODEX-HACCP", "Codex HACCP operational readiness", "Codex Alimentarius", "CXC 1-1969 (2022)", 1, 100,
            new DateOnly(2022, 1, 1), null, "https://www.fao.org/fao-who-codexalimentarius/codex-texts/codes-of-practice/en/",
            E("HACCP-PLAN-01", "HACCP plan is documented", "Verify a current documented food-safety plan.", 20, true, "evidence.minimum", "HACCP-PLAN", "HACCP plan", 1, 365),
            E("HACCP-HA-02", "Hazard analysis is documented", "Verify documented biological, chemical and physical hazard analysis.", 20, true, "evidence.minimum", "HACCP-HA", "Hazard analysis", 1, 365),
            E("HACCP-CCP-03", "Critical-control monitoring records exist", "Verify current monitoring records for identified critical controls.", 25, true, "evidence.minimum", "HACCP-CCP", "Critical-control monitoring record", 3, 90),
            C("HACCP-TRC-04", "Product traceability is operational", "Verify harvested product can be followed into dispatch records.", 20, true, "harvest.traceability"),
            E("HACCP-VER-05", "Verification evidence is current", "Verify periodic HACCP verification or review evidence.", 15, false, "evidence.minimum", "HACCP-VER", "HACCP verification", 1, 365)),

        Pack("iso9001-2015-amd1-2024", "ISO-9001", "ISO 9001 quality-management readiness", "ISO", "2015 + Amd 1:2024", 1, 80,
            new DateOnly(2024, 2, 23), null, "https://www.iso.org/standard/88431.html",
            E("QMS-CTX-01", "QMS context and climate relevance are documented", "Verify organizational context, interested parties and climate relevance records.", 20, false, "evidence.minimum", "QMS-CTX", "QMS context review", 1, 365),
            E("QMS-POL-02", "Quality policy and responsibilities are documented", "Verify approved quality policy and assigned responsibilities.", 20, true, "evidence.minimum", "QMS-POL", "Quality policy", 1, 730),
            C("QMS-OBJ-03", "Quality objectives are measured", "Verify current farm KPI or quality-result records.", 20, false, "quality.objectives"),
            E("QMS-AUD-04", "Internal review evidence is current", "Verify internal audit or management-review evidence.", 20, true, "evidence.minimum", "QMS-AUD", "Internal review", 1, 365),
            C("QMS-CAPA-05", "Nonconformities receive corrective action", "Verify overdue corrective actions are controlled.", 20, true, "corrective.actions.controlled")),

        Pack("eudr-2023-1115-consolidated-2025", "EUDR-2023-1115", "EUDR due-diligence readiness", "European Union", "2023/1115 consolidated 2025", 1, 90,
            new DateOnly(2026, 12, 30), "EU", "https://eur-lex.europa.eu/legal-content/EN/ALL/?uri=CELEX:32023R1115",
            C("EUDR-GEO-01", "Production plots have geolocation evidence", "Verify due-diligence plots retain immutable boundary snapshots.", 20, true, "eudr.plot.evidence"),
            C("EUDR-DEF-02", "Plots have deforestation screening", "Verify every plot has post-cutoff screening evidence.", 25, true, "eudr.screening.complete"),
            C("EUDR-RISK-03", "Risk conclusion is negligible", "Verify a current legality-backed negligible or mitigated-to-negligible risk decision.", 25, true, "eudr.risk.negligible"),
            C("EUDR-DDS-04", "Due-diligence statement is assembled", "Verify a versioned, hashed DDS payload exists.", 20, true, "eudr.statement.assembled"),
            C("EUDR-SUB-05", "Submission is recorded", "Verify submission reference and time when the scoped case has reached submission.", 10, false, "eudr.submission.recorded", ComplianceControlApplicability.Conditional)),

        // FDA Food Traceability Rule, 21 CFR part 1 subpart S (final rule 87 FR 70910, 21 November 2022).
        // Compliance date moved from 20 January 2026 to 20 July 2028 (final rule FR Doc. 2025-14967, 7 August 2025).
        // Key Data Element mapping and gaps: docs/compliance/fsma-204-kde-mapping.md.
        Pack("fda-fsma-204-food-traceability-2022", "FDA-FSMA-204", "FDA Food Traceability Rule (FSMA 204) readiness", "U.S. FDA",
            "21 CFR 1 subpart S (2022)", 1, 90, new DateOnly(2023, 1, 20), "US",
            "https://www.fda.gov/food/food-safety-modernization-act-fsma/fsma-final-rule-requirements-additional-traceability-records-certain-foods",
            Notice + " Covers foods on the FDA Food Traceability List; compliance date 20 July 2028.",
            E("FSMA-PLAN-01", "Traceability plan is maintained", "Verify a written traceability plan (21 CFR 1.1315): record procedures, Food Traceability List foods handled, lot code assignment, point of contact and, for farms growing or raising FTL foods, a farm map.", 15, true, "evidence.minimum", "FSMA-PLAN", "Traceability plan", 1, 365),
            C("FSMA-HAR-02", "Harvesting KDEs are recorded", "Verify every harvest lot records commodity, variety, quantity and unit, farm location, field name, harvest date and, once the lot leaves, the immediate subsequent recipient and reference document (21 CFR 1.1325(a)).", 15, true, "fsma204.harvesting.kdes", ComplianceControlApplicability.Conditional),
            E("FSMA-COOL-03", "Cooling KDEs are recorded", "Verify cooling records before initial packing carry commodity, variety, quantity and unit, cooling location and date, farm location, recipient and reference document (21 CFR 1.1325(b)). MurimiOS does not record cooling events.", 5, false, "evidence.minimum", "FSMA-COOL", "Cooling records", 1, 365, ComplianceControlApplicability.Conditional),
            C("FSMA-PACK-04", "Initial packing KDEs are recorded", "Verify every initial packing event assigns a traceability lot code and records the food received, harvest origin, packed product, packing location and date and a reference document (21 CFR 1.1330(a)).", 15, true, "fsma204.initial_packing.kdes", ComplianceControlApplicability.Conditional),
            C("FSMA-SHIP-05", "Shipping KDEs are recorded", "Verify every shipment of packed food records the lot code, quantity and unit, product, recipient, ship-from location, ship date, lot code source and reference document (21 CFR 1.1340(a)).", 15, true, "fsma204.shipping.kdes", ComplianceControlApplicability.Conditional),
            C("FSMA-RECV-06", "Receiving KDEs are recorded", "Verify every receipt of packed food records the lot code, quantity and unit, product, previous source, receiving location, receive date, lot code source and reference document (21 CFR 1.1345(a)).", 10, true, "fsma204.receiving.kdes", ComplianceControlApplicability.Conditional),
            C("FSMA-TRAN-07", "Transformation KDEs are recorded", "Verify every transformation records each input lot, the new lot code, product, quantity and unit, location, completion date and reference document (21 CFR 1.1350(a)).", 10, true, "fsma204.transformation.kdes", ComplianceControlApplicability.Conditional),
            C("FSMA-TLC-08", "Traceability lot codes are unambiguous", "Verify each packed or transformed lot has a unique traceability lot code tied to the event that assigned it (21 CFR 1.1320).", 10, true, "fsma204.lot_codes", ComplianceControlApplicability.Conditional),
            E("FSMA-OFF-09", "Off-system KDEs are kept", "Verify records for Key Data Elements MurimiOS does not hold yet: location phone numbers, packaging size and style, and cooling records. See docs/compliance/fsma-204-kde-mapping.md.", 5, false, "evidence.minimum", "FSMA-OFF", "Off-system Key Data Element records", 1, 365)),

        // USDA AMS Harmonized GAP Standard Version 3.1 and Combined Checklist 6.2 (effective 3 July 2025),
        // General Questions and Field Operations and Harvesting scopes. Post-harvest, warehouse and logo scopes are not mapped.
        Pack("usda-harmonized-gap-v3-1", "USDA-HGAP", "USDA Harmonized GAP readiness - general, field and harvest", "USDA AMS",
            "Standard 3.1 / Checklist 6.2", 1, 80, new DateOnly(2025, 7, 3), "US",
            "https://www.ams.usda.gov/services/auditing/gap-ghp/harmonized", Notice,
            E("HGAP-G1-01", "Food safety policy and responsibilities are documented", "Verify a written food safety policy and designated responsibilities (G-1).", 10, true, "evidence.minimum", "HGAP-G1", "Food safety policy", 1, 730),
            E("HGAP-G2-02", "Food safety plan or risk assessment is reviewed", "Verify a food safety plan or risk assessment and its annual review (G-2).", 15, true, "evidence.minimum", "HGAP-G2", "Food safety plan review", 1, 365),
            E("HGAP-G4-03", "Worker training is recorded", "Verify worker food safety and hygiene training records (G-4, G-10).", 10, false, "evidence.minimum", "HGAP-G4", "Training record", 1, 365),
            C("HGAP-G6-04", "Harvested product is traceable", "Verify harvest lots can be followed into dispatch records (G-6).", 15, true, "harvest.traceability"),
            E("HGAP-G7-05", "Recall program and mock recall are documented", "Verify written recall procedures and a mock recall or trace exercise within the last year (G-6.2, G-7).", 10, true, "evidence.minimum", "HGAP-G7", "Mock recall record", 1, 365),
            C("HGAP-G8-06", "Corrective actions are controlled", "Verify corrective actions for nonconformities are not overdue (G-8).", 10, false, "corrective.actions.controlled"),
            C("HGAP-G11-07", "Agricultural chemical use is traceable", "Verify input stock and application records (G-11).", 10, true, "inputs.traceability"),
            C("HGAP-F1-08", "Fields are identified", "Verify production fields have current boundaries for field history and assessment (F-1).", 5, false, "farm.fields.boundaries"),
            E("HGAP-F4-09", "Agricultural water is managed and tested", "Verify a water management plan and water testing records (F-2 to F-4).", 10, true, "evidence.minimum", "HGAP-F4", "Water test record", 1, 365),
            C("HGAP-F6-10", "Field operations and soil amendments are recorded", "Verify crop operations, including soil amendment applications, are recorded (F-6).", 5, false, "crop.operations.records"))
    ];

    private const string Notice = "MurimiOS operational readiness mapping; not an official standard text or certification decision.";

    private static ComplianceStandardPack Pack(string key, string code, string name, string scheme, string version,
        int revision, decimal minimumScore, DateOnly effective, string? jurisdiction, string source, params StandardPackControl[] controls) =>
        Pack(key, code, name, scheme, version, revision, minimumScore, effective, jurisdiction, source, Notice, controls);
    private static ComplianceStandardPack Pack(string key, string code, string name, string scheme, string version,
        int revision, decimal minimumScore, DateOnly effective, string? jurisdiction, string source, string notice,
        params StandardPackControl[] controls) =>
        new(key, code, name, scheme, version, revision, effective, jurisdiction, source, notice, new(minimumScore, true), controls);
    private static StandardPackControl C(string code, string title, string description, decimal weight, bool critical,
        string evaluator, ComplianceControlApplicability applicability = ComplianceControlApplicability.Mandatory) =>
        new(code, title, description, applicability, weight, critical, evaluator, []);
    private static StandardPackControl E(string code, string title, string description, decimal weight, bool critical,
        string evaluator, string requirementCode, string requirementName, int count, int age,
        ComplianceControlApplicability applicability = ComplianceControlApplicability.Mandatory) =>
        new(code, title, description, applicability, weight, critical, evaluator,
            [new(requirementCode, requirementName, ComplianceEvidenceType.Document, true, count, age, "Attach controlled, farm-scoped evidence.")]);
}
