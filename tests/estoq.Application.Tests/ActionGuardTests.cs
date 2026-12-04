using Estoq.Core.Roles;
using Estoq.UseCases.Auditing;
using Estoq.UseCases.Security;
using Xunit;

namespace Estoq.Application.Tests;

public sealed class ActionGuardTests
{
    private sealed class FakeVerifier(params (string Code, Approver Approver)[] approvers) : IApprovalVerifier
    {
        public Approver? Verify(string code) => approvers.FirstOrDefault(a => a.Code == code).Approver;
    }

    private static readonly Approver Manager = new(2, "Marta", UserRole.Manager);
    private static readonly Approver Owner = new(1, "Carlos", UserRole.Owner);
    private static readonly Approver CashierAsApprover = new(3, "Cam", UserRole.Cashier);

    private static ActionGuard Guard() => new(new FakeVerifier(("482913", Manager), ("100200", Owner), ("570146", CashierAsApprover)));

    private static Actor As(UserRole role) => new(role == UserRole.Owner ? 1 : role == UserRole.Manager ? 2 : 3, role.ToString(), role);

    [Fact]
    public void Nobody_signed_in_is_refused_everything()
    {
        foreach (var permission in Enum.GetValues<Permission>())
        {
            Assert.Equal(AuthorizationError.NotSignedIn, Guard().Authorize(Actor.None, permission).Error);
        }
    }

    [Fact]
    public void Matrix_decides_every_action_without_approval()
    {
        foreach (var role in Enum.GetValues<UserRole>())
        {
            foreach (var permission in Enum.GetValues<Permission>())
            {
                var result = Guard().Authorize(As(role), permission);
                var expected = RolePermissions.GetAccess(role, permission) switch
                {
                    Access.Yes => AuthorizationError.None,
                    Access.Approve => AuthorizationError.ApprovalRequired,
                    _ => AuthorizationError.Denied,
                };
                Assert.Equal(expected, result.Error);
            }
        }
    }

    [Fact]
    public void Cashier_cannot_adjust_stock_or_export_even_with_a_manager_code()
    {
        Assert.Equal(AuthorizationError.Denied, Guard().Authorize(As(UserRole.Cashier), Permission.AdjustStock, "482913").Error);
        Assert.Equal(AuthorizationError.Denied, Guard().Authorize(As(UserRole.Cashier), Permission.ExportCsv, "100200").Error);
    }

    [Fact]
    public void Manager_view_access_does_not_allow_changing_defaults()
    {
        Assert.Equal(AuthorizationError.Denied, Guard().Authorize(As(UserRole.Manager), Permission.SettingsDefaultsAndRules).Error);
        Assert.True(Guard().Authorize(As(UserRole.Owner), Permission.SettingsDefaultsAndRules).IsAllowed);
    }

    [Fact]
    public void Only_the_owner_changes_the_owner_account()
    {
        Assert.False(Guard().Authorize(As(UserRole.Manager), Permission.ChangeOwnerAccountOrRole).IsAllowed);
        Assert.True(Guard().Authorize(As(UserRole.Owner), Permission.ChangeOwnerAccountOrRole).IsAllowed);
    }

    [Fact]
    public void Cashier_void_needs_a_manager_or_owner_code_and_records_the_approver()
    {
        var cashier = As(UserRole.Cashier);
        Assert.Equal(AuthorizationError.ApprovalRequired, Guard().Authorize(cashier, Permission.VoidSale).Error);
        Assert.Equal(AuthorizationError.ApprovalRequired, Guard().Authorize(cashier, Permission.VoidSale, "  ").Error);

        var byManager = Guard().Authorize(cashier, Permission.VoidSale, "482913");
        Assert.True(byManager.IsAllowed);
        Assert.Equal(2, byManager.ApproverUserId);

        var byOwner = Guard().Authorize(cashier, Permission.VoidSale, " 100200 ");
        Assert.Equal(1, byOwner.ApproverUserId);
    }

