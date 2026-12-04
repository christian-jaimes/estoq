namespace Estoq.Infrastructure.Persistence.Entities;

public sealed class User
{
    public int UserId { get; set; }
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string UserCode { get; set; } = "";
    public string? PasswordHash { get; set; }
    public string Role { get; set; } = "Cashier";
    public string? PhotoPath { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class UserPreference
{
    public int UserId { get; set; }
    public string AppLanguage { get; set; } = "en";
    public string Theme { get; set; } = "System";
    public string DateFormat { get; set; } = "dd-MM-yyyy";
    public string TimeFormat { get; set; } = "HH:mm";
    public string FirstDayOfWeek { get; set; } = "Monday";
    public int GlassFrostPercent { get; set; } = 100;
    public int GlassTransparencyPercent { get; set; } = 50;
    public DateTime UpdatedAt { get; set; }
}

/// <summary>One store-wide setting. The key is the natural primary key.</summary>
public sealed class StoreSetting
{
    public string SettingKey { get; set; } = "";
    public string SettingValue { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
    public int? UserId { get; set; }
}

public sealed class Discount
{
    public int DiscountId { get; set; }
    /// <summary>Percentage scaled by 10,000.</summary>
    public long DiscountPercent { get; set; }
    public bool IsActive { get; set; }
    public bool IsCashierEnabled { get; set; }
    public bool IsManagerEnabled { get; set; }
    public bool IsOwnerEnabled { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class Location
{
    public int LocationId { get; set; }
    public string LocationCode { get; set; } = "";
    public string LocationName { get; set; } = "";
    public string LocationType { get; set; } = "Store";
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}
