using System.Data;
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
