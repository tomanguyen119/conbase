using System.Data;
using Conbase.Shared;
using Conbase.Application.Abstractions;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Infrastructure.Data;

public sealed class DatabaseOptions
{
    /// <summary>Runtime account: data access only (role conbase_runtime, migration V027). Never sysadmin / db_owner in production.</summary>
    public string ConnectionString { get; set; } = "";
    /// <summary>Schema owner used only to apply migrations (deployment / --migrate). Empty: the runtime connection is used (development).</summary>
    public string? MigrationConnectionString { get; set; }
    /// <summary>Database user of the runtime login; after migrating it is mapped and added to conbase_runtime by the migration account.</summary>
    public string? RuntimeUser { get; set; }
    public string EffectiveMigrationConnectionString => string.IsNullOrWhiteSpace(MigrationConnectionString) ? ConnectionString : MigrationConnectionString;
    public bool AutoMigrate { get; set; } = true;
    public int CommandTimeoutSeconds { get; set; } = 30;
}

/// <summary>One SQL connection per scope; nested InTransactionAsync calls join the outer transaction.</summary>
public sealed class DbSession(DatabaseOptions options) : IDbSession, IAsyncDisposable, IDisposable
{
    private SqlConnection? _connection;
    private SqlTransaction? _transaction;

    public IDbConnection Connection
    {
        get
        {
            if (_connection is null)
            {
                _connection = new SqlConnection(options.ConnectionString);
                _connection.Open();
            }
            return _connection;
        }
    }

    public IDbTransaction? Transaction => _transaction;

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default)
    {
        if (_transaction is not null) return await work();
        _ = Connection;
        _transaction = (SqlTransaction)await _connection!.BeginTransactionAsync(isolation, ct);
        try
        {
            var result = await work();
            await _transaction.CommitAsync(ct);
            return result;
        }
        catch
        {
            try { await _transaction.RollbackAsync(CancellationToken.None); } catch (InvalidOperationException) { /* already rolled back by server */ }
            throw;
        }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public Task InTransactionAsync(Func<Task> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default) =>
        InTransactionAsync(async () => { await work(); return true; }, isolation, ct);

    public void Dispose()
    {
        _transaction?.Dispose();
        _connection?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null) await _transaction.DisposeAsync();
        if (_connection is not null) await _connection.DisposeAsync();
    }
}

/// <summary>Thin helpers so repositories always pass the ambient transaction.</summary>
public abstract class RepositoryBase(IDbSession db)
{
    protected IDbSession Db { get; } = db;

    protected Task<IEnumerable<T>> QueryAsync<T>(string sql, object? p = null) => Db.Connection.QueryAsync<T>(sql, p, Db.Transaction);
    protected Task<T?> FirstAsync<T>(string sql, object? p = null) => Db.Connection.QueryFirstOrDefaultAsync<T>(sql, p, Db.Transaction);
    protected Task<T> ScalarAsync<T>(string sql, object? p = null) => Db.Connection.ExecuteScalarAsync<T>(sql, p, Db.Transaction)!;
    protected Task<int> ExecAsync(string sql, object? p = null) => Db.Connection.ExecuteAsync(sql, p, Db.Transaction);
    protected Task<SqlMapper.GridReader> MultiAsync(string sql, object? p = null) => Db.Connection.QueryMultipleAsync(sql, p, Db.Transaction);

    /// <summary>Converts rowversion to base64 inside SQL so DTOs can carry it as a string.</summary>
    protected static string RowVersionB64(string column) =>
        $"CAST(N'' AS XML).value('xs:base64Binary(sql:column(\"{column}\"))', 'varchar(20)')";

    /// <summary>
    /// Counts, per table, the rows that refer to <paramref name="id"/> of <paramref name="table"/> through a foreign key (self references, e.g. ParentId, are
    /// left out: callers check children themselves). The table list comes from sys.foreign_keys, so a table added by a later migration is covered without code
    /// changes; <paramref name="table"/> must be a constant from the caller, never user input. Soft-deleted referring rows are counted too (conservative).
    /// </summary>
    protected async Task<IReadOnlyList<ReferenceCount>> ReferencesAsync(string table, long id)
    {
        const string sql = """
            DECLARE @q nvarchar(max);
            SELECT @q = STRING_AGG(CAST(N'SELECT N''' + s.name + N'.' + t.name + N''' AS TableName, COUNT_BIG(*) AS Cnt FROM ' + QUOTENAME(s.name) + N'.'
                    + QUOTENAME(t.name) + N' WHERE ' + QUOTENAME(c.name) + N' = @id' AS nvarchar(max)), N' UNION ALL ')
            FROM sys.foreign_key_columns fkc
            JOIN sys.tables t ON t.object_id = fkc.parent_object_id
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
            WHERE fkc.referenced_object_id = OBJECT_ID(@table) AND fkc.parent_object_id <> fkc.referenced_object_id;
            IF @q IS NULL SELECT CAST(N'' AS nvarchar(300)) AS TableName, CAST(0 AS bigint) AS [Count] WHERE 1 = 0;
            ELSE
            BEGIN
                SET @q = N'SELECT TableName, SUM(Cnt) AS [Count] FROM (' + @q + N') x GROUP BY TableName HAVING SUM(Cnt) > 0 ORDER BY TableName';
                EXEC sp_executesql @q, N'@id bigint', @id = @id;
            END
            """;
        return (await QueryAsync<ReferenceCount>(sql, new { table, id })).ToList();
    }

    protected static string? Like(string? search) =>
        string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
}

public static class DapperSetup
{
    private static int _done;

    public static void Configure()
    {
        if (Interlocked.Exchange(ref _done, 1) == 1) return;
        SqlMapper.AddTypeHandler(new DateOnlyHandler());
    }

    private sealed class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public override void SetValue(IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = DbType.Date;
            parameter.Value = value.ToDateTime(TimeOnly.MinValue);
        }

        public override DateOnly Parse(object value) => value switch
        {
            DateTime dt => DateOnly.FromDateTime(dt),
            DateOnly d => d,
            _ => DateOnly.Parse(value.ToString()!, System.Globalization.CultureInfo.InvariantCulture),
        };
    }
}
