using System.Diagnostics;
using System.Security.Cryptography;
using Estoq.EncryptionSpike;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

// Throwaway spike for docs/technical/encryption.md. Databases live in %TEMP%, never in the repo.
// Usage: dotnet run -c Release -- [rows]   (default 1,000,000)

SQLitePCL.Batteries_V2.Init();

int rows = args.Length > 0 ? int.Parse(args[0]) : 1_000_000;
const int Variants = 10_000;
string dir = Path.Combine(Path.GetTempPath(), "estoq-spike-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(dir);
string encPath = Path.Combine(dir, "enc.db");
string plainPath = Path.Combine(dir, "plain.db");

// Key from DPAPI (machine scope), round-tripped like the real key file will be.
byte[] rawKey = RandomNumberGenerator.GetBytes(32);
byte[] protectedKey = ProtectedData.Protect(rawKey, null, DataProtectionScope.LocalMachine);
string key = Convert.ToHexString(ProtectedData.Unprotect(protectedKey, null, DataProtectionScope.LocalMachine));
Console.WriteLine($"DPAPI LocalMachine round trip: {(Convert.ToHexString(rawKey) == key ? "OK" : "FAIL")} (blob {protectedKey.Length} bytes)");

string Cs(string path, string? pwd) => new SqliteConnectionStringBuilder
{
    DataSource = path,
    Password = pwd ?? "",
    Pooling = false,
}.ToString();

SqliteConnection Open(string path, string? pwd)
{
    var c = new SqliteConnection(Cs(path, pwd));
    c.Open();
    return c;
}

long Scalar(SqliteConnection c, string sql) => Convert.ToInt64(new SqliteCommand(sql, c).ExecuteScalar());

void Pragmas(SqliteConnection c)
{
    foreach (var p in new[] { "PRAGMA foreign_keys=ON", "PRAGMA journal_mode=WAL", "PRAGMA busy_timeout=5000", "PRAGMA synchronous=NORMAL" })
        new SqliteCommand(p, c).ExecuteNonQuery();
}

string Verdict(bool ok) => ok ? "PASS" : "FAIL";

// ---------- 1. Migrations on encrypted + plain ----------
Console.WriteLine("\n== 1. EF Core migrations ==");
foreach (var (path, pwd) in new[] { (encPath, key), (plainPath, (string?)null) })
{
    var opts = new DbContextOptionsBuilder<SpikeDbContext>().UseSqlite(Cs(path, pwd)).Options;
    using var ctx = new SpikeDbContext(opts);
    ctx.Database.Migrate();
    var applied = ctx.Database.GetAppliedMigrations().Count();
    Console.WriteLine($"{Path.GetFileName(path)}: applied {applied} migration(s)");
}

// ---------- 2. EF Core read/write on encrypted ----------
Console.WriteLine("\n== 2. EF Core CRUD on encrypted ==");
{
    var opts = new DbContextOptionsBuilder<SpikeDbContext>().UseSqlite(Cs(encPath, key)).Options;
    using var ctx = new SpikeDbContext(opts);
    ctx.Variants.Add(new Variant { VariantId = "ef-1", Sku = "EF-1", Name = "EF test" });
    ctx.SaveChanges();
    ctx.StockMovements.Add(new StockMovement { VariantId = "ef-1", MovementDate = "2026-01-01", MovementType = "in", MovementQuantity = 5 });
    ctx.SaveChanges();
    var back = ctx.StockMovements.Count(m => m.VariantId == "ef-1");
    Console.WriteLine($"EF insert + query: {Verdict(back == 1)}");
    ctx.StockMovements.RemoveRange(ctx.StockMovements.Where(m => m.VariantId == "ef-1"));
    ctx.Variants.RemoveRange(ctx.Variants.Where(v => v.VariantId == "ef-1"));
    ctx.SaveChanges();
}

// ---------- 3. Encryption behaviour ----------
Console.WriteLine("\n== 3. Encryption behaviour ==");
{
    byte[] encHead = new byte[16], plainHead = new byte[16];
    using (var f = new FileStream(encPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) f.ReadExactly(encHead);
    using (var f = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) f.ReadExactly(plainHead);
    bool encHasMagic = System.Text.Encoding.ASCII.GetString(encHead).StartsWith("SQLite format 3", StringComparison.Ordinal);
    bool plainHasMagic = System.Text.Encoding.ASCII.GetString(plainHead).StartsWith("SQLite format 3", StringComparison.Ordinal);
    Console.WriteLine($"Plain file has SQLite header: {plainHasMagic}; encrypted file has SQLite header: {encHasMagic} -> {Verdict(plainHasMagic && !encHasMagic)}");

    // Without key
    TryRead("no key", () => { using var c = Open(encPath, null); return Scalar(c, "SELECT count(*) FROM sqlite_master"); });
    // Wrong key
    string wrong = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    TryRead("wrong key", () => { using var c = Open(encPath, wrong); return Scalar(c, "SELECT count(*) FROM sqlite_master"); });
    // Right key
    TryRead("right key", () => { using var c = Open(encPath, key); return Scalar(c, "SELECT count(*) FROM sqlite_master"); });
    // Plain DB opened with a key
    TryRead("plain db opened with key", () => { using var c = Open(plainPath, key); return Scalar(c, "SELECT count(*) FROM sqlite_master"); });

    // Active cipher
    using (var cc = Open(encPath, key))
        Console.WriteLine($"Active cipher: {new SqliteCommand("PRAGMA cipher", cc).ExecuteScalar()}");

    // Re-key
    string newKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    using (var c = Open(encPath, key))
    {
        // Rekeying is refused in WAL mode: switch to DELETE first, then back (finding recorded in encryption.md).
        new SqliteCommand("PRAGMA journal_mode=DELETE", c).ExecuteNonQuery();
        new SqliteCommand($"PRAGMA rekey = '{newKey}'", c).ExecuteNonQuery();
        new SqliteCommand("PRAGMA journal_mode=WAL", c).ExecuteNonQuery();
    }
    TryRead("rekey: new key", () => { using var c = Open(encPath, newKey); return Scalar(c, "SELECT count(*) FROM sqlite_master"); });
    TryRead("rekey: old key (must fail)", () => { using var c = Open(encPath, key); return Scalar(c, "SELECT count(*) FROM sqlite_master"); });
    using (var c = Open(encPath, newKey))
    {
        new SqliteCommand("PRAGMA journal_mode=DELETE", c).ExecuteNonQuery();
        new SqliteCommand($"PRAGMA rekey = '{key}'", c).ExecuteNonQuery();
        new SqliteCommand("PRAGMA journal_mode=WAL", c).ExecuteNonQuery();
    }
}

void TryRead(string label, Func<long> f)
{
    try { Console.WriteLine($"  {label}: opened, {f()} schema objects"); }
    catch (SqliteException e) { Console.WriteLine($"  {label}: SqliteException code {e.SqliteErrorCode}: {e.Message}"); }
    catch (Exception e) { Console.WriteLine($"  {label}: UNEXPECTED {e.GetType().Name}: {e.Message}"); }
}

// ---------- 4. Bulk load + benchmark ----------
Console.WriteLine($"\n== 4. Benchmark: {Variants:N0} variants, {rows:N0} stock_movements ==");
var results = new Dictionary<string, Dictionary<string, double>>();
foreach (var (label, path, pwd) in new[] { ("plain", plainPath, (string?)null), ("encrypted", encPath, key) })
{
    var r = new Dictionary<string, double>();
    results[label] = r;
    using var c = Open(path, pwd);
    Pragmas(c);

    // insert
    var sw = Stopwatch.StartNew();
    using (var tx = c.BeginTransaction())
    {
        using var vc = c.CreateCommand();
        vc.Transaction = tx;
        vc.CommandText = "INSERT INTO variants(variant_id, sku, variant_name) VALUES ($i,$s,$n)";
        var vi = vc.Parameters.Add("$i", SqliteType.Text); var vs = vc.Parameters.Add("$s", SqliteType.Text); var vn = vc.Parameters.Add("$n", SqliteType.Text);
        for (int v = 0; v < Variants; v++) { vi.Value = $"var-{v:D6}"; vs.Value = $"SKU-{v:D6}"; vn.Value = $"Variant {v}"; vc.ExecuteNonQuery(); }

        using var mc = c.CreateCommand();
        mc.Transaction = tx;
        mc.CommandText = "INSERT INTO stock_movements(variant_id, movement_date, movement_type, movement_quantity, reference_id) VALUES ($v,$d,$t,$q,$r)";
        var pv = mc.Parameters.Add("$v", SqliteType.Text); var pd = mc.Parameters.Add("$d", SqliteType.Text);
        var pt = mc.Parameters.Add("$t", SqliteType.Text); var pq = mc.Parameters.Add("$q", SqliteType.Integer); var pr = mc.Parameters.Add("$r", SqliteType.Text);
        var rnd = new Random(42);
        var start = new DateTime(2025, 1, 1);
        string[] types = ["sale", "purchase", "adjustment", "return"];
        for (int i = 0; i < rows; i++)
        {
            pv.Value = $"var-{rnd.Next(Variants):D6}";
            pd.Value = start.AddMinutes(rnd.Next(0, 2 * 365 * 24 * 60)).ToString("yyyy-MM-ddTHH:mm:ss");
            pt.Value = types[rnd.Next(types.Length)];
            pq.Value = rnd.Next(-5, 20);
            pr.Value = $"ref-{i}";
            mc.ExecuteNonQuery();
        }
        tx.Commit();
    }
    r["insert (table + 2 indexes, 1 tx)"] = sw.Elapsed.TotalSeconds;

    sw.Restart();
    new SqliteCommand("PRAGMA wal_checkpoint(TRUNCATE)", c).ExecuteNonQuery();
    r["checkpoint"] = sw.Elapsed.TotalSeconds;
}

// queries on fresh connections (cold cache), 3 runs, take best
foreach (var (label, path, pwd) in new[] { ("plain", plainPath, (string?)null), ("encrypted", encPath, key) })
{
    var r = results[label];
    r["open + first query (ms)"] = Time(() => { using var c = Open(path, pwd); Pragmas(c); Scalar(c, "SELECT count(*) FROM variants"); }, 5) * 1000;

    using var c = Open(path, pwd);
    Pragmas(c);
    r["count(*) stock_movements"] = Time(() => Scalar(c, "SELECT count(*) FROM stock_movements"), 3);

    var rnd = new Random(7);
    r["1,000 lookups by variant+date range (ms)"] = Time(() =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT movement_id, movement_date, movement_quantity FROM stock_movements WHERE variant_id=$v AND movement_date>=$a AND movement_date<$b ORDER BY movement_date DESC";
        var pv = cmd.Parameters.Add("$v", SqliteType.Text); var pa = cmd.Parameters.Add("$a", SqliteType.Text); var pb = cmd.Parameters.Add("$b", SqliteType.Text);
        pa.Value = "2025-06-01"; pb.Value = "2025-09-01";
        for (int i = 0; i < 1000; i++)
        {
            pv.Value = $"var-{rnd.Next(Variants):D6}";
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) { _ = rd.GetInt64(0); }
        }
    }, 3) * 1000;

    r["stock on hand for 1,000 variants (sum, ms)"] = Time(() =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(SUM(movement_quantity),0) FROM stock_movements WHERE variant_id=$v";
        var pv = cmd.Parameters.Add("$v", SqliteType.Text);
        for (int i = 0; i < 1000; i++) { pv.Value = $"var-{rnd.Next(Variants):D6}"; cmd.ExecuteScalar(); }
    }, 3) * 1000;

    r["date range 1 month, list (rows read)"] = Time(() =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT movement_id, variant_id, movement_quantity FROM stock_movements WHERE movement_date>='2025-06-01' AND movement_date<'2025-07-01'";
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) { _ = rd.GetInt64(0); }
    }, 3);

    r["aggregate: sum by variant, full table"] = Time(() =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT variant_id, SUM(movement_quantity) FROM stock_movements GROUP BY variant_id";
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) { _ = rd.GetInt64(1); }
    }, 3);

    r["aggregate: sum by month + type, full table"] = Time(() =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT substr(movement_date,1,7), movement_type, SUM(movement_quantity) FROM stock_movements GROUP BY 1,2";
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) { _ = rd.GetInt64(2); }
    }, 3);

    // single-row writes in autocommit (typical POS sale), WAL
    r["500 single-row inserts, autocommit (ms)"] = Time(() =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO stock_movements(variant_id, movement_date, movement_type, movement_quantity) VALUES ('var-000001','2026-01-01T00:00:00','sale',-1)";
        for (int i = 0; i < 500; i++) cmd.ExecuteNonQuery();
    }, 1) * 1000;

    // EF Core 10,000-row SaveChanges
    var opts = new DbContextOptionsBuilder<SpikeDbContext>().UseSqlite(Cs(path, pwd)).Options;
    r["EF Core SaveChanges 10,000 rows"] = Time(() =>
    {
        using var ctx = new SpikeDbContext(opts);
        for (int i = 0; i < 10_000; i++)
            ctx.StockMovements.Add(new StockMovement { VariantId = "var-000002", MovementDate = "2026-02-01T00:00:00", MovementType = "sale", MovementQuantity = 1 });
        ctx.SaveChanges();
    }, 1);

    r["file size (MB)"] = new FileInfo(path).Length / 1048576.0;
}

