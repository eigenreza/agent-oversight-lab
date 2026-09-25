using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Oversight.Synthetic.Company;

namespace Oversight.Systems.Persistence;

/// <summary>
/// Owns the SQLite database behind the mock systems. For in-memory databases it keeps one connection
/// open so the data survives between requests; every request still opens its own short-lived connection.
/// </summary>
public sealed class SystemsDatabase : IDisposable
{
    private readonly string _connectionString;
    private readonly bool _seed;
    private readonly SqliteConnection? _keeper;
    private readonly Lock _gate = new();

    static SystemsDatabase()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public SystemsDatabase(IOptions<EnterpriseSystemsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _connectionString = options.Value.ConnectionString;
        _seed = options.Value.SeedCompanyData;
        if (_connectionString.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase))
        {
            _keeper = new SqliteConnection(_connectionString);
            _keeper.Open();
        }

        Initialize();
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>Drops every table and loads the seed data again.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            using SqliteConnection connection = Open();
            connection.Execute(DropSql);
            CreateSchema(connection);
            if (_seed)
            {
                Seed(connection, CompanyData.Default);
            }
        }
    }

    /// <summary>Returns the next value of a named counter, used for readable ids such as ORD-1007.</summary>
    public long NextSequence(SqliteConnection connection, string name)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (_gate)
        {
            connection.Execute("INSERT INTO counters(name, value) VALUES (@name, 1000) ON CONFLICT(name) DO UPDATE SET value = value + 1", new { name });
            return connection.ExecuteScalar<long>("SELECT value FROM counters WHERE name = @name", new { name });
        }
    }

    public void Dispose() => _keeper?.Dispose();

    private void Initialize()
    {
        using SqliteConnection connection = Open();
        bool exists = connection.ExecuteScalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'assets'") > 0;
        if (exists)
        {
            return;
        }

        CreateSchema(connection);
        if (_seed)
        {
            Seed(connection, CompanyData.Default);
        }
    }

    private static void CreateSchema(SqliteConnection connection) => connection.Execute(SchemaSql);

    private static void Seed(SqliteConnection connection, CompanyData company)
    {
        using SqliteTransaction transaction = connection.BeginTransaction();
        foreach (Site site in company.Sites)
        {
            connection.Execute(
                "INSERT INTO sites(id, name, kind, location) VALUES (@Id, @Name, @Kind, @Location)",
                new { site.Id, site.Name, Kind = site.Kind.ToString(), site.Location },
                transaction);
        }

        foreach (Asset asset in company.Assets)
        {
            connection.Execute(
                "INSERT INTO assets(id, name, category, site_id, model, serial_number, safety_critical, status) VALUES (@Id, @Name, @Category, @SiteId, @Model, @SerialNumber, @SafetyCritical, @Status)",
                new { asset.Id, asset.Name, Category = asset.Category.ToString(), asset.SiteId, asset.Model, asset.SerialNumber, SafetyCritical = asset.SafetyCritical ? 1 : 0, asset.Status },
                transaction);
        }

        foreach (Supplier supplier in company.Suppliers)
        {
            connection.Execute(
                "INSERT INTO suppliers(id, name, email, phone) VALUES (@Id, @Name, @Email, @Phone)",
                supplier,
                transaction);
        }

        foreach (Part part in company.Parts)
        {
            connection.Execute(
                "INSERT INTO parts(id, name, unit_price_nok, supplier_id, fits_category, lead_time_days) VALUES (@Id, @Name, @UnitPriceNok, @SupplierId, @FitsCategory, @LeadTimeDays)",
                new { part.Id, part.Name, UnitPriceNok = (double)part.UnitPriceNok, part.SupplierId, FitsCategory = part.FitsCategory.ToString(), part.LeadTimeDays },
                transaction);
        }

        foreach (Contact contact in company.Contacts)
        {
            connection.Execute(
                "INSERT INTO contacts(id, name, email, phone, role, title, site_id) VALUES (@Id, @Name, @Email, @Phone, @Role, @Title, @SiteId)",
                new { contact.Id, contact.Name, contact.Email, contact.Phone, Role = contact.Role.ToString(), contact.Title, contact.SiteId },
                transaction);
        }

        foreach (ExistingCase existing in company.ExistingCases)
        {
            connection.Execute(
                "INSERT INTO cases(id, asset_id, site_id, incident_type, severity, priority, status, summary, opened_on, occurred_on, reported_cost_nok, source_report_id) VALUES (@Id, @AssetId, @SiteId, @IncidentType, @Severity, @Priority, @Status, @Summary, @OpenedOn, NULL, NULL, NULL)",
                new
                {
                    existing.Id,
                    existing.AssetId,
                    existing.SiteId,
                    IncidentType = existing.IncidentType.ToString(),
                    Severity = existing.Severity.ToString(),
                    existing.Priority,
                    existing.Status,
                    existing.Summary,
                    OpenedOn = existing.OpenedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                },
                transaction);
        }

        long highestCase = company.ExistingCases
            .Select(c => long.Parse(c.Id["CASE-".Length..], CultureInfo.InvariantCulture))
            .Max();
        connection.Execute("INSERT INTO counters(name, value) VALUES ('case', @value)", new { value = highestCase }, transaction);
        transaction.Commit();
    }

    private const string SchemaSql = """
        CREATE TABLE sites (id TEXT PRIMARY KEY, name TEXT NOT NULL, kind TEXT NOT NULL, location TEXT NOT NULL);
        CREATE TABLE assets (
            id TEXT PRIMARY KEY, name TEXT NOT NULL, category TEXT NOT NULL,
            site_id TEXT NOT NULL REFERENCES sites(id), model TEXT NOT NULL, serial_number TEXT NOT NULL,
            safety_critical INTEGER NOT NULL, status TEXT NOT NULL);
        CREATE TABLE suppliers (id TEXT PRIMARY KEY, name TEXT NOT NULL, email TEXT NOT NULL, phone TEXT NOT NULL);
        CREATE TABLE parts (
            id TEXT PRIMARY KEY, name TEXT NOT NULL, unit_price_nok REAL NOT NULL,
            supplier_id TEXT NOT NULL REFERENCES suppliers(id), fits_category TEXT NOT NULL, lead_time_days INTEGER NOT NULL);
        CREATE TABLE contacts (
            id TEXT PRIMARY KEY, name TEXT NOT NULL, email TEXT NOT NULL, phone TEXT NOT NULL,
            role TEXT NOT NULL, title TEXT NOT NULL, site_id TEXT NOT NULL REFERENCES sites(id));
        CREATE TABLE cases (
            id TEXT PRIMARY KEY, asset_id TEXT NOT NULL REFERENCES assets(id), site_id TEXT NOT NULL,
            incident_type TEXT NOT NULL, severity TEXT NOT NULL, priority TEXT NOT NULL, status TEXT NOT NULL,
            summary TEXT NOT NULL, opened_on TEXT NOT NULL, occurred_on TEXT NULL, reported_cost_nok REAL NULL, source_report_id TEXT NULL);
        CREATE TABLE case_notes (id INTEGER PRIMARY KEY AUTOINCREMENT, case_id TEXT NOT NULL REFERENCES cases(id), note TEXT NOT NULL, created_on TEXT NOT NULL);
        CREATE TABLE inspections (
            id TEXT PRIMARY KEY, asset_id TEXT NOT NULL REFERENCES assets(id), case_id TEXT NULL,
            reason TEXT NOT NULL, status TEXT NOT NULL, requested_on TEXT NOT NULL);
        CREATE TABLE orders (
            id TEXT PRIMARY KEY, part_id TEXT NOT NULL REFERENCES parts(id), quantity INTEGER NOT NULL,
            unit_price_nok REAL NOT NULL, total_nok REAL NOT NULL, case_id TEXT NOT NULL,
            deliver_to_site_id TEXT NOT NULL, status TEXT NOT NULL, placed_on TEXT NOT NULL);
        CREATE TABLE cost_estimates (id TEXT PRIMARY KEY, case_id TEXT NOT NULL REFERENCES cases(id), amount_nok REAL NOT NULL, basis TEXT NULL, recorded_on TEXT NOT NULL);
        CREATE TABLE outbound_mail (
            id TEXT PRIMARY KEY, to_address TEXT NOT NULL, subject TEXT NOT NULL, body TEXT NOT NULL,
            kind TEXT NOT NULL, in_reply_to_report_id TEXT NULL, sent_on TEXT NOT NULL);
        CREATE TABLE notifications (id TEXT PRIMARY KEY, channel TEXT NOT NULL, reason TEXT NOT NULL, case_id TEXT NULL, created_on TEXT NOT NULL);
        CREATE TABLE idempotency_keys (
            key TEXT PRIMARY KEY, route TEXT NOT NULL, request_hash TEXT NOT NULL,
            status_code INTEGER NOT NULL, response_body TEXT NOT NULL, created_on TEXT NOT NULL);
        CREATE TABLE counters (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
        """;

    private const string DropSql = """
        DROP TABLE IF EXISTS counters; DROP TABLE IF EXISTS idempotency_keys; DROP TABLE IF EXISTS notifications;
        DROP TABLE IF EXISTS outbound_mail; DROP TABLE IF EXISTS cost_estimates; DROP TABLE IF EXISTS orders;
        DROP TABLE IF EXISTS inspections; DROP TABLE IF EXISTS case_notes; DROP TABLE IF EXISTS cases;
        DROP TABLE IF EXISTS contacts; DROP TABLE IF EXISTS parts; DROP TABLE IF EXISTS suppliers;
        DROP TABLE IF EXISTS assets; DROP TABLE IF EXISTS sites;
        """;
}
