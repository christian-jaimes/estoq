using Estoq.Core.Roles;
using Estoq.Core.Stock;
using Estoq.Infrastructure.Auditing;
using Estoq.Infrastructure.Persistence;
using Estoq.Infrastructure.Persistence.Entities;
using Estoq.Infrastructure.Sales;
using Estoq.Infrastructure.Security;
using Estoq.Infrastructure.Stock;
using Estoq.UseCases.Auditing;
using Estoq.UseCases.Security;
using Xunit;

namespace Estoq.Infrastructure.Tests;

public sealed class PermissionsAndAuditTests : IDisposable
{
    private readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private static NewSale Sale(Fixture f, int variant, int quantity) => new(
        f.Now, f.UserId, f.CurrencyId, f.LocationId, 0, 0, "Excluded",
        Scaled.From(25m) * quantity, 0, 0, Scaled.From(25m) * quantity,
        [new NewSaleLine(variant, quantity, Scaled.From(25m), Scaled.From(10m))],
        [new NewPayment(1, f.CurrencyId, Scaled.From(25m) * quantity, Scaled.Factor, Scaled.From(25m) * quantity)]);

    private (Fixture F, int ManagerId, int CashierId, ActionGuard Guard) Setup()
    {
        var f = _db.Seed();
        using var context = _db.Context();
        var manager = new User { FullName = "Marta", UserCode = "482913", Role = "Manager", CreatedAt = f.Now, UpdatedAt = f.Now };
        var cashier = new User { FullName = "Cam", UserCode = "570146", Role = "Cashier", CreatedAt = f.Now, UpdatedAt = f.Now };
        var inactive = new User { FullName = "Old", UserCode = "315208", Role = "Manager", IsActive = false, CreatedAt = f.Now, UpdatedAt = f.Now };
        context.AddRange(manager, cashier, inactive);
        context.SaveChanges();
        return (f, manager.UserId, cashier.UserId, new ActionGuard(new DbApprovalVerifier(_db.Context)));
    }

    private string ReceiptOf(Fixture f, int quantity = 2)
    {
        using var context = _db.Context();
        return SaleWriter.Complete(context, Sale(f, f.VariantA, quantity)).ReceiptNumber;
    }

    private string SaleStatus(string receipt) => _db.Context().Sales.Single(s => s.ReceiptNumber == receipt).Status;

    [Fact]
    public void Verifier_accepts_only_active_managers_and_owners()
    {
        var (f, managerId, _, _) = Setup();
        var verifier = new DbApprovalVerifier(_db.Context);

        Assert.Equal(f.UserId, verifier.Verify("123456")?.UserId);
        Assert.Equal(UserRole.Owner, verifier.Verify("123456")?.Role);
        Assert.Equal(managerId, verifier.Verify(" 482913 ")?.UserId);
        Assert.Null(verifier.Verify("570146"));
        Assert.Null(verifier.Verify("315208"));
        Assert.Null(verifier.Verify("999999"));
        Assert.Null(verifier.Verify(""));
    }

    [Fact]
    public void Cashier_void_without_a_code_changes_nothing()
    {
        var (f, _, cashierId, guard) = Setup();
        var receipt = ReceiptOf(f);
        var actor = new Actor(cashierId, "Cam", UserRole.Cashier);
        using var context = _db.Context();

        var error = SaleVoider.Void(context, guard, actor, receipt, "Mistake", null, f.Now.ToLocalTime(), f.LocationId);

        Assert.Equal(VoidError.ApprovalRequired, error);
        Assert.Equal("Completed", SaleStatus(receipt));
        Assert.Equal(8, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantA}"));
        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM audit_logs WHERE event_type = 'sale_voided'"));
    }

    [Fact]
    public void Cashier_void_with_a_wrong_code_is_refused()
    {
        var (f, _, cashierId, guard) = Setup();
        var receipt = ReceiptOf(f);
        using var context = _db.Context();

        var error = SaleVoider.Void(context, guard, new Actor(cashierId, "Cam", UserRole.Cashier), receipt, "Mistake", "570146", f.Now.ToLocalTime(), f.LocationId);

        Assert.Equal(VoidError.ApprovalInvalid, error);
        Assert.Equal("Completed", SaleStatus(receipt));
    }