// ---------- 5. Online backup API ----------
Console.WriteLine("\n== 5. Online backup API ==");
{
    string bk = Path.Combine(dir, "backup-enc.db");
    var sw = Stopwatch.StartNew();
    using (var src = Open(encPath, key))
    using (var dst = Open(bk, key))
        src.BackupDatabase(dst);
    double secs = sw.Elapsed.TotalSeconds;
    using var chk = Open(bk, key);
    long n = Scalar(chk, "SELECT count(*) FROM stock_movements");
    byte[] head = new byte[16];
    using (var f = new FileStream(bk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) f.ReadExactly(head);
    bool magic = System.Text.Encoding.ASCII.GetString(head).StartsWith("SQLite format 3", StringComparison.Ordinal);
    Console.WriteLine($"Encrypted -> encrypted backup: {n:N0} rows, {secs:F2}s, plain header present: {magic} -> {Verdict(n >= rows && !magic)}");
    TryRead("backup opened without key", () => { using var c = Open(bk, null); return Scalar(c, "SELECT count(*) FROM stock_movements"); });
}

// ---------- Report ----------
Console.WriteLine("\n== Results (seconds unless noted) ==");
Console.WriteLine($"{"metric",-50}{"plain",12}{"encrypted",12}{"ratio",8}");
foreach (var k in results["plain"].Keys)
{
    double a = results["plain"][k], b = results["encrypted"][k];
    Console.WriteLine($"{k,-50}{a,12:F3}{b,12:F3}{(a > 0 ? b / a : 0),8:F2}x");
}

try { Directory.Delete(dir, true); } catch { /* best effort */ }

static double Time(Action a, int runs)
{
    double best = double.MaxValue;
    for (int i = 0; i < runs; i++)
    {
        var sw = Stopwatch.StartNew();
        a();
        best = Math.Min(best, sw.Elapsed.TotalSeconds);
    }
    return best;
}
