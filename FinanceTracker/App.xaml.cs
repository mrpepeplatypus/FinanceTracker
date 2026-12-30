using System.IO;
using System.Net.Http;
using System.Windows;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Services;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;
using FinanceTracker.ViewModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceTracker;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    public IServiceProvider Services =>
        _serviceProvider ?? throw new InvalidOperationException("Services are not initialized.");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        try
        {
            string dataDir = GetDataDirectory();
            var cashFlowRepo = _serviceProvider.GetRequiredService<ICashFlowRepository>();
            await cashFlowRepo.InitializeAsync();

            string legacyJsonPath = Path.Combine(dataDir, "data.json");
            await LegacyJsonCashFlowMigrator.MigrateIfNeededAsync(cashFlowRepo, legacyJsonPath);
        }
        catch (Exception ex)
        {
            var localization = _serviceProvider.GetRequiredService<ILocalizationService>();
            MessageBox.Show(
                localization.Format(LocalizationKeys.AppStartupErrorMessage, ex.Message),
                localization.GetString(LocalizationKeys.AppStartupErrorTitle),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        string dataDir = GetDataDirectory();
        string dbPath = Path.Combine(dataDir, "investments.db");
        var dbOptions = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;

        var settingsStore = new JsonUserSettingsStore(Path.Combine(dataDir, "settings.json"));
        var localizationService = new LocalizationService(settingsStore);
        LocalizationService.SetCurrent(localizationService);
        var currencyService = new CurrencyService(settingsStore);
        CurrencyService.SetCurrent(currencyService);

        services.AddSingleton<IUserSettingsStore>(settingsStore);
        services.AddSingleton<ILocalizationService>(localizationService);
        services.AddSingleton<ICurrencyService>(currencyService);
        services.AddSingleton<Func<InvestmentsDbContext>>(() => new InvestmentsDbContext(dbOptions));
        services.AddSingleton<IInvestmentRepository, SqliteInvestmentRepository>();
        services.AddSingleton<ICashFlowRepository, SqliteCashFlowRepository>();
        services.AddSingleton<ISavingsRepository, SqliteSavingsRepository>();
        services.AddSingleton<IAppDataResetService>(sp => new SqliteAppDataResetService(
            sp.GetRequiredService<Func<InvestmentsDbContext>>(),
            Path.Combine(dataDir, "data.json")));
        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(10) });
        services.AddSingleton<IMarketDataService, YahooFinanceMarketDataService>();
        services.AddSingleton<IFxRateService, NbpFxRateService>();
        services.AddSingleton<IPolishBondCalculator, PolishTreasuryBondCalculator>();
        services.AddSingleton<IPortfolioCalculator, PortfolioCalculator>();
        services.AddSingleton<IAssetPriceChartService, AssetPriceChartService>();
        services.AddSingleton<ISavingsCalculator, SavingsCalculator>();
        services.AddSingleton<IOverviewAnalyticsService, OverviewAnalyticsService>();
        services.AddSingleton<ISpendingCategoryCatalog>(SpendingCategoryCatalog.Default);
        services.AddSingleton<IIncomeCategoryCatalog>(IncomeCategoryCatalog.Default);
        services.AddSingleton<IDialogService, WpfDialogService>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<IncomeListVM>();
        services.AddSingleton<SpendingsListVM>();
        services.AddSingleton<SavingsViewModel>();
        services.AddSingleton<InvestmentsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainWindowVM>();
        services.AddTransient<MainWindow>();
    }

    private static string GetDataDirectory()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FinanceTracker");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
