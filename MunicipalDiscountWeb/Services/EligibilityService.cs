using System.Data;
using Microsoft.Data.SqlClient;
using MunicipalDiscountWeb.Classes;
using MunicipalDiscountWeb.Models;

namespace MunicipalDiscountWeb.Services;

/// <summary>
/// All database work behind the eligibility page. The SQL is carried over from
/// the desktop DiscountEligibilityChecks form so results stay identical, but it
/// lives here rather than in the UI so the page stays presentation-only.
/// </summary>
public class EligibilityService
{
    private readonly ILogger<EligibilityService> _log;

    /// <summary>
    /// tbGAssetKinds.Category for residential property — codes 100 (מגורים) and
    /// 110 (מחסן). This page is a residential instrument: a shop or a plot has no
    /// place in a מבחן הכנסה total.
    /// </summary>
    private const string ResidentialCategory = "מגורים";

    public EligibilityService(ILogger<EligibilityService> log) => _log = log;

    /// <summary>Looks the client up in tbYearlyDiscounts for the historical year.</summary>
    public async Task<ClientInfo?> SearchClientAsync(string clientNumber, int previousYear)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        // The client's identity lives in tbClients now; tbYearlyDiscounts holds
        // only the year row and points back with ClientId. Before the schema
        // refactor all of it sat on tbYearlyDiscounts as ClientNumber /
        // ClientName / ClieneWifeNumber / PreviesYear, which is what this query
        // used to read - and why it failed with "Invalid column name".
        const string sql = @"
            SELECT TOP 1 c.ClientName, c.ClieneWifeNumber
            FROM   tbClients c
            INNER  JOIN tbYearlyDiscounts y ON y.ClientId = c.ID
            WHERE  c.ClientNumber = @clientNum
              AND  y.Year_        = @previesYear";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@clientNum", SqlDbType.NVarChar, 20).Value = clientNumber;
        cmd.Parameters.Add("@previesYear", SqlDbType.Int).Value = previousYear;

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new ClientInfo
        {
            ClientNumber = clientNumber,
            ClientName   = reader.IsDBNull(0) ? "" : reader.GetValue(0)?.ToString() ?? "",
            WifeNumber   = reader.IsDBNull(1) ? "" : reader.GetValue(1)?.ToString() ?? "",
        };
    }

    /// <summary>
    /// Two steps, both keyed to the request date.
    ///
    /// STEP 1 - income: every member's income summed, one child counted at half,
    /// divided by the WHOLE household size (minors included) - that divisor is
    /// what tbIncomeDiscountCriteria's NumberOfPeople brackets are built around.
    /// The bracket comes from the criteria version in force on the request date.
    ///
    /// STEP 2 - cap: the מבחן הכנסה code whose DiscountPercent equals that rate
    /// carries a MaximumDiscount, and the answer is the lower of the two. The cap
    /// belongs to the code, not to the citizen - tbDiscountRequests plays no part
    /// in this calculation.
    /// </summary>
    ///
    /// STEP 3 - money: the rate applied to the year's billing, summed over the
    /// citizen's מגורים assets only. This page is a residential instrument; a
    /// shop or a plot of land has no place in a מבחן הכנסה total. The kind comes
    /// from tbYearlyDiscounts.AssetCode -> tbGAssetKinds.Category.
    /// </summary>
    /// <param name="householdSize">
    /// מספר הנפשות, כשהעובד הזין אותו בעצמו — משפחה שאינה בקובץ רישום האוכלוסין.
    /// אחרת null, ומספר הנפשות הוא מספר בני המשפחה שנקראו מהקובץ.
    /// </param>
    public async Task<EligibilityResult> CalculateAsync(
        string clientNumber,
        IReadOnlyCollection<FamilyMember> members,
        int year,
        DateTime requestDate,
        int? householdSize = null)
    {
        // The divisor the brackets are built around. Stated by the worker only
        // when the registry has nothing to count.
        int familySize = householdSize ?? members.Count;
        if (familySize == 0)
            throw new InvalidOperationException("לא נמצאו בני משפחה לחישוב.");

        // Business rule: exactly ONE adult child (קשר = ילד) has their income
        // counted at half — the OLDEST of them. Any further adult children count
        // in full, and the head and spouse always count in full.
        //
        // OrderByDescending is stable, so children of the same age keep registry
        // file order and twins give the same answer every time.
        var halvedChild = members
            .Where(m => m.Kind == RelationKind.Child && m.IsAdult)
            .OrderByDescending(m => m.Age)
            .FirstOrDefault();

        // Every member, not only the adults: a minor's income would count too if
        // the registry ever carried one. In practice minors get no income box, so
        // they contribute 0 — but the rule is the same one the desktop applies.
        decimal countedIncome = 0;
        foreach (var member in members)
        {
            countedIncome += ReferenceEquals(member, halvedChild)
                ? member.Income / 2m
                : member.Income;
        }

        // Divisor is the whole household — minors included.
        decimal average = countedIncome / familySize;

        var criteria = await GetDiscountRateAsync(average, familySize, year, requestDate);
        decimal rate     = criteria.DiscountRate;
        decimal uncapped = rate;

        int?      code     = null;
        string?   codeName = null;
        decimal?  maxCap   = null;
        decimal?  maxArea  = null;
        DateTime? rateFrom = null, rateUntil = null;

        if (rate > 0)
        {
            // The code comes from the bracket itself — tbIncomeDiscountCriteria
            // names it. It used to be inferred by searching for whichever code
            // carried this percentage, which found nothing above 90% and was
            // ambiguous if two codes ever shared a percent.
            code = criteria.MunicipalDiscountCode;

            var codeRate = await GetIncomeTestCodeAsync(code, requestDate);
            codeName  = codeRate.DiscountName;
            maxCap    = codeRate.MaximumDiscount;
            maxArea   = codeRate.MaximumArea;
            rateFrom  = codeRate.RateFrom;
            rateUntil = codeRate.RateUntil;

            if (codeRate.MaximumDiscount > 0 && rate > codeRate.MaximumDiscount)
                rate = codeRate.MaximumDiscount;
        }

        // Every property the citizen holds for the year, then the rate applied to
        // the מגורים ones. Working asset by asset rather than in one SUM is what
        // lets the printed document show where each shekel came from — and it is
        // the same per-asset share the save writes to each request row.
        var assets = await GetAssetsAsync(clientNumber, year);
        decimal? computed = null;

        foreach (var asset in assets)
        {
            asset.IsResidential = asset.Category == ResidentialCategory;

            if (!asset.IsResidential || asset.AnnualBilling is null)
                continue;

            decimal billing = asset.AnnualBilling.Value;

            // The division is reached only once AssetSize > MaximumArea > 0 has
            // been established, so a size of 0 or NULL cannot divide by zero.
            if (maxArea > 0 && asset.AssetSize > maxArea)
            {
                asset.AreaCapped = true;
                asset.Share = (billing / asset.AssetSize!.Value) * maxArea.Value * rate;
            }
            else
            {
                asset.Share = billing * rate;
            }

            computed = (computed ?? 0m) + asset.Share.Value;
        }

        return new EligibilityResult
        {
            FamilySize            = familySize,
            ManualFamily          = householdSize is not null,
            AdultCount            = members.Count(m => m.IsAdult),
            AverageIncome         = average,
            CountedIncome         = countedIncome,
            HalvedChildName       = halvedChild?.FullName,
            DiscountRate          = rate,
            UncappedRate          = uncapped,

            Year                  = year,
            RequestDate           = requestDate,
            CriteriaId            = criteria.Id,
            CriteriaValidityDate  = criteria.ValidityDate,
            CriteriaFromAmount    = criteria.FromAmount,
            CriteriaToAmount      = criteria.ToAmount,

            MunicipalDiscountCode = code,
            MunicipalDiscountName = codeName,
            MaximumDiscount       = maxCap,
            MaximumArea           = maxArea,
            RateFrom              = rateFrom,
            RateUntil             = rateUntil,

            Assets                = assets,
            ComputedDiscount      = computed,
            ResidentialAssets     = assets.Count(a => a.IsResidential),
            AssetsMissingBilling  = assets.Count(a => a.IsResidential && a.AnnualBilling is null),
            AssetsAreaCapped      = assets.Count(a => a.AreaCapped),
            UnclassifiedAssets    = assets.Count(a => a.IsUnclassified),
            TotalAssets           = assets.Count,
        };
    }

    /// <summary>
    /// Newest year that actually has income brackets, or null when the table is
    /// empty. Used to default the criteria year so the page doesn't open on a
    /// year with no data.
    /// </summary>
    public async Task<int?> GetLatestCriteriaYearAsync()
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        await using var cmd = new SqlCommand(
            "SELECT MAX(Year_) FROM tbIncomeDiscountCriteria", conn);

        object? result = await cmd.ExecuteScalarAsync();
        return result is null or DBNull ? null : Convert.ToInt32(result);
    }

    /// <summary>Years that have client rows, newest first — for the year picker.</summary>
    public async Task<List<int>> GetClientYearsAsync()
    {
        var years = new List<int>();

        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        await using var cmd = new SqlCommand(
            "SELECT DISTINCT Year_ FROM tbYearlyDiscounts WHERE Year_ IS NOT NULL ORDER BY Year_ DESC", conn);

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            years.Add(Convert.ToInt32(reader.GetValue(0)));

        return years;
    }

    public async Task<bool> IsYearInCriteriaAsync(int year)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        await using var cmd = new SqlCommand(
            "SELECT COUNT(*) FROM tbIncomeDiscountCriteria WHERE Year_ = @year", conn);
        cmd.Parameters.Add("@year", SqlDbType.Int).Value = year;

        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    /// <summary>
    /// STEP 1 - the income bracket, from the criteria version in force on the
    /// request date. A year holds several versions; without the ValidityDate
    /// filter the query saw all of them at once and ORDER BY ... DESC returned
    /// the highest rate any version had ever offered.
    /// </summary>
    private async Task<(decimal DiscountRate, int? Id, DateTime? ValidityDate,
                        decimal? FromAmount, decimal? ToAmount, int? MunicipalDiscountCode)>
        GetDiscountRateAsync(decimal averageIncome, int familySize, int year, DateTime requestDate)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        // The bracket's own details come back with the rate: a document that only
        // states "80%" cannot be checked, while one naming the row, the version
        // and the bracket can be.
        const string sql = @"
            SELECT TOP 1 c.DiscountRate, c.ID, c.ValidityDate, c.FromAmount, c.ToAmount,
                         c.MunicipalDiscountCode
            FROM tbIncomeDiscountCriteria c
            WHERE c.NumberOfPeople = @numberOfPeople
              AND c.FromAmount    <= @amount
              AND c.ToAmount      >= @amount
              AND c.Year_          = @year
              AND c.ValidityDate   = (
                    SELECT MAX(v.ValidityDate)
                    FROM   tbIncomeDiscountCriteria v
                    WHERE  v.Year_        = @year
                      AND  v.ValidityDate <= @requestDate)
            ORDER BY c.DiscountRate DESC";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@numberOfPeople", SqlDbType.Int).Value = familySize;
        // Precision/scale must be stated: an unqualified SqlDbType.Decimal
        // parameter can reach SQL Server with scale 0 and truncate the average.
        cmd.Parameters.Add(new SqlParameter("@amount", SqlDbType.Decimal)
            { Precision = 18, Scale = 4, Value = averageIncome });
        cmd.Parameters.Add("@year", SqlDbType.Int).Value = year;
        cmd.Parameters.Add("@requestDate", SqlDbType.Date).Value = requestDate.Date;

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return (0, null, null, null, null, null);

        return (
            reader.GetDecimal(0),
            reader.GetInt32(1),
            reader.GetDateTime(2),
            reader.GetDecimal(3),
            reader.GetDecimal(4),
            reader.IsDBNull(5) ? null : reader.GetInt32(5));
    }

    /// <summary>
    /// STEP 2 - the legal ceiling on the income-test discount, read from the
    /// discount code that carries the rate step 1 arrived at (0.80 -> code 780,
    /// מבחן הכנסה 80%), in its rate version in force on the request date.
    ///
    /// It is a property of the CODE, equal for every citizen. This used to be
    /// reached through the citizen's own tbDiscountRequests row, which was both
    /// circular - the code records the percentage granted, so it is an output of
    /// this calculation, not an input - and empty for the 87% of clients with no
    /// income-test request yet, who were then handed an uncapped 80% or 90%.
    ///
    /// vwDiscountRateAsOf is tbDiscountCodeRates with the next version's date
    /// computed by LEAD(), and is the same view the desktop's
    /// SaveEligibilityDecision reads, so both apps share one definition.
    ///
    /// Returns 0 when no code carries this exact rate; the caller then applies
    /// no cap rather than inventing one.
    /// </summary>
    private async Task<(string? DiscountName, decimal MaximumDiscount,
                        decimal? MaximumArea, DateTime? RateFrom, DateTime? RateUntil)>
        GetIncomeTestCodeAsync(int? municipalDiscountCode, DateTime requestDate)
    {
        if (municipalDiscountCode is null)
            return (null, 0, null, null, null);

        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        const string sql = @"
            SELECT TOP 1 v.DiscountName, v.MaximumDiscount,
                         v.MaximumArea, v.RateFrom, v.RateUntil
            FROM   vwDiscountRateAsOf v
            WHERE  v.MunicipalDiscountCode = @code
              AND  @requestDate           >= v.RateFrom
              AND (v.RateUntil IS NULL OR @requestDate < v.RateUntil)
            ORDER  BY v.RateFrom DESC";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@code", SqlDbType.Int).Value = municipalDiscountCode.Value;
        cmd.Parameters.Add("@requestDate", SqlDbType.Date).Value = requestDate.Date;

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return (null, 0, null, null, null);

        return (
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.IsDBNull(1) ? 0    : reader.GetDecimal(1),
            reader.IsDBNull(2) ? null : reader.GetDecimal(2),
            reader.IsDBNull(3) ? null : reader.GetDateTime(3),
            reader.IsDBNull(4) ? null : reader.GetDateTime(4));
    }

    /// <summary>
    /// STEP 3 - every property the citizen holds for the year, with the kind it
    /// was classified as. The rate is applied to them in CalculateAsync rather
    /// than in a SUM here, because the printed document has to show each asset's
    /// own share and the reason any asset was left out.
    ///
    /// A citizen can hold many properties in one year - 1,996 clients do, and one
    /// holds 72 - so this is always a list, never a single row.
    /// </summary>
    private async Task<List<EligibilityAssetLine>> GetAssetsAsync(string clientNumber, int year)
    {
        var assets = new List<EligibilityAssetLine>();

        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        // AssetCode is filled by the billing import from the file's own
        // "קוד סוג נכס" column, and backfilled from tbGOutstandingBalances for
        // rows imported before that column existed. LEFT JOIN: an asset whose
        // kind is unknown still has to appear, marked as excluded.
        const string sql = @"
            SELECT y.AssetNumber, y.AssetCode, k.Name, k.Category,
                   y.AnnualBilling, y.AssetSize
            FROM        tbYearlyDiscounts y
            INNER  JOIN tbClients     c ON c.ID   = y.ClientId
            LEFT   JOIN tbGAssetKinds k ON k.Code = y.AssetCode
            WHERE  c.ClientNumber = @clientNum
              AND  y.Year_        = @year
            ORDER BY y.AssetNumber";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@clientNum", SqlDbType.NVarChar, 20).Value = clientNumber;
        cmd.Parameters.Add("@year", SqlDbType.Int).Value = year;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            assets.Add(new EligibilityAssetLine
            {
                AssetNumber   = reader.IsDBNull(0) ? "" : reader.GetString(0),
                AssetCode     = reader.IsDBNull(1) ? null : reader.GetInt32(1),
                KindName      = reader.IsDBNull(2) ? null : reader.GetString(2),
                Category      = reader.IsDBNull(3) ? null : reader.GetString(3),
                AnnualBilling = reader.IsDBNull(4) ? null : reader.GetDecimal(4),
                AssetSize     = reader.IsDBNull(5) ? null : reader.GetDecimal(5),
            });
        }

        return assets;
    }

    /// NOT YET PORTED to the current schema — throws rather than writing.
    ///
    /// The columns this used to set (CurrentYearDiscountPercent, CurrentYear,
    /// Status on tbYearlyDiscounts) no longer exist. A decision now belongs to a
    /// row of tbDiscountRequests and carries EntitledDiscountPercent,
    /// ComputedDiscount, DiscountRateId, Status and UserId — and ComputedDiscount
    /// is not the plain percentage: the desktop's
    /// DiscountRepository.SaveEligibilityDecision applies the rate version in
    /// force on the request date and the area cap.
    ///
    /// Reimplementing that here would leave two copies of the eligibility rules
    /// free to drift apart, so it waits on a decision about sharing the logic
    /// instead. Until then the button reports this rather than writing something
    /// the desktop would disagree with.
    /// </summary>
    /// <summary>
    /// Writes the decision onto the citizen's מגורים requests for the year:
    /// RequestDate, EntitledDiscountPercent, ComputedDiscount, DiscountRateId,
    /// Status and UserId.
    ///
    /// ONE ROW PER ASSET, not one row carrying the total. The box on screen is a
    /// sum over the citizen's residential properties, but a request belongs to a
    /// single year row, so each gets its own share — otherwise one property would
    /// claim the whole household's discount and the rest would read as zero.
    /// Summing the saved rows reproduces the figure the clerk approved.
    ///
    /// The save INSERTS, and only checks for an existing row first so a second
    /// run cannot leave a duplicate — the same shape the imports use.
    ///
    /// The row it looks for is one already carrying ANY of this year's income-test
    /// codes — not only the code this calculation arrived at. A citizen holds one
    /// income-test discount, and a recalculation that lands on a different
    /// percentage lands on a different bracket and therefore a different code;
    /// insisting the codes match produced a new row every time the answer changed.
    ///
    /// A request belonging to another discount — נכה, אזרח ותיק — is still never
    /// touched: 2,997 of 2026's residential requests carry such codes, and the
    /// set of codes considered here comes from tbIncomeDiscountCriteria for the
    /// year, so only brackets this page can assign are in scope.
    ///
    /// The matched row KEEPS its own MunicipalDiscountCode and ActualDiscountAmount.
    /// Those two say what the municipality granted, and the audit report exists to
    /// compare them against EntitledDiscountPercent and ComputedDiscount, which is
    /// what this writes. A row reading "granted under 780, entitled to 20%" is not
    /// a contradiction — it is the finding.
    ///
    /// Preference among candidates: the exact code first, then an untouched
    /// imported row (Status = 0), then the most recent RequestDate.
    ///
    /// A correction that lands on a DIFFERENT percentage lands on a different
    /// bracket, and so on a different code — the row above then matches nothing
    /// and a new request is inserted. The page's earlier decision is therefore
    /// superseded explicitly: within this year's income-test codes only, a row
    /// the page created itself is deleted, and an imported row keeps its granted
    /// amount and code while losing the decision written onto it. Without that,
    /// one property ends up holding two approved income-test discounts and the
    /// audit report counts both.
    ///
    /// ComputedDiscount is frozen at decision time: a later mid-year rate change
    /// must not make an approval already given look wrong.
    /// </summary>
    public async Task<int> ConfirmDiscountAsync(
        string clientNumber, int year, DateTime requestDate,
        decimal discountRate, int? municipalCode, decimal? maximumArea, int? userId,
        string? newAssetNumber = null)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();

        try
        {
            // אזרח שהגיש בקשה אך אינו בקובץ החיוב: הנכס נוצר כאן עם המספר
            // שהעובד הזין, כדי שקליטת החיוב הבאה — שמתאימה לפי לקוח + שנה +
            // מספר נכס — תמצא אותו ותמלא חיוב, שטח וקוד סוג נכס.
            //
            // AssetCode נשאר ריק בכוונה: רק קובץ החיוב יודע מה סוג הנכס, ולנחש
            // כאן "מגורים" פירושו לקבוע במקומו.
            if (!string.IsNullOrWhiteSpace(newAssetNumber))
            {
                // AssetCode is set to the מגורים kind straight away, taken from
                // tbGAssetKinds rather than written as a literal. This page only
                // ever deals with residential property, so a clerk entering an
                // asset here is stating it is a dwelling — and without the code
                // the row would be invisible to the sum and to both reports until
                // the next billing import, which is months of nothing.
                //
                // A later billing import still wins: it writes
                // ISNULL(file code, existing), so a property that turns out to be
                // something else is corrected by the file.
                const string createAsset = @"
                    INSERT INTO tbYearlyDiscounts (ClientId, Year_, AssetNumber, AssetCode)
                    SELECT c.ID, @year, @assetNumber,
                           (SELECT MIN(k.Code) FROM tbGAssetKinds k WHERE k.Category = @residential)
                    FROM   tbClients c
                    WHERE  c.ClientNumber = @clientNum
                      AND  NOT EXISTS (SELECT 1 FROM tbYearlyDiscounts y
                                       WHERE y.ClientId = c.ID
                                         AND y.Year_ = @year
                                         AND y.AssetNumber = @assetNumber);";

                await using var create = new SqlCommand(createAsset, conn, tx);
                create.Parameters.Add("@clientNum", SqlDbType.NVarChar, 20).Value = clientNumber;
                create.Parameters.Add("@year", SqlDbType.Int).Value = year;
                create.Parameters.Add("@assetNumber", SqlDbType.NVarChar, 20).Value = newAssetNumber.Trim();
                create.Parameters.Add("@residential", SqlDbType.NVarChar, 255).Value = ResidentialCategory;
                await create.ExecuteNonQueryAsync();
            }
            // The residential year rows, each with the request it should write to.
            const string pick = @"
                SELECT y.ID           AS YearlyId,
                       y.AnnualBilling,
                       y.AssetSize,
                       (SELECT TOP 1 r.ID
                        FROM   tbDiscountRequests r
                        WHERE  r.YearlyDiscountId = y.ID
                          AND (r.MunicipalDiscountCode = @municipalCode
                               OR r.MunicipalDiscountCode IN (
                                      SELECT ic.MunicipalDiscountCode
                                      FROM   tbIncomeDiscountCriteria ic
                                      WHERE  ic.Year_ = @year
                                        AND  ic.MunicipalDiscountCode IS NOT NULL))
                        ORDER BY CASE WHEN r.MunicipalDiscountCode = @municipalCode THEN 0 ELSE 1 END,
                                 CASE WHEN r.Status = 0 THEN 0 ELSE 1 END,
                                 r.RequestDate DESC, r.ID DESC) AS RequestId
                INTO   #target
                FROM        tbYearlyDiscounts y
                INNER  JOIN tbClients     c ON c.ID   = y.ClientId
                INNER  JOIN tbGAssetKinds k ON k.Code = y.AssetCode
                WHERE  c.ClientNumber = @clientNum
                  AND  y.Year_        = @year
                  AND  k.Category     = N'מגורים';";

            // MaximumDiscount and MaximumArea both come from tbDiscountCodeRates —
            // vwDiscountRateAsOf is that table joined to tbDiscountsCodes with the
            // next version's date computed by LEAD(), which the raw table has no
            // way to express. RateId is tbDiscountCodeRates.ID.
            const string update = @"
                UPDATE r
                SET    r.RequestDate             = @requestDate,
                       r.EntitledDiscountPercent = @percent,
                       r.ComputedDiscount        =
                           CASE
                               WHEN t.AnnualBilling IS NULL THEN NULL
                               WHEN @maxArea > 0 AND t.AssetSize > @maxArea
                                   THEN (t.AnnualBilling / t.AssetSize) * @maxArea * @percent
                               ELSE t.AnnualBilling * @percent
                           END,
                       r.DiscountRateId          = rate.RateId,
                       r.Status                  = 1,
                       r.UserId                  = @userId
                FROM   tbDiscountRequests r
                INNER  JOIN #target t ON t.RequestId = r.ID
                OUTER  APPLY (
                    SELECT TOP 1 v.RateId
                    FROM   vwDiscountRateAsOf v
                    WHERE  v.MunicipalDiscountCode = r.MunicipalDiscountCode
                      AND  @requestDate >= v.RateFrom
                      AND (v.RateUntil IS NULL OR @requestDate < v.RateUntil)
                    ORDER BY v.RateFrom DESC
                ) rate;";

            // A residential property the citizen was never granted anything on.
            // The code is the one this calculation arrived at, so the row says
            // what it was granted for rather than leaving it blank.
            const string insert = @"
                INSERT INTO tbDiscountRequests
                    (YearlyDiscountId, RequestDate, MunicipalDiscountCode,
                     EntitledDiscountPercent, ComputedDiscount, DiscountRateId, Status, UserId)
                SELECT t.YearlyId, @requestDate, @municipalCode, @percent,
                       CASE
                           WHEN t.AnnualBilling IS NULL THEN NULL
                           WHEN @maxArea > 0 AND t.AssetSize > @maxArea
                               THEN (t.AnnualBilling / t.AssetSize) * @maxArea * @percent
                           ELSE t.AnnualBilling * @percent
                       END,
                       rate.RateId, 1, @userId
                FROM   #target t
                OUTER  APPLY (
                    SELECT TOP 1 v.RateId
                    FROM   vwDiscountRateAsOf v
                    WHERE  v.MunicipalDiscountCode = @municipalCode
                      AND  @requestDate >= v.RateFrom
                      AND (v.RateUntil IS NULL OR @requestDate < v.RateUntil)
                    ORDER BY v.RateFrom DESC
                ) rate
                WHERE  t.RequestId IS NULL;";

            // ההחלטה הקודמת של הדף, במדרגה אחרת, מוחלפת ואינה נשארת לצדה.
            //
            // Two different rows, two different rules, and the distinguishing
            // mark is ActualDiscountAmount — the amount the municipality
            // actually granted.
            //
            // No granted amount means nobody imported the row: it exists only
            // because a calculation created it, and Status = 1 means that
            // calculation was approved. Exactly one such row should exist per
            // property, so the previous one goes. Its code is not consulted:
            // when a bracket carries no MunicipalDiscountCode the row is written
            // with a NULL code, which matches nothing on the next save and would
            // otherwise pile up a new row every single time.
            //
            // A row that does carry a granted amount came from the municipality
            // and is evidence — the audit report exists to compare it against
            // what we compute. It keeps its amount and its code, restricted to
            // this year's income-test codes so a נכה or אזרח ותיק request is
            // never disturbed, and loses only the decision written onto it:
            // back to Status = 0, undecided, as before anyone ruled.
            const string supersede = @"
                DELETE r
                FROM   tbDiscountRequests r
                INNER  JOIN #target t ON t.YearlyId = r.YearlyDiscountId
                WHERE  r.Status = 1
                  AND  r.ActualDiscountAmount IS NULL
                  AND  (t.RequestId IS NULL OR r.ID <> t.RequestId);

                UPDATE r
                SET    r.EntitledDiscountPercent = NULL,
                       r.ComputedDiscount        = NULL,
                       r.DiscountRateId          = NULL,
                       r.Status                  = 0
                FROM   tbDiscountRequests r
                INNER  JOIN #target t ON t.YearlyId = r.YearlyDiscountId
                WHERE  r.Status = 1
                  AND  r.ActualDiscountAmount IS NOT NULL
                  AND  (t.RequestId IS NULL OR r.ID <> t.RequestId)
                  AND  r.MunicipalDiscountCode IN (
                           SELECT ic.MunicipalDiscountCode
                           FROM   tbIncomeDiscountCriteria ic
                           WHERE  ic.Year_ = @year
                             AND  ic.MunicipalDiscountCode IS NOT NULL);
                ";

            void AddParameters(SqlCommand command)
            {
                command.Parameters.Add("@clientNum", SqlDbType.NVarChar, 20).Value = clientNumber;
                command.Parameters.Add("@year", SqlDbType.Int).Value = year;
                command.Parameters.Add("@requestDate", SqlDbType.Date).Value = requestDate.Date;
                // Precision and scale stated: an inferred scale of 0 rounds 0.40
                // to 0 and stores no discount at all.
                command.Parameters.Add(new SqlParameter("@percent", SqlDbType.Decimal)
                    { Precision = 9, Scale = 4, Value = discountRate });
                command.Parameters.Add(new SqlParameter("@maxArea", SqlDbType.Decimal)
                    { Precision = 10, Scale = 2, Value = (object?)maximumArea ?? DBNull.Value });
                command.Parameters.Add("@municipalCode", SqlDbType.Int).Value =
                    (object?)municipalCode ?? DBNull.Value;
                command.Parameters.Add("@userId", SqlDbType.Int).Value = (object?)userId ?? DBNull.Value;
            }

            // הכול בפקודה אחת. פקודה עם פרמטרים רצה דרך sp_executesql, ו-#target
            // שנוצר בתוכה נמחק בסיומה — פיצול לשתי פקודות השאיר את השנייה בלי
            // הטבלה, וזו הייתה השגיאה Invalid object name '#target'.
            //
            // The number the screen reports has to be what was saved, not what
            // was cleared before it, so it is accumulated in @written instead of
            // being taken from the command's own affected-rows total.
            const string prologue = @"
                SET NOCOUNT ON;
                DECLARE @written int = 0;
                ";

            const string count = @"
                SET @written = @written + @@ROWCOUNT;
                ";

            int written;

            await using (var cmd = new SqlCommand(
                prologue + pick + supersede + update + count + insert + count + "SELECT @written;",
                conn, tx))
            {
                AddParameters(cmd);
                written = Convert.ToInt32(await cmd.ExecuteScalarAsync() ?? 0);
            }

            await tx.CommitAsync();
            return written;
        }
        catch
        {
            try { await tx.RollbackAsync(); } catch { /* the original error matters more */ }
            throw;
        }
    }

    /// <summary>
    /// A citizen who applied but is in no file yet: creates the client (when new)
    /// and the year row carrying the property number, so everything else on this
    /// page can find them.
    ///
    /// The property number is REQUIRED. Without it the year row has no property,
    /// and the billing import — which matches on client + year + property number —
    /// would never find it: it would create a separate row for the real property
    /// and the decision would hang on an empty row that never fills in.
    ///
    /// AssetCode is set to the מגורים kind at once, read from tbGAssetKinds rather
    /// than written as a literal. This page deals with residential property alone,
    /// so a clerk adding a property here is stating it is a dwelling — and without
    /// the code the row is invisible to the discount sum and to both reports until
    /// the next billing import, which is months of nothing. A later import still
    /// wins: it writes ISNULL(file code, existing).
    ///
    /// Everything runs in one transaction: a client with no year row would be
    /// found by no search and could not be added again.
    /// </summary>
    /// <param name="annualBilling">
    /// החיוב השנתי מתוך שובר הארנונה שהאזרח מביא. אופציונלי: בלעדיו ההחלטה
    /// נשמרת עם אחוז בלבד ובמסמך יופיע "—" בסכום ההנחה, עד שקליטת החיוב
    /// תמלא אותו. קליטת החיוב דורסת את מה שהוזן כאן — הקובץ הוא המקור.
    /// </param>
    /// <returns>false when the citizen already has a row for that year.</returns>
    public async Task<bool> AddClientAsync(
        string clientNumber, string clientName, string assetNumber, int year,
        decimal? annualBilling = null)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();

        try
        {
            // The citizen may exist from another year — that is not a duplicate,
            // so the check is on the year row, exactly as the desktop form does it.
            const string exists = @"
                SELECT COUNT(*)
                FROM   tbYearlyDiscounts y
                INNER  JOIN tbClients c ON c.ID = y.ClientId
                WHERE  c.ClientNumber = @clientNum
                  AND  y.Year_        = @year";

            await using (var check = new SqlCommand(exists, conn, tx))
            {
                check.Parameters.Add("@clientNum", SqlDbType.NVarChar, 20).Value = clientNumber;
                check.Parameters.Add("@year", SqlDbType.Int).Value = year;

                if (Convert.ToInt32(await check.ExecuteScalarAsync() ?? 0) > 0)
                {
                    await tx.RollbackAsync();
                    return false;
                }
            }

            // The citizen: kept if already known (the name is only filled in when
            // tbClients has none), created when not.
            const string ensureClient = @"
                UPDATE tbClients
                SET    ClientName = COALESCE(ClientName, @clientName)
                WHERE  ClientNumber = @clientNum;

                INSERT INTO tbClients (ClientNumber, ClientName)
                SELECT @clientNum, @clientName
                WHERE  NOT EXISTS (SELECT 1 FROM tbClients WHERE ClientNumber = @clientNum);

                SELECT ID FROM tbClients WHERE ClientNumber = @clientNum;";

            int clientId;
            await using (var ensure = new SqlCommand(ensureClient, conn, tx))
            {
                ensure.Parameters.Add("@clientNum", SqlDbType.NVarChar, 20).Value = clientNumber;
                ensure.Parameters.Add("@clientName", SqlDbType.NVarChar, 255).Value = clientName;

                object? id = await ensure.ExecuteScalarAsync();
                if (id is null or DBNull)
                    throw new InvalidOperationException("הלקוח לא נשמר.");

                clientId = Convert.ToInt32(id);
            }

            const string createYearRow = @"
                INSERT INTO tbYearlyDiscounts (ClientId, Year_, AssetNumber, AssetCode, AnnualBilling)
                SELECT @clientId, @year, @assetNumber,
                       (SELECT MIN(k.Code) FROM tbGAssetKinds k WHERE k.Category = @residential),
                       @annualBilling;";

            await using (var create = new SqlCommand(createYearRow, conn, tx))
            {
                create.Parameters.Add("@clientId", SqlDbType.Int).Value = clientId;
                create.Parameters.Add("@year", SqlDbType.Int).Value = year;
                create.Parameters.Add("@assetNumber", SqlDbType.NVarChar, 20).Value = assetNumber;
                create.Parameters.Add("@residential", SqlDbType.NVarChar, 255).Value = ResidentialCategory;
                // Precision and scale stated, so an inferred scale of 0 cannot
                // round the billing to a whole shekel on the way in.
                create.Parameters.Add(new SqlParameter("@annualBilling", SqlDbType.Decimal)
                { Precision = 18, Scale = 2, Value = (object?)annualBilling ?? DBNull.Value });
                await create.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            _log.LogInformation("Client {Client} added for {Year} with asset {Asset}.",
                clientNumber, year, assetNumber);
            return true;
        }
        catch
        {
            try { await tx.RollbackAsync(); } catch { /* the original error matters more */ }
            throw;
        }
    }
}