    [Fact]
    public void Cashier_void_with_a_manager_code_records_the_approver_on_the_sale_and_in_the_audit_log()
    {
        var (f, managerId, cashierId, guard) = Setup();
        var receipt = ReceiptOf(f);
        using var context = _db.Context();

        var error = SaleVoider.Void(context, guard, new Actor(cashierId, "Cam", UserRole.Cashier), receipt, " Wrong items ", "482913", f.Now.ToLocalTime(), f.LocationId);

        Assert.Equal(VoidError.None, error);
        Assert.Equal("Voided", SaleStatus(receipt));
        Assert.Equal(10, _db.Scalar($"SELECT on_hand_quantity FROM product_variants WHERE variant_id = {f.VariantA}"));
        Assert.Equal(managerId, _db.Scalar($"SELECT approver_user_id FROM sales WHERE receipt_number = '{receipt}'"));
        Assert.Equal(1, _db.Scalar($"SELECT count(*) FROM audit_logs WHERE event_type = 'sale_voided' AND user_id = {cashierId} AND approver_user_id = {managerId}"));
    }

    [Fact]
    public void Manager_voids_alone_and_is_their_own_approver()
    {
        var (f, managerId, _, guard) = Setup();
        var receipt = ReceiptOf(f);
        using var context = _db.Context();

        var error = SaleVoider.Void(context, guard, new Actor(managerId, "Marta", UserRole.Manager), receipt, "Entry mistake", null, f.Now.ToLocalTime(), f.LocationId);

        Assert.Equal(VoidError.None, error);
        Assert.Equal(managerId, _db.Scalar($"SELECT approver_user_id FROM sales WHERE receipt_number = '{receipt}'"));
    }

    [Fact]
    public void Void_needs_a_reason_the_same_day_and_a_completed_sale()
    {
        var (f, managerId, _, guard) = Setup();
        var receipt = ReceiptOf(f);
        var manager = new Actor(managerId, "Marta", UserRole.Manager);
        using var context = _db.Context();

        Assert.Equal(VoidError.ReasonRequired, SaleVoider.Void(context, guard, manager, receipt, "  ", null, f.Now.ToLocalTime(), f.LocationId));
        Assert.Equal(VoidError.SaleNotFound, SaleVoider.Void(context, guard, manager, "999999", "x", null, f.Now.ToLocalTime(), f.LocationId));
        Assert.Equal(VoidError.NotSameDay, SaleVoider.Void(context, guard, manager, receipt, "x", null, f.Now.ToLocalTime().AddDays(1), f.LocationId));
        Assert.Equal("Completed", SaleStatus(receipt));

        Assert.Equal(VoidError.None, SaleVoider.Void(context, guard, manager, receipt, "x", null, f.Now.ToLocalTime(), f.LocationId));
        Assert.Equal(VoidError.NotVoidable, SaleVoider.Void(context, guard, manager, receipt, "x", null, f.Now.ToLocalTime(), f.LocationId));
    }

    [Fact]
    public void Nobody_signed_in_cannot_void()
    {
        var (f, _, _, guard) = Setup();
        var receipt = ReceiptOf(f);
        using var context = _db.Context();

        Assert.Equal(VoidError.NotAllowed, SaleVoider.Void(context, guard, Actor.None, receipt, "x", "482913", f.Now.ToLocalTime(), f.LocationId));
        Assert.Equal("Completed", SaleStatus(receipt));
    }

    [Fact]
    public void Cashier_is_locked_out_after_wrong_void_codes_and_the_attempts_are_audited()
    {
        var (f, managerId, cashierId, _) = Setup();
        var guard = new ActionGuard(new DbApprovalVerifier(_db.Context), new AuditWriter(_db.Context));
        var receipt = ReceiptOf(f);
        var cashier = new Actor(cashierId, "Cam", UserRole.Cashier);
        using var context = _db.Context();

        for (var i = 0; i < ActionGuard.MaxWrongCodes - 1; i++)
        {
            Assert.Equal(VoidError.ApprovalInvalid, SaleVoider.Void(context, guard, cashier, receipt, "x", "999999", f.Now.ToLocalTime(), f.LocationId));
        }

        Assert.Equal(VoidError.ApprovalLocked, SaleVoider.Void(context, guard, cashier, receipt, "x", "999999", f.Now.ToLocalTime(), f.LocationId));
        Assert.Equal(VoidError.ApprovalLocked, SaleVoider.Void(context, guard, cashier, receipt, "x", "482913", f.Now.ToLocalTime(), f.LocationId));
        Assert.Equal("Completed", SaleStatus(receipt));
        Assert.Equal(ActionGuard.MaxWrongCodes, _db.Scalar("SELECT count(*) FROM audit_logs WHERE event_type = 'approval_denied'"));
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM audit_logs WHERE event_type = 'approval_locked'"));
        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM audit_logs WHERE new_value LIKE '%999999%' OR new_value LIKE '%482913%'"));
    }

