using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using FehDialogExtractor.Sevices;
using Microsoft.Data.Sqlite;

namespace FehDialogExtractorTest;


[TestClass]
public class HtmlToDatabaseTest
{

    //[TestMethod]
    //public void TestHtmlToSqlite3()
    //{
    //    try
    //    {
    //        HtmlToDatabaseImporter.HtmlToDatabase(DefaultDatabasePath,
    //        [
    //            //"https://shadows.nintendo.com/ja-JP/topics/246/index.html",
    //            "https://shadows.nintendo.com/ja-JP/topics/259/index.html",
    //        ]);
    //    }
    //    finally
    //    {
    //        SqliteConnection.ClearAllPools();
    //    }
    //}

    [TestMethod]
    public void TestHtmlToDatabase()
    {
        var defaultDatabasePath = @"F:\trunk\Websites\fire-emblem.fun\db\fe-shadows.sqlite3";
        string[] defaultTopicUrls =
        [
            "https://shadows.nintendo.com/ja-JP/topics/231/",
            "https://shadows.nintendo.com/ja-JP/topics/239/index.html",
            "https://shadows.nintendo.com/ja-JP/topics/246/index.html",
            "https://shadows.nintendo.com/ja-JP/topics/259/index.html",
        ];
        string[] targetDiscipleNames = ["ユージーン", "チキ", "ペルペトア", "セリカ"];
        string[] discipleCompareColumns =
        [
            "epithet", "class", "color", "weapon_type", "magics", "release_date", "how_to_get", "hp_lv1", "atk_lv1", "hp_shadow_lv1"
        ];
        string[] magicCompareColumns =
        [
            "description", "type", "color", "cool_time", "use_limit", "release_date", "exclusive_to"
        ];

        if (!File.Exists(defaultDatabasePath))
        {
            Assert.Inconclusive($"DB が見つかりません: {defaultDatabasePath}");
            return;
        }

        var tempDatabasePath = Path.Combine(Path.GetTempPath(), $"fe-shadows-test-{Guid.NewGuid():N}.sqlite3");
        File.Copy(defaultDatabasePath, tempDatabasePath, overwrite: true);

        try
        {
            using var expectedConnection = new SqliteConnection($"Data Source={defaultDatabasePath}");
            expectedConnection.Open();
            var expectedMagicNames = ReadExpectedMagicNames(expectedConnection, targetDiscipleNames);

            using (var workingConnection = new SqliteConnection($"Data Source={tempDatabasePath}"))
            {
                workingConnection.Open();
                DeleteTargetRowsForTest(workingConnection, expectedMagicNames, targetDiscipleNames);
            }

            FeShadowsHtmlToDatabaseImporter.HtmlToDatabase(tempDatabasePath, defaultTopicUrls);

            using var actualConnection = new SqliteConnection($"Data Source={tempDatabasePath}");
            actualConnection.Open();

            AssertDiscipleColumnsEqual(expectedConnection, actualConnection, targetDiscipleNames, discipleCompareColumns);
            AssertMagicColumnsEqual(expectedConnection, actualConnection, expectedMagicNames, magicCompareColumns);
        }
        finally
        {
            SqliteConnection.ClearAllPools();

            if (File.Exists(tempDatabasePath))
            {
                File.Delete(tempDatabasePath);
            }
        }
    }

