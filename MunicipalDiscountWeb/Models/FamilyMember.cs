namespace MunicipalDiscountWeb.Models;

/// <summary>
/// How a registry row relates to the head of household. Only Head, Spouse and
/// Child take part in the discount calculation — siblings (אח), parents (הורה)
/// and anything else are excluded.
/// </summary>
public enum RelationKind
{
    /// <summary>Empty קשר — the head of household himself.</summary>
    Head,
    Spouse,
    Child,
    /// <summary>אח / הורה / anything unrecognised — not counted.</summary>
    NotRelevant,
}

/// <summary>
/// One person from the population-registry Excel file (רישום אוכלוסין).
/// Identity fields come from the file and are never editable by the worker —
/// only <see cref="Income"/> is typed in the page.
/// </summary>
public class FamilyMember
{
    /// <summary>
    /// Client number the row belongs to, when the file carries one. Empty for
    /// per-client files, where every row is the same household by definition.
    /// </summary>
    public string ClientNumber { get; set; } = "";

    public string IdentityCard { get; set; } = "";
    public string FirstName    { get; set; } = "";
    public string LastName     { get; set; } = "";
    public string Relation     { get; set; } = "";

    /// <summary>
    /// מצב משפחתי as the registry writes it. Empty for children: their
    /// column block carries no such field.
    /// </summary>
    public string MaritalStatus { get; set; } = "";

    /// <summary>Parsed form of <see cref="Relation"/>, set by FamilyRegistryService.</summary>
    public RelationKind Kind   { get; set; } = RelationKind.Head;
    public string Status       { get; set; } = "";
    public DateTime? BirthDate { get; set; }
    public int Age             { get; set; }

    /// <summary>True when ת.פטירה is empty and סטטוס reads as active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Adults are the only members who get an income box.</summary>
    public bool IsAdult { get; set; }

    /// <summary>Typed by the worker. Always 0 for non-adults.</summary>
    public decimal Income { get; set; }

    /// <summary>
    /// Not read from the registry file — stated in the page. The spouse of a
    /// client who is in the file only as his parents' child: the marriage is
    /// newer than the file, so she is on no row of it. The grid and the printed
    /// document both say so rather than showing empty identity fields.
    /// </summary>
    public bool IsStated { get; set; }

    public string FullName =>
        string.Join(" ", new[] { FirstName, LastName }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
}
