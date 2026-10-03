using ClosedXML.Excel;
using MunicipalDiscountWeb.Models;

namespace MunicipalDiscountWeb.Services;

/// <summary>
/// Reads household composition from the population-registry Excel file
/// (רישום אוכלוסין) so the worker never types family data by hand — they only
/// fill in income.
///
/// The file is WIDE: row 1 is a header, and each data row is one whole
/// household spread across ~180 columns —
///
///   A..H   the person   תעודת זהות | שם פרטי | שם משפחה | תאריך לידה | גיל | ...
///   I..P   the spouse   ב. זוג ת.ז. | ב. זוג שם משפחה | ב. זוג שם | ...
///   AE..   the children CHILD1_TZ | CHILD1_FIRSTNAME | CHILD1_LASTNAME |
///                       CHILD1_BIRTHDATE | CHILD1_AGE | CHILD1_STATUS,
///                       repeating up to CHILD25
///
/// Only six fields are taken per person: ת.ז., שם פרטי, שם משפחה, תאריך לידה,
/// גיל and מצב משפחתי. Everything else the file carries — gender, resident
/// status, phones and both parents — is deliberately ignored.
///
/// A child block has no מצב משפחתי column, so that field stays empty for
/// children rather than being filled from CHILDn_STATUS, which holds a
/// resident status (פ/ע) and is a different thing entirely.
///
/// Columns are located by header text rather than by position, so a column
/// added or moved in the export cannot silently shift the data.
/// </summary>
public class FamilyRegistryService
{
    /// <summary>The file writes this instead of leaving a cell blank.</summary>
    private const string EmptyMarker = "ריק";

    /// <summary>The widest household the file supports: CHILD1..CHILD25.</summary>
    private const int MaxChildren = 25;

    private readonly AppParameters _parameters;
    private readonly IRegistryFileSource _source;
    private readonly ILogger<FamilyRegistryService> _log;

    public FamilyRegistryService(AppParameters parameters, IRegistryFileSource source,
                                 ILogger<FamilyRegistryService> log)
    {
        _parameters = parameters;
        _source = source;
        _log = log;
    }

    /// <summary>Directory holding the registry file(s).</summary>
    public string Directory =>
        _parameters.Get("FamilyRegistryDir", "FamilyRegistry:Directory");

    /// <summary>
    /// File name, optionally containing {client} which is replaced with the
    /// client number — supports both "one shared file" and "one file per client".
    /// </summary>
    public string FileNamePattern =>
        _parameters.Get("FamilyRegistryFile", "FamilyRegistry:FileNamePattern");

    /// <summary>
    /// Adulthood threshold, INCLUSIVE — a member counts as an adult at this age
    /// or above. At the default of 18 an 18-year-old is a בגיר, which is what the
    /// desktop form applies too.
    /// </summary>
    public int AdultAge =>
        _parameters.GetInt("FamilyRegistryAdultAge", "FamilyRegistry:AdultAge", 18);

    public string ResolvePath(string clientNumber) =>
        Path.Combine(Directory, FileNamePattern.Replace("{client}", clientNumber));

    /// <summary>True when the configured file name is per-client.</summary>
    public bool IsPerClientFile => FileNamePattern.Contains("{client}");

    // ---- the columns taken for the person and for the spouse ---------------
    // The spouse's name columns are in the OPPOSITE order to the person's: the
    // person is שם פרטי then שם משפחה, the spouse is שם משפחה then שם.
    private const string ColId        = "תעודת זהות";
    private const string ColFirstName = "שם פרטי";
    private const string ColLastName  = "שם משפחה";
    private const string ColBirthDate = "תאריך לידה";
    private const string ColAge       = "גיל";
    private const string ColMarital   = "מצב משפחתי";

    private const string ColSpouseId        = "ב. זוג ת.ז.";
    private const string ColSpouseFirstName = "ב. זוג שם";
    private const string ColSpouseLastName  = "ב. זוג שם משפחה";
    private const string ColSpouseBirthDate = "ב. זוג תאריך לידה";
    private const string ColSpouseAge       = "ב. זוג גיל";
    private const string ColSpouseMarital   = "ב. זוג מצב משפחתי";