    private static string[] ReadExpectedMagicNames(SqliteConnection connection, IReadOnlyList<string> targetDiscipleNames)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var discipleName in targetDiscipleNames)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT magics FROM disciples WHERE name = @name LIMIT 1";
            command.Parameters.AddWithValue("@name", discipleName);

            var magicsText = Convert.ToString(command.ExecuteScalar()) ?? string.Empty;
            foreach (var token in magicsText.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                names.Add(token);
            }
        }

        return names.ToArray();
    }

    private static void DeleteTargetRowsForTest(
        SqliteConnection connection,
        IReadOnlyList<string> expectedMagicNames,
        IReadOnlyList<string> targetDiscipleNames)
    {
        if (expectedMagicNames.Count > 0)
        {
            using var deleteMagicsByName = connection.CreateCommand();
            var magicNameParameters = expectedMagicNames.Select((_, i) => $"@m{i}").ToArray();
            deleteMagicsByName.CommandText =
                $"DELETE FROM magics WHERE name IN ({string.Join(",", magicNameParameters)})";

            for (var i = 0; i < expectedMagicNames.Count; i++)
            {
                deleteMagicsByName.Parameters.AddWithValue(magicNameParameters[i], expectedMagicNames[i]);
            }

            deleteMagicsByName.ExecuteNonQuery();
        }

        if (targetDiscipleNames.Count == 0)
        {
            return;
        }

        using var deleteDisciples = connection.CreateCommand();
        var discipleNameParameters = targetDiscipleNames.Select((_, i) => $"@d{i}").ToArray();
        deleteDisciples.CommandText =
            $"DELETE FROM disciples WHERE name IN ({string.Join(",", discipleNameParameters)})";

        for (var i = 0; i < targetDiscipleNames.Count; i++)
        {
            deleteDisciples.Parameters.AddWithValue(discipleNameParameters[i], targetDiscipleNames[i]);
        }

        deleteDisciples.ExecuteNonQuery();
    }

    private static void AssertDiscipleColumnsEqual(
        SqliteConnection expectedConnection,
        SqliteConnection actualConnection,
        IReadOnlyList<string> targetDiscipleNames,
        IReadOnlyList<string> discipleCompareColumns)
    {
        foreach (var discipleName in targetDiscipleNames)
        {
            var expectedRow = ReadSingleRowByName(expectedConnection, "disciples", discipleName, "name", discipleCompareColumns);
            var actualRow = ReadSingleRowByName(actualConnection, "disciples", discipleName, "name", discipleCompareColumns);

            Assert.IsNotNull(expectedRow, $"正解DBに {discipleName} の disciples レコードがありません。");
            Assert.IsNotNull(actualRow, $"生成DBに {discipleName} の disciples レコードがありません。");

            foreach (var column in discipleCompareColumns)
            {
                Assert.AreEqual(
                    expectedRow![column],
                    actualRow![column],
                    $"disciples.{column} が一致しません (name={discipleName})");
            }
        }
    }

    private static void AssertMagicColumnsEqual(
        SqliteConnection expectedConnection,
        SqliteConnection actualConnection,
        IReadOnlyList<string> expectedMagicNames,
        IReadOnlyList<string> magicCompareColumns)
    {
        var expectedRows = ReadMagicRowsByNames(expectedConnection, expectedMagicNames, magicCompareColumns);
        var actualRows = ReadMagicRowsByNames(actualConnection, expectedMagicNames, magicCompareColumns);

        var missingNames = expectedRows.Keys.Except(actualRows.Keys).ToArray();
        var extraNames = actualRows.Keys.Except(expectedRows.Keys).ToArray();
        var keyDifferenceMessage =
            $"magics の対象 name が一致しません。missing=[{string.Join(",", missingNames)}], extra=[{string.Join(",", extraNames)}]";

        CollectionAssert.AreEquivalent(
            expectedRows.Keys.ToArray(),
            actualRows.Keys.ToArray(),
            keyDifferenceMessage);

        foreach (var name in expectedRows.Keys)
        {
            foreach (var column in magicCompareColumns)
            {
                var expectedValue = expectedRows[name][column];
                if (string.IsNullOrWhiteSpace(expectedValue))
                {
                    continue;
                }

                var actualValue = actualRows[name][column];

                Assert.AreEqual(
                    expectedValue,
                    actualValue,
                    $"magics.{column} が一致しません (name={name})");
            }
        }
    }

    private static Dictionary<string, string?>? ReadSingleRowByName(
        SqliteConnection connection,
        string table,
        string name,
        string nameColumn,
        IReadOnlyList<string> columns)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT {string.Join(", ", columns)} FROM {table} WHERE {nameColumn} = @name LIMIT 1";
        command.Parameters.AddWithValue("@name", name);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return ReadCurrentRow(columns, reader);
    }

    private static Dictionary<string, Dictionary<string, string?>> ReadMagicRowsByNames(
        SqliteConnection connection,
        IReadOnlyList<string> names,
        IReadOnlyList<string> magicCompareColumns)
    {
        if (names.Count == 0)
        {
            return new Dictionary<string, Dictionary<string, string?>>(StringComparer.Ordinal);
        }

        using var command = connection.CreateCommand();
        var nameParameters = names.Select((_, i) => $"@n{i}").ToArray();
        command.CommandText =
            $"SELECT name, {string.Join(", ", magicCompareColumns)} FROM magics WHERE name IN ({string.Join(",", nameParameters)})";

        for (var i = 0; i < names.Count; i++)
        {
            command.Parameters.AddWithValue(nameParameters[i], names[i]);
        }

        using var reader = command.ExecuteReader();
        var rows = new Dictionary<string, Dictionary<string, string?>>(StringComparer.Ordinal);
        var scores = new Dictionary<string, int>(StringComparer.Ordinal);

        while (reader.Read())
        {
            var name = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            var values = ReadCurrentRow(magicCompareColumns, reader, startIndex: 1);
            var score = GetRowScore(values);

            if (!rows.TryGetValue(name, out var current) || score > scores[name])
            {
                rows[name] = values;
                scores[name] = score;
            }
        }

        return rows;
    }

    private static int GetRowScore(IReadOnlyDictionary<string, string?> row)
    {
        var score = 0;

        foreach (var value in row.Values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                score += 10;
                score += value.Length;
            }
        }

        return score;
    }

    private static Dictionary<string, string?> ReadCurrentRow(
        IReadOnlyList<string> columns,
        SqliteDataReader reader,
        int startIndex = 0)
    {
        var row = new Dictionary<string, string?>(StringComparer.Ordinal);

        for (var i = 0; i < columns.Count; i++)
        {
            var readerIndex = startIndex + i;
            row[columns[i]] = reader.IsDBNull(readerIndex)
                ? null
                : Convert.ToString(reader.GetValue(readerIndex));
        }

        return row;
    }
}
