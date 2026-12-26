using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// K-95: two lines of migrations were joined. The database they build together has exactly the tables, columns, checks, indexes and foreign
    /// keys of the model (the unit test compares the model with the snapshot), so no line's migration is lost and none is applied twice.
    /// </summary>
    [SqlServerFact]
    public async Task The_accounting_migrations_build_exactly_the_schema_of_the_model()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        var tables = db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables
            .Where(table => table.Schema == "accounting" && !table.IsExcludedFromMigrations).ToArray();
        Assert.NotEmpty(tables);

        var expected = tables.Select(table => $"table {table.Name}")
            .Concat(tables.SelectMany(table => table.Columns.Select(column =>
                $"column {table.Name}.{column.Name} {(column.StoreType == "rowversion" ? "timestamp" : column.StoreType)} {(column.IsNullable ? "null" : "not null")}")))
            .Concat(tables.SelectMany(table => table.CheckConstraints.Select(check => $"check {table.Name}.{check.Name}")))
            .Concat(tables.SelectMany(table => table.Indexes.Select(index =>
                $"index {table.Name}.{index.Name} {(index.IsUnique ? "unique" : "plain")} {(index.Filter is null ? "all" : "filtered")} {string.Join(',', index.Columns.Select(column => column.Name))}")))
            .Concat(tables.SelectMany(table => table.UniqueConstraints.Select(key =>
                $"key {table.Name}.{key.Name} {string.Join(',', key.Columns.Select(column => column.Name))}")))
            .Concat(tables.SelectMany(table => table.ForeignKeyConstraints.Select(key => $"foreign key {table.Name}.{key.Name}")))
            .Order(StringComparer.Ordinal).ToArray();

        const string Columns = "(SELECT STRING_AGG(CAST(c.name AS nvarchar(max)), ',') WITHIN GROUP (ORDER BY ic.key_ordinal) FROM sys.index_columns ic "
            + "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id "
            + "AND ic.is_included_column = 0)";
        const string Own = "t.schema_id = SCHEMA_ID('accounting') AND t.name <> N'__EFMigrationsHistory'";
        var actual = new List<string>();
        await using (var connection = new SqlConnection(db.Database.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT CONCAT('table ', t.name) FROM sys.tables t WHERE {Own} "
                + "UNION ALL SELECT CONCAT('column ', t.name, '.', c.name, ' ', y.name, CASE WHEN y.name IN ('nvarchar', 'nchar') THEN CONCAT('(', "
                + "CASE WHEN c.max_length = -1 THEN 'max' ELSE CAST(c.max_length / 2 AS varchar(9)) END, ')') WHEN y.name IN ('varchar', 'char', 'varbinary', 'binary') "
                + "THEN CONCAT('(', CASE WHEN c.max_length = -1 THEN 'max' ELSE CAST(c.max_length AS varchar(9)) END, ')') WHEN y.name = 'decimal' "
                + "THEN CONCAT('(', c.precision, ',', c.scale, ')') WHEN y.name IN ('datetimeoffset', 'datetime2') AND c.scale <> 7 THEN CONCAT('(', c.scale, ')') END, "
                + "CASE c.is_nullable WHEN 1 THEN ' null' ELSE ' not null' END) FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id "
                + $"JOIN sys.types y ON y.user_type_id = c.user_type_id WHERE {Own} "
                + $"UNION ALL SELECT CONCAT('check ', t.name, '.', k.name) FROM sys.tables t JOIN sys.check_constraints k ON k.parent_object_id = t.object_id WHERE {Own} "
                + $"UNION ALL SELECT CONCAT('foreign key ', t.name, '.', k.name) FROM sys.tables t JOIN sys.foreign_keys k ON k.parent_object_id = t.object_id WHERE {Own} "
                + $"UNION ALL SELECT CONCAT('key ', t.name, '.', i.name, ' ', {Columns}) FROM sys.tables t JOIN sys.indexes i ON i.object_id = t.object_id "
                + $"WHERE {Own} AND (i.is_primary_key = 1 OR i.is_unique_constraint = 1) "
                + "UNION ALL SELECT CONCAT('index ', t.name, '.', i.name, CASE i.is_unique WHEN 1 THEN ' unique' ELSE ' plain' END, "
                + $"CASE i.has_filter WHEN 1 THEN ' filtered ' ELSE ' all ' END, {Columns}) FROM sys.tables t JOIN sys.indexes i ON i.object_id = t.object_id "
                + $"WHERE {Own} AND i.type > 0 AND i.is_primary_key = 0 AND i.is_unique_constraint = 0";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) actual.Add(reader.GetString(0));
        }

        Assert.Equal(expected, actual.Order(StringComparer.Ordinal));

        // The body of a check is compared too: SQL Server rewrites what it stores, so the model's own text is stored beside it, on an empty copy.
        foreach (var table in tables.Where(table => table.CheckConstraints.Any()))
        {
            await run.ExecuteAsync($"SELECT TOP (0) * INTO dbo.[{table.Name}] FROM accounting.[{table.Name}]; "
                + string.Join(' ', table.CheckConstraints.Select(check => $"ALTER TABLE dbo.[{table.Name}] ADD CONSTRAINT [{check.Name}] CHECK ({check.Sql});")));
        }

        const string Bodies = "FROM sys.check_constraints k JOIN sys.check_constraints m ON m.name = k.name AND m.parent_object_id = OBJECT_ID(CONCAT('dbo.', "
            + "QUOTENAME(OBJECT_NAME(k.parent_object_id)))) WHERE k.schema_id = SCHEMA_ID('accounting')";
        Assert.Equal(tables.Sum(table => table.CheckConstraints.Count()), await run.ScalarAsync<int>($"SELECT COUNT(*) {Bodies}"));
        Assert.Equal("", await run.ScalarAsync<string>($"SELECT ISNULL(STRING_AGG(CAST(k.name AS nvarchar(max)), ','), '') {Bodies} "
            + "AND k.definition COLLATE Latin1_General_100_BIN2 <> m.definition COLLATE Latin1_General_100_BIN2"));
    }
}
