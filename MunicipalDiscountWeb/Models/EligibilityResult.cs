namespace MunicipalDiscountWeb.Models;

/// <summary>Outcome of a discount calculation, ready to display.</summary>
public class EligibilityResult
{
    /// <summary>
    /// The household was NOT found in the registry file and the worker stated its
    /// size and income by hand — a newly married couple the file does not know yet.
    /// Carried onto the printed document, so a decision made on typed figures can
    /// never be mistaken for one made on registry data.
    /// </summary>
    public bool ManualFamily { get; set; }

    /// <summary>All active household members — this is what NumberOfPeople matches against.</summary>
    public int FamilySize { get; set; }

    /// <summary>How many of those are adults (the only ones with income).</summary>
    public int AdultCount { get; set; }

    /// <summary>Counted income divided by FamilySize.</summary>
    public decimal AverageIncome { get; set; }

    /// <summary>Adult incomes after the one adult child was halved.</summary>
    public decimal CountedIncome { get; set; }

    /// <summary>
    /// The adult child whose income was counted at half, if there was one.
    /// Shown to the worker so the number is explainable.
    /// </summary>
    public string? HalvedChildName { get; set; }

    /// <summary>Final rate as a fraction (0.6 = 60%), after the mayor's cap.</summary>
    public decimal DiscountRate { get; set; }

    /// <summary>Rate found before the cap was applied, for the explanatory message.</summary>
    public decimal UncappedRate { get; set; }

    // ── what the decision was made against, kept for the printed document ──

    /// <summary>The year and the date the worker typed, which chose every version below.</summary>
    public int      Year        { get; set; }
    public DateTime RequestDate { get; set; }

    /// <summary>tbIncomeDiscountCriteria.ID of the row the income fell into.</summary>
    public int? CriteriaId { get; set; }

    /// <summary>Which version of the criteria table was in force on the request date.</summary>
    public DateTime? CriteriaValidityDate { get; set; }

    /// <summary>The bracket itself, so the document shows why this rate and not the next.</summary>
    public decimal? CriteriaFromAmount { get; set; }
    public decimal? CriteriaToAmount   { get; set; }

    /// <summary>
    /// The מבחן הכנסה code the entitlement percent maps to (0.80 -> 780). Null
    /// when no code carries that percent on the request date.
    /// </summary>
    public int? MunicipalDiscountCode { get; set; }

    public string? MunicipalDiscountName { get; set; }

    /// <summary>The ceiling on that code — what capped the rate, when it did.</summary>
    public decimal? MaximumDiscount { get; set; }

    /// <summary>The area cap on that code, above which billing is pro-rated.</summary>
    public decimal? MaximumArea { get; set; }

    /// <summary>Which version of the code's rate applied, from tbDiscountCodeRates.</summary>
    public DateTime? RateFrom  { get; set; }
    public DateTime? RateUntil { get; set; }

    /// <summary>Every property the citizen holds for the year, counted or not.</summary>
    public List<EligibilityAssetLine> Assets { get; set; } = [];

    /// <summary>
    /// What the discount comes to in money, summed over the citizen's מגורים
    /// assets for the year. Null — not 0 — when there is nothing to compute
    /// from: no residential asset, or none of them has billing yet. 0 would
    /// read as "entitled to nothing", which is a different statement.
    /// </summary>
    public decimal? ComputedDiscount { get; set; }

    /// <summary>מגורים assets that went into the sum.</summary>
    public int ResidentialAssets { get; set; }

    /// <summary>Of those, how many have no AnnualBilling yet.</summary>
    public int AssetsMissingBilling { get; set; }

    /// <summary>Of those, how many exceeded the code's MaximumArea and were pro-rated.</summary>
    public int AssetsAreaCapped { get; set; }

    /// <summary>
    /// Assets whose kind is unknown (no AssetCode, or a code with no category).
    /// They are NOT in the sum — the page says so rather than letting a partial
    /// total pass for a complete one.
    /// </summary>
    public int UnclassifiedAssets { get; set; }

    /// <summary>Every asset the citizen holds for the year, classified or not.</summary>
    public int TotalAssets { get; set; }

    public bool WasCapped => DiscountRate < UncappedRate;
    public bool IsEligible => DiscountRate > 0;

    public string DisplayRate => IsEligible
        ? $"{DiscountRate * 100:0.##}%"
        : "לא זכאי להנחה";

    /// <summary>Formatted as the printed report does it — "4,192 ₪".</summary>
    public string DisplayComputedDiscount =>
        ComputedDiscount is null ? "—" : $"{ComputedDiscount.Value:N0} ₪";
}
