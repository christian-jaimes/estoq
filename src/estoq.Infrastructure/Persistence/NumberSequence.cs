using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Estoq.Infrastructure.Persistence;

/// <summary>
/// Hands out receipt and return numbers from the <c>number_counters</c> row. The increment runs inside the caller's
/// transaction and takes the database write lock, so two tills never get the same number and a rolled-back sale
/// releases its number. Never max()+1.
/// </summary>
public static class NumberSequence
{
    /// <summary>The next receipt number, six digits, for example 000004.</summary>
    public static string NextReceipt(EstoqDbContext context) =>
        Next(context, EstoqDbContext.ReceiptCounter).ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>The next return number, for example R-000004.</summary>
    public static string NextReturn(EstoqDbContext context) =>
        "R-" + Next(context, EstoqDbContext.ReturnCounter).ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>Raises a counter to at least <paramref name="value"/> (used when importing existing numbers).</summary>
    public static void RaiseTo(EstoqDbContext context, string counter, long value)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Database.ExecuteSql(
            $"UPDATE number_counters SET last_value = max(last_value, {value}) WHERE counter_name = {counter}");
    }

    private static long Next(EstoqDbContext context, string counter)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A number may only be taken inside a transaction.");
        }

        var connection = context.Database.GetDbConnection();
        using var command = connection.CreateCommand();
        command.Transaction = context.Database.CurrentTransaction.GetDbTransaction();
        command.CommandText =
            "UPDATE number_counters SET last_value = last_value + 1 WHERE counter_name = $name RETURNING last_value";
        var name = command.CreateParameter();
        name.ParameterName = "$name";
        name.Value = counter;
        command.Parameters.Add(name);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
