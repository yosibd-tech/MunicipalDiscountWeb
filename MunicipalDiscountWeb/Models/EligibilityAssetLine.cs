namespace MunicipalDiscountWeb.Models;

/// <summary>
/// One property the citizen holds for the year, as it entered — or failed to
/// enter — the discount sum. Every asset is carried, included or not, because
/// the printed document has to account for the ones that were left out as well
/// as the ones that counted.
/// </summary>
public class EligibilityAssetLine
{
    public string  AssetNumber   { get; set; } = "";
    public int?    AssetCode     { get; set; }
    public string? KindName      { get; set; }
    public string? Category      { get; set; }
    public decimal? AnnualBilling { get; set; }
    public decimal? AssetSize     { get; set; }

    /// <summary>Category is מגורים, so this asset's billing counts.</summary>
    public bool IsResidential { get; set; }

    /// <summary>Larger than the code's MaximumArea, so billing was pro-rated.</summary>
    public bool AreaCapped { get; set; }

    /// <summary>
    /// This asset's part of the total — what gets written to its own request row.
    /// Null when the asset does not count, or has no billing to apply a rate to.
    /// </summary>
    public decimal? Share { get; set; }

    /// <summary>No AssetCode, or a code whose kind carries no category.</summary>
    public bool IsUnclassified => string.IsNullOrWhiteSpace(Category);

    /// <summary>Why this asset is absent from the sum, in the words the worker reads.</summary>
    public string ExclusionReason =>
        IsResidential
            ? (AnnualBilling is null ? "אין חיוב שנתי" : "")
            : IsUnclassified
                ? "ללא סיווג"
                : Category!;

    public string DisplayShare => Share is null ? "—" : $"{Share.Value:N0} ₪";
}
