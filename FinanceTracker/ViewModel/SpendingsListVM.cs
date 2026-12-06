using FinanceTracker.Model;
using LiveCharts;
using LiveCharts.Configurations;
using LiveCharts.Wpf;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace FinanceTracker.ViewModel
{
    public class SpendingsListVM : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private DateTime _selectedMonth;

        public ObservableCollection<SpendingsListModel> Spendings { get; set; }
        public SeriesCollection PieChartSpendings { get; set; }
        public ICommand PreviousMonthCommand { get; }
        public ICommand NextMonthCommand { get; }
        public ICommand PreviousYearCommand { get; }
        public ICommand NextYearCommand { get; }
        public ICommand AddCommand { get; }
        public ICommand AddValueCommand { get; }
        public ICommand UndoCommand { get; }
        public ICommand RemoveCommand { get; }

        public string SelectedMonthDisplay =>
            _selectedMonth.ToString("MMMM", CultureInfo.InvariantCulture).ToUpperInvariant();

        public string SelectedYearDisplay =>
            _selectedMonth.Year.ToString(CultureInfo.InvariantCulture);

        private static Brush Hex(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }

        private readonly List<Brush> _colorPalette = new()
        {
            Hex("#2ECC71"),
            Hex("#3498DB"),
            Hex("#E74C3C"),
            Hex("#F1C40F"),
            Hex("#9B59B6"),
            Hex("#E67E22"),
            Hex("#1ABC9C"),
            Hex("#E84393"),
            Hex("#34495E"),
            Hex("#00CEC9")
        };

        private Brush GetNextColor()
        {
            var usedColors = Spendings
                .Select(s => s.Color)
                .OfType<SolidColorBrush>()
                .Select(b => b.Color)
                .ToHashSet();

            var available = _colorPalette
                .OfType<SolidColorBrush>()
                .FirstOrDefault(b => !usedColors.Contains(b.Color));

            if (available != null)
                return available;

            return _colorPalette[Spendings.Count % _colorPalette.Count];
        }

        private void Save()
        {
            FinanceDataStore.SaveSpendings(_selectedMonth.Year, _selectedMonth.Month, Spendings);
        }

        private void TrackItem(SpendingsListModel item)
        {
            item.PropertyChanged += OnItemPropertyChanged;
        }

        private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SpendingsListModel.Name))
            {
                Save();
            }
        }

        public SpendingsListVM()
        {
            var today = DateTime.Today;
            _selectedMonth = new DateTime(today.Year, today.Month, 1);

            Spendings = new ObservableCollection<SpendingsListModel>();
            PieChartSpendings = new SeriesCollection();

            LoadSelectedMonth();

            PreviousMonthCommand = new RelayCommand(() => ChangeMonth(-1));
            NextMonthCommand = new RelayCommand(() => ChangeMonth(1));
            PreviousYearCommand = new RelayCommand(() => ChangeYear(-1));
            NextYearCommand = new RelayCommand(() => ChangeYear(1));
            AddCommand = new RelayCommand(ExecuteAdd);
            AddValueCommand = new RelayCommand<SpendingsListModel>(ExecuteAddValue, CanExecuteAddValue);
            UndoCommand = new RelayCommand<SpendingsListModel>(ExecuteUndo, CanExecuteUndo);
            RemoveCommand = new RelayCommand<SpendingsListModel>(ExecuteRemove);
        }

        private void ChangeMonth(int monthOffset)
        {
            _selectedMonth = _selectedMonth.AddMonths(monthOffset);
            OnPropertyChanged(nameof(SelectedMonthDisplay));
            OnPropertyChanged(nameof(SelectedYearDisplay));
            LoadSelectedMonth();
        }

        private void ChangeYear(int yearOffset)
        {
            int targetYear = _selectedMonth.Year + yearOffset;
            if (targetYear < 1 || targetYear > 9999)
            {
                return;
            }

            _selectedMonth = _selectedMonth.AddYears(yearOffset);
            OnPropertyChanged(nameof(SelectedYearDisplay));
            LoadSelectedMonth();
        }

        private void LoadSelectedMonth()
        {
            foreach (var item in Spendings)
            {
                item.PropertyChanged -= OnItemPropertyChanged;
            }

            foreach (var series in PieChartSpendings.OfType<PieSeries>())
            {
                BindingOperations.ClearAllBindings(series);
            }

            PieChartSpendings.Clear();
            Spendings.Clear();

            foreach (var element in FinanceDataStore.LoadSpendings(_selectedMonth.Year, _selectedMonth.Month))
            {
                Spendings.Add(element);
            }

            foreach (var element in Spendings)
            {
                AddSpendingToChart(element);
                TrackItem(element);
            }

            CommandManager.InvalidateRequerySuggested();
        }

        private void ExecuteAdd()
        {
            var newSpending = new SpendingsListModel
            {
                Name = "New Spending",
                Color = GetNextColor()
            };

            Spendings.Add(newSpending);
            AddSpendingToChart(newSpending);
            TrackItem(newSpending);
            Save();
        }

        private static bool CanExecuteAddValue(SpendingsListModel item)
        {
            return item != null && TryParsePositiveDecimal(item.AmountToAdd, out _);
        }

        private void ExecuteAddValue(SpendingsListModel item)
        {
            if (item != null && TryParsePositiveDecimal(item.AmountToAdd, out decimal amount))
            {
                item.AddValue(amount);
                Save();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private static bool CanExecuteUndo(SpendingsListModel item)
        {
            return item != null && item.CanUndo;
        }

        private void ExecuteUndo(SpendingsListModel item)
        {
            if (item != null && item.Undo())
            {
                Save();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private static bool TryParsePositiveDecimal(string? input, out decimal result)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                result = 0m;
                return false;
            }

            string normalized = input.Trim().Replace(',', '.');
            return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out result) && result > 0;
        }

        private void AddSpendingToChart(SpendingsListModel item)
        {
            if (item.Color == null)
            {
                item.Color = GetNextColor();
            }

            var series = new PieSeries
            {
                Values = new ChartValues<SpendingsListModel> { item },
                Configuration = Mappers.Pie<SpendingsListModel>().Value(model => (double)model.Value),
                DataLabels = true,
                Tag = item,
                Fill = item.Color
            };

            BindingOperations.SetBinding(series, PieSeries.TitleProperty, new Binding("Name") { Source = item });
            BindingOperations.SetBinding(series, PieSeries.FillProperty, new Binding("Color") { Source = item });

            PieChartSpendings.Add(series);
        }

        private void RemoveSpendingFromChart(SpendingsListModel item)
        {
            var seriesToRemove = PieChartSpendings
                .OfType<PieSeries>()
                .FirstOrDefault(s => ReferenceEquals(s.Tag, item) || (s.Values != null && s.Values.Cast<object>().Contains(item)));

            if (seriesToRemove != null)
            {
                BindingOperations.ClearAllBindings(seriesToRemove);
                PieChartSpendings.Remove(seriesToRemove);
            }
        }

        private void ExecuteRemove(SpendingsListModel itemToRemove)
        {
            if (itemToRemove != null && Spendings.Contains(itemToRemove))
            {
                itemToRemove.PropertyChanged -= OnItemPropertyChanged;
                Spendings.Remove(itemToRemove);
                RemoveSpendingFromChart(itemToRemove);
                Save();
            }
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

