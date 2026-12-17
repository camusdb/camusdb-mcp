/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Text.Json;
using CamusDB.Client;
using CamusDB.Mcp.Client;
using CamusDB.Mcp.Tools;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// Tests for a database name that selects a schema edition (<c>shop@v2</c>): the check of the name, and
/// the tools against a database with a live edition migration.
///
/// Schema editions are newer than CamusDB 0.20.0. The live test skips on a server that does not know them.
/// </summary>
[Collection("CamusServer")]
public sealed class TestSchemaEditions
{
    private readonly CamusServerFixture _fx;

    public TestSchemaEditions(CamusServerFixture fx) => _fx = fx;

    private CamusClient Camus => _fx.Client;

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    [Theory]
    [InlineData("shop", "shop")]
    [InlineData("_shop1", "_shop1")]
    [InlineData("shop@v2", "shop")]
    [InlineData("shop@2026_12", "shop")]
    public void ValidateDatabase_AcceptsNameWithOptionalEdition(string name, string database)
    {
        Assert.Equal(name, IdentifierValidator.ValidateDatabase(name));
        Assert.Equal(database, IdentifierValidator.WithoutEdition(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("@v2")]
    [InlineData("shop@")]
    [InlineData("shop@a@b")]
    [InlineData("shop @v2")]
    [InlineData("shop@v2; DROP TABLE t")]
    [InlineData("shop@v-2")]
    [InlineData("shop@v2\n")]
    [InlineData("1shop@v2")]
    public void ValidateDatabase_RejectsOtherText(string name)
    {
        CamusException ex = Assert.Throws<CamusException>(() => IdentifierValidator.ValidateDatabase(name));
        Assert.Equal("CADB0400", ex.Code);
    }

    /// <summary>CREATE DATABASE takes the name of a database, so an edition there is a mistake.</summary>
    [Fact]
    public async Task CreateDatabase_WithEdition_IsRefused()
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.CreateDatabase(Camus, "shop@v2", ct: CancellationToken.None));
        Assert.Equal("CADB0400", ex.Code);
    }

    private async Task SkipWithoutEditionsAsync()
    {
        _fx.SkipIfUnavailable();

        try
        {
            await Camus.QueryAsync(_fx.Database, "SHOW EDITIONS", null, 0, CancellationToken.None);
        }
        catch (CamusException ex)
        {
            Skip.If(true, $"The server has no schema editions: {ex.Message}");
        }
    }

    /// <summary>Runs <paramref name="statements"/> in one edition block: an explicit transaction that starts with BEGIN EDITION.</summary>
    private async Task RunEditionBlockAsync(string database, string edition, params string[] statements)
    {
        await using CamusConnection connection = new(_fx.Config.BuildConnectionString(database));
        await connection.OpenAsync();
        CamusTransaction transaction = await connection.BeginTransactionAsync();

        foreach (string sql in (string[])[$"BEGIN EDITION '{edition}'", .. statements])
        {
            using CamusCommand command = connection.CreateCamusCommand(sql);
            command.Transaction = transaction;
            await command.ExecuteDDLAsync();
        }

        await transaction.CommitAsync();
    }

    [SkippableFact]
    public async Task Tools_ReadAndWriteThroughTheNamedEdition()
    {
        await SkipWithoutEditionsAsync();

        CancellationToken ct = CancellationToken.None;
        string database = "mcp_ed_" + Guid.NewGuid().ToString("N")[..12];
        string edition = database + "@v2";
        try
        {
            await CamusDbTools.CreateDatabase(Camus, database, ct: ct);
            await CamusDbTools.CreateTable(
                Camus, database, "orders",
                [
                    new ColumnDefinition { Name = "id", Type = "int64", Primary = true },
                    new ColumnDefinition { Name = "note", Type = "string" },
                ],
                ct: ct);
            await CamusDbTools.InsertRows(Camus, database, "orders", [new() { ["id"] = Json(1), ["note"] = Json("a") }], ct: ct);

            await RunEditionBlockAsync(database, "v2",
                "ALTER TABLE orders ADD COLUMN region string NOT NULL USING ('unknown')",
                "ALTER TABLE orders RENAME COLUMN note TO remark",
                "ALTER TABLE orders RENAME TO customer_orders");

            // Each edition has its own names for the same table.
            Assert.Equal(["customer_orders"], (await CamusDbTools.ListTables(Camus, edition, ct)).Tables);
            GetTableSchemaResult schema = await CamusDbTools.GetTableSchema(Camus, edition, "customer_orders", ct);
            Assert.Equal(["id", "remark", "region"], schema.Columns.Select(c => c["Field"] as string));
            ShowCreateResult ddl = await CamusDbTools.ShowCreate(Camus, edition, "customer_orders", ct: ct);
            Assert.Contains("remark", ddl.Ddl);

            // A write of the new columns needs the edition, and the error without it gives the fix.
            Dictionary<string, JsonElement> row = new() { ["id"] = Json(2), ["remark"] = Json("b"), ["region"] = Json("eu") };
            CamusException unnamed = await Assert.ThrowsAsync<CamusException>(() =>
                CamusDbTools.InsertRows(Camus, database, "customer_orders", [row], ct: ct));
            Assert.Equal("CADB0857", unnamed.Code);
            Assert.Contains("<database>@<edition>", unnamed.Message);

            Assert.Equal(1, (await CamusDbTools.InsertRows(Camus, edition, "customer_orders", [row], ct: ct)).Inserted);
            SelectQueryResult selected = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, edition, "SELECT region FROM customer_orders ORDER BY id", ct: ct);
            Assert.Equal(["unknown", "eu"], selected.Rows.Select(r => r["region"] as string));
            Assert.NotEmpty((await CamusDbTools.ExplainQuery(Camus, edition, "SELECT remark FROM customer_orders", ct: ct)).Plan);

            // These tools put the database in the SQL text, which takes the name without the edition.
            Assert.Empty((await CamusDbTools.ListBranches(Camus, edition, ct)).Branches);
            Assert.Empty((await CamusDbTools.ListAncestors(Camus, edition, ct)).Ancestors);
            await CamusDbTools.ListExtensions(Camus, _fx.Config, edition, ct);

            CamusException unknown = await Assert.ThrowsAsync<CamusException>(() =>
                CamusDbTools.ListTables(Camus, database + "@nope", ct));
            Assert.Equal("CADB0853", unknown.Code);
            Assert.Contains("SHOW EDITIONS", unknown.Message);
        }
        finally
        {
            try { await Camus.ExecuteNonQueryAsync(_fx.Database, $"DROP DATABASE {database}", null, ct); } catch { }
        }
    }
}
