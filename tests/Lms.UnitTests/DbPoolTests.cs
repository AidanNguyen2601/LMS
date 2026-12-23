using Lms.Infrastructure.Persistence;
using Npgsql;
using Xunit;

namespace Lms.UnitTests;

public class DbPoolTests
{
    private const string Conn = "Host=db;Database=lms;Username=lms;Password=x";

    [Fact]
    public void DefaultsTo50_BelowPostgresDefault100() =>
        Assert.Equal(50, new NpgsqlConnectionStringBuilder(DbPool.Apply(Conn, null)).MaxPoolSize);

    [Fact]
    public void UsesConfiguredValue() =>
        Assert.Equal(30, new NpgsqlConnectionStringBuilder(DbPool.Apply(Conn, "30")).MaxPoolSize);

    [Fact]
    public void KeepsExplicitConnectionStringValue() =>
        Assert.Equal(Conn + ";Maximum Pool Size=7", DbPool.Apply(Conn + ";Maximum Pool Size=7", "30"));
}
