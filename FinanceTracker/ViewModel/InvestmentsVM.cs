using FinanceTracker.Model;
using LiveCharts;
using LiveCharts.Wpf;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;

namespace FinanceTracker.ViewModel
{
    public class CategoryFilterOption : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private bool _isSelected;

        public string Name { get; set; } = string.Empty;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }
    }

    public class InvestmentsVM : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private readonly List<InvestmentModel> _allHoldings;
        private InvestmentModel? _editingHolding;
        private InvestmentModel? _topUpHolding;

        private string _selectedCategoryFilter = "All";
        private string _selectedSortOption = "Value (High → Low)";
        private bool _isGroupedByCategory = true;

        private decimal _totalPortfolioValue;
        private decimal _totalInvested;
        private decimal _totalProfitLoss;
        private decimal _totalProfitPercent;
        private decimal _totalDividends;
        private string _bestPerformerText = "—";
        private string _holdingsCountText = string.Empty;

        private bool _isEditorOpen;
        private string _editorTitle = "Add Investment";
        private string _editorName = string.Empty;
        private string _editorTicker = string.Empty;
        private string _editorCategory = "ETFs";
        private bool _editorUseUnitTracking;
        private string _editorQuantityText = string.Empty;
        private string _editorAvgPriceText = string.Empty;
        private string _editorCurrentPriceText = string.Empty;
        private string _editorInvestedText = string.Empty;
        private string _editorCurrentValueText = string.Empty;
        private string _editorDividendsText = "0";
        private string _editorGoalName = string.Empty;
        private string _editorNotes = string.Empty;
        private string _editorErrorMessage = string.Empty;

        private bool _isTopUpOpen;
        private string _topUpTargetName = string.Empty;
        private bool _topUpIsUnitTracked;
        private string _topUpAmountText = string.Empty;
        private string _topUpUnitsText = string.Empty;
        private string _topUpUnitPriceText = string.Empty;
        private string _topUpErrorMessage = string.Empty;

        private static Brush Hex(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }

        private readonly Dictionary<string, Brush> _categoryColors = new()
        {
            ["ETFs"] = Hex("#2ECC71"),
            ["Stocks"] = Hex("#3498DB"),
            ["Bonds"] = Hex("#1ABC9C"),
            ["Savings"] = Hex("#F1C40F"),
            ["Crypto"] = Hex("#E67E22"),
            ["Real Estate"] = Hex("#9B59B6"),
            ["Other"] = Hex("#00CEC9")
        };

        private readonly List<Brush> _palette = new()
        {
            Hex("#2ECC71"),
            Hex("#3498DB"),
            Hex("#1ABC9C"),
            Hex("#F1C40F"),
            Hex("#E67E22"),
            Hex("#9B59B6"),
            Hex("#E84393"),
            Hex("#00CEC9"),
            Hex("#E74C3C")
        };

        public string Title => "YOUR INVESTMENTS";

        public List<string> AvailableCategories { get; } = new()
        {
            "ETFs",
            "Stocks",
            "Bonds",
            "Savings",
            "Crypto",
            "Real Estate",
            "Other"
        };

        public List<string> AvailableGoals { get; } = new()
        {
            "None",
            "Retirement",
            "Emergency Fund",
            "Long-Term Growth"
        };

        public List<string> SortOptions { get; } = new()
        {
            "Value (High → Low)",
            "Profit % (High → Low)",
            "Profit $ (High → Low)",
            "Name (A → Z)",
            "Last Updated"
        };

        public ObservableCollection<CategoryFilterOption> CategoryFilters { get; } = new();
        public ObservableCollection<InvestmentModel> FilteredInvestments { get; } = new();
        public ObservableCollection<AllocationItemModel> AllocationBreakdown { get; } = new();
        public ObservableCollection<InvestmentGoalModel> Goals { get; } = new();

        public SeriesCollection AllocationSeries { get; } = new();
        public SeriesCollection GrowthSeries { get; } = new();
        public string[] GrowthLabels { get; private set; } = Array.Empty<string>();
        public Func<double, string> CurrencyFormatter { get; } = value => $"${value:N0}";

        public decimal TotalPortfolioValue
        {
            get => _totalPortfolioValue;
            private set { _totalPortfolioValue = value; OnPropertyChanged(); }
        }

        public decimal TotalInvested
        {
            get => _totalInvested;
            private set { _totalInvested = value; OnPropertyChanged(); }
        }

        public decimal TotalProfitLoss
        {
            get => _totalProfitLoss;
            private set
            {
                _totalProfitLoss = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsTotalProfit));
                OnPropertyChanged(nameof(TotalProfitDisplay));
            }
        }

        public decimal TotalProfitPercent
        {
            get => _totalProfitPercent;
            private set
            {
                _totalProfitPercent = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalProfitDisplay));
                OnPropertyChanged(nameof(TotalProfitPercentDisplay));
            }
        }

        public bool IsTotalProfit => TotalProfitLoss >= 0;

        public string TotalProfitDisplay
        {
            get
            {
                string sign = TotalProfitLoss >= 0 ? "+" : "-";
                return $"{sign}${Math.Abs(TotalProfitLoss):N2}";
            }
        }

        public string TotalProfitPercentDisplay
        {
            get
            {
                string sign = TotalProfitLoss >= 0 ? "+" : "-";
                return $"{sign}{Math.Abs(TotalProfitPercent):N1}% total return";
            }
        }

        public decimal TotalDividends
        {
            get => _totalDividends;
            private set { _totalDividends = value; OnPropertyChanged(); }
        }

        public string BestPerformerText
        {
            get => _bestPerformerText;
            private set { _bestPerformerText = value; OnPropertyChanged(); }
        }

        public string HoldingsCountText
        {
            get => _holdingsCountText;
            private set { _holdingsCountText = value; OnPropertyChanged(); }
        }

        public bool HasFilteredInvestments => FilteredInvestments.Count > 0;

        public bool IsGroupedByCategory
        {
            get => _isGroupedByCategory;
            set
            {
                if (_isGroupedByCategory != value)
                {
                    _isGroupedByCategory = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsGroupedByAsset));
                    RefreshAllocation();
                }
            }
        }

        public bool IsGroupedByAsset => !IsGroupedByCategory;

        public string SelectedSortOption
        {
            get => _selectedSortOption;
            set
            {
                if (_selectedSortOption != value)
                {
                    _selectedSortOption = value;
                    OnPropertyChanged();
                    RefreshFilteredHoldings();
                }
            }
        }

        public bool IsEditorOpen
        {
            get => _isEditorOpen;
            set { _isEditorOpen = value; OnPropertyChanged(); }
        }

        public string EditorTitle
        {
            get => _editorTitle;
            set { _editorTitle = value; OnPropertyChanged(); }
        }

        public string EditorName
        {
            get => _editorName;
            set { _editorName = value; OnPropertyChanged(); }
        }

        public string EditorTicker
        {
            get => _editorTicker;
            set { _editorTicker = value; OnPropertyChanged(); }
        }

        public string EditorCategory
        {
            get => _editorCategory;
            set { _editorCategory = value; OnPropertyChanged(); }
        }

        public bool EditorUseUnitTracking
        {
            get => _editorUseUnitTracking;
            set
            {
                if (_editorUseUnitTracking != value)
                {
                    _editorUseUnitTracking = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(EditorUseDirectValue));
                }
            }
        }

        public bool EditorUseDirectValue => !EditorUseUnitTracking;

        public string EditorQuantityText
        {
            get => _editorQuantityText;
            set { _editorQuantityText = value; OnPropertyChanged(); }
        }

        public string EditorAvgPriceText
        {
            get => _editorAvgPriceText;
            set { _editorAvgPriceText = value; OnPropertyChanged(); }
        }

        public string EditorCurrentPriceText
        {
            get => _editorCurrentPriceText;
            set { _editorCurrentPriceText = value; OnPropertyChanged(); }
        }

        public string EditorInvestedText
        {
            get => _editorInvestedText;
            set { _editorInvestedText = value; OnPropertyChanged(); }
        }

        public string EditorCurrentValueText
        {
            get => _editorCurrentValueText;
            set { _editorCurrentValueText = value; OnPropertyChanged(); }
        }

        public string EditorDividendsText
        {
            get => _editorDividendsText;
            set { _editorDividendsText = value; OnPropertyChanged(); }
        }

        public string EditorGoalName
        {
            get => _editorGoalName;
            set { _editorGoalName = value; OnPropertyChanged(); }
        }

        public string EditorNotes
        {
            get => _editorNotes;
            set { _editorNotes = value; OnPropertyChanged(); }
        }

        public string EditorErrorMessage
        {
            get => _editorErrorMessage;
            set
            {
                _editorErrorMessage = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasEditorError));
            }
        }

        public bool HasEditorError => !string.IsNullOrWhiteSpace(EditorErrorMessage);

        public bool IsTopUpOpen
        {
            get => _isTopUpOpen;
            set { _isTopUpOpen = value; OnPropertyChanged(); }
        }

        public string TopUpTargetName
        {
            get => _topUpTargetName;
            set { _topUpTargetName = value; OnPropertyChanged(); }
        }

        public bool TopUpIsUnitTracked
        {
            get => _topUpIsUnitTracked;
            set
            {
                _topUpIsUnitTracked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TopUpIsDirectValue));
            }
        }

        public bool TopUpIsDirectValue => !TopUpIsUnitTracked;

        public string TopUpAmountText
        {
            get => _topUpAmountText;
            set { _topUpAmountText = value; OnPropertyChanged(); }
        }

        public string TopUpUnitsText
        {
            get => _topUpUnitsText;
            set { _topUpUnitsText = value; OnPropertyChanged(); }
        }

        public string TopUpUnitPriceText
        {
            get => _topUpUnitPriceText;
            set { _topUpUnitPriceText = value; OnPropertyChanged(); }
        }

        public string TopUpErrorMessage
        {
            get => _topUpErrorMessage;
            set
            {
                _topUpErrorMessage = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasTopUpError));
            }
        }

        public bool HasTopUpError => !string.IsNullOrWhiteSpace(TopUpErrorMessage);

        public ICommand ShowByCategoryCommand { get; }
        public ICommand ShowByAssetCommand { get; }
        public ICommand SelectCategoryCommand { get; }
        public ICommand OpenAddCommand { get; }
        public ICommand OpenEditCommand { get; }
        public ICommand SaveEditorCommand { get; }
        public ICommand CancelEditorCommand { get; }
        public ICommand OpenTopUpCommand { get; }
        public ICommand ConfirmTopUpCommand { get; }
        public ICommand CancelTopUpCommand { get; }
        public ICommand RemoveInvestmentCommand { get; }

        public InvestmentsVM()
        {
            _allHoldings = InvestmentsStore.Holdings;

            CategoryFilters.Add(new CategoryFilterOption { Name = "All", IsSelected = true });
            foreach (string category in AvailableCategories)
            {
                CategoryFilters.Add(new CategoryFilterOption { Name = category, IsSelected = false });
            }

            ShowByCategoryCommand = new RelayCommand(() => IsGroupedByCategory = true);
            ShowByAssetCommand = new RelayCommand(() => IsGroupedByCategory = false);
            SelectCategoryCommand = new RelayCommand<CategoryFilterOption>(SelectCategory);
            OpenAddCommand = new RelayCommand(OpenAddEditor);
            OpenEditCommand = new RelayCommand<InvestmentModel>(OpenEditEditor);
            SaveEditorCommand = new RelayCommand(SaveEditor);
            CancelEditorCommand = new RelayCommand(() => IsEditorOpen = false);
            OpenTopUpCommand = new RelayCommand<InvestmentModel>(OpenTopUp);
            ConfirmTopUpCommand = new RelayCommand(ConfirmTopUp);
            CancelTopUpCommand = new RelayCommand(() => IsTopUpOpen = false);
            RemoveInvestmentCommand = new RelayCommand<InvestmentModel>(RemoveInvestment);

            RefreshAll();
        }

        private void SelectCategory(CategoryFilterOption option)
        {
            _selectedCategoryFilter = option.Name;
            foreach (var filter in CategoryFilters)
            {
                filter.IsSelected = ReferenceEquals(filter, option);
            }

            RefreshFilteredHoldings();
        }

        private void OpenAddEditor()
        {
            _editingHolding = null;
            EditorTitle = "Add Investment";
            EditorName = string.Empty;
            EditorTicker = string.Empty;
            EditorCategory = _selectedCategoryFilter == "All" ? "ETFs" : _selectedCategoryFilter;
            EditorUseUnitTracking = false;
            EditorQuantityText = string.Empty;
            EditorAvgPriceText = string.Empty;
            EditorCurrentPriceText = string.Empty;
            EditorInvestedText = string.Empty;
            EditorCurrentValueText = string.Empty;
            EditorDividendsText = "0";
            EditorGoalName = "None";
            EditorNotes = string.Empty;
            EditorErrorMessage = string.Empty;
            IsTopUpOpen = false;
            IsEditorOpen = true;
        }

        private void OpenEditEditor(InvestmentModel holding)
        {
            _editingHolding = holding;
            EditorTitle = $"Edit {holding.Name}";
            EditorName = holding.Name;
            EditorTicker = holding.Ticker;
            EditorCategory = holding.Category;
            EditorUseUnitTracking = holding.UseUnitTracking;
            EditorQuantityText = holding.Quantity.ToString(CultureInfo.InvariantCulture);
            EditorAvgPriceText = holding.AverageBuyPrice.ToString(CultureInfo.InvariantCulture);
            EditorCurrentPriceText = holding.CurrentUnitPrice.ToString(CultureInfo.InvariantCulture);
            EditorInvestedText = holding.InvestedAmount.ToString(CultureInfo.InvariantCulture);
            EditorCurrentValueText = holding.CurrentValue.ToString(CultureInfo.InvariantCulture);
            EditorDividendsText = holding.DividendsReceived.ToString(CultureInfo.InvariantCulture);
            EditorGoalName = string.IsNullOrWhiteSpace(holding.GoalName) ? "None" : holding.GoalName;
            EditorNotes = holding.Notes;
            EditorErrorMessage = string.Empty;
            IsTopUpOpen = false;
            IsEditorOpen = true;
        }

        private void SaveEditor()
        {
            if (string.IsNullOrWhiteSpace(EditorName))
            {
                EditorErrorMessage = "Enter an investment name.";
                return;
            }

            if (!TryParseDecimal(EditorDividendsText, out decimal dividends, allowEmptyAsZero: true) || dividends < 0)
            {
                EditorErrorMessage = "Dividends must be a non-negative number.";
                return;
            }

            decimal quantity = 0m;
            decimal avgPrice = 0m;
            decimal currentPrice = 0m;
            decimal invested = 0m;
            decimal currentValue = 0m;

            if (EditorUseUnitTracking)
            {
                if (!TryParseDecimal(EditorQuantityText, out quantity) || quantity <= 0 ||
                    !TryParseDecimal(EditorAvgPriceText, out avgPrice) || avgPrice < 0 ||
                    !TryParseDecimal(EditorCurrentPriceText, out currentPrice) || currentPrice < 0)
                {
                    EditorErrorMessage = "Enter valid positive quantity and non-negative unit prices.";
                    return;
                }
            }
            else
            {
                if (!TryParseDecimal(EditorInvestedText, out invested) || invested < 0 ||
                    !TryParseDecimal(EditorCurrentValueText, out currentValue) || currentValue < 0)
                {
                    EditorErrorMessage = "Enter valid non-negative invested and current values.";
                    return;
                }
            }

            if (_editingHolding == null)
            {
                var created = new InvestmentModel
                {
                    Color = GetCategoryOrNextColor(EditorCategory)
                };
                ApplyEditorFields(created, quantity, avgPrice, currentPrice, invested, currentValue, dividends);
                _allHoldings.Add(created);
            }
            else
            {
                ApplyEditorFields(_editingHolding, quantity, avgPrice, currentPrice, invested, currentValue, dividends);
            }

            EditorErrorMessage = string.Empty;
            IsEditorOpen = false;
            RefreshAll();
        }

        private void ApplyEditorFields(
            InvestmentModel target,
            decimal quantity,
            decimal avgPrice,
            decimal currentPrice,
            decimal invested,
            decimal currentValue,
            decimal dividends)
        {
            target.Name = EditorName.Trim();
            target.Ticker = EditorTicker.Trim().ToUpperInvariant();
            target.Category = string.IsNullOrWhiteSpace(EditorCategory) ? "Other" : EditorCategory;
            target.DividendsReceived = dividends;
            target.GoalName = string.Equals(EditorGoalName, "None", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : EditorGoalName.Trim();
            target.Notes = EditorNotes.Trim();
            target.UseUnitTracking = EditorUseUnitTracking;

            if (EditorUseUnitTracking)
            {
                target.Quantity = quantity;
                target.AverageBuyPrice = avgPrice;
                target.CurrentUnitPrice = currentPrice;
            }
            else
            {
                target.InvestedAmount = invested;
                target.CurrentValue = currentValue;
            }

            target.LastEdited = DateTime.Now;
        }

        private void OpenTopUp(InvestmentModel holding)
        {
            _topUpHolding = holding;
            TopUpTargetName = holding.HasTicker ? $"{holding.Name} ({holding.Ticker})" : holding.Name;
            TopUpIsUnitTracked = holding.UseUnitTracking;
            TopUpAmountText = string.Empty;
            TopUpUnitsText = string.Empty;
            TopUpUnitPriceText = holding.CurrentUnitPrice > 0
                ? holding.CurrentUnitPrice.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            TopUpErrorMessage = string.Empty;
            IsEditorOpen = false;
            IsTopUpOpen = true;
        }

        private void ConfirmTopUp()
        {
            if (_topUpHolding == null)
            {
                IsTopUpOpen = false;
                return;
            }

            if (TopUpIsUnitTracked)
            {
                if (!TryParseDecimal(TopUpUnitsText, out decimal addedUnits) || addedUnits <= 0 ||
                    !TryParseDecimal(TopUpUnitPriceText, out decimal buyPrice) || buyPrice < 0)
                {
                    TopUpErrorMessage = "Enter a valid number of units and purchase price.";
                    return;
                }

                decimal existingCost = _topUpHolding.Quantity * _topUpHolding.AverageBuyPrice;
                decimal newQuantity = _topUpHolding.Quantity + addedUnits;
                decimal weightedAvg = newQuantity > 0
                    ? (existingCost + (addedUnits * buyPrice)) / newQuantity
                    : buyPrice;

                _topUpHolding.Quantity = newQuantity;
                _topUpHolding.AverageBuyPrice = Math.Round(weightedAvg, 4);
                _topUpHolding.CurrentUnitPrice = buyPrice;
            }
            else
            {
                if (!TryParseDecimal(TopUpAmountText, out decimal amount) || amount <= 0)
                {
                    TopUpErrorMessage = "Enter a positive amount to add.";
                    return;
                }

                _topUpHolding.InvestedAmount += amount;
                _topUpHolding.CurrentValue += amount;
            }

            TopUpErrorMessage = string.Empty;
            IsTopUpOpen = false;
            RefreshAll();
        }

        private void RemoveInvestment(InvestmentModel holding)
        {
            if (_allHoldings.Remove(holding))
            {
                RefreshAll();
            }
        }

        private void RefreshAll()
        {
            RefreshKpisAndWeights();
            RefreshFilteredHoldings();
            RefreshAllocation();
            RefreshGrowthChart();
            RefreshGoals();
        }

        private void RefreshKpisAndWeights()
        {
            decimal totalValue = _allHoldings.Sum(h => h.CurrentValue);
            decimal totalInvested = _allHoldings.Sum(h => h.InvestedAmount);
            decimal totalDividends = _allHoldings.Sum(h => h.DividendsReceived);

            TotalPortfolioValue = totalValue;
            TotalInvested = totalInvested;
            TotalProfitLoss = totalValue - totalInvested;
            TotalProfitPercent = totalInvested > 0 ? (TotalProfitLoss / totalInvested) * 100m : 0m;
            TotalDividends = totalDividends;

            foreach (var holding in _allHoldings)
            {
                holding.PortfolioWeight = totalValue > 0
                    ? (double)(holding.CurrentValue / totalValue) * 100.0
                    : 0.0;
            }

            var best = _allHoldings
                .Where(h => h.InvestedAmount > 0)
                .OrderByDescending(h => h.ProfitPercent)
                .FirstOrDefault();

            if (best != null)
            {
                string label = best.HasTicker ? best.Ticker : best.Name;
                string sign = best.ProfitPercent >= 0 ? "+" : "";
                BestPerformerText = $"Best: {label} ({sign}{best.ProfitPercent:N1}%)";
            }
            else
            {
                BestPerformerText = "Best: —";
            }
        }

        private void RefreshFilteredHoldings()
        {
            IEnumerable<InvestmentModel> query = _allHoldings;

            if (_selectedCategoryFilter != "All")
            {
                query = query.Where(h => string.Equals(h.Category, _selectedCategoryFilter, StringComparison.OrdinalIgnoreCase));
            }

            query = SelectedSortOption switch
            {
                "Profit % (High → Low)" => query.OrderByDescending(h => h.ProfitPercent),
                "Profit $ (High → Low)" => query.OrderByDescending(h => h.ProfitLoss),
                "Name (A → Z)" => query.OrderBy(h => h.Name),
                "Last Updated" => query.OrderByDescending(h => h.LastEdited),
                _ => query.OrderByDescending(h => h.CurrentValue)
            };

            FilteredInvestments.Clear();
            foreach (var holding in query)
            {
                FilteredInvestments.Add(holding);
            }

            HoldingsCountText = _selectedCategoryFilter == "All"
                ? $"{FilteredInvestments.Count} holdings"
                : $"{FilteredInvestments.Count} of {_allHoldings.Count} holdings";

            OnPropertyChanged(nameof(HasFilteredInvestments));
        }

        private void RefreshAllocation()
        {
            AllocationSeries.Clear();
            AllocationBreakdown.Clear();

            decimal total = _allHoldings.Sum(h => h.CurrentValue);
            if (total <= 0)
            {
                return;
            }

            if (IsGroupedByCategory)
            {
                var groups = _allHoldings
                    .GroupBy(h => h.Category)
                    .Select(g => new
                    {
                        Category = g.Key,
                        Value = g.Sum(x => x.CurrentValue)
                    })
                    .OrderByDescending(g => g.Value)
                    .ToList();

                foreach (var group in groups)
                {
                    Brush color = GetCategoryOrNextColor(group.Category);
                    double actualPct = (double)(group.Value / total) * 100.0;
                    double? targetPct = InvestmentsStore.CategoryTargets.TryGetValue(group.Category, out double t) && t > 0
                        ? t
                        : null;

                    AllocationBreakdown.Add(new AllocationItemModel
                    {
                        Name = group.Category,
                        Color = color,
                        CurrentValue = group.Value,
                        ActualPercent = actualPct,
                        TargetPercent = targetPct
                    });

                    AllocationSeries.Add(new PieSeries
                    {
                        Title = group.Category,
                        Values = new ChartValues<double> { (double)group.Value },
                        Fill = color,
                        Stroke = Hex("#1A1A1A"),
                        StrokeThickness = 2,
                        DataLabels = false
                    });
                }
            }
            else
            {
                foreach (var holding in _allHoldings.OrderByDescending(h => h.CurrentValue))
                {
                    Brush color = holding.Color ?? GetCategoryOrNextColor(holding.Category);
                    double actualPct = (double)(holding.CurrentValue / total) * 100.0;

                    AllocationBreakdown.Add(new AllocationItemModel
                    {
                        Name = holding.HasTicker ? $"{holding.Name} ({holding.Ticker})" : holding.Name,
                        Color = color,
                        CurrentValue = holding.CurrentValue,
                        ActualPercent = actualPct
                    });

                    AllocationSeries.Add(new PieSeries
                    {
                        Title = holding.HasTicker ? holding.Ticker : holding.Name,
                        Values = new ChartValues<double> { (double)holding.CurrentValue },
                        Fill = color,
                        Stroke = Hex("#1A1A1A"),
                        StrokeThickness = 2,
                        DataLabels = false
                    });
                }
            }
        }

        private void RefreshGrowthChart()
        {
            GrowthSeries.Clear();

            var now = DateTime.Now;
            var labels = new string[6];
            for (int i = 0; i < 6; i++)
            {
                labels[i] = now.AddMonths(-(5 - i)).ToString("MMM", CultureInfo.InvariantCulture);
            }
            GrowthLabels = labels;
            OnPropertyChanged(nameof(GrowthLabels));

            // Project a 6-month ramp ending at live totals until transaction history is added.
            double currentTotal = (double)TotalPortfolioValue;
            double currentInvested = (double)TotalInvested;
            double[] valueMultipliers = { 0.72, 0.78, 0.83, 0.88, 0.94, 1.00 };
            double[] investedMultipliers = { 0.75, 0.80, 0.85, 0.90, 0.95, 1.00 };

            var valuePoints = new ChartValues<double>(valueMultipliers.Select(m => Math.Round(currentTotal * m, 0)));
            var investedPoints = new ChartValues<double>(investedMultipliers.Select(m => Math.Round(currentInvested * m, 0)));

            var greenFill = new SolidColorBrush(Color.FromArgb(42, 76, 175, 80));
            greenFill.Freeze();

            GrowthSeries.Add(new LineSeries
            {
                Title = "Portfolio Value",
                Values = valuePoints,
                Stroke = Hex("#4CAF50"),
                StrokeThickness = 2.5,
                Fill = greenFill,
                PointGeometrySize = 6,
                LineSmoothness = 0.3
            });

            GrowthSeries.Add(new LineSeries
            {
                Title = "Total Invested",
                Values = investedPoints,
                Stroke = Hex("#888888"),
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                Fill = Brushes.Transparent,
                PointGeometry = null,
                LineSmoothness = 0.2
            });
        }

        private void RefreshGoals()
        {
            Goals.Clear();
            int index = 0;

            foreach (var entry in InvestmentsStore.GoalTargets)
            {
                decimal funded = _allHoldings
                    .Where(h => string.Equals(h.GoalName, entry.Key, StringComparison.OrdinalIgnoreCase))
                    .Sum(h => h.CurrentValue);

                Goals.Add(new InvestmentGoalModel
                {
                    Name = entry.Key,
                    CurrentAmount = funded,
                    TargetAmount = entry.Value,
                    Color = _palette[index % _palette.Count]
                });
                index++;
            }
        }

        private Brush GetCategoryOrNextColor(string category)
        {
            if (_categoryColors.TryGetValue(category, out Brush? brush))
            {
                return brush;
            }

            return _palette[_allHoldings.Count % _palette.Count];
        }

        private static bool TryParseDecimal(string? input, out decimal result, bool allowEmptyAsZero = false)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                result = 0m;
                return allowEmptyAsZero;
            }

            string normalized = input.Trim().Replace(',', '.');
            return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out result);
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