    /// <summary>
    /// Returns every person of the household the client belongs to.
    ///
    /// The client number is matched against the person's ת.ז. OR the spouse's:
    /// either partner may be the one registered as the municipality's client,
    /// and either way it is the same household on the same row.
    /// </summary>
    public async Task<HouseholdLookup> GetHouseholdAsync(string clientNumber,
                                                         CancellationToken ct = default)
    {
        string path = _source.Describe(clientNumber);
        string wanted = clientNumber.Trim();

        // The stream may be a file or a download held in memory — the registry is
        // מרשם אוכלוסין data and is never written to disk, so which one it is
        // stays the source's business. ClosedXML reads either.
        using var stream = await _source.OpenAsync(clientNumber, ct);
        using var workbook = new XLWorkbook(stream);

        var sheet = workbook.Worksheets.First();
        var columns = MapHeader(sheet.Row(1));

        int idCol = Require(columns, ColId, path);
        int spouseIdCol = Find(columns, ColSpouseId);

        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            bool isHead = string.Equals(Text(row, idCol), wanted, StringComparison.OrdinalIgnoreCase);
            bool isSpouse = spouseIdCol > 0
                && string.Equals(Text(row, spouseIdCol), wanted, StringComparison.OrdinalIgnoreCase);

            if (!isHead && !isSpouse) continue;

            var members = ReadHousehold(row, columns);
            _log.LogInformation(
                "Client {Client} matched the {Side} on household row {Row}: {Count} member(s).",
                clientNumber, isHead ? "person" : "spouse", row.RowNumber(), members.Count);

            return new HouseholdLookup(members, HouseholdLinkage.ClientColumn);
        }

        // Not a head and not a spouse. He may still be in the file as somebody's
        // CHILD - a man who married after the file was produced is still listed
        // under his parents. His parents' household is NOT his, so only he is
        // taken from it; the spouse and the children are stated in the page.
        var asChild = FindAsChild(sheet, columns, wanted);
        if (asChild is not null)
        {
            _log.LogInformation(
                "Client {Client} was found only as a child on another household's row.",
                clientNumber);

            return new HouseholdLookup([asChild], HouseholdLinkage.ChildRow);
        }

        // The path is deliberately NOT in the message: the worker at the counter
        // reads this one all day and can do nothing with a server folder name.
        // It goes to the log, where whoever maintains the file will look.
        _log.LogInformation("Client {Client} was not found in the registry file {Path}.",
            clientNumber, path);

