using System.Diagnostics;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Security;
using Microsoft.Data.Sqlite;

var dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "estoq");
var dbPath = Environment.GetEnvironmentVariable("ESTOQ_DB") ?? Path.Combine(dataFolder, "Data", "estoq.db");
var mode = args.Length > 0 ? args[0] : "inspect";
var key = new DatabaseKeyStore(dataFolder).Read();
SQLitePCL.Batteries_V2.Init();

using var connection = new SqliteConnection(EstoqDatabase.ConnectionString(dbPath, key, pooling: false));
connection.Open();
Exec(connection, "PRAGMA foreign_keys=ON; PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=5000;");

switch (mode)
{
    case "inspect": Inspect(connection); break;
    case "seed": new Estoq.SpeedSeed.Seeder(connection, 50_000, 500_000, 2_000_000, 4).Run(); break;
    case "time": Estoq.SpeedSeed.Timing.Run(dbPath, key, args.Length > 1 ? args[1] : null); break;
    case "plan": Estoq.SpeedSeed.Plans.Run(dbPath, key, args[1]); break;
    case "sql": foreach (var row in Rows(connection, args[1])) Console.WriteLine(string.Join(" | ", row)); break;
    default: Console.WriteLine("unknown mode"); break;
}

static void Inspect(SqliteConnection c)
{
    foreach (var t in Rows(c, "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name"))
    {
        Console.WriteLine($"{t[0],-22} {Scalar(c, $"SELECT count(*) FROM {t[0]}")}");
    }
    foreach (var q in new[] {
        "SELECT user_id, full_name, role, is_active FROM users",
        "SELECT setting_key, setting_value FROM store_settings",
        "SELECT * FROM locations", "SELECT * FROM currencies", "SELECT * FROM number_counters",
        "SELECT * FROM discounts", "SELECT name, tbl_name FROM sqlite_master WHERE type='index' AND name NOT LIKE 'sqlite_%' ORDER BY tbl_name" })
    {
        Console.WriteLine("-- " + q);
        foreach (var r in Rows(c, q)) Console.WriteLine("  " + string.Join(" | ", r));
    }
}

static void Exec(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
static object? Scalar(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return cmd.ExecuteScalar(); }
static List<object?[]> Rows(SqliteConnection c, string sql)
{
    using var cmd = c.CreateCommand(); cmd.CommandText = sql; using var r = cmd.ExecuteReader();
    var list = new List<object?[]>();
    while (r.Read()) { var row = new object?[r.FieldCount]; for (var i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i); list.Add(row); }
    return list;
}
