using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace Wayfinder.Exchange.Tests.SqlServer;

/// <summary>One real SQL Server in a container for every test in the collection; each test gets its own database.</summary>
public sealed class SqlServerContainer : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private int _databases;

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>A new, empty database with the given tables, and its connection string.</summary>
    public string NewDatabase(string createTables)
    {
        var name = $"exchange{Interlocked.Increment(ref _databases)}";
        Run(_container.GetConnectionString(), $"CREATE DATABASE [{name}]");
        var connectionString = new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = name }.ConnectionString;
        Run(connectionString, createTables);
        return connectionString;
    }

    public static void Run(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    public static T Scalar<T>(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return (T)command.ExecuteScalar();
    }
}

[CollectionDefinition(Name)]
public sealed class SqlServerGroup : ICollectionFixture<SqlServerContainer>
{
    public const string Name = "SQL Server";
}
