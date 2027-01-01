using FehDialogExtractor.Sevices;
using Microsoft.Data.Sqlite;

namespace FehDialogExtractorTest;

[TestClass]
public class SkillDatabaseTests
{
    [TestMethod]
    public void AddSkillRowsToSqlite3Db_InsertsNewSkillsAndSkipsExistingNames()
    {
        var path = Path.Combine(Path.GetTempPath(), $"feh-skill-test-{Guid.NewGuid():N}.sqlite3");
        try
        {
            using (var connection = new SqliteConnection($"Data Source={path}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE skills (name TEXT, description TEXT, type TEXT, count INTEGER, might INTEGER)";
                command.ExecuteNonQuery();
            }

            SkillInfoExtractor.AddSkillRowsToSqlite3Db([new SkillInfo("test", "description", "weapon", -1, 16)], path);
            SkillInfoExtractor.AddSkillRowsToSqlite3Db([new SkillInfo("test", "changed", "special", 3, -1)], path);

            using var resultConnection = new SqliteConnection($"Data Source={path}");
            resultConnection.Open();
            using var result = resultConnection.CreateCommand();
            result.CommandText = "SELECT name, description, type, count, might FROM skills";
            using var reader = result.ExecuteReader();
            Assert.IsTrue(reader.Read());
            Assert.AreEqual("test", reader.GetString(0));
            Assert.AreEqual("description", reader.GetString(1));
            Assert.AreEqual("weapon", reader.GetString(2));
            Assert.IsTrue(reader.IsDBNull(3));
            Assert.AreEqual(16L, reader.GetInt64(4));
            Assert.IsFalse(reader.Read());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