    [Fact]
    public void Unknown_code_or_a_cashiers_code_does_not_approve()
    {
        var cashier = As(UserRole.Cashier);
        Assert.Equal(AuthorizationError.ApprovalInvalid, Guard().Authorize(cashier, Permission.VoidSale, "135790").Error);
        Assert.Equal(AuthorizationError.ApprovalInvalid, Guard().Authorize(cashier, Permission.VoidSale, "570146").Error);
    }

    [Fact]
    public void Manager_and_owner_void_without_approval()
    {
        Assert.True(Guard().Authorize(As(UserRole.Manager), Permission.VoidSale).IsAllowed);
        Assert.Null(Guard().Authorize(As(UserRole.Owner), Permission.VoidSale).Approver);
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class RecordingAudit : IAuditWriter
    {
        public List<AuditEvent> Events { get; } = [];

        public void Write(IEnumerable<AuditEvent> events) => Events.AddRange(events);
    }

    private static (ActionGuard Guard, ManualClock Clock, RecordingAudit Audit) AuditedGuard()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
        var audit = new RecordingAudit();
        var guard = new ActionGuard(new FakeVerifier(("482913", Manager), ("570146", CashierAsApprover)), audit, clock);
        return (guard, clock, audit);
    }

    private static void WrongCodes(ActionGuard guard, Actor actor, int count)
    {
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(AuthorizationError.ApprovalInvalid, guard.Authorize(actor, Permission.VoidSale, "135790").Error);
        }
    }

    [Fact]
    public void Fifth_wrong_code_in_a_row_locks_code_entry_even_for_a_right_code()
    {
        var (guard, _, _) = AuditedGuard();
        var cashier = As(UserRole.Cashier);

        WrongCodes(guard, cashier, ActionGuard.MaxWrongCodes - 1);
        var locking = guard.Authorize(cashier, Permission.VoidSale, "135790");
        Assert.Equal(AuthorizationError.ApprovalLocked, locking.Error);
        Assert.NotNull(locking.LockedUntilUtc);

        Assert.Equal(AuthorizationError.ApprovalLocked, guard.Authorize(cashier, Permission.VoidSale, "482913").Error);
        Assert.NotNull(guard.LockoutRemaining(cashier));
    }

    [Fact]
    public void Lockout_ends_after_five_minutes_and_is_per_person()
    {
        var (guard, clock, _) = AuditedGuard();
        var cashier = As(UserRole.Cashier);
        var otherCashier = new Actor(4, "Other", UserRole.Cashier);

        WrongCodes(guard, cashier, ActionGuard.MaxWrongCodes - 1);
        guard.Authorize(cashier, Permission.VoidSale, "135790");

        Assert.True(guard.Authorize(otherCashier, Permission.VoidSale, "482913").IsAllowed);

        clock.Advance(ActionGuard.LockoutDuration - TimeSpan.FromSeconds(1));
        Assert.Equal(AuthorizationError.ApprovalLocked, guard.Authorize(cashier, Permission.VoidSale, "482913").Error);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(guard.LockoutRemaining(cashier));
        Assert.True(guard.Authorize(cashier, Permission.VoidSale, "482913").IsAllowed);
    }

    [Fact]
    public void A_right_code_resets_the_wrong_code_count()
    {
        var (guard, _, _) = AuditedGuard();
        var cashier = As(UserRole.Cashier);

        WrongCodes(guard, cashier, ActionGuard.MaxWrongCodes - 1);
        Assert.True(guard.Authorize(cashier, Permission.VoidSale, "482913").IsAllowed);
        WrongCodes(guard, cashier, ActionGuard.MaxWrongCodes - 1);
        Assert.Null(guard.LockoutRemaining(cashier));
    }

    [Fact]
    public void Denied_attempts_are_audited_without_the_code()
    {
        var (guard, _, audit) = AuditedGuard();
        var cashier = As(UserRole.Cashier);

        guard.Authorize(cashier, Permission.AdjustStock, "482913");
        WrongCodes(guard, cashier, ActionGuard.MaxWrongCodes - 1);
        guard.Authorize(cashier, Permission.VoidSale, "135790");

        Assert.Equal(1, audit.Events.Count(e => e.EventType == AuditEvents.PermissionDenied));
        Assert.Equal(ActionGuard.MaxWrongCodes, audit.Events.Count(e => e.EventType == AuditEvents.ApprovalDenied));
        Assert.Equal(1, audit.Events.Count(e => e.EventType == AuditEvents.ApprovalLocked));
        Assert.All(audit.Events, e => Assert.Equal(cashier.UserId, e.UserId));
        Assert.DoesNotContain(audit.Events, e => e.NewValue is not null && e.NewValue.Contains("482913", StringComparison.Ordinal));
        Assert.DoesNotContain(audit.Events, e => e.NewValue is not null && e.NewValue.Contains("135790", StringComparison.Ordinal));
    }

    [Fact]
    public void A_failing_audit_never_changes_the_answer()
    {
        var guard = new ActionGuard(new FakeVerifier(), new ThrowingAudit());
        Assert.Equal(AuthorizationError.Denied, guard.Authorize(As(UserRole.Cashier), Permission.AdjustStock).Error);
        Assert.Equal(AuthorizationError.ApprovalInvalid, guard.Authorize(As(UserRole.Cashier), Permission.VoidSale, "135790").Error);
    }

    private sealed class ThrowingAudit : IAuditWriter
    {
        public void Write(IEnumerable<AuditEvent> events) => throw new InvalidOperationException("disk full");
    }

    [Fact]
    public void Require_throws_with_the_reason()
    {
        var error = Assert.Throws<PermissionDeniedException>(() => Guard().Require(As(UserRole.Cashier), Permission.AdjustStock));
        Assert.Equal(AuthorizationError.Denied, error.Error);
        Assert.Equal(2, Guard().Require(As(UserRole.Cashier), Permission.VoidSale, "482913")?.UserId);
    }

    [Fact]
    public void Read_scope_and_costs_follow_the_matrix()
    {
        Assert.Equal(Access.Own, ActionGuard.ReadScope(As(UserRole.Cashier), Permission.ViewSalesHistory));
        Assert.Equal(Access.Yes, ActionGuard.ReadScope(As(UserRole.Manager), Permission.ViewSalesHistory));
        Assert.Equal(Access.Yes, ActionGuard.ReadScope(As(UserRole.Manager), Permission.SettingsDefaultsAndRules));
        Assert.Equal(Access.No, ActionGuard.ReadScope(As(UserRole.Cashier), Permission.SettingsData));
        Assert.Equal(Access.No, ActionGuard.ReadScope(Actor.None, Permission.ViewSalesHistory));
        Assert.False(ActionGuard.CanSeeCosts(As(UserRole.Cashier)));
        Assert.True(ActionGuard.CanSeeCosts(As(UserRole.Manager)));
        Assert.True(ActionGuard.CanSeeCosts(As(UserRole.Owner)));
        Assert.False(ActionGuard.CanSeeCosts(Actor.None));
    }

    [Fact]
    public void Field_changes_make_one_event_per_changed_field()
    {
        var at = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        var before = new Dictionary<string, string?> { ["Name"] = "A", ["Description"] = null, ["Price"] = "10" };
        var after = new Dictionary<string, string?> { ["Name"] = "B", ["Description"] = "", ["Price"] = "12", ["New"] = "x" };

        var events = FieldChanges.Compare(AuditEvents.ProductUpdated, "products", "7", before, after, 2, at);

        Assert.Equal(["Name", "Price", "New"], events.Select(e => e.FieldName));
        Assert.All(events, e => Assert.Equal(2, e.UserId));
        Assert.Equal(("A", "B"), (events[0].OldValue, events[0].NewValue));
        Assert.Empty(FieldChanges.Compare(AuditEvents.ProductUpdated, "products", "7", before, before, 2, at));
    }
}
