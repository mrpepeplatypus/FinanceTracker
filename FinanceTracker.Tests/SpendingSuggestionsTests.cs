using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Localization;
using FinanceTracker.Model;
using FinanceTracker.Services;
using FinanceTracker.View.CashFlow;
using FinanceTracker.View.Controls;
using FinanceTracker.View.Icons;
using FinanceTracker.ViewModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

[Collection("WpfUi")]
public sealed class SpendingSuggestionsTests
{
    private sealed class StubDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;

        public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
            InvestmentTransaction? existing = null,
            IReadOnlyCollection<string>? knownTickers = null,
            IReadOnlyDictionary<string, decimal>? fxRates = null,
            IReadOnlyDictionary<string, decimal>? heldQuantities = null,
            IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null) =>
            Task.FromResult<InvestmentTransaction?>(null);

        public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
            string ticker,
            decimal currentPrice,
            string currency,
            bool hasExistingOverride) =>
            Task.FromResult<PriceOverrideDialogResult?>(null);

        public Task<SavingsGoal?> ShowSavingsGoalDialogAsync(SavingsGoal? existing = null) =>
            Task.FromResult<SavingsGoal?>(null);

        public Task<SavingsTransaction?> ShowSavingsTransferDialogAsync(
            SavingsTxType initialType,
            IReadOnlyList<SavingsTransferTargetOption> targetOptions,
            int? preselectedGoalId = null) =>
            Task.FromResult<SavingsTransaction?>(null);

        public bool Confirm(string title, string message) => ConfirmResult;

        public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5) => ConfirmResult;
    }

    private static readonly string[] ExpectedEnglishCategories =
    {
        "Groceries",
        "Restaurant",
        "Catering",
        "Canteen",
        "Fuel",
        "Carwash",
        "Parking",
        "Ticket",
        "Train",
        "Uber",
        "Bolt",
        "Inspection",
        "Service",
        "Repair",
        "Tires",
        "Highway",
        "Insurance",
        "Rent",
        "Electricity",
        "Gas",
        "Water",
        "Internet",
        "Phone",
        "Cleaning",
        "Furniture",
        "Renovation",
        "Gym",
        "Membership",
        "Pool",
        "Supplements",
        "Creatine",
        "Protein",
        "Pharmacy",
        "Medicine",
        "Doctor",
        "Dentist",
        "Hairdresser",
        "Barber",
        "Cosmetics",
        "Perfume",
        "Clothes",
        "Shoes",
        "Subscriptions",
        "Spotify",
        "Netflix",
        "Disney",
        "Max",
        "YouTube",
        "PlayStation",
        "Xbox",
        "Games",
        "Cinema",
        "Concert",
        "Books",
        "Bar",
        "Gift",
        "Vacation",
        "Flights",
        "Accommodation",
        "Hotel",
        "Airbnb",
        "Souvenirs",
        "Studies",
        "Course",
        "Training",
        "Photocopy",
        "Printing",
        "Electronics",
        "Accessories",
        "Fee",
        "Donation",
        "Contribution"
    };

    private static readonly string[] ExpectedEnglishIncomeCategories =
    {
        "Salary",
        "Paycheck",
        "Bonus",
        "Overtime",
        "Commission",
        "Freelance",
        "Scholarship",
        "Refund",
        "Cashback",
        "Interest",
        "Dividend",
        "Sale",
        "Gift",
        "Allowance",
        "Prize",
        "Winnings",
        "Internship",
        "Reimbursement",
        "Rent",
        "Benefit",
        "Relief",
        "Compensation",
        "Tip",
        "Inheritance",
        "Loan",
        "Grant",
        "Subsidy",
        "Investment",
        "Profit",
        "Payout",
        "Stipend",
        "Royalty",
        "Sidehustle",
        "Resale",
        "Crypto"
    };

    [Fact]
    public void SpendingCategoryCatalog_ContainsAll72CategoriesWithValidEmbeddedSvgIcons()
    {
        var localization = new LocalizationService();
        var catalog = SpendingCategoryCatalog.Default;

        var all = catalog.GetAll(localization);
        Assert.Equal(ExpectedEnglishCategories.Length, all.Count);
        Assert.Equal(ExpectedEnglishCategories, all.Select(x => x.Name).ToArray());

        Assert.Equal("shopping", all.Single(x => x.Name == "Groceries").IconKey);
        Assert.Equal("gym", all.Single(x => x.Name == "Gym").IconKey);
        Assert.Equal("clothes", all.Single(x => x.Name == "Clothes").IconKey);
        Assert.Equal("hairdresser", all.Single(x => x.Name == "Hairdresser").IconKey);

        RunOnStaThread(() =>
        {
            foreach (var item in all)
            {
                var image = SvgIconLoader.GetIcon(item.IconKey);
                Assert.NotNull(image);
                Assert.True(image.IsFrozen);
                var group = Assert.IsType<DrawingGroup>(image.Drawing);
                Assert.True(group.Children.Count >= 2, $"Icon '{item.IconKey}' has no visible shapes.");
                Assert.False(group.Bounds.IsEmpty, $"Icon '{item.IconKey}' has empty bounds.");
            }

            Assert.Null(SvgIconLoader.GetIcon(null));
            Assert.Null(SvgIconLoader.GetIcon("   "));
            Assert.Null(SvgIconLoader.GetIcon("nonexistent_icon_key"));
        });
    }

    [Fact]
    public void SpendingCategoryCatalog_SearchRanksMatchesAndSupportsPolishDiacriticFreeTyping()
    {
        var localization = new LocalizationService();
        var catalog = SpendingCategoryCatalog.Default;

        Assert.Empty(catalog.Search(null, localization));
        Assert.Empty(catalog.Search("   ", localization));

        var gMatches = catalog.Search("g", localization);
        Assert.NotEmpty(gMatches);
        Assert.Equal("Groceries", gMatches[0].Name);
        Assert.Contains(gMatches, m => m.Name == "Gym" && m.IconKey == "gym");

        var barMatches = catalog.Search("bar", localization);
        Assert.Equal(new[] { "Bar", "Barber" }, barMatches.Select(m => m.Name).ToArray());

        localization.SetLanguage(AppLanguage.Polish);
        var gymPl = catalog.Search("sil", localization);
        Assert.Contains(gymPl, m => m.Name == "Siłownia" && m.IconKey == "gym");

        var groceriesPl = catalog.Search("spoz", localization);
        Assert.Contains(groceriesPl, m => m.Name == "Zakupy spożywcze" && m.IconKey == "shopping");

        var electricityPl = catalog.Search("prad", localization);
        Assert.Contains(electricityPl, m => m.Name == "Prąd" && m.IconKey == "electricity");

        Assert.Equal("shopping", catalog.ResolveIconKey("Groceries"));
        Assert.Equal("shopping", catalog.ResolveIconKey("zakupy spozywcze"));
        Assert.Equal("gym", catalog.ResolveIconKey("Siłownia"));
        Assert.Equal("clothes", catalog.ResolveIconKey("ubrania"));
        Assert.Equal("hairdresser", catalog.ResolveIconKey("fryzjer"));
        Assert.Null(catalog.ResolveIconKey("Custom Category"));
    }

    [Fact]
    public async Task SpendingsListVM_SuggestionsFilterNavigateSelectAndPersist()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService();
        var localization = new LocalizationService();
        var vm = new SpendingsListVM(repo, dialog, localization);

        Assert.True(vm.HasCategorySuggestions);
        await vm.EnsureLoadedAsync();

        Assert.Equal(2, vm.Items.Count);
        Assert.Equal("rent", vm.Items[0].IconKey);
        Assert.Equal("shopping", vm.Items[1].IconKey);

        await vm.AddCategoryCommand.ExecuteAsync(null);
        var newItem = vm.Items[2];
        Assert.Null(newItem.IconKey);

        vm.UpdateCategorySuggestionsCommand.Execute(new CategorySuggestionQuery(newItem, "hair"));
        Assert.True(vm.IsSuggestionsOpen);
        Assert.Same(newItem, vm.ActiveSuggestionEntry);
        var singleMatch = Assert.Single(vm.FilteredSuggestions);
        Assert.Equal("Hairdresser", singleMatch.Name);
        Assert.Equal("hairdresser", singleMatch.IconKey);

        vm.UpdateCategorySuggestionsCommand.Execute(new CategorySuggestionQuery(newItem, "b"));
        Assert.True(vm.IsSuggestionsOpen);
        Assert.True(vm.FilteredSuggestions.Count > 2);
        Assert.Null(vm.SelectedSuggestion);

        vm.MoveSuggestionSelectionCommand.Execute(new CategorySuggestionNavigation(newItem, "b", 1));
        Assert.Equal(vm.FilteredSuggestions[0], vm.SelectedSuggestion);

        vm.MoveSuggestionSelectionCommand.Execute(new CategorySuggestionNavigation(newItem, "b", -1));
        Assert.Equal(vm.FilteredSuggestions[^1], vm.SelectedSuggestion);

        var clothesMatch = SpendingCategoryCatalog.Default.Search("clothes", localization).Single();
        await vm.SelectCategorySuggestionCommand.ExecuteAsync(new CategorySuggestionSelection(newItem, clothesMatch));

        Assert.Equal("Clothes", newItem.Name);
        Assert.Equal("clothes", newItem.IconKey);
        Assert.False(vm.IsSuggestionsOpen);
        Assert.Null(vm.ActiveSuggestionEntry);
        Assert.Empty(vm.FilteredSuggestions);

        var reloadedVm = new SpendingsListVM(repo, dialog, localization);
        await reloadedVm.EnsureLoadedAsync();
        Assert.Equal(3, reloadedVm.Items.Count);
        Assert.Equal("Clothes", reloadedVm.Items[2].Name);
        Assert.Equal("clothes", reloadedVm.Items[2].IconKey);

        vm.UpdateCategorySuggestionsCommand.Execute(new CategorySuggestionQuery(newItem, "g"));
        Assert.True(vm.IsSuggestionsOpen);
        await vm.NextMonthCommand.ExecuteAsync(null);
        Assert.False(vm.IsSuggestionsOpen);
        Assert.Null(vm.ActiveSuggestionEntry);
    }

    [Fact]
    public void IncomeCategoryCatalog_ContainsAll35CategoriesWithValidEmbeddedSvgIcons()
    {
        var localization = new LocalizationService();
        var catalog = IncomeCategoryCatalog.Default;

        var all = catalog.GetAll(localization);
        Assert.Equal(ExpectedEnglishIncomeCategories.Length, all.Count);
        Assert.Equal(ExpectedEnglishIncomeCategories, all.Select(x => x.Name).ToArray());

        Assert.Equal("salary", all.Single(x => x.Name == "Salary").IconKey);
        Assert.Equal("gift", all.Single(x => x.Name == "Gift").IconKey);
        Assert.Equal("rent", all.Single(x => x.Name == "Rent").IconKey);
        Assert.Equal("crypto", all.Single(x => x.Name == "Crypto").IconKey);

        RunOnStaThread(() =>
        {
            foreach (var item in all)
            {
                var image = SvgIconLoader.GetIcon(item.IconKey);
                Assert.NotNull(image);
                Assert.True(image.IsFrozen);
                var group = Assert.IsType<DrawingGroup>(image.Drawing);
                Assert.True(group.Children.Count >= 2, $"Icon '{item.IconKey}' has no visible shapes.");
                Assert.False(group.Bounds.IsEmpty, $"Icon '{item.IconKey}' has empty bounds.");
            }
        });
    }

    [Fact]
    public void IncomeCategoryCatalog_SearchRanksMatchesAndSupportsPolishDiacriticFreeTyping()
    {
        var localization = new LocalizationService();
        var catalog = IncomeCategoryCatalog.Default;

        Assert.Empty(catalog.Search(null, localization));
        Assert.Empty(catalog.Search("   ", localization));

        var salMatches = catalog.Search("sal", localization);
        Assert.Equal(new[] { "Salary", "Sale", "Resale" }, salMatches.Select(m => m.Name).ToArray());

        Assert.Empty(catalog.Search("groceries", localization));

        localization.SetLanguage(AppLanguage.Polish);
        var paycheckPl = catalog.Search("wyplata", localization);
        Assert.Equal(new[] { "Wypłata", "Wypłata środków" }, paycheckPl.Select(m => m.Name).ToArray());

        var loanPl = catalog.Search("pozycz", localization);
        Assert.Contains(loanPl, m => m.Name == "Pożyczka" && m.IconKey == "loan");

        var benefitPl = catalog.Search("swiad", localization);
        Assert.Contains(benefitPl, m => m.Name == "Świadczenie" && m.IconKey == "benefit");

        Assert.Equal("salary", catalog.ResolveIconKey("Salary"));
        Assert.Equal("salary", catalog.ResolveIconKey("pensja"));
        Assert.Equal("paycheck", catalog.ResolveIconKey("Wypłata"));
        Assert.Equal("rent", catalog.ResolveIconKey("wynajem"));
        Assert.Equal("crypto", catalog.ResolveIconKey("Kryptowaluty"));
        Assert.Null(catalog.ResolveIconKey("Groceries"));

        var englishQueryInPolish = catalog.Search("salary", localization);
        Assert.Contains(englishQueryInPolish, m => m.Name == "Pensja" && m.IconKey == "salary");

        localization.SetLanguage(AppLanguage.English);
        var polishQueryInEnglish = catalog.Search("pensja", localization);
        Assert.Contains(polishQueryInEnglish, m => m.Name == "Salary" && m.IconKey == "salary");
    }

    [Fact]
    public async Task IncomeListVM_SuggestionsFilterNavigateSelectAndPersist()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(conn)
            .Options;

        var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        var dialog = new StubDialogService();
        var localization = new LocalizationService();
        var vm = new IncomeListVM(repo, dialog, localization);

        Assert.True(vm.HasCategorySuggestions);
        await vm.EnsureLoadedAsync();

        await vm.AddCategoryCommand.ExecuteAsync(null);
        var newItem = vm.Items[^1];
        Assert.Null(newItem.IconKey);

        vm.UpdateCategorySuggestionsCommand.Execute(new CategorySuggestionQuery(newItem, "gro"));
        Assert.False(vm.IsSuggestionsOpen);
        Assert.Empty(vm.FilteredSuggestions);

        vm.UpdateCategorySuggestionsCommand.Execute(new CategorySuggestionQuery(newItem, "div"));
        Assert.True(vm.IsSuggestionsOpen);
        Assert.Same(newItem, vm.ActiveSuggestionEntry);
        var dividendMatch = Assert.Single(vm.FilteredSuggestions);
        Assert.Equal("Dividend", dividendMatch.Name);
        Assert.Equal("dividend", dividendMatch.IconKey);

        vm.MoveSuggestionSelectionCommand.Execute(new CategorySuggestionNavigation(newItem, "div", 1));
        Assert.Equal(dividendMatch, vm.SelectedSuggestion);

        await vm.SelectCategorySuggestionCommand.ExecuteAsync(new CategorySuggestionSelection(newItem, dividendMatch));

        Assert.Equal("Dividend", newItem.Name);
        Assert.Equal("dividend", newItem.IconKey);
        Assert.False(vm.IsSuggestionsOpen);
        Assert.Null(vm.ActiveSuggestionEntry);
        Assert.Empty(vm.FilteredSuggestions);

        var reloadedVm = new IncomeListVM(repo, dialog, localization);
        await reloadedVm.EnsureLoadedAsync();
        Assert.Equal("Dividend", reloadedVm.Items[^1].Name);
        Assert.Equal("dividend", reloadedVm.Items[^1].IconKey);
    }

    [Fact]
    public void CashFlowView_SpendingsAutoCompleteBox_BindsIconsAndIsolatesActiveRowPopup()
    {
        RunOnStaThread(() =>
        {
            var originalLoc = LocalizationService.Current;
            var localization = new LocalizationService();
            LocalizationService.SetCurrent(localization);

            try
            {
                if (Application.Current is null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                using var conn = new SqliteConnection("Data Source=:memory:");
                conn.Open();
                var dbOptions = new DbContextOptionsBuilder<InvestmentsDbContext>()
                    .UseSqlite(conn)
                    .Options;

                var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(dbOptions));
                var spendingsVm = new SpendingsListVM(repo, new StubDialogService(), localization);
                spendingsVm.EnsureLoadedAsync().GetAwaiter().GetResult();

                var spendingsView = new CashFlowViewUC { DataContext = spendingsVm };
                var hostWindow = new Window
                {
                    Width = 960,
                    Height = 640,
                    Left = -20000,
                    Top = -20000,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStyle = WindowStyle.None,
                    Content = spendingsView
                };

                try
                {
                    hostWindow.Show();
                    hostWindow.UpdateLayout();

                    var boxes = FindVisualChildren<CategoryAutoCompleteBox>(spendingsView).ToList();
                    Assert.Equal(2, boxes.Count);
                    Assert.All(boxes, box => Assert.True(box.EnableSuggestions));
                    Assert.Equal("Rent", boxes[0].Text);
                    Assert.Equal("Groceries", boxes[1].Text);

                    var groceriesIcon = Assert.IsType<Image>(boxes[1].FindName("CategoryIconImage"));
                    Assert.IsType<DrawingImage>(groceriesIcon.Source);
                    Assert.Equal(Visibility.Visible, groceriesIcon.Visibility);

                    spendingsVm.UpdateCategorySuggestionsCommand.Execute(
                        new CategorySuggestionQuery(spendingsVm.Items[1], "a"));
                    hostWindow.UpdateLayout();

                    Assert.True(boxes[1].IsDropDownOpen);
                    var popup = Assert.IsType<Popup>(boxes[1].FindName("PART_Popup"));
                    Assert.True(popup.IsOpen);

                    var listBox = Assert.IsType<ListBox>(boxes[1].FindName("PART_SuggestionsList"));
                    listBox.ApplyTemplate();
                    listBox.UpdateLayout();
                    var popupScrollViewer = Assert.IsType<ScrollViewer>(
                        listBox.Template.FindName("PART_PopupScrollViewer", listBox));
                    Assert.True(popupScrollViewer.ScrollableHeight > 0);

                    popupScrollViewer.ScrollToVerticalOffset(60);
                    hostWindow.UpdateLayout();

                    Assert.True(boxes[1].IsDropDownOpen);
                    Assert.True(popup.IsOpen);
                    Assert.True(popupScrollViewer.VerticalOffset > 0);

                    var dropDownBorder = Assert.IsType<Border>(boxes[1].FindName("DropDownBorder"));
                    var wheelArgs = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                    {
                        RoutedEvent = UIElement.PreviewMouseWheelEvent,
                        Source = dropDownBorder
                    };
                    dropDownBorder.RaiseEvent(wheelArgs);
                    hostWindow.UpdateLayout();

                    Assert.True(wheelArgs.Handled);
                    Assert.True(boxes[1].IsDropDownOpen);
                    Assert.True(popup.IsOpen);

                    spendingsVm.UpdateCategorySuggestionsCommand.Execute(
                        new CategorySuggestionQuery(spendingsVm.Items[1], "gy"));
                    hostWindow.UpdateLayout();

                    Assert.False(boxes[0].IsDropDownOpen);
                    Assert.True(boxes[1].IsDropDownOpen);
                    Assert.True(popup.IsOpen);

                    var firstSuggestion = Assert.IsType<CategorySuggestion>(Assert.Single(listBox.Items));
                    Assert.Equal("Gym", firstSuggestion.Name);
                    Assert.Equal("gym", firstSuggestion.IconKey);

                    spendingsVm.SelectCategorySuggestionCommand.ExecuteAsync(
                        new CategorySuggestionSelection(spendingsVm.Items[1], firstSuggestion)).GetAwaiter().GetResult();
                    hostWindow.UpdateLayout();

                    Assert.Equal("Gym", boxes[1].Text);
                    Assert.Equal("gym", boxes[1].IconKey);
                    Assert.False(boxes[1].IsDropDownOpen);
                    Assert.False(popup.IsOpen);
                }
                finally
                {
                    hostWindow.Close();
                }

                var incomesVm = new IncomeListVM(repo, new StubDialogService(), localization);
                incomesVm.EnsureLoadedAsync().GetAwaiter().GetResult();
                incomesVm.AddCategoryCommand.ExecuteAsync(null).GetAwaiter().GetResult();

                var incomesView = new CashFlowViewUC { DataContext = incomesVm };
                var incomeHostWindow = new Window
                {
                    Width = 960,
                    Height = 640,
                    Left = -20000,
                    Top = -20000,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStyle = WindowStyle.None,
                    Content = incomesView
                };

                try
                {
                    incomeHostWindow.Show();
                    incomeHostWindow.UpdateLayout();

                    var incomeBoxes = FindVisualChildren<CategoryAutoCompleteBox>(incomesView).ToList();
                    var incomeBox = Assert.Single(incomeBoxes);
                    Assert.True(incomeBox.EnableSuggestions);

                    incomesVm.UpdateCategorySuggestionsCommand.Execute(
                        new CategorySuggestionQuery(incomesVm.Items[0], "cryp"));
                    incomeHostWindow.UpdateLayout();

                    Assert.True(incomeBox.IsDropDownOpen);
                    var incomePopup = Assert.IsType<Popup>(incomeBox.FindName("PART_Popup"));
                    Assert.True(incomePopup.IsOpen);

                    var incomeListBox = Assert.IsType<ListBox>(incomeBox.FindName("PART_SuggestionsList"));
                    var cryptoSuggestion = Assert.IsType<CategorySuggestion>(Assert.Single(incomeListBox.Items));
                    Assert.Equal("Crypto", cryptoSuggestion.Name);
                    Assert.Equal("crypto", cryptoSuggestion.IconKey);

                    incomesVm.SelectCategorySuggestionCommand.ExecuteAsync(
                        new CategorySuggestionSelection(incomesVm.Items[0], cryptoSuggestion)).GetAwaiter().GetResult();
                    incomeHostWindow.UpdateLayout();

                    Assert.Equal("Crypto", incomeBox.Text);
                    Assert.Equal("crypto", incomeBox.IconKey);
                    Assert.False(incomeBox.IsDropDownOpen);
                    Assert.False(incomePopup.IsOpen);

                    var incomeIcon = Assert.IsType<Image>(incomeBox.FindName("CategoryIconImage"));
                    Assert.IsType<DrawingImage>(incomeIcon.Source);
                    Assert.Equal(Visibility.Visible, incomeIcon.Visibility);
                }
                finally
                {
                    incomeHostWindow.Close();
                }
            }
            finally
            {
                LocalizationService.SetCurrent(originalLoc);
            }
        });
    }

    [Fact]
    public void CashFlowView_ChartLegend_DisplaysSharePercentagesForIncomesAndSpendings()
    {
        RunOnStaThread(() =>
        {
            var originalLoc = LocalizationService.Current;
            var localization = new LocalizationService();
            LocalizationService.SetCurrent(localization);

            try
            {
                if (Application.Current is null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                using var conn = new SqliteConnection("Data Source=:memory:");
                conn.Open();
                var dbOptions = new DbContextOptionsBuilder<InvestmentsDbContext>()
                    .UseSqlite(conn)
                    .Options;

                var repo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(dbOptions));
                var dialog = new StubDialogService();

                var incomesVm = new IncomeListVM(repo, dialog, localization);
                incomesVm.EnsureLoadedAsync().GetAwaiter().GetResult();
                incomesVm.Items[0].AmountToAdd = "1500";
                incomesVm.AddValueCommand.ExecuteAsync(incomesVm.Items[0]).GetAwaiter().GetResult();
                incomesVm.Items[1].AmountToAdd = "500";
                incomesVm.AddValueCommand.ExecuteAsync(incomesVm.Items[1]).GetAwaiter().GetResult();

                var incomesView = new CashFlowViewUC { DataContext = incomesVm };
                incomesView.Measure(new Size(960, 640));
                incomesView.Arrange(new Rect(0, 0, 960, 640));
                incomesView.UpdateLayout();

                var incomeTexts = FindVisualChildren<TextBlock>(incomesView).Select(tb => tb.Text).ToList();
                Assert.Contains("75.0%", incomeTexts);
                Assert.Contains("25.0%", incomeTexts);

                var spendingsVm = new SpendingsListVM(repo, dialog, localization);
                spendingsVm.EnsureLoadedAsync().GetAwaiter().GetResult();
                spendingsVm.AddCategoryCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                spendingsVm.AddCategoryCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                spendingsVm.Items[0].AmountToAdd = "600";
                spendingsVm.AddValueCommand.ExecuteAsync(spendingsVm.Items[0]).GetAwaiter().GetResult();
                spendingsVm.Items[1].AmountToAdd = "400";
                spendingsVm.AddValueCommand.ExecuteAsync(spendingsVm.Items[1]).GetAwaiter().GetResult();

                var spendingsView = new CashFlowViewUC { DataContext = spendingsVm };
                spendingsView.Measure(new Size(960, 640));
                spendingsView.Arrange(new Rect(0, 0, 960, 640));
                spendingsView.UpdateLayout();

                var spendingTexts = FindVisualChildren<TextBlock>(spendingsView).Select(tb => tb.Text).ToList();
                Assert.Contains("60.0%", spendingTexts);
                Assert.Contains("40.0%", spendingTexts);
            }
            finally
            {
                LocalizationService.SetCurrent(originalLoc);
            }
        });
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                exception = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (exception is not null)
        {
            throw new Exception("STA test thread failed.", exception);
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (var descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