        throw new InvalidOperationException(
            $"לא נמצאו רשומות ללקוח {clientNumber} בקובץ רישום אוכלוסין.");
    }

    /// <summary>
    /// The client as a child block on any household row, or null. Rare enough to
    /// be worth a second pass over the sheet rather than slowing the usual search:
    /// it runs only when neither the person nor the spouse columns matched.
    /// </summary>
    private FamilyMember? FindAsChild(IXLWorksheet sheet,
                                      Dictionary<string, int> columns, string wanted)
    {
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            for (int n = 1; n <= MaxChildren; n++)
            {
                int idColumn = Find(columns, $"CHILD{n}_TZ");
                if (idColumn == 0) continue;

                if (!string.Equals(Text(row, idColumn), wanted, StringComparison.OrdinalIgnoreCase))
                    continue;

                var person = ReadPerson(row, columns,
                    $"CHILD{n}_TZ", $"CHILD{n}_FIRSTNAME", $"CHILD{n}_LASTNAME",
                    $"CHILD{n}_BIRTHDATE", $"CHILD{n}_AGE", maritalName: null);

                if (person is null) continue;

                // He is the applicant now, not his parents' child.
                person.Kind = RelationKind.Head;
                person.Relation = "מבקש/ת ההנחה";
                person.IsAdult = person.Age >= AdultAge;

                return person;
            }
        }

        return null;
    }

    /// <summary>Header text to column number, from row 1 of the sheet.</summary>
    private static Dictionary<string, int> MapHeader(IXLRow headerRow)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
        {
            string name = Normalize(cell.GetString());
            if (name.Length > 0 && !map.ContainsKey(name))
                map[name] = cell.Address.ColumnNumber;
        }
        return map;
    }

    private static int Require(Dictionary<string, int> columns, string name, string path)
    {
        int column = Find(columns, name);
        if (column > 0) return column;

        throw new InvalidOperationException(
            $"עמודת '{name}' חסרה בקובץ רישום אוכלוסין:\n{path}");
    }

    private static int Find(Dictionary<string, int> columns, string name) =>
        columns.TryGetValue(Normalize(name), out int column) ? column : 0;

    /// <summary>The person, the spouse, and every child present on the row.</summary>
    private List<FamilyMember> ReadHousehold(IXLRow row, Dictionary<string, int> columns)
    {
        var members = new List<FamilyMember>();

        var head = ReadPerson(row, columns,
            ColId, ColFirstName, ColLastName, ColBirthDate, ColAge, ColMarital);
        if (head is not null)
        {
            head.Kind = RelationKind.Head;
            head.Relation = "ראש משפחה";
            members.Add(head);
        }

        var spouse = ReadPerson(row, columns,
            ColSpouseId, ColSpouseFirstName, ColSpouseLastName,
            ColSpouseBirthDate, ColSpouseAge, ColSpouseMarital);
        if (spouse is not null)
        {
            spouse.Kind = RelationKind.Spouse;
            spouse.Relation = "בן/בת זוג";
            members.Add(spouse);
        }

        // Children are numbered blocks, and every one of the 25 is examined.
        // A block with no ת.ז. is padding and is skipped rather than treated as
        // the end of the family: stopping at the first empty block would
        // silently drop every later child if a file ever leaves a gap in the
        // middle — a child removed, say — and the loss would look like a
        // smaller family rather than an error.
        for (int n = 1; n <= MaxChildren; n++)
        {
            var child = ReadPerson(row, columns,
                $"CHILD{n}_TZ", $"CHILD{n}_FIRSTNAME", $"CHILD{n}_LASTNAME",
                $"CHILD{n}_BIRTHDATE", $"CHILD{n}_AGE", maritalName: null);
            if (child is null) continue;

            child.Kind = RelationKind.Child;
            child.Relation = "ילד/ה";
            members.Add(child);
        }

        foreach (var member in members)
            member.IsAdult = member.Age >= AdultAge;  // 18 counts as בגיר

        return members;
    }

    /// <summary>
    /// One person from a set of columns, or null when the ת.ז. is empty — which
    /// is how the file says "no spouse" or "no further children".
    /// </summary>
    private static FamilyMember? ReadPerson(
        IXLRow row, Dictionary<string, int> columns,
        string idName, string firstName, string lastName,
        string birthDateName, string ageName, string? maritalName)
    {
        int idColumn = Find(columns, idName);
        if (idColumn == 0) return null;

        string id = Text(row, idColumn);
        if (id.Length == 0) return null;

        var member = new FamilyMember
        {
            IdentityCard = id,
            FirstName = Text(row, Find(columns, firstName)),
            LastName = Text(row, Find(columns, lastName)),
            BirthDate = Date(row, Find(columns, birthDateName)),
            MaritalStatus = maritalName is null ? "" : Text(row, Find(columns, maritalName)),
        };

        if (int.TryParse(Text(row, Find(columns, ageName)), out int age))
            member.Age = age;

        // The file's גיל is authoritative, but it is blank on some rows — fall
        // back to the birth date so those people are still aged correctly.
        if (member.Age == 0 && member.BirthDate is DateTime birthDate)
            member.Age = AgeOn(birthDate, DateTime.Today);

        return member;
    }

    private static string Text(IXLRow row, int column)
    {
        if (column == 0) return "";

        string raw = row.Cell(column).GetString().Trim();
        return raw == EmptyMarker ? "" : raw;
    }

    private static DateTime? Date(IXLRow row, int column)
    {
        if (column == 0) return null;

        var cell = row.Cell(column);
        if (cell.DataType == XLDataType.DateTime && cell.TryGetValue(out DateTime typed))
            return typed;

        string raw = Text(row, column);
        if (raw.Length == 0) return null;

        // The file writes dd/MM/yyyy as text. That shape is parsed explicitly so
        // a machine set to US format cannot read 05/06/1996 as the 6th of May.
        if (DateTime.TryParseExact(raw, new[] { "dd/MM/yyyy", "d/M/yyyy" },
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out DateTime exact))
            return exact;

        return DateTime.TryParse(raw, out DateTime parsed) ? parsed : null;
    }

    private static int AgeOn(DateTime birthDate, DateTime on)
    {
        int age = on.Year - birthDate.Year;
        if (birthDate.Date > on.Date.AddYears(-age)) age--;
        return age < 0 ? 0 : age;
    }

    /// <summary>Header text as matched: trimmed, with runs of whitespace collapsed.</summary>
    private static string Normalize(string text) =>
        string.Join(" ", (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
