using System.Reflection;
using Microsoft.Data.Sqlite;

namespace DataMeter.Storage;

public sealed class SchemaMigrator
{
    private const int LatestVersion = 1;

    private static readonly (int Version, string ResourceName)[] Migrations =
    [
        (1, "DataMeter.Storage.Migrations.001_InitialSchema.sql"),
    ];

    private readonly SqliteConnectionFactory _connectionFactory;

    public SchemaMigrator(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public int CurrentVersion
    {
        get
        {
            using var connection = _connectionFactory.CreateOpenConnection();
            return ReadUserVersion(connection);
        }
    }

    public void Migrate()
    {
        using var connection = _connectionFactory.CreateOpenConnection();
        var currentVersion = ReadUserVersion(connection);
        if (currentVersion >= LatestVersion)
        {
            return;
        }

        foreach (var (version, resourceName) in Migrations)
        {
            if (version <= currentVersion)
            {
                continue;
            }

            var sql = LoadEmbeddedSql(resourceName);
            using var tx = connection.BeginTransaction();

            using (var command = connection.CreateCommand())
            {
                command.Transaction = tx;
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            using (var versionCommand = connection.CreateCommand())
            {
                versionCommand.Transaction = tx;
                versionCommand.CommandText = $"PRAGMA user_version = {version};";
                versionCommand.ExecuteNonQuery();
            }

            tx.Commit();
            currentVersion = version;
        }
    }

    private static int ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var result = command.ExecuteScalar();
        return result is null ? 0 : Convert.ToInt32(result);
    }

    private static string LoadEmbeddedSql(string resourceName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded SQL migration not found: {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
