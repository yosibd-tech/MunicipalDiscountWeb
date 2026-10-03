namespace MunicipalDiscountWeb.Models;

/// <summary>How confident we are that the registry rows belong to the searched client.</summary>
public enum HouseholdLinkage
{
    /// <summary>The file name is per-client ({client}), so the file IS the household.</summary>
    PerClientFile,

    /// <summary>Rows carry a מספר לקוח column and were filtered by it.</summary>
    ClientColumn,

    /// <summary>A row's ת.ז equals the client number — the head of household matched.</summary>
    HeadIdentityMatch,

    /// <summary>
    /// The client is in the file only as a CHILD of another household — married
    /// since the file was produced, most often. His own household is not there:
    /// only he is, and the worker states the spouse and the children.
    /// </summary>
    ChildRow,

    /// <summary>Nothing in the file ties these rows to the client. Show a warning.</summary>
    Unverified,
}

/// <param name="Members">Only relevant relations — head, spouse and children.</param>
/// <param name="ExcludedCount">
/// Active rows dropped because their קשר is not relevant (אח, הורה, ...). Surfaced
/// so the worker can see the file held more people than the table shows.
/// </param>
public record HouseholdLookup(
    List<FamilyMember> Members,
    HouseholdLinkage Linkage,
    int ExcludedCount = 0)
{
    public bool IsVerified => Linkage != HouseholdLinkage.Unverified;
}
