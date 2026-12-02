using Estoq.App.Services;
using Estoq.App.ViewModels;
using Estoq.App.ViewModels.AddProduct;
using Estoq.App.ViewModels.Inventory;
using Estoq.App.ViewModels.StockAdjustments;
using Estoq.App.ViewModels.PointOfSale;
using Estoq.App.ViewModels.Settings;
using Estoq.App.ViewModels.Movements;
using Estoq.App.ViewModels.Sales;
using Estoq.App.ViewModels.Returns;
using Estoq.App.ViewModels.Setup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Estoq.App;

public partial class App : Microsoft.UI.Xaml.Application
{
    // Testing shortcut: skip first-run setup and launch directly at sign-in.
    private const bool SkipSetupForTesting = true;

    private Window? _window;
    private ILogger<App>? _logger;

    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            _logger?.LogCritical(e.ExceptionObject as Exception, "Unhandled domain exception");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _logger?.LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
    }

    public static new App Current => (App)Microsoft.UI.Xaml.Application.Current;

    public IServiceProvider Services { get; }

    /// <summary>The main window; used for dialogs that need its handle (file picker, printing).</summary>
    public MainWindow? MainWindow => _window as MainWindow;

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Information).AddDebug());

        services.AddSingleton<INavigationService, NavigationService>();
        // Loading pill and toasts, and the reset of every screen on sign-out (docs/technical/ui-implementation.md).
        services.AddSingleton<IFeedbackService, FeedbackService>();
        services.AddSingleton<ISignOutReset, SignOutResetService>();
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<ShellViewModel>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<InventoryViewModel>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<DashboardViewModel>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<PopupViewModel>());
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IPopupService, PopupService>();
        services.AddSingleton<INotificationService, CsvNotificationService>();
        services.AddSingleton<NotificationsViewModel>();
        services.AddSingleton<ICatalogService, SampleCatalogService>();
        services.AddSingleton<AddProductViewModel>();
        services.AddSingleton<ReturnsViewModel>();
        services.AddSingleton<IStockAdjustmentService, SampleStockAdjustmentService>();
        services.AddSingleton<StockAdjustmentViewModel>();
        services.AddSingleton<PopupViewModel>();
        services.AddSingleton<ISaleHistory, SampleSaleHistory>();
        services.AddSingleton<IPointOfSaleService, SamplePointOfSaleService>();
        services.AddSingleton<IReturnsService, SampleReturnsService>();
        services.AddSingleton<PointOfSaleViewModel>();
        services.AddSingleton<ShellViewModel>();
        // The low stock threshold now comes from the owner's Store setting (SampleSettingsService implements IStockSettings).
        services.AddSingleton<IStockSettings>(sp => (IStockSettings)sp.GetRequiredService<ISettingsService>());
        services.AddSingleton<IInventoryService, SampleInventoryService>();
        services.AddSingleton<ICsvExportService, CsvExportService>();
        services.AddSingleton<InventoryViewModel>();

        // Setup wizard. The view models are singletons so a language change can rebuild the page without losing input.
        services.AddSingleton<ILocalizer, Localizer>();
        services.AddSingleton<ISessionService, SessionService>();
        services.AddSingleton<IAccountService, SampleAccountService>();
        services.AddSingleton<ISecuritySettings, SecuritySettings>();
        services.AddSingleton<IInactivityMonitor, InactivityMonitor>();
        services.AddSingleton<ISettingsService, SampleSettingsService>();
        services.AddSingleton<AccountSettingsViewModel>();
        services.AddSingleton<StoreSettingsViewModel>();
        services.AddSingleton<StaffSettingsViewModel>();
        services.AddSingleton<PreferencesViewModel>();
        services.AddSingleton<DiscountsSettingsViewModel>();
        services.AddSingleton<ExchangeRatesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<SignInViewModel>();
        services.AddSingleton<ISetupService, SampleSetupService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<ILogoPickerService, LogoPickerService>();
        services.AddSingleton<IRecoveryKeyPrinter, RecoveryKeyPrinter>();
        services.AddSingleton<IReceiptPrinter, ReceiptPrinter>();
        services.AddSingleton<ISaleReceiptRenderer, SaleReceiptRenderer>();
        services.AddSingleton<ISaleReceiptPrinter, WindowsReceiptPrinter>();
        services.AddSingleton<IDashboardService, SampleDashboardService>();
        services.AddSingleton<IReportExportService, ReportExportService>();
        services.AddSingleton<WelcomeStepViewModel>();
        services.AddSingleton<OwnerStepViewModel>();
        services.AddSingleton<StoreStepViewModel>();
        services.AddSingleton<PreferencesStepViewModel>();
        services.AddSingleton<RecoveryStepViewModel>();
        services.AddSingleton<SetupWizardViewModel>();
        services.AddSingleton<ISalesService, SampleSalesService>();
        services.AddSingleton<IGlobalSearchService, GlobalSearchService>();
        services.AddTransient<SalesViewModel>();
        services.AddSingleton<IMovementsService, SampleMovementsService>();
        services.AddSingleton<MovementNavigator>();
        services.AddSingleton<IMovementNavigator>(sp => sp.GetRequiredService<MovementNavigator>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<MovementNavigator>());
        services.AddTransient<MovementsViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddTransient<PlaceholderViewModel>();
        return services.BuildServiceProvider();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _logger = Services.GetRequiredService<ILogger<App>>();
        _window = new MainWindow();
        _window.Activate();

        // Frosted glass strength (Settings > Preferences): applied now and whenever the preferences change.
        var settings = Services.GetRequiredService<ISettingsService>();
        GlassBrushes.Apply(settings.GetPreferences());
        settings.Changed += (_, _) => GlassBrushes.Apply(settings.GetPreferences());

        // Splash for two seconds, then: sign-in for testing or once setup is complete; otherwise the first-run wizard.
        var window = (MainWindow)_window;
        window.ShowSplash(() =>
        {
            if (SkipSetupForTesting || Services.GetRequiredService<ISetupService>().IsSetupComplete)
            {
                window.ShowSignIn();
            }
            else
            {
                window.ShowSetup();
            }
        });
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled UI exception");
        e.Handled = true;
    }
}