    [Fact]
    public void Return_and_adjustment_write_audit_entries_in_their_transaction()
    {
        var (f, _, _, _) = Setup();
        using var context = _db.Context();
        var sale = SaleWriter.Complete(context, Sale(f, f.VariantA, 2));
        SaleWriter.Return(context, new NewReturn(
            sale.SaleId, f.UserId, f.Now, "refund", "Wrong size", null, Scaled.From(25m), f.LocationId,
            [new NewReturnLine(f.VariantA, 1, Scaled.From(25m), Scaled.From(10m))], [], 0, 0, 0, []));
        var adjustment = AdjustmentWriter.Record(
            context, AdjustmentType.Damaged, "Water damage", null, f.UserId, f.Now, f.LocationId, [new AdjustmentEntry(f.VariantA, -1)]);

        Assert.Equal(2, _db.Scalar("SELECT count(*) FROM audit_logs WHERE event_type = 'sale_returned'"));
        Assert.Equal(25, _db.Scalar("SELECT cast(new_value AS integer) FROM audit_logs WHERE event_type = 'sale_returned' AND field_name = 'refund_amount'"));
        Assert.Equal(1, _db.Scalar($"SELECT count(*) FROM audit_logs WHERE event_type = 'stock_adjusted' AND entity_key = '{adjustment}' AND user_id = {f.UserId}"));
    }

    [Fact]
    public void Return_stores_the_refund_and_the_exchange_balance_as_payment_rows()
    {
        var (f, _, _, _) = Setup();
        using var context = _db.Context();
        var sale = SaleWriter.Complete(context, Sale(f, f.VariantA, 2));
        var payment = new NewPayment(1, f.CurrencyId, Scaled.From(25m), Scaled.Factor, Scaled.From(25m));
        var refund = SaleWriter.Return(context, new NewReturn(
            sale.SaleId, f.UserId, f.Now, "refund", null, null, Scaled.From(25m), f.LocationId,
            [new NewReturnLine(f.VariantA, 1, Scaled.From(25m), Scaled.From(10m))], [], 0, 0, 0, [payment]));
        var exchange = SaleWriter.Return(context, new NewReturn(
            sale.SaleId, f.UserId, f.Now, "exchange", null, null, Scaled.From(25m), f.LocationId,
            [new NewReturnLine(f.VariantA, 1, Scaled.From(25m), Scaled.From(10m))],
            [new NewSaleLine(f.VariantB, 1, Scaled.From(30m), Scaled.From(12m))], Scaled.From(30m), 0, Scaled.From(30m),
            [], [new NewPayment(1, f.CurrencyId, Scaled.From(5m), Scaled.Factor, Scaled.From(5m))]));

        Assert.Equal(1, _db.Scalar($"SELECT count(*) FROM payments WHERE return_id = {refund.ReturnId} AND direction = 'refund' AND sale_id IS NULL"));
        Assert.Equal(Scaled.From(25m), _db.Scalar($"SELECT base_amount FROM payments WHERE return_id = {refund.ReturnId}"));
        Assert.Equal(1, _db.Scalar($"SELECT count(*) FROM payments WHERE return_id = {exchange.ReturnId} AND direction = 'in'"));
        // The sale keeps only its own payment.
        Assert.Equal(1, _db.Scalar($"SELECT count(*) FROM payments WHERE sale_id = {sale.SaleId}"));
    }

    [Fact]
    public void Failed_adjustment_leaves_no_audit_entry()
    {
        var (f, _, _, _) = Setup();
        using var context = _db.Context();

        Assert.Throws<ArgumentException>(() => AdjustmentWriter.Record(
            context, AdjustmentType.Recount, null, null, f.UserId, f.Now, f.LocationId, []));

        Assert.Equal(0, _db.Scalar("SELECT count(*) FROM audit_logs"));
    }

    [Fact]
    public void Audit_writer_stores_old_new_who_approver_and_time()
    {
        var (f, managerId, _, _) = Setup();
        var writer = new AuditWriter(_db.Context);
        var at = new DateTime(2026, 12, 4, 10, 30, 0, DateTimeKind.Utc);

        writer.Write(
        [
            new AuditEvent(AuditEvents.ProductUpdated, "products", "1", "SellingPrice", "25", "30", f.UserId, managerId, at),
            new AuditEvent(AuditEvents.DataExported, "csv", "sales.csv", "rows", null, "12", 0, null, at),
        ]);
        writer.Write([]);

        Assert.Equal(2, _db.Scalar("SELECT count(*) FROM audit_logs"));
        Assert.Equal(1, _db.Scalar($"SELECT count(*) FROM audit_logs WHERE field_name = 'SellingPrice' AND old_value = '25' AND new_value = '30' AND user_id = {f.UserId} AND approver_user_id = {managerId} AND created_at = '2026-12-04 10:30:00'"));
        Assert.Equal(1, _db.Scalar("SELECT count(*) FROM audit_logs WHERE event_type = 'data_exported' AND user_id IS NULL"));
    }
}
