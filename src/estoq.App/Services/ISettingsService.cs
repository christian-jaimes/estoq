using Estoq.Core.Labels;
using Estoq.Core.Receipts;
using Estoq.Core.Roles;
using Estoq.Core.Sales;
using Estoq.Core.Settings;
using Estoq.Core.Setup;

namespace Estoq.App.Services;

/// <summary>The signed-in person's own details, edited in the Account section.</summary>
public sealed record AccountProfile(string Name, string Email, string Code, UserRole Role, string? PhotoPath);

/// <summary>A currency with its rate in force now, for the Exchange rates table. The base currency has no entry.</summary>
public sealed record CurrentRate(string Currency, bool IsBase, RateEntry? Entry);

/// <summary>
/// What the Settings pop-up reads and writes (docs/features/settings.md). Every change is audited with old value, new
/// value, who and when. The CSV implementation keeps everything in the dummy data files (store settings, staff, rates, discounts, preferences, audit log); the back end replaces it with the
/// encrypted database and enforces the permission matrix again (hiding a control is never enough).
/// </summary>
public interface ISettingsService
{
    /// <summary>Raised after any saved change, so open lists can refresh.</summary>
    event EventHandler? Changed;

    AccountProfile GetAccount();

    ValidationCode SaveAccount(AccountProfile profile);

    /// <summary>Changes the signed-in person's password. The change is audited without the password itself.</summary>
    ValidationCode ChangePassword(string password, string confirmation);

    /// <summary>The signed-in person's date format, time format and first day of the week.</summary>
    DisplayPreferences GetPreferences();

    void SavePreferences(DisplayPreferences preferences);

    StoreProfile GetStore();

    /// <summary>Saves the store details. Only managers and owners; returns the first validation problem, or None.</summary>
    ValidationCode SaveStore(StoreProfile profile);

    /// <summary>The printer and paper width receipts print on (docs/features/receipts.md).</summary>
    ReceiptPrinterSettings GetReceiptPrinter();

    /// <summary>Saves the receipt printer and paper width. Managers and owners; false for any other role. Audited as a Store change.</summary>
    bool SaveReceiptPrinter(ReceiptPrinterSettings settings);

    /// <summary>The printer, sticker size and automatic printing of product labels (docs/features/label-printing.md).</summary>
    LabelPrinterSettings GetLabelPrinter();

    /// <summary>Saves the label printer settings. Managers and owners; false for any other role. Audited as a Store change.</summary>
    bool SaveLabelPrinter(LabelPrinterSettings settings);

    /// <summary>Idle time before automatic log out. Only the owner may change it.</summary>
    TimeSpan InactivityTimeout { get; }

    bool SaveInactivityTimeout(TimeSpan timeout);

    /// <summary>True (the default) when closing the window sends the app to the system tray; false when closing the window exits. Only the owner may change it.</summary>
    bool CloseToTray { get; }

    bool SaveCloseToTray(bool closeToTray);

    /// <summary>Stock at or below this count is "Low stock" (see <see cref="LowStockPolicy"/>). Only the owner may change it.</summary>
    int LowStockThreshold { get; }

    bool SaveLowStockThreshold(int threshold);

    /// <summary>The store's discount list: which percentages are offered, active, and for which roles. The point of sale reads it on every open.</summary>
    DiscountSettings GetDiscounts();

    /// <summary>Saves the discount list. Managers and owners; false for any other role. Every added, removed or changed percentage is audited.</summary>
    bool SaveDiscounts(DiscountSettings settings);

    IReadOnlyList<StaffMember> Staff { get; }

    StaffError AddStaff(string name, string? email, UserRole role, out StaffMember? added);

    StaffError EditStaff(int id, string name, string? email, UserRole role);

    StaffError SetStaffStatus(int id, AccountStatus status);

    StaffError RegenerateStaffCode(int id);

    /// <summary>The base currency first, then every accepted currency, each with the rate in force now.</summary>
    IReadOnlyList<CurrentRate> CurrentRates();

    /// <summary>Adds an accepted currency (it then gets a row in Exchange rates). Only managers and owners; audited.</summary>
    bool AddAcceptedCurrency(string code);

    /// <summary>Stops accepting a currency. Its recorded rates are kept. Only managers and owners; audited.</summary>
    bool RemoveAcceptedCurrency(string code);

    /// <summary>Every rate ever recorded for the currency, newest first. Rates are never overwritten.</summary>
    IReadOnlyList<RateEntry> RateHistory(string currency);

    /// <summary>Appends a rate effective from <paramref name="effectiveAt"/>. Open to every role.</summary>
    bool UpdateRate(string currency, decimal rate, DateTimeOffset effectiveAt);

    /// <summary>Audited changes of a section, newest first. Empty for roles that may not see history.</summary>
    IReadOnlyList<SettingChange> History(SettingsSection section);
}
