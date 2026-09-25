namespace Oversight.Systems;

/// <summary>Settings for the mock enterprise systems. Bound from the "EnterpriseSystems" configuration section.</summary>
public sealed class EnterpriseSystemsOptions
{
    public const string SectionName = "EnterpriseSystems";

    /// <summary>SQLite connection string. The default keeps the database in memory for the life of the process.</summary>
    public string ConnectionString { get; set; } = InMemoryConnectionString();

    /// <summary>Load the fictional company's sites, assets, parts, contacts and open cases on startup.</summary>
    public bool SeedCompanyData { get; set; } = true;

    /// <summary>Requests allowed per minute across all API clients before the API answers 429.</summary>
    public int RequestsPerMinute { get; set; } = 600;

    /// <summary>Expose POST /api/admin/reset, which wipes the database and reloads the seed data.</summary>
    public bool AllowReset { get; set; }

    public static string InMemoryConnectionString() => $"Data Source=systems-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
}
