namespace EdgIQ.MurimiOS.Domain.Common;

/// <summary>An active ISO 4217 currency: alphabetic code, numeric code and minor units (decimal places).</summary>
public sealed record Iso4217Currency(string Code, int NumericCode, int MinorUnits, string Name);

/// <summary>
/// The active entries of ISO 4217 List One (current currency and funds codes) that have a numeric minor
/// unit. Codes marked "N.A." (precious metals, testing and similar) are left out. Source: the SIX
/// maintenance-agency list as published in the <c>datasets/currency-codes</c> mirror, read on
/// <see cref="ListDate"/>; it already reflects Bulgaria's move to the euro (BGN withdrawn 2026-01).
/// </summary>
public static class Iso4217
{
    public const string ListDate = "2026-12-16";

    /// <summary>
    /// Money columns are stored with two decimal places. Currencies with three or four minor units (none
    /// in the launch markets) are rounded to this scale for storage until those columns are widened.
    /// </summary>
    public const int StorageScale = 2;

    /// <summary>Used for a three-letter code that is not in the list, so that unknown codes behave as before.</summary>
    public const int DefaultMinorUnits = 2;

    private static readonly IReadOnlyDictionary<string, Iso4217Currency> currencies = new Dictionary<string, Iso4217Currency>(StringComparer.Ordinal)
    {
        ["AED"] = new("AED", 784, 2, "UAE Dirham"),
        ["AFN"] = new("AFN", 971, 2, "Afghani"),
        ["ALL"] = new("ALL", 8, 2, "Lek"),
        ["AMD"] = new("AMD", 51, 2, "Armenian Dram"),
        ["AOA"] = new("AOA", 973, 2, "Kwanza"),
        ["ARS"] = new("ARS", 32, 2, "Argentine Peso"),
        ["AUD"] = new("AUD", 36, 2, "Australian Dollar"),
        ["AWG"] = new("AWG", 533, 2, "Aruban Florin"),
        ["AZN"] = new("AZN", 944, 2, "Azerbaijan Manat"),
        ["BAM"] = new("BAM", 977, 2, "Convertible Mark"),
        ["BBD"] = new("BBD", 52, 2, "Barbados Dollar"),
        ["BDT"] = new("BDT", 50, 2, "Taka"),
        ["BHD"] = new("BHD", 48, 3, "Bahraini Dinar"),
        ["BIF"] = new("BIF", 108, 0, "Burundi Franc"),
        ["BMD"] = new("BMD", 60, 2, "Bermudian Dollar"),
        ["BND"] = new("BND", 96, 2, "Brunei Dollar"),
        ["BOB"] = new("BOB", 68, 2, "Boliviano"),
        ["BOV"] = new("BOV", 984, 2, "Mvdol"),
        ["BRL"] = new("BRL", 986, 2, "Brazilian Real"),
        ["BSD"] = new("BSD", 44, 2, "Bahamian Dollar"),
        ["BTN"] = new("BTN", 64, 2, "Ngultrum"),
        ["BWP"] = new("BWP", 72, 2, "Pula"),
        ["BYN"] = new("BYN", 933, 2, "Belarusian Ruble"),
        ["BZD"] = new("BZD", 84, 2, "Belize Dollar"),
        ["CAD"] = new("CAD", 124, 2, "Canadian Dollar"),
        ["CDF"] = new("CDF", 976, 2, "Congolese Franc"),
        ["CHE"] = new("CHE", 947, 2, "WIR Euro"),
        ["CHF"] = new("CHF", 756, 2, "Swiss Franc"),
        ["CHW"] = new("CHW", 948, 2, "WIR Franc"),
        ["CLF"] = new("CLF", 990, 4, "Unidad de Fomento"),
        ["CLP"] = new("CLP", 152, 0, "Chilean Peso"),
        ["CNY"] = new("CNY", 156, 2, "Yuan Renminbi"),
        ["COP"] = new("COP", 170, 2, "Colombian Peso"),
        ["COU"] = new("COU", 970, 2, "Unidad de Valor Real"),
        ["CRC"] = new("CRC", 188, 2, "Costa Rican Colon"),
        ["CUP"] = new("CUP", 192, 2, "Cuban Peso"),
        ["CVE"] = new("CVE", 132, 2, "Cabo Verde Escudo"),
        ["CZK"] = new("CZK", 203, 2, "Czech Koruna"),
        ["DJF"] = new("DJF", 262, 0, "Djibouti Franc"),
        ["DKK"] = new("DKK", 208, 2, "Danish Krone"),
        ["DOP"] = new("DOP", 214, 2, "Dominican Peso"),
        ["DZD"] = new("DZD", 12, 2, "Algerian Dinar"),
        ["EGP"] = new("EGP", 818, 2, "Egyptian Pound"),
        ["ERN"] = new("ERN", 232, 2, "Nakfa"),
        ["ETB"] = new("ETB", 230, 2, "Ethiopian Birr"),
        ["EUR"] = new("EUR", 978, 2, "Euro"),
        ["FJD"] = new("FJD", 242, 2, "Fiji Dollar"),
        ["FKP"] = new("FKP", 238, 2, "Falkland Islands Pound"),
        ["GBP"] = new("GBP", 826, 2, "Pound Sterling"),
        ["GEL"] = new("GEL", 981, 2, "Lari"),
        ["GHS"] = new("GHS", 936, 2, "Ghana Cedi"),
        ["GIP"] = new("GIP", 292, 2, "Gibraltar Pound"),
        ["GMD"] = new("GMD", 270, 2, "Dalasi"),
        ["GNF"] = new("GNF", 324, 0, "Guinean Franc"),
        ["GTQ"] = new("GTQ", 320, 2, "Quetzal"),
        ["GYD"] = new("GYD", 328, 2, "Guyana Dollar"),
        ["HKD"] = new("HKD", 344, 2, "Hong Kong Dollar"),
        ["HNL"] = new("HNL", 340, 2, "Lempira"),
        ["HTG"] = new("HTG", 332, 2, "Gourde"),
        ["HUF"] = new("HUF", 348, 2, "Forint"),
        ["IDR"] = new("IDR", 360, 2, "Rupiah"),
        ["ILS"] = new("ILS", 376, 2, "New Israeli Sheqel"),
        ["INR"] = new("INR", 356, 2, "Indian Rupee"),
        ["IQD"] = new("IQD", 368, 3, "Iraqi Dinar"),
        ["IRR"] = new("IRR", 364, 2, "Iranian Rial"),
        ["ISK"] = new("ISK", 352, 0, "Iceland Krona"),
        ["JMD"] = new("JMD", 388, 2, "Jamaican Dollar"),
        ["JOD"] = new("JOD", 400, 3, "Jordanian Dinar"),
        ["JPY"] = new("JPY", 392, 0, "Yen"),
        ["KES"] = new("KES", 404, 2, "Kenyan Shilling"),
        ["KGS"] = new("KGS", 417, 2, "Som"),
        ["KHR"] = new("KHR", 116, 2, "Riel"),
        ["KMF"] = new("KMF", 174, 0, "Comorian Franc"),
        ["KPW"] = new("KPW", 408, 2, "North Korean Won"),
        ["KRW"] = new("KRW", 410, 0, "Won"),
        ["KWD"] = new("KWD", 414, 3, "Kuwaiti Dinar"),
        ["KYD"] = new("KYD", 136, 2, "Cayman Islands Dollar"),
        ["KZT"] = new("KZT", 398, 2, "Tenge"),
        ["LAK"] = new("LAK", 418, 2, "Lao Kip"),
        ["LBP"] = new("LBP", 422, 2, "Lebanese Pound"),
        ["LKR"] = new("LKR", 144, 2, "Sri Lanka Rupee"),
        ["LRD"] = new("LRD", 430, 2, "Liberian Dollar"),
        ["LSL"] = new("LSL", 426, 2, "Loti"),
        ["LYD"] = new("LYD", 434, 3, "Libyan Dinar"),
        ["MAD"] = new("MAD", 504, 2, "Moroccan Dirham"),
        ["MDL"] = new("MDL", 498, 2, "Moldovan Leu"),
        ["MGA"] = new("MGA", 969, 2, "Malagasy Ariary"),
        ["MKD"] = new("MKD", 807, 2, "Denar"),
        ["MMK"] = new("MMK", 104, 2, "Kyat"),
        ["MNT"] = new("MNT", 496, 2, "Tugrik"),
        ["MOP"] = new("MOP", 446, 2, "Pataca"),
        ["MRU"] = new("MRU", 929, 2, "Ouguiya"),
        ["MUR"] = new("MUR", 480, 2, "Mauritius Rupee"),
        ["MVR"] = new("MVR", 462, 2, "Rufiyaa"),
        ["MWK"] = new("MWK", 454, 2, "Malawi Kwacha"),
        ["MXN"] = new("MXN", 484, 2, "Mexican Peso"),
        ["MXV"] = new("MXV", 979, 2, "Mexican Unidad de Inversion (UDI)"),
        ["MYR"] = new("MYR", 458, 2, "Malaysian Ringgit"),
        ["MZN"] = new("MZN", 943, 2, "Mozambique Metical"),
        ["NAD"] = new("NAD", 516, 2, "Namibia Dollar"),
        ["NGN"] = new("NGN", 566, 2, "Naira"),
        ["NIO"] = new("NIO", 558, 2, "Cordoba Oro"),
        ["NOK"] = new("NOK", 578, 2, "Norwegian Krone"),
        ["NPR"] = new("NPR", 524, 2, "Nepalese Rupee"),
        ["NZD"] = new("NZD", 554, 2, "New Zealand Dollar"),
        ["OMR"] = new("OMR", 512, 3, "Rial Omani"),
        ["PAB"] = new("PAB", 590, 2, "Balboa"),
        ["PEN"] = new("PEN", 604, 2, "Sol"),
        ["PGK"] = new("PGK", 598, 2, "Kina"),
        ["PHP"] = new("PHP", 608, 2, "Philippine Peso"),
        ["PKR"] = new("PKR", 586, 2, "Pakistan Rupee"),
        ["PLN"] = new("PLN", 985, 2, "Zloty"),
        ["PYG"] = new("PYG", 600, 0, "Guarani"),
        ["QAR"] = new("QAR", 634, 2, "Qatari Rial"),
        ["RON"] = new("RON", 946, 2, "Romanian Leu"),
        ["RSD"] = new("RSD", 941, 2, "Serbian Dinar"),
        ["RUB"] = new("RUB", 643, 2, "Russian Ruble"),
        ["RWF"] = new("RWF", 646, 0, "Rwanda Franc"),
        ["SAR"] = new("SAR", 682, 2, "Saudi Riyal"),
        ["SBD"] = new("SBD", 90, 2, "Solomon Islands Dollar"),
        ["SCR"] = new("SCR", 690, 2, "Seychelles Rupee"),
        ["SDG"] = new("SDG", 938, 2, "Sudanese Pound"),
        ["SEK"] = new("SEK", 752, 2, "Swedish Krona"),
        ["SGD"] = new("SGD", 702, 2, "Singapore Dollar"),
        ["SHP"] = new("SHP", 654, 2, "Saint Helena Pound"),
        ["SLE"] = new("SLE", 925, 2, "Leone"),
        ["SOS"] = new("SOS", 706, 2, "Somali Shilling"),
        ["SRD"] = new("SRD", 968, 2, "Surinam Dollar"),
        ["SSP"] = new("SSP", 728, 2, "South Sudanese Pound"),
        ["STN"] = new("STN", 930, 2, "Dobra"),
        ["SVC"] = new("SVC", 222, 2, "El Salvador Colon"),
        ["SYP"] = new("SYP", 760, 2, "Syrian Pound"),
        ["SZL"] = new("SZL", 748, 2, "Lilangeni"),
        ["THB"] = new("THB", 764, 2, "Baht"),
        ["TJS"] = new("TJS", 972, 2, "Somoni"),
        ["TMT"] = new("TMT", 934, 2, "Turkmenistan New Manat"),
        ["TND"] = new("TND", 788, 3, "Tunisian Dinar"),
        ["TOP"] = new("TOP", 776, 2, "Pa’anga"),
        ["TRY"] = new("TRY", 949, 2, "Turkish Lira"),
        ["TTD"] = new("TTD", 780, 2, "Trinidad and Tobago Dollar"),
        ["TWD"] = new("TWD", 901, 2, "New Taiwan Dollar"),
        ["TZS"] = new("TZS", 834, 2, "Tanzanian Shilling"),
        ["UAH"] = new("UAH", 980, 2, "Hryvnia"),
        ["UGX"] = new("UGX", 800, 0, "Uganda Shilling"),
        ["USD"] = new("USD", 840, 2, "US Dollar"),
        ["USN"] = new("USN", 997, 2, "US Dollar (Next day)"),
        ["UYI"] = new("UYI", 940, 0, "Uruguay Peso en Unidades Indexadas (UI)"),
        ["UYU"] = new("UYU", 858, 2, "Peso Uruguayo"),
        ["UYW"] = new("UYW", 927, 4, "Unidad Previsional"),
        ["UZS"] = new("UZS", 860, 2, "Uzbekistan Sum"),
        ["VED"] = new("VED", 926, 2, "Bolívar Soberano"),
        ["VES"] = new("VES", 928, 2, "Bolívar Soberano"),
        ["VND"] = new("VND", 704, 0, "Dong"),
        ["VUV"] = new("VUV", 548, 0, "Vatu"),
        ["WST"] = new("WST", 882, 2, "Tala"),
        ["XAD"] = new("XAD", 396, 2, "Arab Accounting Dinar"),
        ["XAF"] = new("XAF", 950, 0, "CFA Franc BEAC"),
        ["XCD"] = new("XCD", 951, 2, "East Caribbean Dollar"),
        ["XCG"] = new("XCG", 532, 2, "Caribbean Guilder"),
        ["XOF"] = new("XOF", 952, 0, "CFA Franc BCEAO"),
        ["XPF"] = new("XPF", 953, 0, "CFP Franc"),
        ["YER"] = new("YER", 886, 2, "Yemeni Rial"),
        ["ZAR"] = new("ZAR", 710, 2, "Rand"),
        ["ZMW"] = new("ZMW", 967, 2, "Zambian Kwacha"),
        ["ZWG"] = new("ZWG", 924, 2, "Zimbabwe Gold"),
    };

    public static IReadOnlyCollection<Iso4217Currency> All => currencies.Values.ToArray();

    public static Iso4217Currency? Find(string? code) =>
        code is not null && currencies.TryGetValue(code.Trim().ToUpperInvariant(), out Iso4217Currency? currency) ? currency : null;

    public static bool IsActive(string? code) => Find(code) is not null;

    /// <summary>ISO minor units of the currency, or <see cref="DefaultMinorUnits"/> when the code is not listed.</summary>
    public static int MinorUnits(string? code) => Find(code)?.MinorUnits ?? DefaultMinorUnits;

    /// <summary>Decimal places money in this currency is rounded to before it is stored.</summary>
    public static int StoredDecimals(string? code) => Math.Min(MinorUnits(code), StorageScale);

    /// <summary>Rounds an amount of money in <paramref name="currency"/> half away from zero, as stored.</summary>
    public static decimal Round(decimal amount, string? currency) =>
        decimal.Round(amount, StoredDecimals(currency), MidpointRounding.AwayFromZero);
}
