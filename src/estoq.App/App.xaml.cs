using Estoq.App.Services;
using Estoq.Core.Products;
using Estoq.Infrastructure.Images;
using Estoq.UseCases.Auditing;
using Estoq.UseCases.Security;
using Estoq.Infrastructure.Auditing;
using Estoq.Infrastructure.Backup;
using Estoq.Infrastructure.Catalog;
using Estoq.Infrastructure.Security;
using Estoq.App.ViewModels;
using Estoq.App.ViewModels.AddProduct;
using Estoq.App.ViewModels.Inventory;
using Estoq.App.ViewModels.StockAdjustments;
using Estoq.App.ViewModels.PointOfSale;
using Estoq.App.ViewModels.Settings;
using Estoq.App.ViewModels.MasterData;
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
    private Window? _window;
    private ILogger<App>? _logger;

    // For OnSecondLaunch, which runs on a background thread: the window and its dispatcher, set once the window exists.
    private static volatile MainWindow? s_mainWindow;
    private static volatile Microsoft.UI.Dispatching.DispatcherQueue? s_uiQueue;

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

    /// <summary>A second launch was redirected to this running copy (Program.cs): show the window and bring it to the front.</summary>
    internal static void OnSecondLaunch()
    {
        var window = s_mainWindow;
        s_uiQueue?.TryEnqueue(() => window?.BringToFront());
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppDatabase>(AppDatabase.Start());
        services.AddSingleton<IApprovalVerifier>(sp => new DbApprovalVerifier(sp.GetRequiredService<IAppDatabase>().Open));
        services.AddSingleton<IAuditWriter>(sp => new AuditWriter(sp.GetRequiredService<IAppDatabase>().Open));
        services.AddSingleton<ActionGuard>();

        // Backup and restore (docs/features/backup.md). The backup key and the Google sign-in sit under DPAPI in the data folder; the Google client id
        // comes from the environment or google-oauth.json, never from the source.
        services.AddSingleton(new BackupKeyStore(AppDatabase.DataFolder));
        services.AddSingleton<IBackupKeyStore>(sp => sp.GetRequiredService<BackupKeyStore>());
        services.AddSingleton(new BackupStateStore(AppDatabase.DataFolder));
        services.AddSingleton(GoogleOAuthConfig.Load([AppContext.BaseDirectory, AppDatabase.DataFolder]));
        services.AddSingleton(new DriveTokenStore(AppDatabase.DataFolder));
        services.AddSingleton(sp => new GoogleDriveStorage(
            new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, sp.GetRequiredService<GoogleOAuthConfig>(), sp.GetRequiredService<DriveTokenStore>()));
        services.AddSingleton<IDriveStorage>(sp => sp.GetRequiredService<GoogleDriveStorage>());
        services.AddSingleton<ICatalogDriveStorage>(sp => sp.GetRequiredService<GoogleDriveStorage>());

        // Optional product catalog on Google Drive (docs/features/catalog.md): pictures as JPG plus one PDF sheet per product, updated with each backup.
        services.AddSingleton<ICatalogRenderer, SkiaCatalogRenderer>();
        services.AddSingleton<ICatalogSource>(sp => new DbCatalogSource(
            sp.GetRequiredService<IAppDatabase>().Open, AppDatabase.ImagesFolder,
            () => CatalogStoreInfoProvider.Read(sp.GetRequiredService<ISettingsService>(), sp.GetRequiredService<ILocalizer>())));
        services.AddSingleton(sp => new CatalogSync(
            sp.GetRequiredService<ICatalogSource>(), sp.GetRequiredService<ICatalogDriveStorage>(), sp.GetRequiredService<ICatalogRenderer>(),
            () => CatalogSettingsMapper.Options(sp.GetRequiredService<BackupStateStore>().Load())));
        services.AddSingleton(sp => new BackupService(
            sp.GetRequiredService<IAppDatabase>().BackupSource, sp.GetRequiredService<IBackupKeyStore>(), sp.GetRequiredService<IDriveStorage>(),
            sp.GetRequiredService<BackupStateStore>(), Path.Combine(AppDatabase.DataFolder, "Backups"), TimeProvider.System, AppDatabase.ImagesFolder,
            sp.GetRequiredService<CatalogSync>()));
        services.AddSingleton<IBackupManager, BackupManager>();
        services.AddSingleton<DataSettingsViewModel>();
        services.AddSingleton<IActorProvider, SessionActorProvider>();
        services.AddSingleton<ISaleVoidService, DbSaleVoidService>();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Information).AddDebug());

        services.AddSingleton<INavigationService, NavigationService>();
        // Loading pill and toasts, and the reset of every screen on sign-out (docs/technical/ui-implementation.md).
        services.AddSingleton<IFeedbackService, FeedbackService>();
        services.AddSingleton<ISignOutReset, SignOutResetService>();
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<ShellViewModel>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<InventoryViewModel>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<DashboardViewModel>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<PopupViewModel>());
        services.AddSingleton<SkeletonService>();
        services.AddSingleton<ISkeletonService>(sp => sp.GetRequiredService<SkeletonService>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<SkeletonService>());
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IPopupService, PopupService>();
        services.AddSingleton<INotificationService, DbNotificationService>();
        services.AddSingleton<NotificationsViewModel>();
        services.AddSingleton<IProductImageStore>(new SkiaProductImageStore(AppDatabase.ImagesFolder));
        services.AddSingleton<IProductImages, DbProductImages>();
        services.AddSingleton<ICatalogService, DbCatalogService>();
        services.AddSingleton<AddProductViewModel>();
        services.AddSingleton<ReturnsViewModel>();
        services.AddSingleton<IStockAdjustmentService, DbStockAdjustmentService>();
        services.AddSingleton<StockAdjustmentViewModel>();
        services.AddSingleton<PopupViewModel>();
        services.AddSingleton<ISaleHistory, DbSaleHistory>();
        services.AddSingleton<IPointOfSaleService, DbPointOfSaleService>();
        services.AddSingleton<IReturnsService, DbReturnsService>();
        services.AddSingleton<PointOfSaleViewModel>();
        services.AddSingleton<ShellViewModel>();
        // The low stock threshold now comes from the owner's Store setting (SettingsService implements IStockSettings).
        services.AddSingleton<IStockSettings>(sp => (IStockSettings)sp.GetRequiredService<ISettingsService>());
        services.AddSingleton<IInventoryService, DbInventoryService>();
        services.AddSingleton<ICsvExportService, CsvExportService>();
        services.AddSingleton<InventoryViewModel>();

        // Setup wizard. The view models are singletons so a language change can rebuild the page without losing input.
        services.AddSingleton<ILocalizer, Localizer>();
        services.AddSingleton<ISessionService, SessionService>();
        services.AddSingleton<IAccountService, AccountService>();
        services.AddSingleton<ISecuritySettings, SecuritySettings>();

        // The dummy data files (data/dummy_*.csv): one repository or store per table, shared by every service that needs it.
        services.AddSingleton<IStaffRepository, DbStaffRepository>();
        services.AddSingleton<IStoreSettingsTable, DbStoreSettingsTable>();
        services.AddSingleton<IAuditLog, DbAuditLog>();
        services.AddSingleton<IExchangeRateStore, DbExchangeRateStore>();
        services.AddSingleton<IUserPreferenceStore, DbUserPreferenceStore>();
        services.AddSingleton<IDisplayFormat, DisplayFormat>();
        services.AddSingleton<IUserPreferenceSync, UserPreferenceSync>();
        services.AddSingleton<ISaleLedger, DbSaleLedger>();
        services.AddSingleton<IInactivityMonitor, InactivityMonitor>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IRateFeed, ExchangeRateApiFeed>();
        services.AddSingleton<AccountSettingsViewModel>();
        services.AddSingleton<StoreSettingsViewModel>();
        services.AddSingleton<CatalogSettingsViewModel>();
        services.AddSingleton<StaffSettingsViewModel>();
        services.AddSingleton<PreferencesViewModel>();
        services.AddSingleton<DiscountsSettingsViewModel>();
        services.AddSingleton<SecuritySettingsViewModel>();
        services.AddSingleton<IKeyRotationService, KeyRotationService>();
        services.AddSingleton<ExchangeRatesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<SignInViewModel>();
        services.AddSingleton<ISetupService, SetupService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<ILogoPickerService, LogoPickerService>();
        services.AddSingleton<IRecoveryKeyPrinter, RecoveryKeyPrinter>();
        services.AddSingleton<IReceiptPrinter, ReceiptPrinter>();
        services.AddSingleton<ISaleReceiptRenderer, SaleReceiptRenderer>();
        services.AddSingleton<ISaleReceiptPrinter, WindowsReceiptPrinter>();
        services.AddSingleton<ILabelPrinter, WindowsLabelPrinter>();
        services.AddSingleton<ILabelService, LabelService>();
        services.AddSingleton<IDashboardService, DbDashboardService>();
        services.AddSingleton<IReportExportService, ReportExportService>();
        services.AddSingleton<WelcomeStepViewModel>();
        services.AddSingleton<OwnerStepViewModel>();
        services.AddSingleton<StoreStepViewModel>();
        services.AddSingleton<PreferencesStepViewModel>();
        services.AddSingleton<RecoveryStepViewModel>();
        services.AddSingleton<SetupWizardViewModel>();
        services.AddSingleton<ISalesService, DbSalesService>();
        services.AddSingleton<IGlobalSearchService, GlobalSearchService>();
        services.AddTransient<SalesViewModel>();
        services.AddSingleton<IMovementsService, DbMovementsService>();
        services.AddSingleton<MovementNavigator>();
        services.AddSingleton<IMovementNavigator>(sp => sp.GetRequiredService<MovementNavigator>());
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<MovementNavigator>());
        services.AddTransient<MovementsViewModel>();
        services.AddSingleton<IMasterDataService, DbMasterDataService>();
        services.AddSingleton<MasterEditorViewModel>();
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<MasterEditorViewModel>());
        services.AddSingleton<MasterDataViewModel>();
        services.AddSingleton<IScreenReset>(sp => sp.GetRequiredService<MasterDataViewModel>());
        services.AddSingleton<DashboardViewModel>();
        services.AddTransient<PlaceholderViewModel>();
        return services.BuildServiceProvider();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _logger = Services.GetRequiredService<ILogger<App>>();
        _window = new MainWindow();
        s_uiQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        s_mainWindow = (MainWindow)_window;
        _window.Activate();

        // Each person's saved theme and language are applied at sign-in and saved when they change; the service must exist from the start.
        _ = Services.GetRequiredService<IUserPreferenceSync>();

        // The backup schedule runs in the background for as long as the app is open (first look after 30 seconds).
        Services.GetRequiredService<IBackupManager>().Start();

        // Frosted glass strength (Settings > Preferences): applied now and whenever the preferences change.
        var settings = Services.GetRequiredService<ISettingsService>();
        GlassBrushes.Apply(settings.GetPreferences());
        settings.Changed += (_, _) => GlassBrushes.Apply(settings.GetPreferences());

        // Splash for two seconds, then: sign-in once setup is complete (an owner and a store exist in the data files); otherwise the first-run wizard.
        var window = (MainWindow)_window;
        window.ShowSplash(() =>
        {
            if (Services.GetRequiredService<ISetupService>().IsSetupComplete)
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
